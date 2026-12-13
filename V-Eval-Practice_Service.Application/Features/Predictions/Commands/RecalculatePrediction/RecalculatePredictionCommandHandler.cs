using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Predictions.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Predictions.Commands.RecalculatePrediction;

public class RecalculatePredictionCommandHandler
    : IRequestHandler<RecalculatePredictionCommand, Result<RecalculatePredictionResponseDto>>
{
    private const double DefaultTimeBudgetHours = 6.0;
    private const double ConfidenceZ95 = 1.96;

    private readonly IScorePredictionRepository _predictionRepo;
    private readonly IMockExamRepository _mockExamRepo;
    private readonly IExamSubmissionRepository _examSubmissionRepo;
    private readonly IMistakeNotebookRepository _mistakeRepo;
    private readonly ILearningProfileRepository _learningProfileRepo;
    private readonly IContentGrpcClient _contentGrpc;
    private readonly IIdentityGrpcClient? _identityGrpc;
    private readonly ILearningRoadmapRepository? _roadmapRepo;
    private readonly IScorePrescriptionRepository? _prescriptionRepo;
    private readonly ILogger<RecalculatePredictionCommandHandler> _logger;

    public RecalculatePredictionCommandHandler(
        IScorePredictionRepository predictionRepo,
        IMockExamRepository mockExamRepo,
        IExamSubmissionRepository examSubmissionRepo,
        IMistakeNotebookRepository mistakeRepo,
        ILearningProfileRepository learningProfileRepo,
        IContentGrpcClient contentGrpc,
        ILogger<RecalculatePredictionCommandHandler>? logger = null,
        IIdentityGrpcClient? identityGrpc = null,
        ILearningRoadmapRepository? roadmapRepo = null,
        IScorePrescriptionRepository? prescriptionRepo = null)
    {
        _predictionRepo = predictionRepo;
        _mockExamRepo = mockExamRepo;
        _examSubmissionRepo = examSubmissionRepo;
        _mistakeRepo = mistakeRepo;
        _learningProfileRepo = learningProfileRepo;
        _contentGrpc = contentGrpc;
        _identityGrpc = identityGrpc;
        _roadmapRepo = roadmapRepo;
        _prescriptionRepo = prescriptionRepo;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<RecalculatePredictionCommandHandler>.Instance;
    }

    public async Task<Result<RecalculatePredictionResponseDto>> Handle(
        RecalculatePredictionCommand command,
        CancellationToken cancellationToken)
    {
        var studentId = command.EffectiveStudentId;
        var req = command.Request ?? new RecalculatePredictionRequestDto();
        var timeBudgetHours = req.TimeBudgetHours is > 0
            ? Math.Round(Math.Clamp(req.TimeBudgetHours.Value, 1.0, 40.0), 1)
            : DefaultTimeBudgetHours;

        var previousPrediction = await _predictionRepo.GetLatestByStudentIdAsync(studentId, cancellationToken);
        var profiles = (await _learningProfileRepo.GetByStudentIdAsync(studentId, cancellationToken))?.ToList()
                       ?? new List<LearningProfile>();
        var submissions = (await _examSubmissionRepo.GetSummariesByStudentIdAsync(studentId, cancellationToken))?.ToList();
        if (submissions == null || submissions.Count == 0)
        {
            submissions = (await _examSubmissionRepo.GetByStudentIdAsync(studentId, cancellationToken))?.ToList();
        }
        submissions ??= new List<ExamSubmission>();

        if (req.ReferenceSubmissionId.HasValue && _mockExamRepo != null)
        {
            var refSub = await _mockExamRepo.GetByIdAsync(req.ReferenceSubmissionId.Value, cancellationToken);
            if (refSub != null && submissions.All(s => s.SubmissionId != refSub.SubmissionId))
            {
                submissions.Add(refSub);
            }
        }

        var targetScore = await ResolveTargetScoreAsync(studentId, previousPrediction, cancellationToken);
        var (predictedScore, sem) = ComputePredictedScoreAndSem(submissions, profiles, previousPrediction);

        var scoreMin = Math.Max(0, (int)Math.Round(predictedScore - ConfidenceZ95 * sem));
        var scoreMax = Math.Min(1200, (int)Math.Round(predictedScore + ConfidenceZ95 * sem));
        var deficitScore = Math.Max(0, targetScore - predictedScore);
        var status = deficitScore == 0
            ? "ON_TRACK"
            : (deficitScore > 50 ? "CRITICAL" : "AT_RISK");

        var candidateItems = await BuildWeaknessCandidatesAsync(studentId, profiles, cancellationToken);
        var optimalPrescriptions = SelectOptimalKnapsackItems(candidateItems, timeBudgetHours);
        var totalRecommendedHours = Math.Round(optimalPrescriptions.Sum(p => p.StudyHoursNeeded), 1);

        var prediction = new ScorePrediction
        {
            PredictionId = Guid.NewGuid(),
            StudentId = studentId,
            PredictedScore = predictedScore,
            PredictedScoreMin = scoreMin,
            PredictedScoreMax = scoreMax,
            ConfidenceRate = 0.95,
            TargetScore = targetScore,
            DeficitScore = deficitScore,
            SemScore = sem,
            PrescriptionItems = JsonSerializer.Serialize(optimalPrescriptions),
            CalculationSource = string.IsNullOrWhiteSpace(req.TriggerSource) ? "MOCK_EXAM" : req.TriggerSource,
            CreatedAt = DateTime.UtcNow
        };

        await _predictionRepo.AddAsync(prediction, cancellationToken);

        // Lưu chuẩn hóa từng mục Toa bù điểm vào bảng ScorePrescriptions để nối sang chặng học P-L-A-R
        if (_prescriptionRepo != null && optimalPrescriptions.Count > 0)
        {
            try
            {
                await _prescriptionRepo.SupersedeOpenForStudentAsync(studentId, prediction.PredictionId, cancellationToken);
                var activeRoadmap = _roadmapRepo != null
                    ? (await _roadmapRepo.GetActiveByStudentIdAsync(studentId, cancellationToken)
                       ?? await _roadmapRepo.GetLatestByStudentIdAsync(studentId, cancellationToken))
                    : null;

                var nodeBySkill = activeRoadmap?.Nodes
                    .GroupBy(n => n.SkillId)
                    .ToDictionary(g => g.Key, g => g.First())
                    ?? new Dictionary<Guid, RoadmapNode>();

                var rows = optimalPrescriptions
                    .Where(p => p.SkillId != Guid.Empty)
                    .GroupBy(p => p.SkillId)
                    .Select(g => g.First())
                    .Select(p =>
                    {
                        nodeBySkill.TryGetValue(p.SkillId, out var linkedNode);
                        return new ScorePrescription
                        {
                            PrescriptionItemId = Guid.NewGuid(),
                            PredictionId = prediction.PredictionId,
                            StudentId = studentId,
                            SkillId = p.SkillId,
                            RoadmapNodeId = linkedNode?.NodeId,
                            EstimatedHours = Math.Round((decimal)Math.Max(0.5, p.StudyHoursNeeded), 1),
                            ExpectedScoreGain = Math.Round((decimal)Math.Max(0.0, p.DeltaScore), 2),
                            PriorityRank = p.PriorityRank,
                            Status = p.IsRemedied ? "RESOLVED" : "RECOMMENDED",
                            ResolvedAt = p.IsRemedied ? DateTime.UtcNow : null,
                            CreatedAt = prediction.CreatedAt
                        };
                    })
                    .ToList();

                await _prescriptionRepo.AddRangeAsync(rows, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Flow 6] Không thể lưu bản ghi ScorePrescriptions cho Prediction {PredictionId}.", prediction.PredictionId);
            }
        }

        _logger.LogInformation(
            "[Flow 6] Recalculated prediction {PredictionId} for student {StudentId}: Predicted={Predicted} [{Min}-{Max}] SEM={Sem}, Target={Target}, Budget={Budget}h, Selected={Count}",
            prediction.PredictionId, studentId, predictedScore, scoreMin, scoreMax, sem, targetScore, timeBudgetHours, optimalPrescriptions.Count);

        return Result<RecalculatePredictionResponseDto>.Success(new RecalculatePredictionResponseDto
        {
            PredictionId = prediction.PredictionId,
            StudentId = studentId,
            PredictedScore = predictedScore,
            ScoreRange = new ScoreRangeDto { Min = scoreMin, Max = scoreMax },
            SemScore = sem,
            ConfidenceRate = 0.95,
            TimeBudgetHours = timeBudgetHours,
            TotalRecommendedHours = totalRecommendedHours,
            TargetScore = targetScore,
            DeficitScore = deficitScore,
            Status = status,
            CalculationSource = prediction.CalculationSource,
            PrescriptionItemsCount = optimalPrescriptions.Count,
            CreatedAt = prediction.CreatedAt
        });
    }

    private async Task<int> ResolveTargetScoreAsync(
        Guid studentId,
        ScorePrediction? previousPrediction,
        CancellationToken ct)
    {
        if (_identityGrpc != null)
        {
            try
            {
                var identityProfile = await _identityGrpc.GetStudentProfileAsync(studentId, ct);
                if (identityProfile.Exists && identityProfile.TargetScore >= 400)
                {
                    return Math.Clamp(identityProfile.TargetScore, 400, 1200);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Flow 6] Failed to resolve TargetScore from Identity gRPC for {StudentId}", studentId);
            }
        }

        if (_roadmapRepo != null)
        {
            try
            {
                var roadmap = await _roadmapRepo.GetActiveByStudentIdAsync(studentId, ct)
                              ?? await _roadmapRepo.GetLatestByStudentIdAsync(studentId, ct);
                if (roadmap != null && roadmap.TargetScore >= 400)
                {
                    return Math.Clamp(roadmap.TargetScore, 400, 1200);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Flow 6] Failed to resolve TargetScore from LearningRoadmap for {StudentId}", studentId);
            }
        }

        if (previousPrediction?.TargetScore is >= 400)
        {
            return Math.Clamp(previousPrediction.TargetScore.Value, 400, 1200);
        }

        return 900;
    }

    private static (int PredictedScore, double Sem) ComputePredictedScoreAndSem(
        List<ExamSubmission> submissions,
        List<LearningProfile> profiles,
        ScorePrediction? previousPrediction)
    {
        var completed = submissions
            .Where(s => s.TotalQuestions >= 10 &&
                        !string.Equals(s.ExamType, "KNAPSACK_PRACTICE", StringComparison.OrdinalIgnoreCase) &&
                        (s.TotalScore > 0 || s.TotalCorrect > 0 ||
                        s.Status.Contains("COMPLETED", StringComparison.OrdinalIgnoreCase) ||
                        s.Status.Contains("GRADED", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => s.CompletedAt != default ? s.CompletedAt : s.StartedAt)
            .Take(5)
            .ToList();

        double predicted;
        int latestQuestions = 60;

        if (completed.Count > 0)
        {
            latestQuestions = Math.Max(20, completed[0].TotalQuestions);
            double weightedSum = 0.0;
            double totalWeight = 0.0;
            var scaledScores = new List<double>(completed.Count);

            for (int i = 0; i < completed.Count; i++)
            {
                var scaled = ScaleSubmissionScore(completed[i]);
                scaledScores.Add(scaled);
                double weight = Math.Pow(0.72, i);
                weightedSum += scaled * weight;
                totalWeight += weight;
            }

            predicted = totalWeight > 0 ? weightedSum / totalWeight : scaledScores[0];

            // Tính SEM thực tế dựa trên sai số chuẩn nhị thức của đề + độ phân tán qua các lần thi
            double p = Math.Clamp(predicted / 1200.0, 0.05, 0.95);
            double itemSe = 420.0 * Math.Sqrt(p * (1.0 - p) / latestQuestions);

            double empiricalSe = 0.0;
            if (scaledScores.Count >= 2)
            {
                double mean = scaledScores.Average();
                double variance = scaledScores.Sum(x => (x - mean) * (x - mean)) / (scaledScores.Count - 1);
                empiricalSe = Math.Sqrt(variance) / Math.Sqrt(scaledScores.Count);
            }

            double combinedSem = empiricalSe > 0
                ? (0.55 * itemSe + 0.45 * empiricalSe)
                : itemSe;

            return (
                Math.Clamp((int)Math.Round(predicted), 100, 1200),
                Math.Round(Math.Clamp(combinedSem, 10.0, 45.0), 1)
            );
        }

        if (profiles.Count > 0)
        {
            double avgMastery = Math.Clamp(profiles.Average(pr => pr.MasteryScore), 0.1, 0.98);
            predicted = Math.Clamp((int)Math.Round(avgMastery * 1200.0), 100, 1200);
            double variance = profiles.Count >= 2
                ? profiles.Sum(pr => Math.Pow((pr.MasteryScore - avgMastery) * 1200.0, 2)) / (profiles.Count - 1)
                : 0.0;
            double profileSe = profiles.Count >= 2
                ? Math.Sqrt(variance) / Math.Sqrt(profiles.Count) * 0.25
                : 24.0;
            double itemSe = 420.0 * Math.Sqrt(avgMastery * (1.0 - avgMastery) / 60.0);
            double sem = Math.Round(Math.Clamp(0.6 * itemSe + 0.4 * profileSe, 12.0, 45.0), 1);
            return ((int)predicted, sem);
        }

        int fallbackScore = previousPrediction?.PredictedScore is > 0 ? previousPrediction.PredictedScore.Value : 650;
        double fallbackSem = previousPrediction?.SemScore is > 0 ? previousPrediction.SemScore.Value : 26.0;
        return (Math.Clamp(fallbackScore, 100, 1200), Math.Round(Math.Clamp(fallbackSem, 10.0, 45.0), 1));
    }

    private static double ScaleSubmissionScore(ExamSubmission s)
    {
        if (s.TotalQuestions > 0 && s.TotalCorrect >= 0)
        {
            if (s.TotalScore > 120 && s.TotalScore <= 1200)
            {
                return s.TotalScore;
            }

            return Math.Clamp((double)s.TotalCorrect / s.TotalQuestions * 1200.0, 0.0, 1200.0);
        }

        return Math.Clamp(s.TotalScore, 0.0, 1200.0);
    }

    private async Task<List<PrescriptionItemDto>> BuildWeaknessCandidatesAsync(
        Guid studentId,
        List<LearningProfile> profiles,
        CancellationToken ct)
    {
        IReadOnlyList<SkillTreeNodeDto> skillTree = Array.Empty<SkillTreeNodeDto>();
        try
        {
            skillTree = await _contentGrpc.GetSkillsTreeAsync(ct) ?? Array.Empty<SkillTreeNodeDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Flow 6] Failed to fetch SkillsTree from Content gRPC");
        }

        var skillLookup = skillTree.ToDictionary(s => s.SkillId, s => s);
        var profileBySkill = profiles.GroupBy(p => p.SkillId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().MasteryScore);

        var (mistakes, _) = await _mistakeRepo.GetByFilterAsync(
            studentId,
            skillId: null,
            cognitiveErrorTag: null,
            isMastered: false,
            pageIndex: 1,
            pageSize: 20,
            ct: ct);

        var candidates = new Dictionary<Guid, PrescriptionItemDto>();

        if (mistakes != null)
        {
            foreach (var group in mistakes.Where(m => m.SkillId != Guid.Empty).GroupBy(m => m.SkillId))
            {
                var skillId = group.Key;
                var skillNode = skillLookup.TryGetValue(skillId, out var node) ? node : null;
                var mastery = profileBySkill.TryGetValue(skillId, out var mScore) ? mScore : 0.45;
                var errorCount = group.Count();
                var weightFactor = skillNode != null && skillNode.Weight > 0 ? Math.Clamp(skillNode.Weight, 0.8, 1.5) : 1.0;

                double deltaScore = Math.Round(Math.Clamp((12.0 + errorCount * 4.5 + (1.0 - mastery) * 18.0) * weightFactor, 10.0, 48.0), 1);
                double hours = Math.Round(Math.Clamp(1.0 + Math.Min(3, errorCount) * 0.2 + Math.Max(0.0, 0.75 - mastery) * 1.4, 1.0, 2.5) * 2.0) / 2.0;

                var patternId = !string.IsNullOrWhiteSpace(group.First().PatternId) && group.First().PatternId != "STANDARD"
                    ? group.First().PatternId
                    : (skillNode?.DomainCode is { Length: > 0 } code ? $"{code}_{skillId.ToString()[..6].ToUpperInvariant()}" : $"SKILL_{skillId.ToString()[..8].ToUpperInvariant()}");

                candidates[skillId] = new PrescriptionItemDto
                {
                    PatternId = patternId,
                    PatternName = skillNode?.Name is { Length: > 0 } sName ? sName : $"Kỹ năng trọng tâm #{skillId.ToString()[..8]}",
                    SkillId = skillId,
                    DeltaScore = deltaScore,
                    StudyHoursNeeded = hours,
                    RoiScore = Math.Round(deltaScore / hours, 2),
                    IsRemedied = false
                };
            }
        }

        foreach (var prof in profiles.Where(p => p.SkillId != Guid.Empty && p.MasteryScore < 0.78).OrderBy(p => p.MasteryScore))
        {
            if (candidates.ContainsKey(prof.SkillId))
            {
                continue;
            }

            var skillNode = skillLookup.TryGetValue(prof.SkillId, out var node) ? node : null;
            var weightFactor = skillNode != null && skillNode.Weight > 0 ? Math.Clamp(skillNode.Weight, 0.8, 1.5) : 1.0;
            double deltaScore = Math.Round(Math.Clamp((0.82 - prof.MasteryScore) * 42.0 * weightFactor, 8.0, 38.0), 1);
            double hours = Math.Round(Math.Clamp(1.0 + Math.Max(0.0, 0.78 - prof.MasteryScore) * 2.1, 1.0, 2.5) * 2.0) / 2.0;

            var patternId = skillNode?.DomainCode is { Length: > 0 } code
                ? $"{code}_{prof.SkillId.ToString()[..6].ToUpperInvariant()}"
                : $"SKILL_{prof.SkillId.ToString()[..8].ToUpperInvariant()}";

            candidates[prof.SkillId] = new PrescriptionItemDto
            {
                PatternId = patternId,
                PatternName = skillNode?.Name is { Length: > 0 } sName ? sName : $"Chuyên đề #{prof.SkillId.ToString()[..8]}",
                SkillId = prof.SkillId,
                DeltaScore = deltaScore,
                StudyHoursNeeded = hours,
                RoiScore = Math.Round(deltaScore / hours, 2),
                IsRemedied = false
            };
        }

        var allCandidates = candidates.Values.ToList();
        if (skillLookup.Count > 0)
        {
            var withEnoughQuestions = allCandidates
                .Where(c => skillLookup.TryGetValue(c.SkillId, out var sn) && sn.QuestionCount >= 2)
                .ToList();
            if (withEnoughQuestions.Count >= 3)
            {
                return withEnoughQuestions;
            }

            var withAnyQuestions = allCandidates
                .Where(c => skillLookup.TryGetValue(c.SkillId, out var sn) && sn.QuestionCount >= 1)
                .ToList();
            if (withAnyQuestions.Count > 0)
            {
                return withAnyQuestions;
            }
        }

        return allCandidates;
    }

    /// <summary>
    /// Giải bài toán Balo 0/1 Knapsack theo đơn vị 0.5 giờ nhằm tối đa hóa điểm cộng trong quỹ thời gian hiện có.
    /// </summary>
    public static List<PrescriptionItemDto> SelectOptimalKnapsackItems(
        List<PrescriptionItemDto> candidates,
        double timeBudgetHours,
        int maxItems = 3)
    {
        if (candidates == null || candidates.Count == 0 || timeBudgetHours <= 0)
        {
            return new List<PrescriptionItemDto>();
        }

        int budgetUnits = Math.Max(1, (int)Math.Floor(timeBudgetHours * 2.0 + 1e-6));
        int n = candidates.Count;
        var weights = candidates.Select(c => Math.Max(1, (int)Math.Round(c.StudyHoursNeeded * 2.0))).ToArray();
        var values = candidates.Select(c => c.DeltaScore).ToArray();

        // DP[i, w] = max DeltaScore using first i items within w half-hour units (and keeping track of item count <= maxItems is handled by 2D or post-ranking if > maxItems)
        var dp = new double[n + 1, budgetUnits + 1];
        var keep = new bool[n + 1, budgetUnits + 1];

        for (int i = 1; i <= n; i++)
        {
            int wItem = weights[i - 1];
            double vItem = values[i - 1];
            for (int w = 0; w <= budgetUnits; w++)
            {
                dp[i, w] = dp[i - 1, w];
                if (wItem <= w && dp[i - 1, w - wItem] + vItem > dp[i, w] + 1e-6)
                {
                    dp[i, w] = dp[i - 1, w - wItem] + vItem;
                    keep[i, w] = true;
                }
            }
        }

        var selected = new List<PrescriptionItemDto>();
        int remW = budgetUnits;
        for (int i = n; i >= 1 && remW > 0; i--)
        {
            if (keep[i, remW])
            {
                selected.Add(candidates[i - 1]);
                remW -= weights[i - 1];
            }
        }

        var ordered = selected
            .OrderByDescending(x => x.RoiScore)
            .ThenByDescending(x => x.DeltaScore)
            .Take(maxItems)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            ordered[i].PriorityRank = i + 1;
        }

        return ordered;
    }
}
