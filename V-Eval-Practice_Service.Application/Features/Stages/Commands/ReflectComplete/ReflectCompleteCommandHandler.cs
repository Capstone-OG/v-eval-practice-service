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
using V_Eval_Practice_Service.Application.Features.Predictions.Commands.RecalculatePrediction;
using V_Eval_Practice_Service.Application.Features.Predictions.DTOs;
using V_Eval_Practice_Service.Application.Features.Stages.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Stages.Commands.ReflectComplete;

public class ReflectCompleteCommandHandler : IRequestHandler<ReflectCompleteCommand, Result<ReflectCompleteResponseDto>>
{
    private readonly IStageProgressRepository _stageProgressRepository;
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly ILogger<ReflectCompleteCommandHandler> _logger;
    private readonly IScorePrescriptionRepository? _scorePrescriptionRepository;
    private readonly IScorePredictionRepository? _scorePredictionRepository;
    private readonly ISender? _mediator;
    private readonly IContentGrpcClient? _contentGrpcClient;

    public ReflectCompleteCommandHandler(
        IStageProgressRepository stageProgressRepository,
        ILearningRoadmapRepository roadmapRepository,
        ILearningProfileRepository learningProfileRepository,
        ILogger<ReflectCompleteCommandHandler> logger,
        IScorePrescriptionRepository? scorePrescriptionRepository = null,
        IScorePredictionRepository? scorePredictionRepository = null,
        ISender? mediator = null,
        IContentGrpcClient? contentGrpcClient = null)
    {
        _stageProgressRepository = stageProgressRepository;
        _roadmapRepository = roadmapRepository;
        _learningProfileRepository = learningProfileRepository;
        _logger = logger;
        _scorePrescriptionRepository = scorePrescriptionRepository;
        _scorePredictionRepository = scorePredictionRepository;
        _mediator = mediator;
        _contentGrpcClient = contentGrpcClient;
    }

    public async Task<Result<ReflectCompleteResponseDto>> Handle(ReflectCompleteCommand request, CancellationToken ct)
    {
        var progress = await _stageProgressRepository.GetByIdAsync(request.StageProgressId, ct);
        if (progress == null)
        {
            return Result<ReflectCompleteResponseDto>.Failure(
                Error.NotFound("StageProgress.NotFound", $"Không tìm thấy tiến trình chặng học {request.StageProgressId}"));
        }

        if (progress.StudentId != request.Request.StudentId)
        {
            return Result<ReflectCompleteResponseDto>.Failure(
                Error.Validation("StageProgress.Forbidden", "Tiến trình này không thuộc về học sinh hiện tại."));
        }

        if (progress.CurrentStep != "REFLECT" && progress.BktMasteryPlt < 0.80)
        {
            return Result<ReflectCompleteResponseDto>.Failure(
                Error.Validation("StageProgress.NotEligibleForReflect",
                    $"Chặng học hiện đang ở bước '{progress.CurrentStep}' (độ thành thạo P(Lt)={progress.BktMasteryPlt * 100:F1}%). Bạn cần hoàn thành phần luyện tập thích ứng trước khi phản tư kết thúc."));
        }

        progress.CurrentStep = "REFLECT";
        progress.Status = "COMPLETED";
        progress.ConfidenceRating = Math.Clamp(request.Request.ConfidenceRating, 1, 5);
        progress.LearnedSummary = request.Request.LearnedSummary?.Trim();
        progress.MistakeNotes = request.Request.MistakeNotes?.Trim();
        progress.UpdatedAt = DateTime.UtcNow;

        await _stageProgressRepository.UpdateAsync(progress, ct);

        Guid? nextUnlockedNodeId = null;

        if (progress.RoadmapNode != null)
        {
            progress.RoadmapNode.Status = "COMPLETED";
            progress.RoadmapNode.CompletedAt = DateTime.UtcNow;
            progress.RoadmapNode.QuizScore = Math.Round(progress.BktMasteryPlt * 10.0, 2);
            progress.RoadmapNode.IsQuizPassed = true;

            // Đồng bộ CompletedMilestones thật vào bảng LearningRoadmaps để Dashboard hiển thị đúng tiến độ!
            if (progress.RoadmapNode.Roadmap != null)
            {
                var roadmap = progress.RoadmapNode.Roadmap;
                roadmap.CompletedMilestones = roadmap.Nodes.Count(n => n.Status == "COMPLETED");
                roadmap.UpdatedAt = DateTime.UtcNow;
            }

            // Mở khóa dây chuyền chuẩn DAG: ưu tiên mở các chặng con đang LOCKED có tiên quyết là chặng vừa hoàn thành (và đủ mọi tiên quyết >= 85% / COMPLETED)
            bool unlockedByDag = false;
            if (_contentGrpcClient != null && progress.RoadmapNode.Roadmap?.Nodes != null && progress.RoadmapNode.SkillId != Guid.Empty)
            {
                try
                {
                    var skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
                    var profiles = await _learningProfileRepository.GetByStudentIdAsync(progress.StudentId, ct);
                    var masteryMap = profiles
                        .GroupBy(p => p.SkillId)
                        .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().MasteryScore);
                    masteryMap[progress.RoadmapNode.SkillId] = Math.Max(masteryMap.GetValueOrDefault(progress.RoadmapNode.SkillId, 0.0), progress.BktMasteryPlt);

                    var skillLookup = skillsTree.ToDictionary(s => s.SkillId, s => s);
                    var nodesBySkill = progress.RoadmapNode.Roadmap.Nodes
                        .GroupBy(n => n.SkillId)
                        .ToDictionary(g => g.Key, g => g.First());

                    var lockedChildren = progress.RoadmapNode.Roadmap.Nodes
                        .Where(n => string.Equals(n.Status, "LOCKED", StringComparison.OrdinalIgnoreCase)
                                    && skillLookup.TryGetValue(n.SkillId, out var sk)
                                    && sk.PrerequisiteIds != null
                                    && sk.PrerequisiteIds.Contains(progress.RoadmapNode.SkillId))
                        .OrderBy(n => n.StepOrder)
                        .ToList();

                    foreach (var child in lockedChildren)
                    {
                        var childSkill = skillLookup[child.SkillId];
                        bool allPrereqsSatisfied = childSkill.PrerequisiteIds.All(pid =>
                            (nodesBySkill.TryGetValue(pid, out var pNode) && string.Equals(pNode.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase)) ||
                            (masteryMap.TryGetValue(pid, out var pm) && pm >= 0.85));

                        if (allPrereqsSatisfied)
                        {
                            child.Status = "IN_PROGRESS";
                            child.UnlockedAt = DateTime.UtcNow;
                            nextUnlockedNodeId ??= child.NodeId;
                            unlockedByDag = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Không thể kiểm tra mở khóa dây chuyền DAG từ Content gRPC, fallback mở tuần tự StepOrder.");
                }
            }

            // Fallback mở khóa chặng học tiếp theo đang bị khóa (LOCKED) theo StepOrder nếu không có nhánh DAG tường minh nào được mở
            if (!unlockedByDag)
            {
                var nextNode = await _roadmapRepository.GetNextLockedNodeAsync(
                    progress.RoadmapNode.RoadmapId,
                    progress.RoadmapNode.StepOrder,
                    ct);

                if (nextNode != null)
                {
                    nextNode.Status = "IN_PROGRESS";
                    nextNode.UnlockedAt = DateTime.UtcNow;
                    nextUnlockedNodeId = nextNode.NodeId;

                    _logger.LogInformation("Đã tự động mở khóa chặng học tiếp theo {NextNodeId} (Thứ tự {StepOrder}) trên lộ trình {RoadmapId}.",
                        nextNode.NodeId, nextNode.StepOrder, progress.RoadmapNode.RoadmapId);
                }
            }

            await _roadmapRepository.SaveChangesAsync(ct);

            // Đồng bộ mastery cuối cùng sang LearningProfiles
            if (progress.RoadmapNode.SkillId != Guid.Empty)
            {
                try
                {
                    await _learningProfileRepository.UpsertSkillPriorsAsync(
                        progress.StudentId,
                        new List<(Guid SkillId, double MasteryScore)> { (progress.RoadmapNode.SkillId, Math.Round(Math.Clamp(progress.BktMasteryPlt, 0.05, 0.99), 4)) },
                        ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Không thể cập nhật LearningProfiles khi hoàn thành REFLECT cho Skill {SkillId}.", progress.RoadmapNode.SkillId);
                }

                // Quy tắc 4 & Khép vòng lặp Toa bù điểm: đánh dấu RESOLVED & cập nhật lại điểm dự báo mới
                await ResolvePrescriptionAndRefreshForecastAsync(
                    progress.StudentId,
                    progress.RoadmapNode.NodeId,
                    progress.RoadmapNode.SkillId,
                    progress.RoadmapNode.IsPrescriptionBoost,
                    ct);
            }
        }

        _logger.LogInformation(
            "Học sinh {StudentId} hoàn thành P-L-A-R chặng {RoadmapNodeId}: Rating={Rating}/5, Summary='{Summary}', MistakeNotes='{Notes}'",
            progress.StudentId,
            progress.RoadmapNodeId,
            request.Request.ConfidenceRating,
            request.Request.LearnedSummary ?? "",
            request.Request.MistakeNotes ?? "");

        string message = nextUnlockedNodeId.HasValue
            ? "Chúc mừng bạn đã hoàn thành chặng học theo chuẩn chu trình P-L-A-R! Chặng học kế tiếp trên lộ trình đã được tự động mở khóa."
            : "Chúc mừng bạn đã hoàn thành toàn bộ lộ trình học tập thích ứng cá nhân hóa!";

        var response = new ReflectCompleteResponseDto(
            progress.Id,
            progress.RoadmapNodeId,
            progress.Status,
            request.Request.ConfidenceRating,
            progress.BktMasteryPlt,
            nextUnlockedNodeId,
            message
        );

        return Result<ReflectCompleteResponseDto>.Success(response);
    }

    private async Task ResolvePrescriptionAndRefreshForecastAsync(
        Guid studentId,
        Guid roadmapNodeId,
        Guid skillId,
        bool isPrescriptionBoost,
        CancellationToken ct)
    {
        bool resolvedAny = false;
        var now = DateTime.UtcNow;

        if (_scorePrescriptionRepository != null)
        {
            try
            {
                var byNode = await _scorePrescriptionRepository.GetActiveByStudentAndNodeAsync(studentId, roadmapNodeId, ct);
                var bySkill = await _scorePrescriptionRepository.GetActiveByStudentAndSkillAsync(studentId, skillId, ct);
                var toResolve = byNode
                    .Concat(bySkill)
                    .GroupBy(x => x.PrescriptionItemId)
                    .Select(g => g.First())
                    .ToList();

                if (toResolve.Count > 0)
                {
                    foreach (var item in toResolve)
                    {
                        item.RoadmapNodeId ??= roadmapNodeId;
                        item.Status = "RESOLVED";
                        item.ResolvedAt = now;
                    }
                    await _scorePrescriptionRepository.UpdateRangeAsync(toResolve, ct);
                    resolvedAny = true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể cập nhật trạng thái RESOLVED trên ScorePrescriptions cho Skill {SkillId}.", skillId);
            }
        }

        // Cập nhật đồng bộ cờ is_remedied trong JSONB của ScorePrediction mới nhất
        if (_scorePredictionRepository != null)
        {
            try
            {
                var latest = await _scorePredictionRepository.GetLatestByStudentIdAsync(studentId, ct);
                if (latest != null && !string.IsNullOrWhiteSpace(latest.PrescriptionItems))
                {
                    var items = JsonSerializer.Deserialize<List<PrescriptionItemDto>>(
                        latest.PrescriptionItems,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    if (items != null)
                    {
                        bool changed = false;
                        foreach (var p in items.Where(x => x.SkillId == skillId))
                        {
                            if (!p.IsRemedied || p.PrescriptionStatus != "RESOLVED")
                            {
                                p.IsRemedied = true;
                                p.PrescriptionStatus = "RESOLVED";
                                p.RoadmapNodeId ??= roadmapNodeId;
                                changed = true;
                                resolvedAny = true;
                            }
                        }

                        if (changed)
                        {
                            latest.PrescriptionItems = JsonSerializer.Serialize(items);
                            await _scorePredictionRepository.UpdateAsync(latest, ct);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể đồng bộ is_remedied trên ScorePredictions cho Skill {SkillId}.", skillId);
            }
        }

        // Tự động tính lại điểm dự báo mới sau khi hoàn thành chặng bù điểm (không tạo ExamSubmission 120 câu)
        if (_mediator != null && (resolvedAny || isPrescriptionBoost))
        {
            try
            {
                await _mediator.Send(
                    new RecalculatePredictionCommand(
                        studentId,
                        new RecalculatePredictionRequestDto
                        {
                            StudentId = studentId,
                            TriggerSource = "STAGE_COMPLETION"
                        }),
                    ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể kích hoạt tính lại dự báo điểm sau khi hoàn thành chặng P-L-A-R {NodeId}.", roadmapNodeId);
            }
        }
    }
}
