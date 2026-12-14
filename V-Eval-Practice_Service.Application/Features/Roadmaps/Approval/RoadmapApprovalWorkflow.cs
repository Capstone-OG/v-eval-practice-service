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

namespace V_Eval_Practice_Service.Application.Features.Roadmaps.Approval;

public record RoadmapReviewQueueItemDto(
    Guid RoadmapId,
    Guid StudentId,
    string StudentName,
    Guid? DiagnosticSubmissionId,
    int? DiagnosticScore,
    int? DiagnosticCorrect,
    int? DiagnosticTotal,
    string? PlacementClass,
    int TargetScore,
    int TotalMilestones,
    int ActiveMilestones,
    int PrunedMilestones,
    int CompletedMilestones,
    string Status,
    string? ReviewNote,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? ClassName = null
);

public record TeacherReviewRoadmapRequestDto(
    int? TargetScore,
    string? TeacherNote,
    List<Guid>? PruneNodeIds,
    List<Guid>? RestoreNodeIds,
    List<Guid>? OrderedNodeIds,
    List<Guid>? AddSkillIds,
    bool SubmitForDirectorApproval = false
);

public record DirectorDecisionRequestDto(
    bool Approve,
    string? DirectorNote,
    bool EscalateToDirector = false,
    string? ReviewerRole = null
);

public record RoadmapActionResponseDto(
    Guid RoadmapId,
    Guid StudentId,
    string Status,
    int TargetScore,
    int ActiveMilestones,
    int PrunedMilestones,
    string? ReviewNote,
    string Message
);

// =========================================================================
// 1. Query: Lấy danh sách lộ trình theo trạng thái duyệt (Teacher, Manager theo CampusId, Director liên cơ sở)
// =========================================================================
public record GetRoadmapReviewQueueQuery(
    string? StatusFilter = null,
    Guid? CampusId = null,
    Guid? TeacherId = null
) : IRequest<Result<IReadOnlyList<RoadmapReviewQueueItemDto>>>;

internal static class TeacherRoadmapAccessGuard
{
    public static async Task<bool> CanTeacherAccessStudentAsync(
        IClassEnrollmentRepository? enrollmentRepository,
        Guid? restrictToTeacherId,
        Guid studentId,
        CancellationToken ct)
    {
        if (!restrictToTeacherId.HasValue || restrictToTeacherId.Value == Guid.Empty)
        {
            return true;
        }

        if (enrollmentRepository == null)
        {
            return false;
        }

        var contexts = await enrollmentRepository.GetStudentClassContextsAsync(new[] { studentId }, ct);
        return contexts.Any(c => c.TeacherId == restrictToTeacherId.Value);
    }
}

public class GetRoadmapReviewQueueQueryHandler : IRequestHandler<GetRoadmapReviewQueueQuery, Result<IReadOnlyList<RoadmapReviewQueueItemDto>>>
{
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly IClassEnrollmentRepository _enrollmentRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetRoadmapReviewQueueQueryHandler> _logger;

    public GetRoadmapReviewQueueQueryHandler(
        ILearningRoadmapRepository roadmapRepository,
        IClassEnrollmentRepository enrollmentRepository,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetRoadmapReviewQueueQueryHandler> logger)
    {
        _roadmapRepository = roadmapRepository;
        _enrollmentRepository = enrollmentRepository;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<IReadOnlyList<RoadmapReviewQueueItemDto>>> Handle(
        GetRoadmapReviewQueueQuery request,
        CancellationToken ct)
    {
        var statuses = string.IsNullOrWhiteSpace(request.StatusFilter) || string.Equals(request.StatusFilter, "ALL", StringComparison.OrdinalIgnoreCase)
            ? new[] { "DRAFT_PENDING_TEACHER", "PENDING_MANAGER_APPROVAL", "PENDING_DIRECTOR_APPROVAL", "ACTIVE" }
            : request.StatusFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var roadmaps = await _roadmapRepository.GetByStatusesAsync(statuses, ct);

        var classNameByStudent = new Dictionary<Guid, string>();
        if (roadmaps.Count > 0)
        {
            var allStudentIds = roadmaps.Select(r => r.StudentId).Distinct().ToList();
            var classContexts = await _enrollmentRepository.GetStudentClassContextsAsync(allStudentIds, ct);

            // Nếu lọc theo Giảng viên (Teacher chỉ được xem đúng học sinh thuộc các lớp mình phụ trách)
            if (request.TeacherId.HasValue && request.TeacherId.Value != Guid.Empty)
            {
                var teacherId = request.TeacherId.Value;
                var teacherContexts = classContexts
                    .Where(c => c.TeacherId == teacherId)
                    .ToList();

                var allowedStudentIds = teacherContexts
                    .Select(c => c.StudentId)
                    .ToHashSet();

                foreach (var grp in teacherContexts.GroupBy(c => c.StudentId))
                {
                    var className = grp.First().ClassName;
                    if (!string.IsNullOrWhiteSpace(className))
                    {
                        classNameByStudent[grp.Key] = className;
                    }
                }

                roadmaps = roadmaps.Where(r => allowedStudentIds.Contains(r.StudentId)).ToList();
            }
            else
            {
                foreach (var grp in classContexts.GroupBy(c => c.StudentId))
                {
                    var className = grp.First().ClassName;
                    if (!string.IsNullOrWhiteSpace(className))
                    {
                        classNameByStudent[grp.Key] = className;
                    }
                }
            }
        }

        // Nếu lọc theo cơ sở (Academic Manager hoặc Director chọn lọc cơ sở) -> giữ học sinh thuộc cơ sở đó
        // (bao gồm cả học sinh đã xếp lớp trong ClassEnrollments lẫn học sinh mới gán CampusId ở Identity nhưng chưa xếp lớp)
        if ((!request.TeacherId.HasValue || request.TeacherId.Value == Guid.Empty) &&
            request.CampusId.HasValue &&
            request.CampusId.Value != Guid.Empty)
        {
            var campusStudentIds = await _enrollmentRepository.GetEnrolledStudentIdsByCampusIdAsync(request.CampusId.Value, ct);
            var campusSet = campusStudentIds.ToHashSet();
            var targetCampusStr = request.CampusId.Value.ToString();

            var unplacedIds = roadmaps
                .Select(r => r.StudentId)
                .Distinct()
                .Where(id => !campusSet.Contains(id))
                .ToList();

            if (unplacedIds.Count > 0)
            {
                using var sem = new SemaphoreSlim(8);
                var profileTasks = unplacedIds.Select(async sid =>
                {
                    await sem.WaitAsync(ct);
                    try
                    {
                        var prof = await _identityGrpcClient.GetStudentProfileAsync(sid, ct);
                        return (sid, prof.Exists && string.Equals(prof.CampusId, targetCampusStr, StringComparison.OrdinalIgnoreCase));
                    }
                    catch
                    {
                        return (sid, false);
                    }
                    finally
                    {
                        sem.Release();
                    }
                });

                var resolvedCampus = await Task.WhenAll(profileTasks);
                foreach (var (sid, sameCampus) in resolvedCampus)
                {
                    if (sameCampus) campusSet.Add(sid);
                }
            }

            roadmaps = roadmaps.Where(r => campusSet.Contains(r.StudentId)).ToList();
        }

        var studentNames = new Dictionary<Guid, string>();
        try
        {
            var ids = roadmaps.Select(r => r.StudentId).Distinct().ToList();
            if (ids.Count > 0)
            {
                studentNames = await _identityGrpcClient.GetStudentNamesAsync(ids, ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể tra cứu tên học sinh qua Identity gRPC cho hàng đợi duyệt lộ trình.");
        }

        var items = roadmaps.Select(r =>
        {
            string name = studentNames.TryGetValue(r.StudentId, out var resolved) && !string.IsNullOrWhiteSpace(resolved)
                ? resolved
                : $"Học sinh #{r.StudentId.ToString()[..8].ToUpperInvariant()}";

            int prunedCount = r.Nodes.Count(n => n.IsPruned || n.Status == "SKIPPED_PRUNED");
            int activeCount = r.Nodes.Count - prunedCount;
            int completedCount = r.Nodes.Count(n => n.Status == "COMPLETED");

            return new RoadmapReviewQueueItemDto(
                RoadmapId: r.RoadmapId,
                StudentId: r.StudentId,
                StudentName: name,
                DiagnosticSubmissionId: r.DiagnosticSubmissionId,
                DiagnosticScore: r.DiagnosticSubmission != null ? (int?)Math.Round((double)r.DiagnosticSubmission.TotalScore) : null,
                DiagnosticCorrect: r.DiagnosticSubmission?.TotalCorrect,
                DiagnosticTotal: r.DiagnosticSubmission?.TotalQuestions,
                PlacementClass: r.DiagnosticSubmission?.PlacementClass,
                TargetScore: r.TargetScore,
                TotalMilestones: r.Nodes.Count,
                ActiveMilestones: activeCount,
                PrunedMilestones: prunedCount,
                CompletedMilestones: completedCount,
                Status: r.Status,
                ReviewNote: r.PrunedReason,
                CreatedAt: r.CreatedAt,
                UpdatedAt: r.UpdatedAt,
                ClassName: classNameByStudent.TryGetValue(r.StudentId, out var matchedClassName) ? matchedClassName : null
            );
        }).ToList();

        return Result<IReadOnlyList<RoadmapReviewQueueItemDto>>.Success(items);
    }
}

// =========================================================================
// 2. Query: Xem chi tiết lộ trình theo RoadmapId (cho Teacher & Director)
// =========================================================================
public record GetRoadmapByIdQuery(
    Guid RoadmapId,
    Guid? RestrictToTeacherId = null
) : IRequest<Result<RoadmapTimelineDto>>;

public class GetRoadmapByIdQueryHandler : IRequestHandler<GetRoadmapByIdQuery, Result<RoadmapTimelineDto>>
{
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly IClassHeatmapRepository _heatmapRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILogger<GetRoadmapByIdQueryHandler> _logger;
    private readonly IClassEnrollmentRepository? _enrollmentRepository;

    public GetRoadmapByIdQueryHandler(
        ILearningRoadmapRepository roadmapRepository,
        IClassHeatmapRepository heatmapRepository,
        IContentGrpcClient contentGrpcClient,
        ILogger<GetRoadmapByIdQueryHandler> logger,
        IClassEnrollmentRepository? enrollmentRepository = null)
    {
        _roadmapRepository = roadmapRepository;
        _heatmapRepository = heatmapRepository;
        _contentGrpcClient = contentGrpcClient;
        _logger = logger;
        _enrollmentRepository = enrollmentRepository;
    }

    public async Task<Result<RoadmapTimelineDto>> Handle(GetRoadmapByIdQuery request, CancellationToken ct)
    {
        var roadmap = await _roadmapRepository.GetByIdAsync(request.RoadmapId, ct);
        if (roadmap == null)
        {
            return Result<RoadmapTimelineDto>.Failure(
                Error.NotFound("Roadmap.NotFound", $"Không tìm thấy lộ trình {request.RoadmapId}."));
        }

        if (!await TeacherRoadmapAccessGuard.CanTeacherAccessStudentAsync(
                _enrollmentRepository, request.RestrictToTeacherId, roadmap.StudentId, ct))
        {
            return Result<RoadmapTimelineDto>.Failure(
                Error.Forbidden("Roadmap.TeacherAccessDenied", "Bạn chỉ có quyền xem lộ trình của học sinh thuộc lớp bạn phụ trách."));
        }

        IReadOnlyDictionary<Guid, SkillTreeNodeDto> skillMap = new Dictionary<Guid, SkillTreeNodeDto>();
        try
        {
            var skills = await _contentGrpcClient.GetSkillsTreeAsync(ct);
            skillMap = skills.ToDictionary(s => s.SkillId, s => s);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể nạp metadata kỹ năng từ Content gRPC khi xem chi tiết Roadmap {RoadmapId}.", request.RoadmapId);
        }

        var heatmaps = await _heatmapRepository.GetHeatmapsByStudentIdAsync(roadmap.StudentId, ct);
        var heatmapBySkill = heatmaps
            .GroupBy(h => h.SkillId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

        var nodeDtos = roadmap.Nodes
            .OrderBy(n => n.StepOrder)
            .Select(n =>
            {
                skillMap.TryGetValue(n.SkillId, out var skillInfo);
                heatmapBySkill.TryGetValue(n.SkillId, out var hm);
                double plt = hm?.PltValue ?? 0.0;
                string assessStatus = n.Status == "COMPLETED"
                    ? "COMPLETED"
                    : hm != null
                        ? (plt >= 0.70 ? "MASTERED" : "WEAK")
                        : "UNASSESSED";
                int gradeLevel = GenerateRoadmapCommandHandler.InferGradeLevel(
                    skillInfo?.ChapterName,
                    skillInfo?.LessonName,
                    skillInfo?.Name);

                return new RoadmapNodeSummaryDto(
                    n.NodeId,
                    n.SkillId,
                    skillInfo?.Name ?? "Kỹ năng chuyên đề",
                    skillInfo?.DomainId ?? Guid.Empty,
                    !string.IsNullOrWhiteSpace(skillInfo?.DomainName) ? skillInfo.DomainName : "Lĩnh vực chung",
                    n.StepOrder,
                    n.MaterialId ?? skillInfo?.MaterialId,
                    n.QuizExamId,
                    n.Status,
                    n.IsPruned,
                    n.UnlockedAt,
                    n.CompletedAt,
                    skillInfo?.DomainCode ?? "",
                    skillInfo?.SubjectName ?? "",
                    skillInfo?.ChapterName ?? "",
                    skillInfo?.LessonName ?? "",
                    skillInfo?.VideoUrl ?? "",
                    Math.Round(plt, 4),
                    "",
                    assessStatus,
                    gradeLevel
                );
            })
            .ToList();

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

        int activeCount = nodeDtos.Count(n => !n.IsPruned);
        int completedCount = nodeDtos.Count(n => n.Status == "COMPLETED");
        double pct = activeCount > 0 ? Math.Round((double)completedCount / activeCount * 100.0, 2) : 0.0;

        return Result<RoadmapTimelineDto>.Success(new RoadmapTimelineDto(
            RoadmapId: roadmap.RoadmapId,
            StudentId: roadmap.StudentId,
            DiagnosticSubmissionId: roadmap.DiagnosticSubmissionId,
            TargetScore: roadmap.TargetScore,
            TotalMilestones: activeCount,
            CompletedMilestones: completedCount,
            ProgressPercentage: pct,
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
        ));
    }
}

// =========================================================================
// 3. Command: Giảng viên tinh chỉnh bản nháp & gửi lên Giám đốc phê duyệt
// =========================================================================
public record TeacherReviewRoadmapCommand(
    Guid RoadmapId,
    Guid ReviewerId,
    TeacherReviewRoadmapRequestDto Request,
    Guid? RestrictToTeacherId = null
) : IRequest<Result<RoadmapActionResponseDto>>;

public class TeacherReviewRoadmapCommandHandler : IRequestHandler<TeacherReviewRoadmapCommand, Result<RoadmapActionResponseDto>>
{
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly ILogger<TeacherReviewRoadmapCommandHandler> _logger;
    private readonly IClassEnrollmentRepository? _enrollmentRepository;

    public TeacherReviewRoadmapCommandHandler(
        ILearningRoadmapRepository roadmapRepository,
        ILogger<TeacherReviewRoadmapCommandHandler> logger,
        IClassEnrollmentRepository? enrollmentRepository = null)
    {
        _roadmapRepository = roadmapRepository;
        _logger = logger;
        _enrollmentRepository = enrollmentRepository;
    }

    public async Task<Result<RoadmapActionResponseDto>> Handle(
        TeacherReviewRoadmapCommand command,
        CancellationToken ct)
    {
        var roadmap = await _roadmapRepository.GetByIdAsync(command.RoadmapId, ct);
        if (roadmap == null)
        {
            return Result<RoadmapActionResponseDto>.Failure(
                Error.NotFound("Roadmap.NotFound", $"Không tìm thấy lộ trình {command.RoadmapId}."));
        }

        if (!await TeacherRoadmapAccessGuard.CanTeacherAccessStudentAsync(
                _enrollmentRepository, command.RestrictToTeacherId, roadmap.StudentId, ct))
        {
            return Result<RoadmapActionResponseDto>.Failure(
                Error.Forbidden("Roadmap.TeacherAccessDenied", "Bạn chỉ có quyền rà soát lộ trình của học sinh thuộc lớp bạn phụ trách."));
        }

        if (roadmap.Status == "ARCHIVED")
        {
            return Result<RoadmapActionResponseDto>.Failure(
                Error.Validation("Roadmap.Archived", "Không thể chỉnh sửa lộ trình đã lưu trữ."));
        }

        var req = command.Request;

        if (req.TargetScore.HasValue && req.TargetScore.Value >= 400 && req.TargetScore.Value <= 1200)
        {
            roadmap.TargetScore = req.TargetScore.Value;
        }

        var pruneSet = req.PruneNodeIds?.ToHashSet() ?? new HashSet<Guid>();
        var restoreSet = req.RestoreNodeIds?.ToHashSet() ?? new HashSet<Guid>();

        foreach (var node in roadmap.Nodes)
        {
            if (pruneSet.Contains(node.NodeId))
            {
                node.IsPruned = true;
                if (node.Status != "COMPLETED") node.Status = "SKIPPED_PRUNED";
            }
            else if (restoreSet.Contains(node.NodeId))
            {
                node.IsPruned = false;
                if (node.Status == "SKIPPED_PRUNED") node.Status = "UNLOCKED";
            }
        }

        // Thêm chặng kỹ năng mới theo đề xuất của Giảng viên
        if (req.AddSkillIds != null && req.AddSkillIds.Count > 0)
        {
            var existingSkillIds = roadmap.Nodes.Select(n => n.SkillId).ToHashSet();
            int maxStep = roadmap.Nodes.Any() ? roadmap.Nodes.Max(n => n.StepOrder) : 0;
            foreach (var skillId in req.AddSkillIds.Distinct())
            {
                if (skillId == Guid.Empty || existingSkillIds.Contains(skillId)) continue;
                var newNode = new RoadmapNode
                {
                    NodeId = Guid.NewGuid(),
                    RoadmapId = roadmap.RoadmapId,
                    SkillId = skillId,
                    StepOrder = ++maxStep,
                    Status = "UNLOCKED",
                    IsPruned = false,
                    UnlockedAt = DateTime.UtcNow
                };
                await _roadmapRepository.AddNodeAsync(newNode, ct);
                roadmap.Nodes.Add(newNode);
                existingSkillIds.Add(skillId);
            }
        }

        // Đổi thứ tự ưu tiên chặng học (đưa các node trong OrderedNodeIds lên đầu theo đúng thứ tự)
        if (req.OrderedNodeIds != null && req.OrderedNodeIds.Count > 0)
        {
            var orderIndex = new Dictionary<Guid, int>();
            for (int i = 0; i < req.OrderedNodeIds.Count; i++)
            {
                if (!orderIndex.ContainsKey(req.OrderedNodeIds[i]))
                {
                    orderIndex[req.OrderedNodeIds[i]] = i;
                }
            }

            var reordered = roadmap.Nodes
                .OrderBy(n => orderIndex.TryGetValue(n.NodeId, out var idx) ? idx : int.MaxValue)
                .ThenBy(n => n.StepOrder)
                .ToList();

            for (int i = 0; i < reordered.Count; i++)
            {
                reordered[i].StepOrder = i + 1;
            }
        }

        if (!string.IsNullOrWhiteSpace(req.TeacherNote))
        {
            roadmap.PrunedReason = $"[GV] {req.TeacherNote.Trim()}";
        }
        else if (req.SubmitForDirectorApproval)
        {
            // Xóa ghi chú yêu cầu sửa cũ từ Manager/Director khi GV đã chỉnh sửa và gửi lại
            roadmap.PrunedReason = null;
        }

        int prunedCount = roadmap.Nodes.Count(n => n.IsPruned || n.Status == "SKIPPED_PRUNED");
        int activeCount = roadmap.Nodes.Count - prunedCount;
        roadmap.IsPruned = prunedCount > 0;
        roadmap.TotalMilestones = activeCount;

        if (req.SubmitForDirectorApproval)
        {
            roadmap.Status = "PENDING_MANAGER_APPROVAL";
        }

        roadmap.UpdatedAt = DateTime.UtcNow;
        await _roadmapRepository.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Giảng viên {ReviewerId} đã cập nhật lộ trình {RoadmapId} -> Status={Status}, Active={Active}, Pruned={Pruned}.",
            command.ReviewerId, roadmap.RoadmapId, roadmap.Status, activeCount, prunedCount);

        string msg = req.SubmitForDirectorApproval
            ? "Đã lưu chỉnh sửa và gửi lộ trình lên Quản lý Cơ sở phê duyệt."
            : "Đã lưu bản chỉnh sửa nháp lộ trình của học sinh.";

        return Result<RoadmapActionResponseDto>.Success(new RoadmapActionResponseDto(
            roadmap.RoadmapId,
            roadmap.StudentId,
            roadmap.Status,
            roadmap.TargetScore,
            activeCount,
            prunedCount,
            roadmap.PrunedReason,
            msg
        ));
    }
}

// =========================================================================
// 4. Command: Giám đốc / Quản lý học thuật phê duyệt cuối cùng -> ACTIVE
// =========================================================================
public record DirectorDecisionCommand(
    Guid RoadmapId,
    Guid DirectorId,
    DirectorDecisionRequestDto Request
) : IRequest<Result<RoadmapActionResponseDto>>;

public class DirectorDecisionCommandHandler : IRequestHandler<DirectorDecisionCommand, Result<RoadmapActionResponseDto>>
{
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly ILogger<DirectorDecisionCommandHandler> _logger;

    public DirectorDecisionCommandHandler(
        ILearningRoadmapRepository roadmapRepository,
        ILogger<DirectorDecisionCommandHandler> logger)
    {
        _roadmapRepository = roadmapRepository;
        _logger = logger;
    }

    public async Task<Result<RoadmapActionResponseDto>> Handle(
        DirectorDecisionCommand command,
        CancellationToken ct)
    {
        var roadmap = await _roadmapRepository.GetByIdAsync(command.RoadmapId, ct);
        if (roadmap == null)
        {
            return Result<RoadmapActionResponseDto>.Failure(
                Error.NotFound("Roadmap.NotFound", $"Không tìm thấy lộ trình {command.RoadmapId}."));
        }

        var req = command.Request;
        var nowUtc = DateTime.UtcNow;
        bool isManagerAction = string.Equals(req.ReviewerRole, "manager", StringComparison.OrdinalIgnoreCase);
        string actorTag = isManagerAction ? "Manager" : "Director";
        string actionLabel;
        string msg;

        if (req.EscalateToDirector)
        {
            roadmap.Status = "PENDING_DIRECTOR_APPROVAL";
            string note = string.IsNullOrWhiteSpace(req.DirectorNote)
                ? "Quản lý cơ sở chuyển ca ngoại lệ lên Giám đốc Học thuật xem xét."
                : req.DirectorNote.Trim();
            roadmap.PrunedReason = string.IsNullOrWhiteSpace(roadmap.PrunedReason)
                ? $"[Manager chuyển Giám đốc] {note}"
                : $"{roadmap.PrunedReason} | [Manager chuyển Giám đốc] {note}";
            actionLabel = "CHUYỂN GIÁM ĐỐC";
            msg = "Đã chuyển lộ trình (ca ngoại lệ) lên Giám đốc Học thuật phê duyệt.";
        }
        else if (req.Approve)
        {
            // Archive các lộ trình ACTIVE cũ (nếu có) trước khi kích hoạt bản mới được phê duyệt
            var allStudentRoadmaps = await _roadmapRepository.GetByStudentIdAsync(roadmap.StudentId, ct);
            foreach (var old in allStudentRoadmaps)
            {
                if (old.RoadmapId != roadmap.RoadmapId && old.Status == "ACTIVE")
                {
                    old.Status = "ARCHIVED";
                    old.UpdatedAt = nowUtc;
                }
            }

            roadmap.Status = "ACTIVE";
            // Xóa ghi chú yêu cầu sửa cũ khi đã phê duyệt; chỉ giữ ghi chú duyệt mới nếu có
            roadmap.PrunedReason = !string.IsNullOrWhiteSpace(req.DirectorNote)
                ? $"[{actorTag}] {req.DirectorNote.Trim()}"
                : null;

            // Đảm bảo chặng đầu tiên không bị prune ở trạng thái IN_PROGRESS để học sinh vào học ngay
            var firstActiveNode = roadmap.Nodes
                .Where(n => !n.IsPruned && n.Status != "SKIPPED_PRUNED" && n.Status != "COMPLETED")
                .OrderBy(n => n.StepOrder)
                .FirstOrDefault();

            if (firstActiveNode != null)
            {
                firstActiveNode.Status = "IN_PROGRESS";
                firstActiveNode.UnlockedAt ??= nowUtc;
            }

            actionLabel = "PHÊ DUYỆT";
            msg = isManagerAction
                ? "Quản lý Cơ sở đã phê duyệt và kích hoạt lộ trình (ACTIVE)! Học sinh có thể vào học ngay."
                : "Giám đốc Học thuật đã phê duyệt và kích hoạt lộ trình (ACTIVE)! Học sinh có thể vào học ngay.";
        }
        else
        {
            roadmap.Status = "DRAFT_PENDING_TEACHER";
            string note = string.IsNullOrWhiteSpace(req.DirectorNote)
                ? "Yêu cầu giảng viên rà soát và điều chỉnh lại lộ trình."
                : req.DirectorNote.Trim();
            roadmap.PrunedReason = $"[{actorTag} yêu cầu sửa] {note}";
            actionLabel = "TRẢ LẠI";
            msg = "Đã trả lại lộ trình cho Giảng viên điều chỉnh thêm.";
        }

        roadmap.UpdatedAt = nowUtc;
        await _roadmapRepository.SaveChangesAsync(ct);

        int prunedCount = roadmap.Nodes.Count(n => n.IsPruned || n.Status == "SKIPPED_PRUNED");
        int activeCount = roadmap.Nodes.Count - prunedCount;

        _logger.LogInformation(
            "{ActorTag} {DirectorId} đã {Action} lộ trình {RoadmapId} của học sinh {StudentId} -> Status={Status}.",
            actorTag, command.DirectorId, actionLabel, roadmap.RoadmapId, roadmap.StudentId, roadmap.Status);

        return Result<RoadmapActionResponseDto>.Success(new RoadmapActionResponseDto(
            roadmap.RoadmapId,
            roadmap.StudentId,
            roadmap.Status,
            roadmap.TargetScore,
            activeCount,
            prunedCount,
            roadmap.PrunedReason,
            msg
        ));
    }
}

// =========================================================================
// 5. Command: Giảng viên Phê duyệt & Mô tả Định hướng Lộ trình (Non-Blocking)
// =========================================================================
public record ApproveRoadmapRequestDto(
    string? TeacherKickoffNote,
    Guid? TeacherId = null
);

public record RoadmapApprovalResultDto(
    Guid RoadmapId,
    Guid StudentId,
    string Status,
    bool IsTeacherApproved,
    Guid? ApprovedByTeacherId,
    DateTime? ApprovedAt,
    string? TeacherKickoffNote,
    string Message
);

public record ApproveRoadmapCommand(
    Guid RoadmapId,
    Guid TeacherId,
    ApproveRoadmapRequestDto Request,
    Guid? RestrictToTeacherId = null
) : IRequest<Result<RoadmapApprovalResultDto>>;

public class ApproveRoadmapCommandHandler : IRequestHandler<ApproveRoadmapCommand, Result<RoadmapApprovalResultDto>>
{
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly ILogger<ApproveRoadmapCommandHandler> _logger;
    private readonly IClassEnrollmentRepository? _enrollmentRepository;

    public ApproveRoadmapCommandHandler(
        ILearningRoadmapRepository roadmapRepository,
        ILogger<ApproveRoadmapCommandHandler> logger,
        IClassEnrollmentRepository? enrollmentRepository = null)
    {
        _roadmapRepository = roadmapRepository;
        _logger = logger;
        _enrollmentRepository = enrollmentRepository;
    }

    public async Task<Result<RoadmapApprovalResultDto>> Handle(ApproveRoadmapCommand command, CancellationToken ct)
    {
        var roadmap = await _roadmapRepository.GetByIdAsync(command.RoadmapId, ct);
        if (roadmap == null)
        {
            return Result<RoadmapApprovalResultDto>.Failure(
                Error.NotFound("Roadmap.NotFound", $"Không tìm thấy lộ trình {command.RoadmapId}"));
        }

        if (!await TeacherRoadmapAccessGuard.CanTeacherAccessStudentAsync(
                _enrollmentRepository, command.RestrictToTeacherId, roadmap.StudentId, ct))
        {
            return Result<RoadmapApprovalResultDto>.Failure(
                Error.Forbidden("Roadmap.TeacherAccessDenied", "Bạn chỉ có quyền phê duyệt lộ trình của học sinh thuộc lớp bạn phụ trách."));
        }

        var nowUtc = DateTime.UtcNow;
        roadmap.IsTeacherApproved = true;
        if (command.TeacherId != Guid.Empty)
        {
            roadmap.ApprovedByTeacherId = command.TeacherId;
        }
        roadmap.ApprovedAt = nowUtc;
        roadmap.TeacherKickoffNote = string.IsNullOrWhiteSpace(command.Request.TeacherKickoffNote)
            ? roadmap.TeacherKickoffNote
            : command.Request.TeacherKickoffNote.Trim();

        if (!string.Equals(roadmap.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(roadmap.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
        {
            roadmap.Status = "ACTIVE";
        }
        roadmap.UpdatedAt = nowUtc;

        await _roadmapRepository.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Teacher {TeacherId} approved roadmap {RoadmapId} (Non-Blocking) for student {StudentId}.",
            roadmap.ApprovedByTeacherId, roadmap.RoadmapId, roadmap.StudentId);

        return Result<RoadmapApprovalResultDto>.Success(new RoadmapApprovalResultDto(
            RoadmapId: roadmap.RoadmapId,
            StudentId: roadmap.StudentId,
            Status: roadmap.Status,
            IsTeacherApproved: roadmap.IsTeacherApproved,
            ApprovedByTeacherId: roadmap.ApprovedByTeacherId,
            ApprovedAt: roadmap.ApprovedAt,
            TeacherKickoffNote: roadmap.TeacherKickoffNote,
            Message: "Đã phê duyệt lộ trình và đồng bộ mô tả định hướng đến Học sinh & Phụ huynh."
        ));
    }
}
