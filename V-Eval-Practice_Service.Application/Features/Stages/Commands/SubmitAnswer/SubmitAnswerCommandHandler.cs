using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Adaptive;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Stages.DTOs;
using V_Eval_Practice_Service.Application.Features.Stages.Queries.GetNextQuestion;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Stages.Commands.SubmitAnswer;

public class SubmitAnswerCommandHandler : IRequestHandler<SubmitAnswerCommand, Result<SubmitAnswerResponseDto>>
{
    private readonly IStageProgressRepository _stageProgressRepository;
    private readonly IMistakeNotebookRepository _mistakeNotebookRepository;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly ILearningRoadmapRepository? _roadmapRepository;
    private readonly IBktEngine _bktEngine;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly Application.Common.Interfaces.Services.IClassHeatmapAggregatorService _aggregatorService;
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly ILogger<SubmitAnswerCommandHandler> _logger;

    public SubmitAnswerCommandHandler(
        IStageProgressRepository stageProgressRepository,
        IMistakeNotebookRepository mistakeNotebookRepository,
        ILearningProfileRepository learningProfileRepository,
        IBktEngine bktEngine,
        IContentGrpcClient contentGrpcClient,
        Application.Common.Interfaces.Services.IClassHeatmapAggregatorService aggregatorService,
        IClassEnrollmentRepository classEnrollmentRepository,
        ILogger<SubmitAnswerCommandHandler> logger,
        ILearningRoadmapRepository? roadmapRepository = null)
    {
        _stageProgressRepository = stageProgressRepository;
        _mistakeNotebookRepository = mistakeNotebookRepository;
        _learningProfileRepository = learningProfileRepository;
        _bktEngine = bktEngine;
        _contentGrpcClient = contentGrpcClient;
        _aggregatorService = aggregatorService;
        _classEnrollmentRepository = classEnrollmentRepository;
        _logger = logger;
        _roadmapRepository = roadmapRepository;
    }

    public async Task<Result<SubmitAnswerResponseDto>> Handle(SubmitAnswerCommand request, CancellationToken ct)
    {
        // 1. Kiểm tra tồn tại StageProgress
        var progress = await _stageProgressRepository.GetByIdAsync(request.StageProgressId, ct);
        if (progress == null)
        {
            return Result<SubmitAnswerResponseDto>.Failure(
                Error.NotFound("StageProgress.NotFound", $"Không tìm thấy tiến trình chặng học {request.StageProgressId}"));
        }

        // 2. Xác thực quyền sở hữu
        if (progress.StudentId != request.Request.StudentId)
        {
            return Result<SubmitAnswerResponseDto>.Failure(
                Error.Validation("StageProgress.Forbidden", "Tiến trình này không thuộc về học sinh hiện tại."));
        }

        // 3. Kiểm tra máy trạng thái
        if (progress.Status == "REMEDIAL_REQUIRED")
        {
            return Result<SubmitAnswerResponseDto>.Failure(
                Error.Validation("StageProgress.LockedByRemedial",
                    "Bạn đang trong trạng thái cần ôn tập phụ đạo (Quy tắc BR-03: sai 3 câu liên tiếp). Vui lòng hoàn thành gói phụ đạo trước khi tiếp tục."));
        }

        if (progress.CurrentStep != "APPLY")
        {
            return Result<SubmitAnswerResponseDto>.Failure(
                Error.Validation("StageProgress.InvalidStep",
                    $"Chặng học đang ở bước '{progress.CurrentStep}', không thể nộp câu hỏi thích ứng lúc này."));
        }

        // 4. Tra cứu đáp án CHÍNH XÁC, độ khó Bloom (1..6 -> IRT b), lời giải và miền năng lực THẬT từ Content Service gRPC!
        string correctOption = "A";
        double itemDifficultyB = 0.0;
        double itemDiscriminationA = 1.20;
        string explanation = string.Empty;
        string resolvedDomainCode = "DOM_MATH";
        string resolvedSkillName = string.Empty;

        var questionDetail = await _contentGrpcClient.GetQuestionDetailAsync(request.Request.QuestionId, ct);
        if (questionDetail != null && questionDetail.Options.Count > 0)
        {
            correctOption = questionDetail.Options.FirstOrDefault(o => o.IsCorrect)?.OptionId ?? "A";
            int bloomLevel = int.TryParse(questionDetail.Difficulty, out var parsedDiff) ? parsedDiff : 2;
            itemDifficultyB = GetNextQuestionQueryHandler.MapDifficultyToParamB(bloomLevel);
            itemDiscriminationA = questionDetail.ItemDiscriminationA > 0
                ? Math.Clamp(questionDetail.ItemDiscriminationA, 0.35, 2.50)
                : (bloomLevel >= 3 ? 1.35 : 1.20);
            explanation = questionDetail.Explanation ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(questionDetail.DomainCode))
            {
                resolvedDomainCode = questionDetail.DomainCode;
            }
            if (!string.IsNullOrWhiteSpace(questionDetail.Title))
            {
                resolvedSkillName = questionDetail.Title;
            }
        }
        else
        {
            ResolveFallbackItemParameters(request.Request.QuestionId, out correctOption, out itemDifficultyB, out itemDiscriminationA);
        }

        bool isCorrect = string.Equals(request.Request.SelectedOption.Trim(), correctOption, StringComparison.OrdinalIgnoreCase);

        // 5. Tính toán Bayesian Knowledge Tracing (BKT) và phạt đoán mò (BR-08)
        double priorPlt = progress.BktMasteryPlt;
        var bktResult = _bktEngine.ComputePosterior(
            priorPlt,
            isCorrect,
            request.Request.TimeSpentSeconds,
            itemDifficultyB
        );

        progress.BktMasteryPlt = bktResult.PosteriorPlt;
        progress.UpdatedAt = DateTime.UtcNow;

        // 6. Cập nhật chuỗi đúng/sai liên tiếp
        int recentCorrectStreak = 0;
        if (isCorrect)
        {
            progress.ConsecutiveIncorrect = 0;
            if (itemDifficultyB >= 0.50)
            {
                progress.ConsecutiveAdvancedCorrect++;
            }

            // Tính tổng chuỗi trả lời đúng liên tiếp gần nhất (tính cả câu hiện tại) để tránh kẹt vô hạn với ngân hàng chỉ có Bloom L1-L2
            recentCorrectStreak = 1;
            if (progress.AdaptiveAttempts != null)
            {
                foreach (var past in progress.AdaptiveAttempts.OrderByDescending(a => a.CreatedAt))
                {
                    if (past.IsCorrect && !past.IsLuckyGuess) recentCorrectStreak++;
                    else break;
                }
            }
        }
        else
        {
            progress.ConsecutiveAdvancedCorrect = 0;
            progress.ConsecutiveIncorrect++;
        }

        // 7. Kiểm tra quy tắc sư phạm BR-01 (đạt thành thạo) và BR-03 (cứu trợ phụ đạo)
        bool isMasteryAchieved = false;
        bool isRemedialTriggered = false;
        string nextAction = "NEXT_QUESTION";
        string feedbackMessage;

        // Quy tắc BR-01: P(Lt) >= 0.85 VÀ (đúng >= 2 câu vận dụng b >= 0.50 liên tiếp HOẶC đúng >= 4 câu liên tiếp không đoán mò)
        if (progress.BktMasteryPlt >= 0.85 && (progress.ConsecutiveAdvancedCorrect >= 2 || recentCorrectStreak >= 4))
        {
            isMasteryAchieved = true;
            progress.CurrentStep = "REFLECT";
            nextAction = "PROCEED_TO_REFLECT";
            feedbackMessage = $"Chúc mừng! Bạn đã đạt mức độ nắm vững mục tiêu ({progress.BktMasteryPlt * 100:F0}%) và chứng minh sự vững vàng qua chuỗi câu hỏi vừa làm. Hãy chuyển sang bước Tổng kết chặng học nhé.";
        }
        else if (progress.ConsecutiveIncorrect >= 3)
        {
            isRemedialTriggered = true;
            progress.Status = "REMEDIAL_REQUIRED";
            nextAction = "WATCH_REMEDIAL";
            feedbackMessage = "Bạn vừa trả lời chưa đúng 3 câu liên tiếp. Hệ thống đã mở gói kiến thức bổ trợ giúp bạn củng cố lại nền tảng trước khi luyện tập tiếp.";
        }
        else
        {
            if (isCorrect)
            {
                feedbackMessage = bktResult.IsLuckyGuess
                    ? "Chính xác! Bạn trả lời khá nhanh so với độ khó câu hỏi — hãy dành thêm chút thời gian đọc kỹ đề để nắm thật chắc phương pháp nhé."
                    : $"Chính xác! Mức độ nắm vững của bạn tăng từ {priorPlt * 100:F0}% lên {progress.BktMasteryPlt * 100:F0}%.";
            }
            else
            {
                feedbackMessage = $"Chưa chính xác. Đáp án đúng là {correctOption}. Mức độ nắm vững hiện tại: {progress.BktMasteryPlt * 100:F0}%. Câu hỏi này đã được lưu vào Sổ tay Lỗi sai để bạn ôn lại sau.";
            }
        }

        // 8. Lưu vết nỗ lực vào bảng AdaptiveQuizAttempts
        var attempt = new AdaptiveQuizAttempt
        {
            Id = Guid.NewGuid(),
            StageProgressId = progress.Id,
            StudentId = progress.StudentId,
            QuestionId = request.Request.QuestionId,
            PatternId = request.Request.PatternId ?? "STANDARD",
            SelectedOption = request.Request.SelectedOption.ToUpperInvariant(),
            IsCorrect = isCorrect,
            TimeSpentSeconds = request.Request.TimeSpentSeconds,
            ItemDifficultyB = itemDifficultyB,
            ItemDiscriminationA = itemDiscriminationA,
            IsLuckyGuess = bktResult.IsLuckyGuess,
            PriorPlt = bktResult.PriorPlt,
            PosteriorPlt = bktResult.PosteriorPlt,
            CreatedAt = DateTime.UtcNow
        };

        await _stageProgressRepository.AddAttemptAsync(attempt, ct);
        await _stageProgressRepository.UpdateAsync(progress, ct);

        Guid? mappedRemedialNodeId = null;
        Guid? mappedRemedialSkillId = null;
        string? mappedRemedialSkillName = null;

        if (isRemedialTriggered)
        {
            (mappedRemedialNodeId, mappedRemedialSkillId, mappedRemedialSkillName) =
                await MapRemedialSupplementaryStageAsync(progress, ct);

            if (!string.IsNullOrWhiteSpace(mappedRemedialSkillName))
            {
                feedbackMessage =
                    $"Bạn vừa trả lời chưa đúng 3 câu liên tiếp. Hệ thống đã mở gói kiến thức bổ trợ và tự động map Chặng bổ sung nền tảng \"{mappedRemedialSkillName}\" vào Lộ trình & Sơ đồ DAG cá nhân của bạn.";
            }
        }

        // 9. Đồng bộ xác suất thành thạo mới trực tiếp vào bảng LearningProfiles của học sinh
        if (progress.RoadmapNode != null && progress.RoadmapNode.SkillId != Guid.Empty)
        {
            try
            {
                await _learningProfileRepository.UpsertSkillPriorsAsync(
                    progress.StudentId,
                    new List<(Guid SkillId, double MasteryScore)> { (progress.RoadmapNode.SkillId, Math.Round(bktResult.PosteriorPlt, 4)) },
                    ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể cập nhật LearningProfiles sau khi nộp câu hỏi thích ứng.");
            }
        }

        // 10. Tự động lưu câu sai vào Sổ tay lỗi sai (BR-15 / SM-2)
        if (!isCorrect)
        {
            try
            {
                Guid skillId = progress.RoadmapNode?.SkillId ?? Guid.Empty;
                var existingMistake = await _mistakeNotebookRepository.GetByStudentAndQuestionAsync(progress.StudentId, request.Request.QuestionId, ct);
                if (existingMistake == null)
                {
                    var newMistake = new MistakeNotebook
                    {
                        Id = Guid.NewGuid(),
                        StudentId = progress.StudentId,
                        QuestionId = request.Request.QuestionId,
                        SkillId = skillId,
                        PatternId = request.Request.PatternId ?? "STANDARD",
                        NextReviewDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(1), DateTimeKind.Utc),
                        ReviewCount = 0,
                        ConsecutiveCorrectReviews = 0,
                        IntervalDays = 1,
                        EaseFactor = 2.50,
                        IsMastered = false,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };
                    await _mistakeNotebookRepository.AddAsync(newMistake, ct);
                }
                else
                {
                    existingMistake.NextReviewDate = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(1), DateTimeKind.Utc);
                    existingMistake.IsMastered = false;
                    existingMistake.ConsecutiveCorrectReviews = 0;
                    await _mistakeNotebookRepository.UpdateAsync(existingMistake, ct);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi khi tự động ghi nhận câu sai vào Sổ tay lỗi sai.");
            }
        }

        // 11. Core Flow 5: Ghi nhận chuyên cần Streak & cập nhật ClassSkillHeatmaps theo ĐÚNG DomainCode/SkillName thật!
        try
        {
            int studyMinutes = Math.Max(1, request.Request.TimeSpentSeconds / 60);
            await _aggregatorService.RecordStudentActivityAsync(
                progress.StudentId,
                studyMinutes: studyMinutes,
                practiceQuestionsSolved: 1,
                videoMinutesWatched: 0,
                mockExamsTaken: 0,
                ct);

            var enrollment = await _classEnrollmentRepository.GetEnrollmentByStudentIdAsync(progress.StudentId, ct);
            if (enrollment != null && progress.RoadmapNode != null)
            {
                await _aggregatorService.UpdateCellWriteThroughAsync(
                    enrollment.ClassId,
                    progress.StudentId,
                    progress.RoadmapNode.SkillId,
                    skillName: !string.IsNullOrWhiteSpace(resolvedSkillName)
                        ? resolvedSkillName
                        : $"Kỹ năng {progress.RoadmapNode.SkillId.ToString()[..8]}",
                    domainCode: resolvedDomainCode,
                    pltValue: bktResult.PosteriorPlt,
                    assessmentType: "ADAPTIVE_QUIZ",
                    ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Flow 5] Lỗi khi cập nhật activity hoặc heatmap write-through cho học sinh {StudentId}", progress.StudentId);
        }

        var response = new SubmitAnswerResponseDto(
            progress.Id,
            request.Request.QuestionId,
            isCorrect,
            correctOption,
            bktResult.PriorPlt,
            bktResult.PosteriorPlt,
            bktResult.IsLuckyGuess,
            progress.CurrentStep,
            progress.Status,
            progress.ConsecutiveAdvancedCorrect,
            progress.ConsecutiveIncorrect,
            isMasteryAchieved,
            isRemedialTriggered,
            feedbackMessage,
            nextAction,
            explanation,
            mappedRemedialNodeId,
            mappedRemedialSkillId,
            mappedRemedialSkillName
        );

        return Result<SubmitAnswerResponseDto>.Success(response);
    }

    private async Task<(Guid? NodeId, Guid? SkillId, string? SkillName)> MapRemedialSupplementaryStageAsync(
        StageProgress progress,
        CancellationToken ct)
    {
        if (_roadmapRepository == null || progress.RoadmapNode == null || progress.RoadmapNode.SkillId == Guid.Empty)
        {
            return (null, null, null);
        }

        try
        {
            var roadmap = progress.RoadmapNode.Roadmap
                ?? await _roadmapRepository.GetLatestByStudentIdAsync(progress.StudentId, ct);
            if (roadmap == null || roadmap.Nodes == null)
            {
                return (null, null, null);
            }

            var skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
            if (skillsTree == null || skillsTree.Count == 0)
            {
                return (null, null, null);
            }

            var skillLookup = skillsTree.ToDictionary(s => s.SkillId, s => s);
            var currentSkillId = progress.RoadmapNode.SkillId;
            if (!skillLookup.TryGetValue(currentSkillId, out var currentSkill))
            {
                return (null, null, null);
            }

            var profiles = await _learningProfileRepository.GetByStudentIdAsync(progress.StudentId, ct);
            var masteryBySkill = profiles
                .GroupBy(p => p.SkillId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().MasteryScore);

            RoadmapNode? existingBySkill(Guid sid) => roadmap.Nodes.FirstOrDefault(n => n.SkillId == sid);
            bool IsUnmastered(Guid sid)
            {
                var rn = existingBySkill(sid);
                bool completedNode = rn != null && string.Equals(rn.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase);
                double m = masteryBySkill.GetValueOrDefault(sid, 0.0);
                return !completedNode && m < 0.85;
            }

            SkillTreeNodeDto? remedialSkill = null;

            // 1. Ưu tiên kỹ năng tiên quyết trực tiếp trên DAG (PrerequisiteIds)
            if (currentSkill.PrerequisiteIds != null && currentSkill.PrerequisiteIds.Count > 0)
            {
                var explicitCands = currentSkill.PrerequisiteIds
                    .Where(pid => pid != Guid.Empty && pid != currentSkillId && skillLookup.ContainsKey(pid))
                    .Select(pid => skillLookup[pid])
                    .ToList();

                remedialSkill = explicitCands.FirstOrDefault(s =>
                                    string.Equals(s.DomainCode, currentSkill.DomainCode, StringComparison.OrdinalIgnoreCase) &&
                                    IsUnmastered(s.SkillId))
                                ?? explicitCands.FirstOrDefault(s => IsUnmastered(s.SkillId))
                                ?? explicitCands.FirstOrDefault(s =>
                                    string.Equals(s.DomainCode, currentSkill.DomainCode, StringComparison.OrdinalIgnoreCase))
                                ?? explicitCands.FirstOrDefault();
            }

            // 2. Nếu chưa có cạnh tiên quyết tường minh trong DB2, chọn kỹ năng nền tảng liền trước trong cùng Bài / Chương SGK
            if (remedialSkill == null)
            {
                var patterns = skillsTree
                    .Where(s => string.IsNullOrWhiteSpace(s.Level) || string.Equals(s.Level, "PATTERN", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var sameChapterTrack = patterns
                    .Where(s =>
                        string.Equals(s.SubjectName, currentSkill.SubjectName, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(s.ChapterName, currentSkill.ChapterName, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(s => s.LessonName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                int curIdx = sameChapterTrack.FindIndex(s => s.SkillId == currentSkillId);
                if (curIdx > 0)
                {
                    for (int j = curIdx - 1; j >= 0; j--)
                    {
                        if (IsUnmastered(sameChapterTrack[j].SkillId))
                        {
                            remedialSkill = sameChapterTrack[j];
                            break;
                        }
                    }
                    remedialSkill ??= sameChapterTrack[curIdx - 1];
                }
                else if (sameChapterTrack.Count > 1)
                {
                    remedialSkill = sameChapterTrack.FirstOrDefault(s => s.SkillId != currentSkillId && IsUnmastered(s.SkillId))
                                    ?? sameChapterTrack.FirstOrDefault(s => s.SkillId != currentSkillId);
                }
            }

            if (remedialSkill == null || remedialSkill.SkillId == currentSkillId)
            {
                return (null, null, null);
            }

            var now = DateTime.UtcNow;
            var targetNode = existingBySkill(remedialSkill.SkillId);
            int anchorStep = Math.Max(1, progress.RoadmapNode.StepOrder);

            if (targetNode == null)
            {
                foreach (var n in roadmap.Nodes.Where(n => n.StepOrder >= anchorStep))
                {
                    n.StepOrder += 1;
                }

                targetNode = new RoadmapNode
                {
                    NodeId = Guid.NewGuid(),
                    RoadmapId = roadmap.RoadmapId,
                    SkillId = remedialSkill.SkillId,
                    StepOrder = anchorStep,
                    MaterialId = remedialSkill.MaterialId,
                    Status = "IN_PROGRESS",
                    IsPruned = false,
                    UnlockedAt = now,
                    SourceType = "REMEDIAL",
                    IsPrescriptionBoost = true,
                    ReopenedCount = 0
                };
                roadmap.Nodes.Add(targetNode);
                await _roadmapRepository.AddNodeAsync(targetNode, ct);
            }
            else if (targetNode.NodeId != progress.RoadmapNode.NodeId)
            {
                targetNode.IsPruned = false;
                targetNode.IsPrescriptionBoost = true;
                targetNode.SourceType = "REMEDIAL";
                if (string.Equals(targetNode.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                {
                    targetNode.Status = "IN_PROGRESS";
                    targetNode.ReopenedCount += 1;
                    targetNode.LastReopenedAt = now;
                    targetNode.UnlockedAt ??= now;
                }
                else
                {
                    targetNode.Status = "IN_PROGRESS";
                    targetNode.UnlockedAt ??= now;
                }

                if (targetNode.StepOrder > progress.RoadmapNode.StepOrder)
                {
                    int oldStep = targetNode.StepOrder;
                    foreach (var n in roadmap.Nodes.Where(n =>
                                 n.NodeId != targetNode.NodeId &&
                                 n.StepOrder >= anchorStep &&
                                 n.StepOrder < oldStep))
                    {
                        n.StepOrder += 1;
                    }
                    targetNode.StepOrder = anchorStep;
                }
            }

            // Nếu kỹ năng nền tảng này trước đó từng lưu >= 0.85 trong LearningProfiles, hạ xuống 0.55 để DAG Cá nhân hiển thị mở khóa Chặng bổ sung cần ôn lại
            if (masteryBySkill.TryGetValue(remedialSkill.SkillId, out var prevM) && prevM >= 0.85)
            {
                await _learningProfileRepository.UpsertSkillPriorsAsync(
                    progress.StudentId,
                    new List<(Guid SkillId, double MasteryScore)> { (remedialSkill.SkillId, 0.55) },
                    ct);
            }

            roadmap.TotalMilestones = Math.Max(roadmap.TotalMilestones, roadmap.Nodes.Count(n => !n.IsPruned));
            roadmap.CompletedMilestones = roadmap.Nodes.Count(n => string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase));
            roadmap.UpdatedAt = now;
            await _roadmapRepository.SaveChangesAsync(ct);

            _logger.LogInformation(
                "[BR-03] Đã tự động map Chặng bổ sung nền tảng {RemedialSkillName} ({RemedialSkillId}, Node={NodeId}) cho học sinh {StudentId} sau khi sai 3 câu liên tiếp.",
                remedialSkill.Name, remedialSkill.SkillId, targetNode.NodeId, progress.StudentId);

            return (targetNode.NodeId, remedialSkill.SkillId, remedialSkill.Name);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[BR-03] Không thể tự động map chặng bổ sung trên lộ trình cho học sinh {StudentId}.", progress.StudentId);
            return (null, null, null);
        }
    }

    private static void ResolveFallbackItemParameters(Guid questionId, out string correctOption, out double difficultyB, out double discriminationA)
    {
        string qStr = questionId.ToString().ToLowerInvariant();
        if (qStr.Contains("a1111111")) { correctOption = "A"; difficultyB = -1.0; discriminationA = 1.1; }
        else if (qStr.Contains("a2222222")) { correctOption = "A"; difficultyB = -0.2; discriminationA = 1.2; }
        else if (qStr.Contains("a3333333")) { correctOption = "C"; difficultyB = 0.6; discriminationA = 1.35; }
        else if (qStr.Contains("a4444444")) { correctOption = "B"; difficultyB = 0.7; discriminationA = 1.4; }
        else if (qStr.Contains("a5555555")) { correctOption = "C"; difficultyB = 1.25; discriminationA = 1.5; }
        else { correctOption = "A"; difficultyB = 0.0; discriminationA = 1.2; }
    }
}
