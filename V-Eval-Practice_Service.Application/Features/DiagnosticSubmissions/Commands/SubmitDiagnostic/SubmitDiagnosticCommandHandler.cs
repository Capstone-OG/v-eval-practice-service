using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions.DTOs;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Commands.GenerateRoadmap;
using V_Eval_Practice_Service.Domain.Constants;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions.Commands.SubmitDiagnostic;

public class SubmitDiagnosticCommandHandler : IRequestHandler<SubmitDiagnosticCommand, Result<SubmitDiagnosticResponseDto>>
{
    private const string DefaultCampusId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    private const string DefaultCampusName = "Cơ sở 1: ĐHQG TP.HCM";

    private readonly IExamSubmissionRepository _submissionRepository;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly IClassHeatmapRepository _heatmapRepository;
    private readonly IStudentActivityRepository _activityRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly IAiDiagnosticClient _aiDiagnosticClient;
    private readonly ISender _mediator;
    private readonly ILogger<SubmitDiagnosticCommandHandler> _logger;

    public SubmitDiagnosticCommandHandler(
        IExamSubmissionRepository submissionRepository,
        ILearningProfileRepository learningProfileRepository,
        IClassEnrollmentRepository classEnrollmentRepository,
        IClassHeatmapRepository heatmapRepository,
        IStudentActivityRepository activityRepository,
        IIdentityGrpcClient identityGrpcClient,
        IContentGrpcClient contentGrpcClient,
        IAiDiagnosticClient aiDiagnosticClient,
        ISender mediator,
        ILogger<SubmitDiagnosticCommandHandler> logger)
    {
        _submissionRepository = submissionRepository;
        _learningProfileRepository = learningProfileRepository;
        _classEnrollmentRepository = classEnrollmentRepository;
        _heatmapRepository = heatmapRepository;
        _activityRepository = activityRepository;
        _identityGrpcClient = identityGrpcClient;
        _contentGrpcClient = contentGrpcClient;
        _aiDiagnosticClient = aiDiagnosticClient;
        _mediator = mediator;
        _logger = logger;
    }

    public async Task<Result<SubmitDiagnosticResponseDto>> Handle(
        SubmitDiagnosticCommand request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Processing diagnostic submission for Student {StudentId}, Exam {ExamId}",
            request.StudentId, request.ExamId);

        if (request.StudentId == Guid.Empty)
        {
            return Result<SubmitDiagnosticResponseDto>.Failure(
                Error.Validation("Student.Invalid", "Mã định danh học sinh không hợp lệ."));
        }

        // 1. Lấy thông tin học sinh & Campus qua Identity gRPC (hỗ trợ fallback mềm nếu học sinh mới chưa gán Campus)
        string campusId = DefaultCampusId;
        string campusName = DefaultCampusName;
        int targetScore = request.TargetScore is > 0 ? request.TargetScore.Value : 900;

        try
        {
            var profile = await _identityGrpcClient.GetStudentProfileAsync(request.StudentId, cancellationToken);
            if (profile.Exists)
            {
                if (!string.IsNullOrWhiteSpace(profile.CampusId))
                {
                    campusId = profile.CampusId;
                    campusName = !string.IsNullOrWhiteSpace(profile.CampusName) ? profile.CampusName : DefaultCampusName;
                }

                if (profile.TargetScore > 0)
                {
                    targetScore = profile.TargetScore;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Identity gRPC unavailable when submitting diagnostic for Student {StudentId}. Using default campus {CampusId}.",
                request.StudentId, campusId);
        }

        // 2. Kiểm tra trường hợp phiên làm bài hiện tại quá 24 giờ (Unhappy Case: EXPIRED)
        DateTime completedAtUtc = request.CompletedAt.HasValue
            ? DateTime.SpecifyKind(request.CompletedAt.Value.ToUniversalTime(), DateTimeKind.Utc)
            : DateTime.UtcNow;

        bool isExpired = false;
        DateTime startTime = request.StartedAt.HasValue
            ? DateTime.SpecifyKind(request.StartedAt.Value.ToUniversalTime(), DateTimeKind.Utc)
            : completedAtUtc;

        if (request.StartedAt.HasValue && (completedAtUtc - startTime).TotalHours > 24)
        {
            isExpired = true;
        }
        else if (request.Answers != null && request.Answers.Sum(a => a.TimeSpentSeconds) > 86400)
        {
            isExpired = true;
            startTime = completedAtUtc.AddSeconds(-request.Answers.Sum(a => a.TimeSpentSeconds));
        }

        if (isExpired)
        {
            var expiredSubmission = new ExamSubmission
            {
                SubmissionId = Guid.NewGuid(),
                StudentId = request.StudentId,
                ExamId = request.ExamId,
                ExamType = "DIAGNOSTIC",
                TotalScore = 0,
                TotalCorrect = 0,
                TotalQuestions = request.Answers?.Count ?? 0,
                TotalTimeSpentSeconds = (int)Math.Min(Math.Max(0, (completedAtUtc - startTime).TotalSeconds), int.MaxValue),
                StartedAt = startTime,
                CompletedAt = completedAtUtc,
                Status = "EXPIRED",
                Theta0 = null,
                PlacementClass = null,
                AiCommentary = "Bài kiểm tra chẩn đoán đã quá thời hạn 24 giờ do học sinh bỏ dở (EXPIRED). Hệ thống đã tự động khóa phiên làm bài quá hạn để bảo vệ độ tin cậy của tham số năng lực theta_0."
            };

            await _submissionRepository.AddAsync(expiredSubmission, cancellationToken);
            await _submissionRepository.SaveChangesAsync(cancellationToken);

            return Result<SubmitDiagnosticResponseDto>.Failure(
                Error.Validation("Exam.Expired", "Phiên làm bài kiểm tra chẩn đoán đã quá 24 giờ và đã hết hạn (EXPIRED). Vui lòng làm một bài chẩn đoán mới."));
        }

        // 3. Lấy bảng đáp án từ Content Service gRPC hoặc tổng hợp từ metadata đề thi AI (Gemini / Fallback)
        var answersList = request.Answers ?? new List<QuestionAnswerInputDto>();
        IReadOnlyDictionary<Guid, ExamQuestionKeyDto> answerKeys = new Dictionary<Guid, ExamQuestionKeyDto>();

        try
        {
            if (request.ExamId != Guid.Empty)
            {
                answerKeys = await _contentGrpcClient.GetExamAnswerKeysAsync(request.ExamId, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Content gRPC unavailable for Exam {ExamId}. Falling back to client-supplied question metadata if available.",
                request.ExamId);
        }

        var normalizedInputAnswers = new List<(Guid ResolvedQuestionId, QuestionAnswerInputDto Input)>();
        var usedQuestionIds = new HashSet<Guid>();
        for (int idx = 0; idx < answersList.Count; idx++)
        {
            var item = answersList[idx];
            var qId = item.QuestionId;
            if (qId == Guid.Empty || !usedQuestionIds.Add(qId))
            {
                qId = ToDeterministicGuid($"q:{request.ExamId}:{idx + 1}:{item.SkillId}");
                usedQuestionIds.Add(qId);
            }
            normalizedInputAnswers.Add((qId, item));
        }

        if (answerKeys.Count == 0 && normalizedInputAnswers.Any(x => !string.IsNullOrWhiteSpace(x.Input.CorrectOption)))
        {
            var syntheticKeys = new Dictionary<Guid, ExamQuestionKeyDto>();
            for (int idx = 0; idx < normalizedInputAnswers.Count; idx++)
            {
                var (qId, input) = normalizedInputAnswers[idx];
                string domainCode = NormalizeDomainCode(input.DomainId, input.DomainName);
                string domainName = !string.IsNullOrWhiteSpace(input.DomainName)
                    ? input.DomainName!
                    : GetDefaultDomainName(domainCode);
                string skillId = !string.IsNullOrWhiteSpace(input.SkillId)
                    ? input.SkillId!
                    : $"sk_{domainCode.ToLowerInvariant()}";
                string skillName = !string.IsNullOrWhiteSpace(input.SkillName)
                    ? input.SkillName!
                    : domainName;
                int diff = Math.Clamp(input.DifficultyLevel ?? 2, 1, 6);

                syntheticKeys[qId] = new ExamQuestionKeyDto(
                    QuestionId: qId,
                    QuestionOrder: idx + 1,
                    CorrectOption: (input.CorrectOption ?? "A").Trim().ToUpperInvariant(),
                    SkillId: skillId,
                    DifficultyLevel: diff,
                    SkillName: skillName,
                    DomainId: domainCode,
                    DomainName: domainName
                );
            }
            answerKeys = syntheticKeys;
        }

        if (answerKeys.Count == 0)
        {
            return Result<SubmitDiagnosticResponseDto>.Failure(
                Error.NotFound("Exam.NotFound", $"Không tìm thấy bộ đề thi hoặc đề thi {request.ExamId} chưa có câu hỏi."));
        }

        // 4. Tiến hành chấm điểm và ghi nhận vi mô từng câu
        var studentAnswersMap = normalizedInputAnswers
            .GroupBy(a => a.ResolvedQuestionId)
            .ToDictionary(g => g.Key, g => g.First().Input);

        var submissionAnswers = new List<SubmissionAnswer>();
        var questionResults = new List<QuestionResultDto>();

        int totalCorrect = 0;
        int totalTimeSpent = 0;
        var submissionId = Guid.NewGuid();

        foreach (var key in answerKeys.Values.OrderBy(k => k.QuestionOrder))
        {
            studentAnswersMap.TryGetValue(key.QuestionId, out var studentAns);

            string? selectedOption = studentAns?.SelectedOption?.Trim().ToUpperInvariant();
            int timeSpent = Math.Max(0, studentAns?.TimeSpentSeconds ?? 0);
            bool isRapidGuess = DiagnosticRapidGuessRules.IsRapidGuess(selectedOption, timeSpent);
            totalTimeSpent += timeSpent;

            bool isCorrect = !string.IsNullOrEmpty(selectedOption) &&
                             string.Equals(selectedOption, key.CorrectOption?.Trim().ToUpperInvariant(), StringComparison.OrdinalIgnoreCase);

            if (isCorrect)
            {
                totalCorrect++;
            }

            submissionAnswers.Add(new SubmissionAnswer
            {
                AnswerId = Guid.NewGuid(),
                SubmissionId = submissionId,
                QuestionId = key.QuestionId,
                SelectedOption = selectedOption,
                IsCorrect = isCorrect,
                TimeSpentSeconds = timeSpent
            });

            questionResults.Add(new QuestionResultDto
            {
                QuestionId = key.QuestionId,
                QuestionOrder = key.QuestionOrder,
                SelectedOption = selectedOption,
                CorrectOption = key.CorrectOption ?? string.Empty,
                IsCorrect = isCorrect,
                TimeSpentSeconds = timeSpent,
                IsRapidGuess = isRapidGuess,
                SkillId = key.SkillId,
                SkillName = key.SkillName,
                DomainId = key.DomainId,
                DomainName = key.DomainName,
                DomainCode = !string.IsNullOrWhiteSpace(key.DomainCode) ? key.DomainCode : NormalizeDomainCode(key.DomainId, key.DomainName),
                SubjectName = key.SubjectName,
                ChapterName = key.ChapterName,
                LessonName = key.LessonName,
                DifficultyLevel = key.DifficultyLevel,
                ItemDiscriminationA = key.ItemDiscriminationA > 0 ? Math.Clamp(key.ItemDiscriminationA, 0.35, 2.50) : 1.20,
                Content = key.Content,
                Options = key.Options != null ? key.Options.ToList() : new List<string>(),
                Explanation = key.Explanation,
                PassageContent = key.PassageContent,
                PassageTitle = key.PassageTitle
            });
        }

        int totalQuestions = answerKeys.Count;
        double accuracyPercentage = totalQuestions > 0
            ? Math.Round((totalCorrect / (double)totalQuestions) * 100, 2)
            : 0;

        int rapidGuessCount = questionResults.Count(q => q.IsRapidGuess);
        if (rapidGuessCount > 0)
        {
            _logger.LogWarning(
                "Diagnostic submission for Student {StudentId} contains {RapidGuessCount}/{TotalQuestions} rapid-guess answers (< {Threshold}s).",
                request.StudentId, rapidGuessCount, questionResults.Count, DiagnosticRapidGuessRules.RapidGuessThresholdSeconds);
        }

        var effectiveSkillRates = DiagnosticRapidGuessRules.BuildEffectiveSkillRates(questionResults);

        // 5. Phân tích chẩn đoán theo Kỹ năng, Môn học & Độ khó
        var skillBreakdowns = DiagnosticRapidGuessRules.BuildSkillBreakdowns(questionResults, includeEmptySkillAsDefault: true);

        var subjectBreakdowns = questionResults
            .GroupBy(q => !string.IsNullOrWhiteSpace(q.SubjectName) ? q.SubjectName : GetDefaultDomainName(q.DomainCode))
            .Select(g =>
            {
                var first = g.First();
                int count = g.Count();
                int correct = g.Count(x => x.IsCorrect);
                double pct = Math.Round((correct / (double)count) * 100, 2);
                return new SubjectDiagnosticDto
                {
                    SubjectName = g.Key,
                    DomainCode = first.DomainCode,
                    DomainName = !string.IsNullOrWhiteSpace(first.DomainName) ? first.DomainName : GetDefaultDomainName(first.DomainCode),
                    TotalQuestions = count,
                    CorrectCount = correct,
                    AccuracyPercentage = pct,
                    IsWeak = pct < 60.0
                };
            })
            .OrderBy(s => s.AccuracyPercentage)
            .ToList();

        var weakSkillIds = skillBreakdowns.Where(s => s.IsWeak).Select(s => s.SkillId).ToList();
        var weakSkills = skillBreakdowns
            .Where(s => s.IsWeak)
            .Select(s => new WeakSkillDto
            {
                SkillId = s.SkillId,
                SkillName = s.SkillName,
                DomainName = s.DomainName,
                TotalQuestions = s.TotalQuestions,
                CorrectCount = s.CorrectCount,
                AccuracyPercentage = s.AccuracyPercentage
            })
            .ToList();

        var difficultyBreakdowns = questionResults
            .GroupBy(q => q.DifficultyLevel)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                int count = g.Count();
                int correct = g.Count(x => x.IsCorrect);
                double pct = Math.Round((correct / (double)count) * 100, 2);
                return new DifficultyBreakdownDto
                {
                    DifficultyLevel = g.Key,
                    LevelName = BloomTaxonomy.GetName(g.Key),
                    TotalQuestions = count,
                    CorrectCount = correct,
                    AccuracyPercentage = pct
                };
            })
            .ToList();

        // 6. Nạp danh sách kỹ năng học tập (PATTERN) từ Content Service để AI suy luận cold-start P(L0) theo miền
        var allCurriculumSkillDomainMap = new Dictionary<string, string>();
        var curriculumSkillInfoMap = new Dictionary<string, (string SkillName, string DomainName)>(StringComparer.OrdinalIgnoreCase);
        var curriculumDomainNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(cancellationToken);
            foreach (var sk in skillsTree)
            {
                var dId = sk.DomainId != Guid.Empty ? sk.DomainId.ToString() : sk.DomainCode;
                var resolvedDomainName = !string.IsNullOrWhiteSpace(sk.DomainName)
                    ? sk.DomainName
                    : GetDefaultDomainName(NormalizeDomainCode(dId, sk.DomainCode));
                if (!string.IsNullOrWhiteSpace(dId) && !string.IsNullOrWhiteSpace(resolvedDomainName))
                {
                    curriculumDomainNameMap[dId] = resolvedDomainName;
                }
                if (!string.IsNullOrWhiteSpace(sk.Name))
                {
                    curriculumSkillInfoMap[sk.SkillId.ToString()] = (sk.Name, resolvedDomainName);
                }
                if (string.Equals(sk.Level, "PATTERN", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(dId))
                {
                    allCurriculumSkillDomainMap[sk.SkillId.ToString()] = dId;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể nạp cây kỹ năng để suy luận cold-start P(L0). Tiếp tục với các kỹ năng có trong đề.");
        }

        // Gửi dữ liệu sang AI Subsystem ước lượng theta_0 (IRT 2PL) & BKT P(L0) (có fallback tất định)
        var domainNamePayloads = questionResults
            .Where(q => !string.IsNullOrEmpty(q.DomainId))
            .GroupBy(q => q.DomainId)
            .Select(g => new DiagnosticDomainNamePayload(g.Key, g.First().DomainName))
            .ToList();

        if (domainNamePayloads.Count == 0)
        {
            domainNamePayloads = new List<DiagnosticDomainNamePayload>
            {
                new("DOM_LANG", "Sử dụng Ngôn ngữ"),
                new("DOM_MATH", "Toán & Tư duy Logic"),
                new("DOM_NAT_SCI", "Khoa học Tự nhiên"),
                new("DOM_SOC_SCI", "Khoa học Xã hội")
            };
        }

        DiagnosticAnalyzeResponsePayload? aiResult = null;
        try
        {
            var aiPayload = new DiagnosticAnalyzeRequestPayload(
                StudentId: request.StudentId.ToString(),
                SubmissionId: submissionId.ToString(),
                TargetScore: targetScore,
                Answers: questionResults.Select(q => new DiagnosticAnswerItemPayload(
                    QuestionId: q.QuestionId.ToString(),
                    SkillId: q.SkillId,
                    DomainId: q.DomainId,
                    DifficultyLevel: q.DifficultyLevel,
                    IsCorrect: q.IsCorrect,
                    TimeSpentSeconds: q.TimeSpentSeconds,
                    ItemDiscriminationA: q.ItemDiscriminationA > 0 ? q.ItemDiscriminationA : 1.20
                )).ToList(),
                DomainNames: domainNamePayloads,
                AllSkillIds: allCurriculumSkillDomainMap
            );

            aiResult = await _aiDiagnosticClient.AnalyzeDiagnosticAsync(aiPayload, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "AI Diagnostic Subsystem unavailable for Submission {SubmissionId}. Using deterministic IRT 2PL logit calculation.",
                submissionId);
        }

        double effectiveRatio = DiagnosticRapidGuessRules.ComputeEffectiveCorrectRatio(questionResults);
        double clampedP = Math.Clamp(totalQuestions > 0 ? effectiveRatio : 0.5, 0.04, 0.96);
        double fallbackTheta0 = Math.Round(Math.Log(clampedP / (1.0 - clampedP)), 2);
        double theta0 = aiResult?.Theta0 ?? fallbackTheta0;
        string placementClass = aiResult?.PlacementClass
            ?? (theta0 >= 0.5 ? "BREAKTHROUGH" : theta0 >= -0.5 ? "ACCELERATION" : "FOUNDATION");
        string aiCommentary = !string.IsNullOrWhiteSpace(aiResult?.AiCommentary)
            ? aiResult!.AiCommentary
            : $"Bạn đã hoàn thành {totalCorrect}/{totalQuestions} câu ({accuracyPercentage}%). Hệ thống đã ghi nhận kết quả và xây dựng lộ trình ôn luyện phù hợp cho bạn.";
        if (rapidGuessCount > 0 && !aiCommentary.Contains("dưới 5 giây", StringComparison.OrdinalIgnoreCase))
        {
            aiCommentary = $"{aiCommentary.TrimEnd()} Lưu ý: Hệ thống ghi nhận {rapidGuessCount} câu chọn đáp án dưới {DiagnosticRapidGuessRules.RapidGuessThresholdSeconds} giây và đã giảm trọng số đánh giá để bảo vệ độ chính xác của kết quả.";
        }

        // 7. Lưu trữ bài thi vào PostgreSQL
        DateTime actualStartedAt = request.StartedAt.HasValue
            ? startTime
            : completedAtUtc.AddSeconds(-Math.Max(1, totalTimeSpent));

        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            StudentId = request.StudentId,
            ExamId = request.ExamId == Guid.Empty ? ToDeterministicGuid(request.ExamTitle ?? "diagnostic_default") : request.ExamId,
            ExamType = "DIAGNOSTIC",
            TotalScore = totalCorrect,
            TotalCorrect = totalCorrect,
            TotalQuestions = totalQuestions,
            TotalTimeSpentSeconds = totalTimeSpent,
            StartedAt = actualStartedAt,
            CompletedAt = completedAtUtc,
            Status = "COMPLETED",
            Theta0 = theta0,
            PlacementClass = placementClass,
            AiCommentary = aiCommentary,
            MentorNotes = !string.IsNullOrWhiteSpace(request.ExamTitle) ? request.ExamTitle.Trim() : null,
            Answers = submissionAnswers
        };

        await _submissionRepository.AddAsync(submission, cancellationToken);
        await _submissionRepository.SaveChangesAsync(cancellationToken);

        // 8. Lưu giá trị tiên nghiệm BKT P(L0) vào LearningProfiles (hỗ trợ cả SkillId dạng chuỗi lẫn UUID)
        var priorsBySkillKey = new Dictionary<Guid, double>();
        if (aiResult?.SkillPriors != null && aiResult.SkillPriors.Count > 0)
        {
            foreach (var sp in aiResult.SkillPriors)
            {
                var skGuid = ToSkillGuid(sp.SkillId);
                priorsBySkillKey[skGuid] = Math.Clamp(sp.PL0, 0.05, 0.98);
            }
        }

        // Chỉ fallback sang tỷ lệ trả lời hiệu quả cho các kỹ năng chưa có P(L0) từ IRT AI Engine
        // (khi AI Engine offline hoặc không trả về prior tương ứng), giữ nguyên P(L0) = sigmoid(theta_skill) từ IRT.
        foreach (var sb in skillBreakdowns)
        {
            var skGuid = ToSkillGuid(sb.SkillId);
            if (priorsBySkillKey.ContainsKey(skGuid))
            {
                continue;
            }

            double effectiveSkillRate = effectiveSkillRates.TryGetValue(sb.SkillId, out var rate)
                ? rate
                : sb.AccuracyPercentage / 100.0;
            priorsBySkillKey[skGuid] = Math.Round(Math.Clamp(effectiveSkillRate, 0.05, 0.98), 4);
        }

        if (priorsBySkillKey.Count > 0)
        {
            var priorsToUpsert = priorsBySkillKey
                .Select(kv => (SkillId: kv.Key, MasteryScore: kv.Value))
                .ToList();
            await _learningProfileRepository.UpsertSkillPriorsAsync(request.StudentId, priorsToUpsert, cancellationToken);
        }

        // 9. Tự động xếp học sinh vào lớp học tại cơ sở (Core Flow 1 - Bước 5)
        var (classId, className, enrollmentId) = await _classEnrollmentRepository.EnrollStudentAsync(
            request.StudentId,
            campusId,
            placementClass,
            submissionId,
            campusName,
            cancellationToken);

        submission.EnrolledClassId = classId;
        await _submissionRepository.SaveChangesAsync(cancellationToken);

        // 10. Đồng bộ sang Core Flow 5: Cập nhật ClassSkillHeatmaps & StudentDailyActivities (Streak)
        var heatmapCells = new List<ClassSkillHeatmap>();
        foreach (var sb in skillBreakdowns)
        {
            var skGuid = ToSkillGuid(sb.SkillId);
            double plt = priorsBySkillKey.TryGetValue(skGuid, out var pVal)
                ? pVal
                : Math.Clamp(sb.AccuracyPercentage / 100.0, 0.05, 0.98);

            string canonicalDomain = NormalizeDomainCode(sb.DomainId, sb.DomainName);
            string masteryLevel = plt < 0.30
                ? "CRITICAL"
                : plt < 0.50
                    ? "WEAK"
                    : plt < 0.70
                        ? "DEVELOPING"
                        : "MASTERED";

            heatmapCells.Add(new ClassSkillHeatmap
            {
                Id = Guid.NewGuid(),
                ClassId = classId,
                StudentId = request.StudentId,
                SkillId = skGuid,
                SkillName = !string.IsNullOrWhiteSpace(sb.SkillName) ? sb.SkillName : GetDefaultDomainName(canonicalDomain),
                DomainCode = canonicalDomain,
                PltValue = Math.Round(plt, 4),
                MasteryLevel = masteryLevel,
                LastAssessmentType = "DIAGNOSTIC",
                UpdatedAt = completedAtUtc
            });
        }

        if (heatmapCells.Count > 0)
        {
            // Gộp trùng theo SkillId trước khi batch upsert để tránh xung đột unique constraint (class_id, student_id, skill_id)
            var deduplicatedCells = heatmapCells
                .GroupBy(c => c.SkillId)
                .Select(g =>
                {
                    var first = g.First();
                    double avgPlt = Math.Round(g.Average(x => x.PltValue), 4);
                    first.PltValue = avgPlt;
                    first.MasteryLevel = avgPlt < 0.30 ? "CRITICAL" : avgPlt < 0.50 ? "WEAK" : avgPlt < 0.70 ? "DEVELOPING" : "MASTERED";
                    return first;
                })
                .ToList();

            await _heatmapRepository.BatchUpsertHeatmapCellsAsync(deduplicatedCells, cancellationToken);
        }

        var activityDate = DateTime.SpecifyKind(completedAtUtc.Date, DateTimeKind.Utc);
        var existingActivity = await _activityRepository.GetDailyActivityAsync(request.StudentId, activityDate, cancellationToken);
        int addedMinutes = Math.Max(1, (int)Math.Ceiling(totalTimeSpent / 60.0));

        var dailyActivity = existingActivity ?? new StudentDailyActivity
        {
            Id = Guid.NewGuid(),
            StudentId = request.StudentId,
            ActivityDate = activityDate,
            CreatedAt = completedAtUtc
        };

        dailyActivity.StudyTimeMinutes += addedMinutes;
        dailyActivity.PracticeQuestionsSolved += totalQuestions;
        dailyActivity.MockExamsTaken += 1;
        dailyActivity.IsStreakCounted = true;
        dailyActivity.UpdatedAt = completedAtUtc;

        await _activityRepository.UpsertDailyActivityAsync(dailyActivity, cancellationToken);

        _logger.LogInformation(
            "Diagnostic submission {SubmissionId} persisted & synced to Flow 5: correct={Correct}/{Total}, theta_0={Theta0}, class={ClassName}",
            submissionId, totalCorrect, totalQuestions, theta0, className);

        // 10b. Tự động sinh Lộ trình học tập Non-Blocking (ACTIVE ngay, IsTeacherApproved = false chờ Giảng viên rà soát & gửi định hướng song song)
        try
        {
            var draftResult = await _mediator.Send(new GenerateRoadmapCommand(
                StudentId: request.StudentId,
                DiagnosticSubmissionId: submissionId,
                ExamDate: DateTime.UtcNow.AddDays(90),
                StudyHoursPerDay: 2.0,
                InitialStatus: "ACTIVE"
            ), cancellationToken);

            if (draftResult.IsSuccess)
            {
                _logger.LogInformation(
                    "Auto-generated Non-Blocking ACTIVE roadmap {RoadmapId} for Student {StudentId} from Diagnostic {SubmissionId}.",
                    draftResult.Value.RoadmapId, request.StudentId, submissionId);
            }
            else
            {
                _logger.LogWarning(
                    "Auto-draft roadmap generation returned failure for Student {StudentId}: {Error}",
                    request.StudentId, draftResult.Error.Description);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal error while auto-generating DRAFT_PENDING_TEACHER roadmap for Student {StudentId}.", request.StudentId);
        }

        // 11. Tạo DTO phản hồi hoàn chỉnh cho Client
        var radarDtos = aiResult?.RadarChart?.Select(r => new DiagnosticRadarAxisDto
        {
            DomainId = r.DomainId,
            DomainName = r.DomainName,
            StudentPct = r.StudentPct,
            BenchmarkPct = r.BenchmarkPct
        }).ToList();

        if (radarDtos == null || radarDtos.Count == 0)
        {
            radarDtos = questionResults
                .GroupBy(q => NormalizeDomainCode(q.DomainId, q.DomainName))
                .Select(g => new DiagnosticRadarAxisDto
                {
                    DomainId = g.Key,
                    DomainName = GetDefaultDomainName(g.Key),
                    StudentPct = Math.Round((g.Count(x => x.IsCorrect) / (double)Math.Max(1, g.Count())) * 100.0, 1),
                    BenchmarkPct = g.Key == "DOM_MATH" ? 85.0 : 80.0
                })
                .ToList();
        }

        var skillNameMap = questionResults
            .Where(q => !string.IsNullOrEmpty(q.SkillId))
            .GroupBy(q => q.SkillId)
            .ToDictionary(g => g.Key, g => (SkillName: g.First().SkillName, DomainName: g.First().DomainName), StringComparer.OrdinalIgnoreCase);

        var skillBreakdownById = skillBreakdowns
            .Where(s => !string.IsNullOrEmpty(s.SkillId))
            .GroupBy(s => s.SkillId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var skillPriorDtos = aiResult?.SkillPriors?.Select(p =>
        {
            skillNameMap.TryGetValue(p.SkillId, out var directInfo);
            curriculumSkillInfoMap.TryGetValue(p.SkillId, out var treeInfo);
            skillBreakdownById.TryGetValue(p.SkillId, out var directBreakdown);

            var resolvedSkillName = !string.IsNullOrWhiteSpace(directInfo.SkillName)
                ? directInfo.SkillName
                : (!string.IsNullOrWhiteSpace(treeInfo.SkillName) ? treeInfo.SkillName : string.Empty);

            var resolvedDomainName = !string.IsNullOrWhiteSpace(directInfo.DomainName)
                ? directInfo.DomainName
                : !string.IsNullOrWhiteSpace(treeInfo.DomainName)
                    ? treeInfo.DomainName
                    : curriculumDomainNameMap.TryGetValue(p.DomainId ?? string.Empty, out var mappedDom)
                        ? mappedDom
                        : GetDefaultDomainName(NormalizeDomainCode(p.DomainId, null));

            return new DiagnosticSkillPriorDto
            {
                SkillId = p.SkillId,
                SkillName = !string.IsNullOrWhiteSpace(resolvedSkillName) ? resolvedSkillName : "Dạng bài chuyên đề",
                DomainId = p.DomainId ?? string.Empty,
                DomainName = resolvedDomainName,
                ThetaSkill = p.ThetaSkill,
                PL0 = p.PL0,
                AccuracyPercentage = directBreakdown?.AccuracyPercentage,
                TotalQuestions = directBreakdown?.TotalQuestions ?? 0,
                CorrectCount = directBreakdown?.CorrectCount ?? 0,
                SubjectName = directBreakdown?.SubjectName ?? string.Empty,
                Source = p.Source
            };
        }).ToList() ?? new List<DiagnosticSkillPriorDto>();

        if (skillPriorDtos.Count == 0 && skillBreakdowns.Count > 0)
        {
            skillPriorDtos = skillBreakdowns.Select(sb =>
            {
                double effectiveSkillRate = effectiveSkillRates.TryGetValue(sb.SkillId, out var rate)
                    ? rate
                    : sb.AccuracyPercentage / 100.0;
                double pl0 = Math.Round(Math.Clamp(effectiveSkillRate, 0.05, 0.98), 4);
                double thetaSkill = Math.Round(Math.Log(pl0 / (1.0 - pl0)), 2);
                string domCode = NormalizeDomainCode(sb.DomainId, sb.DomainName);
                return new DiagnosticSkillPriorDto
                {
                    SkillId = sb.SkillId,
                    SkillName = !string.IsNullOrWhiteSpace(sb.SkillName) ? sb.SkillName : sb.SkillId,
                    DomainId = !string.IsNullOrWhiteSpace(sb.DomainId) ? sb.DomainId : domCode,
                    DomainName = !string.IsNullOrWhiteSpace(sb.DomainName) ? sb.DomainName : GetDefaultDomainName(domCode),
                    ThetaSkill = thetaSkill,
                    PL0 = pl0,
                    AccuracyPercentage = sb.AccuracyPercentage,
                    TotalQuestions = sb.TotalQuestions,
                    CorrectCount = sb.CorrectCount,
                    SubjectName = sb.SubjectName,
                    Source = "measured"
                };
            }).ToList();
        }

        var responseDto = new SubmitDiagnosticResponseDto
        {
            SubmissionId = submission.SubmissionId,
            StudentId = submission.StudentId,
            ExamId = submission.ExamId,
            ExamType = submission.ExamType,
            Status = submission.Status,
            CampusId = campusId,
            CampusName = campusName,
            TotalScore = submission.TotalScore,
            TotalCorrect = submission.TotalCorrect,
            TotalQuestions = submission.TotalQuestions,
            AccuracyPercentage = accuracyPercentage,
            TotalTimeSpentSeconds = submission.TotalTimeSpentSeconds,
            RapidGuessCount = rapidGuessCount,
            StartedAt = submission.StartedAt,
            CompletedAt = submission.CompletedAt,
            SkillBreakdowns = skillBreakdowns,
            SubjectBreakdowns = subjectBreakdowns,
            WeakSkillIds = weakSkillIds,
            WeakSkills = weakSkills,
            DifficultyBreakdowns = difficultyBreakdowns,
            Questions = questionResults,
            Theta0 = theta0,
            PlacementClass = placementClass,
            ClassName = className,
            ClassId = classId,
            EnrollmentId = enrollmentId,
            AiCommentary = aiCommentary,
            RadarChart = radarDtos,
            SkillPriors = skillPriorDtos
        };

        try
        {
            await _mediator.Send(
                new V_Eval_Practice_Service.Application.Features.Predictions.Commands.RecalculatePrediction.RecalculatePredictionCommand(
                    submission.StudentId,
                    new V_Eval_Practice_Service.Application.Features.Predictions.DTOs.RecalculatePredictionRequestDto
                    {
                        StudentId = submission.StudentId,
                        TriggerSource = "DIAGNOSTIC_EXAM",
                        ReferenceSubmissionId = submission.SubmissionId
                    }),
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Flow 6] Không thể tự động tính lại dự báo sau Diagnostic cho học sinh {StudentId}", submission.StudentId);
        }

        return Result<SubmitDiagnosticResponseDto>.Success(responseDto);
    }

    private static Guid ToSkillGuid(string? rawSkillId)
    {
        if (!string.IsNullOrWhiteSpace(rawSkillId) && Guid.TryParse(rawSkillId, out var parsed))
        {
            return parsed;
        }
        return ToDeterministicGuid($"skill:{rawSkillId ?? "default"}");
    }

    private static Guid ToDeterministicGuid(string input)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(bytes);
    }

    private static string NormalizeDomainCode(string? domainId, string? domainName)
    {
        string rawId = (domainId ?? string.Empty).Trim().ToLowerInvariant();
        if (rawId == "b581ee4c-7277-4be8-a156-c5b20a0a59f6") return "DOM_LANG";
        if (rawId == "6f3765db-943e-4810-bf74-d6a8bdc215da") return "DOM_MATH";
        if (rawId == "77777777-7777-7777-7777-000000000001") return "DOM_NAT_SCI";
        if (rawId == "77777777-7777-7777-7777-000000000002") return "DOM_SOC_SCI";

        string raw = $"{domainId} {domainName}".ToLowerInvariant();
        if (raw.Contains("dom_nat") || raw.Contains("natural_sciences") || raw.Contains("tự nhiên")
            || raw.Contains("vật lý") || raw.Contains("vật lí") || raw.Contains("hóa") || raw.Contains("hoá") || raw.Contains("sinh học"))
        {
            return "DOM_NAT_SCI";
        }
        if (raw.Contains("dom_soc") || raw.Contains("social_sciences") || raw.Contains("xã hội")
            || raw.Contains("lịch sử") || raw.Contains("địa lý") || raw.Contains("địa lí")
            || raw.Contains("gdkt") || raw.Contains("pháp luật") || raw.Contains("kinh tế"))
        {
            return "DOM_SOC_SCI";
        }
        if (raw.Contains("dom_lang") || raw.Contains("language") || raw.Contains("ngôn ngữ")
            || raw.Contains("tiếng việt") || raw.Contains("ngữ văn") || raw.Contains("tiếng anh") || raw.Contains("english"))
        {
            return "DOM_LANG";
        }
        return "DOM_MATH";
    }

    private static string GetDefaultDomainName(string domainCode) => domainCode switch
    {
        "DOM_LANG" => "Sử dụng Ngôn ngữ (Việt - Anh)",
        "DOM_NAT_SCI" => "Giải quyết vấn đề - Khoa học Tự nhiên",
        "DOM_SOC_SCI" => "Giải quyết vấn đề - Khoa học Xã hội",
        _ => "Toán học, Tư duy Logic & Phân tích số liệu"
    };
}
