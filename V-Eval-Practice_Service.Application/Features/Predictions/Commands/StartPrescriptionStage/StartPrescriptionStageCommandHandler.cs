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

namespace V_Eval_Practice_Service.Application.Features.Predictions.Commands.StartPrescriptionStage;

/// <summary>
/// Chuyển một chuyên đề từ Toa bù điểm 0/1 Knapsack thành chặng học ưu tiên P-L-A-R trên Lộ trình cá nhân hóa:
/// 1. Không tạo chặng trùng (nếu đã có -> mở khóa + gắn cờ is_prescription_boost + đẩy ưu tiên).
/// 2. Không đẩy lộ trình đã duyệt quay lại trạng thái chờ duyệt (giữ nguyên IsTeacherApproved / Status).
/// 3. Kiểm tra kiến thức nền tiên quyết (mastery < 0.85) và mở kèm nếu có trong lộ trình.
/// 4. Nếu chặng đã COMPLETED trước đó nhưng lỗ hổng tái phát -> mở lại (ReopenedCount++, tạo StageProgress AttemptNo + 1).
/// 5. Ghi nhận trạng thái vào bảng ScorePrescriptions.
/// </summary>
public class StartPrescriptionStageCommandHandler
    : IRequestHandler<StartPrescriptionStageCommand, Result<StartPrescriptionStageResponseDto>>
{
    private const double MasteryThreshold = 0.85;

    private readonly ILearningRoadmapRepository _roadmapRepo;
    private readonly IStageProgressRepository _stageProgressRepo;
    private readonly ILearningProfileRepository _learningProfileRepo;
    private readonly IScorePredictionRepository _predictionRepo;
    private readonly IScorePrescriptionRepository _prescriptionRepo;
    private readonly IContentGrpcClient _contentGrpc;
    private readonly ILogger<StartPrescriptionStageCommandHandler> _logger;

    public StartPrescriptionStageCommandHandler(
        ILearningRoadmapRepository roadmapRepo,
        IStageProgressRepository stageProgressRepo,
        ILearningProfileRepository learningProfileRepo,
        IScorePredictionRepository predictionRepo,
        IScorePrescriptionRepository prescriptionRepo,
        IContentGrpcClient contentGrpc,
        ILogger<StartPrescriptionStageCommandHandler>? logger = null)
    {
        _roadmapRepo = roadmapRepo;
        _stageProgressRepo = stageProgressRepo;
        _learningProfileRepo = learningProfileRepo;
        _predictionRepo = predictionRepo;
        _prescriptionRepo = prescriptionRepo;
        _contentGrpc = contentGrpc;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<StartPrescriptionStageCommandHandler>.Instance;
    }

    public async Task<Result<StartPrescriptionStageResponseDto>> Handle(
        StartPrescriptionStageCommand command,
        CancellationToken ct)
    {
        var studentId = command.EffectiveStudentId;
        var req = command.Request;

        if (studentId == Guid.Empty)
        {
            return Result<StartPrescriptionStageResponseDto>.Failure(
                Error.Unauthorized("Auth.StudentIdRequired", "Không tìm thấy định danh học sinh."));
        }

        if (req.SkillId == Guid.Empty)
        {
            return Result<StartPrescriptionStageResponseDto>.Failure(
                Error.Validation("Prescription.SkillIdRequired", "Thiếu mã kỹ năng (skill_id) cho chuyên đề bù điểm."));
        }

        var roadmap = await _roadmapRepo.GetActiveByStudentIdAsync(studentId, ct)
                      ?? await _roadmapRepo.GetLatestByStudentIdAsync(studentId, ct);

        if (roadmap == null)
        {
            return Result<StartPrescriptionStageResponseDto>.Failure(
                Error.NotFound("Roadmap.NotFound", "Học sinh chưa có lộ trình học cá nhân hóa. Hãy hoàn thành bài kiểm tra đầu vào trước."));
        }

        var profiles = (await _learningProfileRepo.GetByStudentIdAsync(studentId, ct))?.ToList()
                       ?? new List<LearningProfile>();
        var masteryBySkill = profiles
            .GroupBy(p => p.SkillId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().MasteryScore);

        IReadOnlyList<SkillTreeNodeDto> skillTree = Array.Empty<SkillTreeNodeDto>();
        try
        {
            skillTree = await _contentGrpc.GetSkillsTreeAsync(ct) ?? Array.Empty<SkillTreeNodeDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Prescription->PLAR] Không tải được cây kỹ năng từ Content gRPC, tiếp tục không chặn luồng.");
        }

        var skillMap = skillTree.ToDictionary(s => s.SkillId, s => s);
        skillMap.TryGetValue(req.SkillId, out var targetSkill);

        var now = DateTime.UtcNow;
        var existingNode = roadmap.Nodes.FirstOrDefault(n => n.SkillId == req.SkillId);
        string action;
        RoadmapNode targetNode;
        StageProgress? activeProgress = null;
        int attemptNo = 1;

        if (existingNode != null)
        {
            targetNode = existingNode;
            targetNode.IsPrescriptionBoost = true;
            targetNode.IsPruned = false;

            if (string.Equals(targetNode.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
            {
                // Quy tắc 4: Cho phép học lại nếu lỗ hổng tái phát (bảo toàn lịch sử lượt cũ bằng attempt_no + 1)
                action = "REOPENED";
                targetNode.Status = "IN_PROGRESS";
                targetNode.ReopenedCount += 1;
                targetNode.LastReopenedAt = now;
                targetNode.UnlockedAt ??= now;

                var latestProgress = await _stageProgressRepo.GetByStudentAndNodeAsync(studentId, targetNode.NodeId, ct);
                attemptNo = (latestProgress?.AttemptNo ?? 0) + 1;

                var priorPlt = masteryBySkill.TryGetValue(req.SkillId, out var m)
                    ? Math.Clamp(m, 0.10, 0.80)
                    : 0.25;

                activeProgress = new StageProgress
                {
                    Id = Guid.NewGuid(),
                    StudentId = studentId,
                    RoadmapNodeId = targetNode.NodeId,
                    AttemptNo = attemptNo,
                    CurrentStep = "PREVIEW",
                    Status = "IN_PROGRESS",
                    BktMasteryPlt = Math.Round(priorPlt, 4),
                    VideoWatchPercentage = 0m,
                    ConsecutiveAdvancedCorrect = 0,
                    ConsecutiveIncorrect = 0,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                await _stageProgressRepo.AddAsync(activeProgress, ct);
            }
            else
            {
                // Quy tắc 1: Đã tồn tại trong lộ trình -> mở khóa + đẩy ưu tiên, tuyệt đối không tạo chặng trùng
                action = "BOOSTED_EXISTING";
                if (!string.Equals(targetNode.Status, "IN_PROGRESS", StringComparison.OrdinalIgnoreCase))
                {
                    targetNode.Status = "IN_PROGRESS";
                    targetNode.UnlockedAt ??= now;
                }

                activeProgress = await _stageProgressRepo.GetByStudentAndNodeAsync(studentId, targetNode.NodeId, ct);
                attemptNo = activeProgress?.AttemptNo ?? 1;
            }

            // Đẩy lên đầu nhóm chặng chưa hoàn thành mà không làm gián đoạn thứ tự các chặng đã hoàn thành
            var minIncompleteStep = roadmap.Nodes
                .Where(n => n.NodeId != targetNode.NodeId && !string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                .Select(n => (int?)n.StepOrder)
                .Min();

            if (minIncompleteStep.HasValue && targetNode.StepOrder > minIncompleteStep.Value)
            {
                foreach (var n in roadmap.Nodes.Where(n =>
                             n.NodeId != targetNode.NodeId
                             && n.StepOrder >= minIncompleteStep.Value
                             && n.StepOrder < targetNode.StepOrder))
                {
                    n.StepOrder += 1;
                }
                targetNode.StepOrder = minIncompleteStep.Value;
            }
        }
        else
        {
            // Quy tắc 1: Chưa có trong lộ trình -> tạo chặng mới gắn nhãn PRESCRIPTION ở đầu nhóm ưu tiên
            action = "CREATED_NEW";
            var insertStep = roadmap.Nodes
                .Where(n => !string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                .Select(n => (int?)n.StepOrder)
                .Min() ?? (roadmap.Nodes.Count + 1);

            foreach (var n in roadmap.Nodes.Where(n => n.StepOrder >= insertStep))
            {
                n.StepOrder += 1;
            }

            targetNode = new RoadmapNode
            {
                NodeId = Guid.NewGuid(),
                RoadmapId = roadmap.RoadmapId,
                SkillId = req.SkillId,
                StepOrder = insertStep,
                MaterialId = targetSkill?.MaterialId,
                Status = "IN_PROGRESS",
                IsPruned = false,
                UnlockedAt = now,
                SourceType = "PRESCRIPTION",
                IsPrescriptionBoost = true,
                ReopenedCount = 0
            };

            roadmap.Nodes.Add(targetNode);
            await _roadmapRepo.AddNodeAsync(targetNode, ct);
        }

        // Quy tắc 3 & Khóa tuần tự chuẩn DAG (>= 85%):
        // Chỉ dựa trên cạnh tiên quyết tường minh (PrerequisiteIds) — tuyệt đối không nối bừa theo tên chương.
        // Nếu còn bất kỳ nút nền tảng bên trái nào chưa đạt >= 85% (hoặc chưa COMPLETED) -> mở nút nền đầu tiên, KHÓA nút Toa bù điểm và nút Kế tiếp sau.
        var unmasteredPrerequisites = new List<UnmasteredPrerequisiteDto>();
        Guid? recommendedStartNodeId = targetNode.NodeId;

        if (targetSkill != null)
        {
            // 1. Kiểm tra toàn bộ kỹ năng tiên quyết tường minh bên trái
            var explicitPrereqIds = (targetSkill.PrerequisiteIds ?? Array.Empty<Guid>())
                .Where(pid => pid != Guid.Empty && pid != req.SkillId)
                .Distinct()
                .ToList();

            var unmasteredExplicitPrereqIds = new List<Guid>();
            foreach (var pid in explicitPrereqIds)
            {
                var pNode = roadmap.Nodes.FirstOrDefault(n => n.SkillId == pid);
                bool pCompleted = pNode != null && string.Equals(pNode.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase);
                double pMastery = masteryBySkill.TryGetValue(pid, out var pm) ? pm : 0.0;
                if (!pCompleted && pMastery < MasteryThreshold)
                {
                    unmasteredExplicitPrereqIds.Add(pid);
                }
            }

            // Nếu có tiên quyết bên trái chưa đạt >= 85%: chỉ mở nút nền đầu tiên chưa đạt (học trước), KHÓA nút Toa bù điểm trung tâm
            if (unmasteredExplicitPrereqIds.Count > 0)
            {
                bool unlockedFirstPrereq = false;
                foreach (var prereqId in unmasteredExplicitPrereqIds)
                {
                    var prereqMastery = masteryBySkill.TryGetValue(prereqId, out var pm) ? pm : 0.0;
                    var prereqInfo = skillMap.TryGetValue(prereqId, out var ps) ? ps : null;
                    var prereqName = prereqInfo?.Name ?? "Kiến thức nền tiên quyết";
                    var prereqNode = roadmap.Nodes.FirstOrDefault(n => n.SkillId == prereqId);
                    bool shouldUnlockThis = req.UnlockPrerequisites && !unlockedFirstPrereq;
                    bool unlockedForStudy = false;

                    if (prereqNode == null && shouldUnlockThis)
                    {
                        int preStep = Math.Max(1, targetNode.StepOrder);
                        foreach (var n in roadmap.Nodes.Where(n => n.StepOrder >= preStep))
                        {
                            n.StepOrder += 1;
                        }
                        prereqNode = new RoadmapNode
                        {
                            NodeId = Guid.NewGuid(),
                            RoadmapId = roadmap.RoadmapId,
                            SkillId = prereqId,
                            StepOrder = preStep,
                            MaterialId = prereqInfo?.MaterialId,
                            Status = "IN_PROGRESS",
                            IsPruned = false,
                            UnlockedAt = now,
                            SourceType = "PRESCRIPTION",
                            IsPrescriptionBoost = true,
                            ReopenedCount = 0
                        };
                        roadmap.Nodes.Add(prereqNode);
                        await _roadmapRepo.AddNodeAsync(prereqNode, ct);
                        unlockedForStudy = true;
                        unlockedFirstPrereq = true;
                        recommendedStartNodeId = prereqNode.NodeId;
                    }
                    else if (prereqNode != null)
                    {
                        prereqNode.IsPrescriptionBoost = true;
                        prereqNode.IsPruned = false;
                        if (shouldUnlockThis && string.Equals(prereqNode.Status, "LOCKED", StringComparison.OrdinalIgnoreCase))
                        {
                            prereqNode.Status = "IN_PROGRESS";
                            prereqNode.UnlockedAt ??= now;
                        }
                        unlockedForStudy = string.Equals(prereqNode.Status, "IN_PROGRESS", StringComparison.OrdinalIgnoreCase);
                        if (unlockedForStudy && !unlockedFirstPrereq)
                        {
                            unlockedFirstPrereq = true;
                            recommendedStartNodeId = prereqNode.NodeId;
                        }
                    }

                    unmasteredPrerequisites.Add(new UnmasteredPrerequisiteDto
                    {
                        SkillId = prereqId,
                        SkillName = prereqName,
                        CurrentMastery = Math.Round(prereqMastery, 4),
                        RoadmapNodeId = prereqNode?.NodeId,
                        UnlockedForStudy = unlockedForStudy
                    });
                }

                // Khóa nút trung tâm cho tới khi toàn bộ nút nền bên trái đạt >= 85%
                targetNode.Status = "LOCKED";
            }

            // 2. Tìm tối đa 1 kỹ năng kế tiếp tường minh SAU (có PrerequisiteIds chứa targetSkill) — LUÔN KHÓA (LOCKED) cho tới khi hoàn thành targetNode >= 85%
            Guid? successorId = skillTree
                .Where(s => s.SkillId != req.SkillId
                            && s.PrerequisiteIds != null
                            && s.PrerequisiteIds.Contains(req.SkillId)
                            && (!masteryBySkill.TryGetValue(s.SkillId, out var sm) || sm < MasteryThreshold))
                .Select(s => (Guid?)s.SkillId)
                .FirstOrDefault();

            if (successorId.HasValue && successorId.Value != Guid.Empty && successorId.Value != req.SkillId)
            {
                var succNode = roadmap.Nodes.FirstOrDefault(n => n.SkillId == successorId.Value);
                if (succNode == null)
                {
                    var succInfo = skillMap.TryGetValue(successorId.Value, out var ss) ? ss : null;
                    int nextStep = targetNode.StepOrder + 1;
                    foreach (var n in roadmap.Nodes.Where(n => n.StepOrder >= nextStep))
                    {
                        n.StepOrder += 1;
                    }
                    succNode = new RoadmapNode
                    {
                        NodeId = Guid.NewGuid(),
                        RoadmapId = roadmap.RoadmapId,
                        SkillId = successorId.Value,
                        StepOrder = nextStep,
                        MaterialId = succInfo?.MaterialId,
                        Status = "LOCKED",
                        IsPruned = false,
                        UnlockedAt = null,
                        SourceType = "PRESCRIPTION",
                        IsPrescriptionBoost = true,
                        ReopenedCount = 0
                    };
                    roadmap.Nodes.Add(succNode);
                    await _roadmapRepo.AddNodeAsync(succNode, ct);
                }
                else if (!string.Equals(succNode.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                {
                    succNode.IsPrescriptionBoost = true;
                    succNode.IsPruned = false;
                    succNode.Status = "LOCKED";
                }
            }
        }

        // Quy tắc 2: Giữ nguyên trạng thái duyệt (IsTeacherApproved / Status), chỉ đồng bộ thống kê chặng
        roadmap.TotalMilestones = roadmap.Nodes.Count;
        roadmap.CompletedMilestones = roadmap.Nodes.Count(n => string.Equals(n.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase));
        roadmap.UpdatedAt = now;
        await _roadmapRepo.SaveChangesAsync(ct);

        // Đồng bộ trạng thái vào bảng ScorePrescriptions (nếu có bản dự báo gần nhất)
        var latestPrediction = await _predictionRepo.GetLatestByStudentIdAsync(studentId, ct);
        if (latestPrediction != null)
        {
            try
            {
                var existingPrescription = await _prescriptionRepo.GetByPredictionAndSkillAsync(
                    latestPrediction.PredictionId, req.SkillId, ct);

                if (existingPrescription != null)
                {
                    existingPrescription.RoadmapNodeId = targetNode.NodeId;
                    existingPrescription.Status = "IN_PROGRESS";
                    existingPrescription.AddedToRoadmapAt ??= now;
                    await _prescriptionRepo.UpdateAsync(existingPrescription, ct);
                }
                else
                {
                    // Fallback nếu bản ScorePrediction cũ chỉ mới có JSONB PrescriptionItems
                    var jsonItems = DeserializePrescriptionJson(latestPrediction.PrescriptionItems);
                    var matchedJson = jsonItems.FirstOrDefault(i => i.SkillId == req.SkillId);
                    var createdPrescription = new ScorePrescription
                    {
                        PrescriptionItemId = Guid.NewGuid(),
                        PredictionId = latestPrediction.PredictionId,
                        StudentId = studentId,
                        SkillId = req.SkillId,
                        RoadmapNodeId = targetNode.NodeId,
                        EstimatedHours = matchedJson != null ? Math.Round((decimal)matchedJson.StudyHoursNeeded, 1) : 1.0m,
                        ExpectedScoreGain = matchedJson != null ? Math.Round((decimal)matchedJson.DeltaScore, 2) : 0m,
                        PriorityRank = matchedJson?.PriorityRank ?? 1,
                        Status = "IN_PROGRESS",
                        AddedToRoadmapAt = now,
                        CreatedAt = now
                    };
                    await _prescriptionRepo.AddRangeAsync(new[] { createdPrescription }, ct);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Prescription->PLAR] Không thể đồng bộ bảng ScorePrescriptions cho Skill {SkillId}.", req.SkillId);
            }
        }

        bool targetNodeLocked = string.Equals(targetNode.Status, "LOCKED", StringComparison.OrdinalIgnoreCase);

        string msg = targetNodeLocked && unmasteredPrerequisites.Count > 0
            ? $"Đã đưa chuyên đề vào Sơ đồ DAG cá nhân! Cần hoàn thành kiến thức nền '{unmasteredPrerequisites[0].SkillName}' đạt >= 85% trước để mở khóa chặng này."
            : action switch
            {
                "CREATED_NEW" => "Đã bổ sung chuyên đề từ Toa bù điểm vào Sơ đồ DAG cá nhân. Bạn có thể bắt đầu học ngay 4 pha P-L-A-R!",
                "REOPENED" => $"Đã mở lại chặng học (lượt ôn #{attemptNo}) từ Toa bù điểm trên Sơ đồ DAG cá nhân.",
                _ => "Chuyên đề đã có trong lộ trình — hệ thống đã đẩy lên nhóm ưu tiên Toa bù điểm trên Sơ đồ DAG cá nhân!"
            };

        return Result<StartPrescriptionStageResponseDto>.Success(new StartPrescriptionStageResponseDto
        {
            RoadmapId = roadmap.RoadmapId,
            RoadmapNodeId = targetNode.NodeId,
            StageProgressId = activeProgress?.Id,
            SkillId = req.SkillId,
            Action = action,
            SourceType = targetNode.SourceType,
            IsPrescriptionBoost = targetNode.IsPrescriptionBoost,
            ReopenedCount = targetNode.ReopenedCount,
            AttemptNo = attemptNo,
            IsTeacherApproved = roadmap.IsTeacherApproved,
            UnmasteredPrerequisites = unmasteredPrerequisites,
            DomainCode = targetSkill?.DomainCode,
            TargetNodeLocked = targetNodeLocked,
            RecommendedStartNodeId = recommendedStartNodeId,
            Message = msg
        });
    }

    private static List<PrescriptionItemDto> DeserializePrescriptionJson(string? json)
        => PrescriptionItemDto.DeserializeList(json);
}
