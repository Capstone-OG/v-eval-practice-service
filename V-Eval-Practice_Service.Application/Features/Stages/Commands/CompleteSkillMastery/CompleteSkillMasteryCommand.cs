using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;

namespace V_Eval_Practice_Service.Application.Features.Stages.Commands.CompleteSkillMastery;

public record CompleteSkillMasteryRequestDto(
    Guid StudentId,
    double MasteryPlt = 0.85,
    int ConfidenceRating = 4,
    string? LearnedSummary = null,
    string? MistakeNotes = null
);

public record CompleteSkillMasteryResponseDto(
    Guid SkillId,
    double MasteryScore,
    string Status,
    List<Guid> UnlockedNodeIds,
    string Message
);

public record CompleteSkillMasteryCommand(
    Guid SkillId,
    CompleteSkillMasteryRequestDto Request
) : IRequest<Result<CompleteSkillMasteryResponseDto>>;

public class CompleteSkillMasteryCommandHandler
    : IRequestHandler<CompleteSkillMasteryCommand, Result<CompleteSkillMasteryResponseDto>>
{
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly IStageProgressRepository? _stageProgressRepository;
    private readonly IContentGrpcClient? _contentGrpcClient;
    private readonly ILogger<CompleteSkillMasteryCommandHandler> _logger;

    public CompleteSkillMasteryCommandHandler(
        ILearningProfileRepository learningProfileRepository,
        ILearningRoadmapRepository roadmapRepository,
        ILogger<CompleteSkillMasteryCommandHandler> logger,
        IContentGrpcClient? contentGrpcClient = null,
        IStageProgressRepository? stageProgressRepository = null)
    {
        _learningProfileRepository = learningProfileRepository;
        _roadmapRepository = roadmapRepository;
        _logger = logger;
        _contentGrpcClient = contentGrpcClient;
        _stageProgressRepository = stageProgressRepository;
    }

    public async Task<Result<CompleteSkillMasteryResponseDto>> Handle(
        CompleteSkillMasteryCommand request,
        CancellationToken ct)
    {
        if (request.SkillId == Guid.Empty || request.Request.StudentId == Guid.Empty)
        {
            return Result<CompleteSkillMasteryResponseDto>.Failure(
                Error.Validation("SkillMastery.InvalidInput", "SkillId và StudentId không được để trống."));
        }

        double clampedMastery = Math.Round(Math.Clamp(request.Request.MasteryPlt, 0.85, 0.99), 4);

        // 1. Lưu trực tiếp độ thành thạo vào LearningProfiles để sơ đồ DAG & kiểm tra tiên quyết nhận diện ngay
        await _learningProfileRepository.UpsertSkillPriorsAsync(
            request.Request.StudentId,
            new List<(Guid SkillId, double MasteryScore)> { (request.SkillId, clampedMastery) },
            ct);

        var unlockedNodeIds = new List<Guid>();

        // 2. Đồng bộ chặng trùng Skill (nếu có) và mở khóa dây chuyền các chặng con đang LOCKED trên lộ trình ACTIVE
        try
        {
            var roadmaps = await _roadmapRepository.GetByStudentIdAsync(request.Request.StudentId, ct);
            var activeRoadmap = roadmaps.FirstOrDefault(r =>
                string.Equals(r.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)) ?? roadmaps.FirstOrDefault();

            if (activeRoadmap != null)
            {
                activeRoadmap.Nodes ??= new List<V_Eval_Practice_Service.Domain.Entities.RoadmapNode>();
                bool changed = false;
                var now = DateTime.UtcNow;

                IReadOnlyList<SkillTreeNodeDto>? skillsTree = null;
                if (_contentGrpcClient != null)
                {
                    try
                    {
                        skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Không tải được SkillsTree khi hoàn thành kỹ năng {SkillId}.", request.SkillId);
                    }
                }
                var skillLookup = skillsTree?.ToDictionary(s => s.SkillId, s => s) ?? new Dictionary<Guid, SkillTreeNodeDto>();

                var existingMatches = activeRoadmap.Nodes
                    .Where(n => n.SkillId == request.SkillId)
                    .ToList();

                V_Eval_Practice_Service.Domain.Entities.RoadmapNode targetRoadmapNode;

                if (existingMatches.Count > 0)
                {
                    targetRoadmapNode = existingMatches[0];
                    foreach (var matchingNode in existingMatches)
                    {
                        if (!string.Equals(matchingNode.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase) || matchingNode.IsPruned)
                        {
                            matchingNode.Status = "COMPLETED";
                            matchingNode.IsPruned = false;
                            matchingNode.CompletedAt ??= now;
                            matchingNode.UnlockedAt ??= now;
                            matchingNode.QuizScore = Math.Round(clampedMastery * 10.0, 2);
                            matchingNode.IsQuizPassed = true;
                            changed = true;
                        }
                    }
                }
                else
                {
                    // Bổ sung chặng COMPLETED vào RoadmapNodes để bài học sinh đã làm xong hiển thị đầy đủ trên cả DAG cá nhân & tab Đã hoàn thành
                    int nextStepOrder = activeRoadmap.Nodes.Count > 0
                        ? activeRoadmap.Nodes.Max(n => n.StepOrder) + 1
                        : 1;
                    skillLookup.TryGetValue(request.SkillId, out var skMeta);

                    targetRoadmapNode = new V_Eval_Practice_Service.Domain.Entities.RoadmapNode
                    {
                        NodeId = Guid.NewGuid(),
                        RoadmapId = activeRoadmap.RoadmapId,
                        SkillId = request.SkillId,
                        StepOrder = nextStepOrder,
                        MaterialId = skMeta?.MaterialId,
                        Status = "COMPLETED",
                        IsPruned = false,
                        UnlockedAt = now,
                        CompletedAt = now,
                        QuizScore = Math.Round(clampedMastery * 10.0, 2),
                        IsQuizPassed = true,
                        SourceType = "CURRICULUM",
                        IsPrescriptionBoost = false,
                        ReopenedCount = 0
                    };
                    activeRoadmap.Nodes.Add(targetRoadmapNode);
                    await _roadmapRepository.AddNodeAsync(targetRoadmapNode, ct);
                    changed = true;
                }

                if (skillLookup.Count > 0 && activeRoadmap.Nodes.Count > 0)
                {
                    var profiles = await _learningProfileRepository.GetByStudentIdAsync(request.Request.StudentId, ct);
                    var masteryMap = profiles
                        .GroupBy(p => p.SkillId)
                        .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().MasteryScore);
                    masteryMap[request.SkillId] = Math.Max(masteryMap.GetValueOrDefault(request.SkillId, 0.0), clampedMastery);

                    var nodesBySkill = activeRoadmap.Nodes
                        .GroupBy(n => n.SkillId)
                        .ToDictionary(g => g.Key, g => g.First());

                    var lockedChildren = activeRoadmap.Nodes
                        .Where(n => string.Equals(n.Status, "LOCKED", StringComparison.OrdinalIgnoreCase)
                                    && skillLookup.TryGetValue(n.SkillId, out var sk)
                                    && sk.PrerequisiteIds != null
                                    && sk.PrerequisiteIds.Contains(request.SkillId))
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
                            child.UnlockedAt = now;
                            unlockedNodeIds.Add(child.NodeId);
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    activeRoadmap.TotalMilestones = Math.Max(activeRoadmap.TotalMilestones, activeRoadmap.Nodes.Count(n => !n.IsPruned));
                    activeRoadmap.CompletedMilestones = activeRoadmap.Nodes.Count(n =>
                        string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase));
                    activeRoadmap.UpdatedAt = now;
                    await _roadmapRepository.SaveChangesAsync(ct);
                }

                // Lưu luôn bản ghi StageProgress COMPLETED để khi học sinh bấm Xem lại vẫn giữ nguyên sổ ghi nhớ Reflect
                if (_stageProgressRepository != null && targetRoadmapNode.NodeId != Guid.Empty)
                {
                    var existingSp = await _stageProgressRepository.GetByStudentAndNodeAsync(
                        request.Request.StudentId,
                        targetRoadmapNode.NodeId,
                        ct);
                    if (existingSp == null)
                    {
                        await _stageProgressRepository.AddAsync(new V_Eval_Practice_Service.Domain.Entities.StageProgress
                        {
                            Id = Guid.NewGuid(),
                            StudentId = request.Request.StudentId,
                            RoadmapNodeId = targetRoadmapNode.NodeId,
                            AttemptNo = 1,
                            CurrentStep = "REFLECT",
                            Status = "COMPLETED",
                            VideoWatchPercentage = 100m,
                            BktMasteryPlt = clampedMastery,
                            ConfidenceRating = Math.Clamp(request.Request.ConfidenceRating, 1, 5),
                            LearnedSummary = request.Request.LearnedSummary?.Trim(),
                            MistakeNotes = request.Request.MistakeNotes?.Trim(),
                            CreatedAt = now,
                            UpdatedAt = now
                        }, ct);
                    }
                    else if (!string.Equals(existingSp.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                    {
                        existingSp.CurrentStep = "REFLECT";
                        existingSp.Status = "COMPLETED";
                        existingSp.BktMasteryPlt = Math.Max(existingSp.BktMasteryPlt, clampedMastery);
                        existingSp.ConfidenceRating = Math.Clamp(request.Request.ConfidenceRating, 1, 5);
                        existingSp.LearnedSummary = request.Request.LearnedSummary?.Trim();
                        existingSp.MistakeNotes = request.Request.MistakeNotes?.Trim();
                        existingSp.UpdatedAt = now;
                        await _stageProgressRepository.UpdateAsync(existingSp, ct);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể đồng bộ mở khóa dây chuyền DAG sau khi hoàn thành kỹ năng nền tảng {SkillId}.", request.SkillId);
        }

        string msg = unlockedNodeIds.Count > 0
            ? $"Đã lưu hoàn thành kỹ năng nền tảng ({clampedMastery * 100:F0}%) và tự động mở khóa {unlockedNodeIds.Count} chặng tiếp theo trên lộ trình!"
            : $"Đã lưu hoàn thành kỹ năng ({clampedMastery * 100:F0}%) vào hồ sơ năng lực cá nhân!";

        return Result<CompleteSkillMasteryResponseDto>.Success(new CompleteSkillMasteryResponseDto(
            request.SkillId,
            clampedMastery,
            "COMPLETED",
            unlockedNodeIds,
            msg
        ));
    }
}
