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
    private readonly IContentGrpcClient? _contentGrpcClient;
    private readonly ILogger<CompleteSkillMasteryCommandHandler> _logger;

    public CompleteSkillMasteryCommandHandler(
        ILearningProfileRepository learningProfileRepository,
        ILearningRoadmapRepository roadmapRepository,
        ILogger<CompleteSkillMasteryCommandHandler> logger,
        IContentGrpcClient? contentGrpcClient = null)
    {
        _learningProfileRepository = learningProfileRepository;
        _roadmapRepository = roadmapRepository;
        _logger = logger;
        _contentGrpcClient = contentGrpcClient;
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

            if (activeRoadmap?.Nodes != null && activeRoadmap.Nodes.Count > 0)
            {
                bool changed = false;
                var now = DateTime.UtcNow;

                foreach (var matchingNode in activeRoadmap.Nodes.Where(n =>
                    n.SkillId == request.SkillId &&
                    !string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(n.Status, "SKIPPED_PRUNED", StringComparison.OrdinalIgnoreCase)))
                {
                    matchingNode.Status = "COMPLETED";
                    matchingNode.CompletedAt = now;
                    matchingNode.QuizScore = Math.Round(clampedMastery * 10.0, 2);
                    matchingNode.IsQuizPassed = true;
                    changed = true;
                }

                if (_contentGrpcClient != null)
                {
                    var skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
                    var profiles = await _learningProfileRepository.GetByStudentIdAsync(request.Request.StudentId, ct);
                    var masteryMap = profiles
                        .GroupBy(p => p.SkillId)
                        .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().MasteryScore);
                    masteryMap[request.SkillId] = Math.Max(masteryMap.GetValueOrDefault(request.SkillId, 0.0), clampedMastery);

                    var skillLookup = skillsTree.ToDictionary(s => s.SkillId, s => s);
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
                    activeRoadmap.CompletedMilestones = activeRoadmap.Nodes.Count(n =>
                        string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase));
                    activeRoadmap.UpdatedAt = now;
                    await _roadmapRepository.SaveChangesAsync(ct);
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
