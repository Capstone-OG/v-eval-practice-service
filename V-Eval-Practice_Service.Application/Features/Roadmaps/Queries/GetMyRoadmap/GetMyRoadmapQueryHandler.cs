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
using V_Eval_Practice_Service.Application.Features.Roadmaps.Commands.GenerateRoadmap;
using V_Eval_Practice_Service.Application.Features.Roadmaps.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetMyRoadmap;

/// <summary>
/// Handler tra cứu lộ trình học tập cá nhân hóa đang kích hoạt của học sinh (Core Flow 2 - API 2)
/// Tự động đánh giá lại (Re-evaluate) trạng thái từng chặng dựa trên toàn bộ bài test học sinh đã làm về sau
/// (Diagnostic 2/3, Đề thi thử MockExam, Quick Check Preview và Luyện tập Apply trong ClassSkillHeatmaps + StageProgress):
///   1. WEAK (Ưu tiên cải thiện ngay — xếp đầu lộ trình)
///   2. UNASSESSED (Chưa đánh giá — vẫn nối tiếp theo lộ trình học tuần tự từ đầu đến cuối Lớp 10 -> 11 -> 12, Chương 1..N, Bài 1..M)
///   3. MASTERED / COMPLETED (Đã làm bài test đạt điểm OK hoặc đã hoàn thành PLAR — đẩy xuống hiển thị ở sau cùng)
/// </summary>
public class GetMyRoadmapQueryHandler : IRequestHandler<GetMyRoadmapQuery, Result<RoadmapTimelineDto>>
{
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly IStageProgressRepository _stageProgressRepository;
    private readonly IClassHeatmapRepository _heatmapRepository;
    private readonly ILearningProfileRepository? _learningProfileRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly IIdentityGrpcClient? _identityGrpcClient;
    private readonly ILogger<GetMyRoadmapQueryHandler> _logger;

    public GetMyRoadmapQueryHandler(
        ILearningRoadmapRepository roadmapRepository,
        IStageProgressRepository stageProgressRepository,
        IClassHeatmapRepository heatmapRepository,
        IContentGrpcClient contentGrpcClient,
        ILogger<GetMyRoadmapQueryHandler> logger,
        IIdentityGrpcClient? identityGrpcClient = null,
        ILearningProfileRepository? learningProfileRepository = null)
    {
        _roadmapRepository = roadmapRepository;
        _stageProgressRepository = stageProgressRepository;
        _heatmapRepository = heatmapRepository;
        _contentGrpcClient = contentGrpcClient;
        _identityGrpcClient = identityGrpcClient;
        _learningProfileRepository = learningProfileRepository;
        _logger = logger;
    }

    public async Task<Result<RoadmapTimelineDto>> Handle(
        GetMyRoadmapQuery request,
        CancellationToken ct)
    {
        _logger.LogInformation("Tra cứu & đánh giá lại lộ trình học tập cá nhân hóa (ACTIVE) cho học sinh {StudentId}", request.StudentId);

        var roadmap = await _roadmapRepository.GetLatestByStudentIdAsync(request.StudentId, ct);

        if (roadmap == null)
        {
            return Result<RoadmapTimelineDto>.Failure(
                Error.NotFound("Roadmap.NotFound",
                    $"Học sinh {request.StudentId} chưa có lộ trình học tập nào. Vui lòng hoàn thành bài thi chẩn đoán 30 câu để hệ thống khởi tạo bản nháp lộ trình."));
        }

        // Đồng bộ mục tiêu điểm số mới nhất từ Identity Service (tránh hiển thị mục tiêu cũ bị đóng băng lúc khởi tạo Roadmap)
        int resolvedTargetScore = roadmap.TargetScore;
        if (_identityGrpcClient != null)
        {
            try
            {
                var profile = await _identityGrpcClient.GetStudentProfileAsync(request.StudentId, ct);
                if (profile.Exists && profile.TargetScore >= 300 && profile.TargetScore <= 1200)
                {
                    resolvedTargetScore = profile.TargetScore;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể lấy TargetScore từ Identity gRPC cho học sinh {StudentId}, sử dụng mục tiêu lưu trên Roadmap ({TargetScore}).", request.StudentId, roadmap.TargetScore);
            }
        }

        // Nạp metadata kỹ năng, môn, chương, bài từ Content Service qua gRPC
        IReadOnlyDictionary<Guid, SkillTreeNodeDto> skillMap = new Dictionary<Guid, SkillTreeNodeDto>();
        try
        {
            var skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
            skillMap = skillsTree.ToDictionary(s => s.SkillId, s => s);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể kết nối gRPC Content Service để lấy metadata kỹ năng cho Roadmap {RoadmapId}.", roadmap.RoadmapId);
        }

        // Nạp trạng thái PLAR thực tế của từng node & điểm đánh giá trực tiếp từ các bài test (ClassSkillHeatmaps)
        var nodeIds = roadmap.Nodes.Select(n => n.NodeId).ToList();
        var progresses = await _stageProgressRepository.GetByStudentAndNodeIdsAsync(request.StudentId, nodeIds, ct);
        var progressByNodeId = progresses
            .GroupBy(p => p.RoadmapNodeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

        var heatmaps = await _heatmapRepository.GetHeatmapsByStudentIdAsync(request.StudentId, ct);
        var heatmapBySkillId = heatmaps
            .GroupBy(h => h.SkillId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

        var profileBySkillId = new Dictionary<Guid, LearningProfile>();
        if (_learningProfileRepository != null)
        {
            var profiles = await _learningProfileRepository.GetByStudentIdAsync(request.StudentId, ct);
            profileBySkillId = profiles
                .GroupBy(p => p.SkillId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First());
        }

        // Đồng bộ các kỹ năng nền tảng học sinh đã học đạt >= 85% trong LearningProfiles nhưng chưa có RoadmapNode
        if (profileBySkillId.Count > 0 && skillMap.Count > 0)
        {
            var existingSkillSet = roadmap.Nodes.Select(n => n.SkillId).ToHashSet();
            int maxStep = roadmap.Nodes.Count > 0 ? roadmap.Nodes.Max(n => n.StepOrder) : 0;
            bool addedCompletedNodes = false;
            var now = DateTime.UtcNow;

            foreach (var (skId, lp) in profileBySkillId)
            {
                if (lp.MasteryScore < 0.85 || existingSkillSet.Contains(skId)) continue;
                if (!skillMap.TryGetValue(skId, out var skMeta)) continue;
                if (!string.IsNullOrWhiteSpace(skMeta.Level) &&
                    !string.Equals(skMeta.Level, "PATTERN", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var syncedNode = new RoadmapNode
                {
                    NodeId = Guid.NewGuid(),
                    RoadmapId = roadmap.RoadmapId,
                    SkillId = skId,
                    StepOrder = ++maxStep,
                    MaterialId = skMeta.MaterialId,
                    Status = "COMPLETED",
                    IsPruned = false,
                    UnlockedAt = lp.LastUpdated != default ? lp.LastUpdated : now,
                    CompletedAt = lp.LastUpdated != default ? lp.LastUpdated : now,
                    QuizScore = Math.Round(lp.MasteryScore * 10.0, 2),
                    IsQuizPassed = true,
                    SourceType = "CURRICULUM"
                };
                roadmap.Nodes.Add(syncedNode);
                await _roadmapRepository.AddNodeAsync(syncedNode, ct);
                existingSkillSet.Add(skId);
                addedCompletedNodes = true;
            }

            if (addedCompletedNodes)
            {
                try
                {
                    roadmap.CompletedMilestones = roadmap.Nodes.Count(n => n.Status == "COMPLETED");
                    roadmap.UpdatedAt = now;
                    await _roadmapRepository.SaveChangesAsync(ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Không thể đồng bộ các kỹ năng đã hoàn thành từ LearningProfiles vào Roadmap {RoadmapId}.", roadmap.RoadmapId);
                }
            }
        }

        var evaluatedEntries = roadmap.Nodes
            .Select(n =>
            {
                skillMap.TryGetValue(n.SkillId, out var skillInfo);
                progressByNodeId.TryGetValue(n.NodeId, out var stageProg);
                heatmapBySkillId.TryGetValue(n.SkillId, out var heatmapCell);
                profileBySkillId.TryGetValue(n.SkillId, out var profileCell);

                double profileMastery = profileCell?.MasteryScore ?? 0.0;
                bool isSkippedByTeacher = string.Equals(n.Status, "SKIPPED_PRUNED", StringComparison.OrdinalIgnoreCase);

                bool isCompleted = !isSkippedByTeacher && (
                    string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stageProg?.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase)
                    || profileMastery >= 0.85);

                bool hasActivePlarAssessment = stageProg != null && (
                    string.Equals(stageProg.CurrentStep, "LEARN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stageProg.CurrentStep, "APPLY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stageProg.CurrentStep, "REFLECT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stageProg.Status, "REMEDIAL_REQUIRED", StringComparison.OrdinalIgnoreCase));

                bool isBoostedOrRemedial = n.IsPrescriptionBoost
                    || string.Equals(n.SourceType, "PRESCRIPTION", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n.SourceType, "REMEDIAL", StringComparison.OrdinalIgnoreCase);

                string assessmentStatus;
                double masteryPlt;

                if (isCompleted)
                {
                    assessmentStatus = "COMPLETED";
                    masteryPlt = Math.Max(
                        Math.Max(stageProg?.BktMasteryPlt ?? 0.0, heatmapCell?.PltValue ?? 0.0),
                        profileMastery >= 0.85 ? profileMastery : 0.90);
                }
                else if (isBoostedOrRemedial)
                {
                    // Chặng được bổ sung/ưu tiên từ Toa bù điểm hoặc Chặng bổ sung BR-03 luôn nằm trong nhóm Ưu tiên (WEAK) cho tới khi hoàn thành P-L-A-R
                    masteryPlt = Math.Max(Math.Max(stageProg?.BktMasteryPlt ?? 0.0, heatmapCell?.PltValue ?? 0.0), profileMastery);
                    assessmentStatus = "WEAK";
                }
                else if (heatmapCell != null || profileCell != null)
                {
                    // Đã được kiểm tra trực tiếp (qua bài Diagnostic đầu vào, các bài Test/Thi thử làm về sau, hoặc Quick Check/Apply)
                    double measured = Math.Max(heatmapCell?.PltValue ?? 0.0, profileMastery);
                    masteryPlt = hasActivePlarAssessment
                        ? Math.Max(stageProg!.BktMasteryPlt, measured)
                        : measured;
                    assessmentStatus = masteryPlt >= 0.70 ? "MASTERED" : (masteryPlt > 0 ? "WEAK" : "UNASSESSED");
                }
                else if (hasActivePlarAssessment)
                {
                    masteryPlt = stageProg!.BktMasteryPlt;
                    assessmentStatus = masteryPlt >= 0.70 ? "MASTERED" : "WEAK";
                }
                else
                {
                    // Chưa từng gặp trong bài test nào -> giữ nguyên trong mạch lộ trình học tuần tự từ đầu đến cuối
                    assessmentStatus = "UNASSESSED";
                    masteryPlt = 0.0;
                }

                string currentPlarStep = stageProg != null
                    ? (stageProg.Status == "REMEDIAL_REQUIRED" ? "REMEDIAL" : stageProg.CurrentStep)
                    : (isCompleted ? "COMPLETED" : n.Status == "IN_PROGRESS" ? "PREVIEW" : "");

                int gradeLevel = GenerateRoadmapCommandHandler.InferGradeLevel(
                    skillInfo?.ChapterName,
                    skillInfo?.LessonName,
                    skillInfo?.Name);

                return new
                {
                    Entity = n,
                    SkillInfo = skillInfo,
                    AssessmentStatus = assessmentStatus,
                    MasteryPlt = Math.Round(masteryPlt, 4),
                    CurrentPlarStep = currentPlarStep,
                    GradeLevel = gradeLevel,
                    IsCompleted = isCompleted
                };
            })
            // GIỮ NGUYÊN THỨ TỰ CHẶNG TUẦN TỰ (StepOrder 1..N) ĐÃ LƯU TRONG DB:
            // Tuyệt đối không xáo trộn hay ghi đè StepOrder khi học sinh đang học dở (Preview -> Learn -> Apply)
            // hoặc khi đã hoàn thành chặng (COMPLETED), để Chặng #1 luôn là #1, Chặng #2 luôn là #2...
            .OrderBy(x => x.Entity.StepOrder)
            .ToList();

        bool statusChanged = false;
        var nodeDtos = new List<RoadmapNodeSummaryDto>(evaluatedEntries.Count);

        for (int idx = 0; idx < evaluatedEntries.Count; idx++)
        {
            var item = evaluatedEntries[idx];
            int stableStepOrder = item.Entity.StepOrder > 0 ? item.Entity.StepOrder : idx + 1;

            if (item.IsCompleted && item.Entity.Status != "COMPLETED")
            {
                item.Entity.Status = "COMPLETED";
                statusChanged = true;
            }

            nodeDtos.Add(new RoadmapNodeSummaryDto(
                item.Entity.NodeId,
                item.Entity.SkillId,
                item.SkillInfo?.Name ?? "Kỹ năng chuyên đề",
                item.SkillInfo?.DomainId ?? Guid.Empty,
                !string.IsNullOrWhiteSpace(item.SkillInfo?.DomainName) ? item.SkillInfo.DomainName : "Lĩnh vực chung",
                stableStepOrder,
                item.Entity.MaterialId ?? item.SkillInfo?.MaterialId,
                item.Entity.QuizExamId,
                item.IsCompleted ? "COMPLETED" : item.Entity.Status,
                item.Entity.IsPruned,
                item.Entity.UnlockedAt,
                item.Entity.CompletedAt,
                item.SkillInfo?.DomainCode ?? "",
                item.SkillInfo?.SubjectName ?? "",
                item.SkillInfo?.ChapterName ?? "",
                item.SkillInfo?.LessonName ?? "",
                item.SkillInfo?.VideoUrl ?? "",
                item.MasteryPlt,
                item.CurrentPlarStep,
                item.AssessmentStatus,
                item.GradeLevel,
                item.Entity.SourceType,
                item.Entity.IsPrescriptionBoost,
                item.Entity.ReopenedCount
            ));
        }

        if (statusChanged)
        {
            try
            {
                roadmap.CompletedMilestones = roadmap.Nodes.Count(n => n.Status == "COMPLETED");
                roadmap.UpdatedAt = DateTime.UtcNow;
                await _roadmapRepository.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể đồng bộ trạng thái COMPLETED cho Roadmap {RoadmapId}.", roadmap.RoadmapId);
            }
        }

        var stageDtos = nodeDtos
            .GroupBy(n => new { n.DomainId, n.DomainName, n.DomainCode })
            .Select(g => new RoadmapStageDto(
                g.Key.DomainId,
                g.Key.DomainName,
                g.Count(),
                g.Count(n => n.Status == "COMPLETED"),
                g.OrderBy(n => n.StepOrder).ToList(),
                g.Key.DomainCode
            ))
            .ToList();

        int completedMilestones = nodeDtos.Count(n => n.Status == "COMPLETED");
        int totalActiveMilestones = nodeDtos.Count(n => !n.IsPruned);
        if (totalActiveMilestones == 0) totalActiveMilestones = roadmap.TotalMilestones;

        double progressPercentage = totalActiveMilestones > 0
            ? Math.Round((double)completedMilestones / totalActiveMilestones * 100.0, 2)
            : 0.0;

        var timelineDto = new RoadmapTimelineDto(
            RoadmapId: roadmap.RoadmapId,
            StudentId: roadmap.StudentId,
            DiagnosticSubmissionId: roadmap.DiagnosticSubmissionId,
            TargetScore: resolvedTargetScore,
            TotalMilestones: totalActiveMilestones,
            CompletedMilestones: completedMilestones,
            ProgressPercentage: progressPercentage,
            IsPruned: roadmap.IsPruned,
            PrunedReason: roadmap.PrunedReason,
            Status: roadmap.Status,
            CreatedAt: roadmap.CreatedAt,
            UpdatedAt: roadmap.UpdatedAt,
            Stages: stageDtos,
            Nodes: nodeDtos,
            IsTeacherApproved: roadmap.IsTeacherApproved,
            ApprovedByTeacherId: roadmap.ApprovedByTeacherId,
            ApprovedAt: roadmap.ApprovedAt,
            TeacherKickoffNote: roadmap.TeacherKickoffNote
        );

        return Result<RoadmapTimelineDto>.Success(timelineDto);
    }
}
