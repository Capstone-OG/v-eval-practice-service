using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetMyRoadmapDag;

public class GetMyRoadmapDagQueryHandler : IRequestHandler<GetMyRoadmapDagQuery, Result<RoadmapDagResponseDto>>
{
    private static readonly (string Key, string Label)[] DomainDefinitions =
    {
        ("MATH", "Toán & Tư duy Logic"),
        ("LANG", "Sử dụng Ngôn ngữ"),
        ("NAT_SCI", "Khoa học Tự nhiên"),
        ("SOC_SCI", "Khoa học Xã hội")
    };

    private static readonly Regex ChapterNumRegex = new(@"Chương\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SubjectParenRegex = new(@"\(([^–\-()]+)", RegexOptions.Compiled);

    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILearningRoadmapRepository _roadmapRepository;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly IStageProgressRepository _stageProgressRepository;
    private readonly IClassHeatmapRepository _heatmapRepository;
    private readonly TarjanCycleDetector _tarjanCycleDetector;
    private readonly ILogger<GetMyRoadmapDagQueryHandler> _logger;

    public GetMyRoadmapDagQueryHandler(
        IContentGrpcClient contentGrpcClient,
        ILearningRoadmapRepository roadmapRepository,
        ILearningProfileRepository learningProfileRepository,
        IStageProgressRepository stageProgressRepository,
        IClassHeatmapRepository heatmapRepository,
        TarjanCycleDetector tarjanCycleDetector,
        ILogger<GetMyRoadmapDagQueryHandler> logger)
    {
        _contentGrpcClient = contentGrpcClient;
        _roadmapRepository = roadmapRepository;
        _learningProfileRepository = learningProfileRepository;
        _stageProgressRepository = stageProgressRepository;
        _heatmapRepository = heatmapRepository;
        _tarjanCycleDetector = tarjanCycleDetector;
        _logger = logger;
    }

    public async Task<Result<RoadmapDagResponseDto>> Handle(GetMyRoadmapDagQuery request, CancellationToken ct)
    {
        // 1. Lấy toàn bộ cây kỹ năng từ DB2 Content qua gRPC (đã cache IMemoryCache -> < 5ms)
        var allSkillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
        if (allSkillsTree == null || allSkillsTree.Count == 0)
        {
            return Result<RoadmapDagResponseDto>.Failure(
                Error.NotFound("Dag.SkillsNotFound", "Không tải được khung kỹ năng từ Content Service."));
        }

        // Lọc ra các node kỹ năng/dạng bài thực học (loại trừ node cha thuần tiêu đề Chương/Bài nếu có con trỏ tới)
        var parentIdsWithChildren = new HashSet<Guid>(
            allSkillsTree.Where(s => s.ParentId.HasValue).Select(s => s.ParentId!.Value));
        var leafSkills = allSkillsTree
            .Where(s => !parentIdsWithChildren.Contains(s.SkillId))
            .ToList();
        if (leafSkills.Count == 0)
        {
            leafSkills = allSkillsTree.ToList();
        }

        // 2. Xác minh đồ thị vô chu trình trên toàn bộ khung kỹ năng bằng Tarjan SCC
        var fullAdj = new Dictionary<Guid, List<Guid>>(allSkillsTree.Count);
        int totalExplicitEdges = 0;
        foreach (var sk in allSkillsTree)
        {
            var prereqs = sk.PrerequisiteIds?.Distinct().Where(pid => pid != sk.SkillId).ToList() ?? new List<Guid>();
            fullAdj[sk.SkillId] = prereqs;
            totalExplicitEdges += prereqs.Count;
        }
        var cycles = _tarjanCycleDetector.DetectCycles(fullAdj);

        // 3. Nạp dữ liệu học tập thực tế của học sinh từ DB3 (Roadmap, LearningProfiles, StageProgress)
        var roadmap = await _roadmapRepository.GetLatestByStudentIdAsync(request.StudentId, ct);
        var profiles = await _learningProfileRepository.GetByStudentIdAsync(request.StudentId, ct);
        var profileBySkill = profiles
            .GroupBy(p => p.SkillId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First());

        var heatmaps = await _heatmapRepository.GetHeatmapsByStudentIdAsync(request.StudentId, ct);
        var heatmapBySkill = heatmaps
            .GroupBy(h => h.SkillId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

        var roadmapNodesBySkill = new Dictionary<Guid, RoadmapNode>();
        var stageProgressByNodeId = new Dictionary<Guid, StageProgress>();
        Guid? activeRoadmapNodeId = null;

        if (roadmap?.Nodes != null && roadmap.Nodes.Count > 0)
        {
            var nodeIds = roadmap.Nodes.Select(n => n.NodeId).ToList();
            var stageList = await _stageProgressRepository.GetByStudentAndNodeIdsAsync(request.StudentId, nodeIds, ct);
            stageProgressByNodeId = stageList
                .GroupBy(p => p.RoadmapNodeId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

            foreach (var rn in roadmap.Nodes.OrderBy(n => n.StepOrder))
            {
                if (!roadmapNodesBySkill.ContainsKey(rn.SkillId))
                {
                    roadmapNodesBySkill[rn.SkillId] = rn;
                }
            }

            var firstUnfinished = roadmap.Nodes
                .Where(n => !n.IsPruned && n.Status != "COMPLETED" && n.Status != "SKIPPED_PRUNED")
                .OrderBy(n => n.StepOrder)
                .FirstOrDefault();
            activeRoadmapNodeId = firstUnfinished?.NodeId;
        }

        // 4. Chuẩn hóa metadata (Domain, Subject, Grade, ChapterKey, Mastery, Status) cho toàn bộ leafSkills
        var skillLookup = allSkillsTree.ToDictionary(s => s.SkillId);
        var enrichedAll = new List<EnrichedSkill>(leafSkills.Count);

        foreach (var sk in leafSkills)
        {
            string domainKey = ClassifyDomain(sk);
            string chapterName = ResolveChapterName(sk, skillLookup);
            string subjectName = ResolveSubjectName(sk, chapterName, domainKey);
            int gradeLevel = InferGrade(chapterName, sk.LessonName ?? string.Empty, sk.Name ?? string.Empty);
            string chapterKey = $"{domainKey}::{subjectName}::{gradeLevel}::{chapterName}";

            roadmapNodesBySkill.TryGetValue(sk.SkillId, out var rn);
            StageProgress? sp = (rn != null && stageProgressByNodeId.TryGetValue(rn.NodeId, out var foundSp)) ? foundSp : null;
            profileBySkill.TryGetValue(sk.SkillId, out var lp);
            heatmapBySkill.TryGetValue(sk.SkillId, out var hm);

            double mastery = Math.Max(
                Math.Max(lp?.MasteryScore ?? 0.0, sp?.BktMasteryPlt ?? 0.0),
                hm?.PltValue ?? 0.0);

            bool inRoadmap = rn != null;
            bool isPruned = rn?.IsPruned ?? false;
            bool passedReflect = sp != null && (
                string.Equals(sp.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sp.CurrentStep, "COMPLETED", StringComparison.OrdinalIgnoreCase));
            string status;

            // Chuẩn ĐÃ ĐẠT (COMPLETED): chỉ khi đạt ngưỡng >= 85% HOẶC đã hoàn thành pha Tổng kết (Reflect)
            // (không đánh dấu ĐÃ ĐẠT cho các node bị prune sớm ở mức 70%–84% khi chưa qua Reflect)
            if (mastery >= 0.85 || passedReflect)
            {
                status = "COMPLETED";
            }
            else if (rn != null && (
                rn.NodeId == activeRoadmapNodeId ||
                rn.IsPruned ||
                string.Equals(rn.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rn.Status, "IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rn.Status, "UNLOCKED", StringComparison.OrdinalIgnoreCase) ||
                IsActivePlarStep(sp?.CurrentStep)))
            {
                status = "IN_PROGRESS";
            }
            else if (rn != null)
            {
                status = "LOCKED";
            }
            else
            {
                status = "AVAILABLE";
            }

            enrichedAll.Add(new EnrichedSkill(
                Skill: sk,
                DomainKey: domainKey,
                SubjectName: subjectName,
                GradeLevel: gradeLevel,
                ChapterKey: chapterKey,
                ChapterName: chapterName,
                LessonName: sk.LessonName ?? string.Empty,
                RoadmapNode: rn,
                StageProgress: sp,
                MasteryPlt: Math.Clamp(mastery, 0.0, 1.0),
                Status: status,
                InRoadmap: inRoadmap,
                IsPruned: isPruned
            ));
        }

        // 4a. Chuẩn hóa trạng thái KHÓA tuần tự chuẩn DAG (>= 85%):
        // Nếu 1 nút chưa COMPLETED có bất kỳ tiên quyết trực tiếp nào cùng miền chưa đạt >= 85% (và chưa COMPLETED) -> ép trạng thái LOCKED
        var enrichedById = enrichedAll.ToDictionary(x => x.Skill.SkillId);
        for (int i = 0; i < enrichedAll.Count; i++)
        {
            var cur = enrichedAll[i];
            if (cur.Status == "COMPLETED" || cur.Skill.PrerequisiteIds == null || cur.Skill.PrerequisiteIds.Count == 0)
                continue;

            bool hasUnmasteredPrereq = cur.Skill.PrerequisiteIds.Any(pid =>
                pid != cur.Skill.SkillId &&
                enrichedById.TryGetValue(pid, out var p) &&
                p.DomainKey == cur.DomainKey &&
                p.Status != "COMPLETED" &&
                p.MasteryPlt < 0.85);

            if (hasUnmasteredPrereq && cur.Status != "LOCKED")
            {
                var lockedItem = cur with { Status = "LOCKED" };
                enrichedAll[i] = lockedItem;
                enrichedById[cur.Skill.SkillId] = lockedItem;
            }
        }

        // 4b. Mở rộng lân cận ±1: Ưu tiên cạnh tiên quyết thật (PrerequisiteIds / reverseExplicitAdj);
        // nếu kỹ năng chưa có cạnh trong SkillPrerequisites (DB hiện mới có 9 cạnh/974 kỹ năng), chỉ fallback trong CÙNG CHƯƠNG SGK (ChapterKey) theo thứ tự bài học (không nối bừa chéo chương/môn).
        var priorityRoleBySkill = new Dictionary<Guid, string>();
        var expandedNeighborEdges = new List<(Guid SrcId, Guid TgtId)>();
        var reverseExplicitAdj = new Dictionary<Guid, List<Guid>>();
        foreach (var item in enrichedAll)
        {
            if (item.Skill.PrerequisiteIds == null) continue;
            foreach (var pid in item.Skill.PrerequisiteIds)
            {
                if (!reverseExplicitAdj.TryGetValue(pid, out var list))
                {
                    list = new List<Guid>();
                    reverseExplicitAdj[pid] = list;
                }
                list.Add(item.Skill.SkillId);
            }
        }

        var chapterSkillTracks = enrichedAll
            .GroupBy(x => x.ChapterKey)
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderBy(x => ExtractChapterNumber(x.LessonName))
                    .ThenBy(x => x.LessonName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList());

        // Chỉ những kỹ năng CHƯA hoàn thành / còn yếu (< 85%) trong lộ trình (hoặc được gắn Toa bù điểm / Chặng bổ sung) mới là "Ưu tiên" (CORE)
        var corePrioritySkills = enrichedAll
            .Where(x => x.InRoadmap && !x.IsPruned && x.Status != "COMPLETED" && (
                x.MasteryPlt < 0.85 ||
                (x.RoadmapNode?.IsPrescriptionBoost ?? false) ||
                string.Equals(x.RoadmapNode?.SourceType, "PRESCRIPTION", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x.RoadmapNode?.SourceType, "REMEDIAL", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => (x.RoadmapNode?.IsPrescriptionBoost ?? false)
                || string.Equals(x.RoadmapNode?.SourceType, "PRESCRIPTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(x.RoadmapNode?.SourceType, "REMEDIAL", StringComparison.OrdinalIgnoreCase))
            .ThenBy(x => x.RoadmapNode!.StepOrder)
            .Take(40)
            .ToList();

        foreach (var core in corePrioritySkills)
        {
            priorityRoleBySkill[core.Skill.SkillId] = "CORE";
            bool isPrescriptionCore = (core.RoadmapNode?.IsPrescriptionBoost ?? false)
                || string.Equals(core.RoadmapNode?.SourceType, "PRESCRIPTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(core.RoadmapNode?.SourceType, "REMEDIAL", StringComparison.OrdinalIgnoreCase);

            // Giữ kết nối từ các tiên quyết ĐÃ HOÀN THÀNH sang chặng ưu tiên để node đã học không bị đứt mạch trên DAG cá nhân
            if (core.Skill.PrerequisiteIds != null)
            {
                foreach (var donePid in core.Skill.PrerequisiteIds)
                {
                    if (donePid != core.Skill.SkillId &&
                        enrichedById.TryGetValue(donePid, out var donePre) &&
                        donePre.DomainKey == core.DomainKey &&
                        donePre.Status == "COMPLETED")
                    {
                        expandedNeighborEdges.Add((donePid, core.Skill.SkillId));
                    }
                }
            }

            // 1 node nền tảng TRƯỚC: ưu tiên cạnh thật; chặng Toa bù điểm / Bổ sung hỗ trợ fallback ±1 trong cùng Chương SGK
            Guid? preId = core.Skill.PrerequisiteIds?
                .FirstOrDefault(pid =>
                    enrichedById.TryGetValue(pid, out var p) &&
                    p.DomainKey == core.DomainKey &&
                    p.Skill.SkillId != core.Skill.SkillId &&
                    p.Status != "COMPLETED" &&
                    p.MasteryPlt < 0.85);
            if (isPrescriptionCore && (!preId.HasValue || preId.Value == Guid.Empty) && chapterSkillTracks.TryGetValue(core.ChapterKey, out var chTrackPre))
            {
                int idx = chTrackPre.FindIndex(x => x.Skill.SkillId == core.Skill.SkillId);
                if (idx > 0 && chTrackPre[idx - 1].Status == "COMPLETED")
                {
                    expandedNeighborEdges.Add((chTrackPre[idx - 1].Skill.SkillId, core.Skill.SkillId));
                }
                for (int j = idx - 1; j >= 0; j--)
                {
                    var cand = chTrackPre[j];
                    if (cand.Status != "COMPLETED" && cand.MasteryPlt < 0.85)
                    {
                        preId = cand.Skill.SkillId;
                        break;
                    }
                }
            }
            if (preId.HasValue && preId.Value != Guid.Empty && preId.Value != core.Skill.SkillId)
            {
                if (!priorityRoleBySkill.ContainsKey(preId.Value))
                {
                    priorityRoleBySkill[preId.Value] = "PREREQ";
                }
                expandedNeighborEdges.Add((preId.Value, core.Skill.SkillId));
            }

            // 1 node kế tiếp SAU: ưu tiên cạnh thật; CHỈ riêng chặng Toa bù điểm mới fallback ±1 trong cùng Chương SGK
            Guid? nextId = reverseExplicitAdj.TryGetValue(core.Skill.SkillId, out var kids)
                ? kids.FirstOrDefault(nid =>
                    enrichedById.TryGetValue(nid, out var n) &&
                    n.DomainKey == core.DomainKey &&
                    n.Skill.SkillId != core.Skill.SkillId &&
                    n.Status != "COMPLETED" &&
                    n.MasteryPlt < 0.85)
                : Guid.Empty;
            if (isPrescriptionCore && (!nextId.HasValue || nextId.Value == Guid.Empty) && chapterSkillTracks.TryGetValue(core.ChapterKey, out var chTrackNext))
            {
                int idx = chTrackNext.FindIndex(x => x.Skill.SkillId == core.Skill.SkillId);
                for (int j = idx + 1; j < chTrackNext.Count; j++)
                {
                    var cand = chTrackNext[j];
                    if (cand.Status != "COMPLETED" && cand.MasteryPlt < 0.85)
                    {
                        nextId = cand.Skill.SkillId;
                        break;
                    }
                }
            }
            if (nextId.HasValue && nextId.Value != Guid.Empty && nextId.Value != core.Skill.SkillId)
            {
                if (!priorityRoleBySkill.ContainsKey(nextId.Value))
                {
                    priorityRoleBySkill[nextId.Value] = "NEXT";
                }
                expandedNeighborEdges.Add((core.Skill.SkillId, nextId.Value));
            }
        }

        // 4c. Mở bước nâng cao kế tiếp cho TẤT CẢ các node ĐÃ HOÀN THÀNH (COMPLETED - cả trong lộ trình lẫn kỹ năng nền tảng đã học xong):
        // Chỉ nối theo cạnh thật đi ra (reverseExplicitAdj) khi mọi tiên quyết đã đạt >= 85% / COMPLETED
        var completedPersonalSkills = enrichedAll
            .Where(x => x.Status == "COMPLETED")
            .ToList();

        foreach (var comp in completedPersonalSkills)
        {
            if (!reverseExplicitAdj.TryGetValue(comp.Skill.SkillId, out var outgoingIds))
                continue;

            Guid nextUnlockedFromCompleted = outgoingIds.FirstOrDefault(nid =>
            {
                if (!enrichedById.TryGetValue(nid, out var child)) return false;
                if (child.DomainKey != comp.DomainKey || child.Status == "COMPLETED" || child.MasteryPlt >= 0.85) return false;
                bool allPrereqsMet = (child.Skill.PrerequisiteIds == null || child.Skill.PrerequisiteIds.Count == 0) ||
                    child.Skill.PrerequisiteIds.All(pid =>
                        !enrichedById.TryGetValue(pid, out var p) ||
                        p.DomainKey != child.DomainKey ||
                        p.Status == "COMPLETED" ||
                        p.MasteryPlt >= 0.85);
                return allPrereqsMet;
            });

            if (nextUnlockedFromCompleted != Guid.Empty)
            {
                if (!priorityRoleBySkill.ContainsKey(nextUnlockedFromCompleted))
                {
                    priorityRoleBySkill[nextUnlockedFromCompleted] = "NEXT";
                }
                expandedNeighborEdges.Add((comp.Skill.SkillId, nextUnlockedFromCompleted));
            }
        }

        // Quy chuẩn tập node Cá nhân: LUÔN GIỮ toàn bộ bài đã hoàn thành (Status == COMPLETED, kể cả bài nền tảng ngoài RoadmapNodes),
        // cộng với các chặng đang kích hoạt trên lộ trình (!IsPruned) và các node lân cận ưu tiên (PREREQ / CORE / NEXT).
        bool IsPersonalDagSkill(EnrichedSkill x) =>
            x.Status == "COMPLETED"
            || (x.InRoadmap && !x.IsPruned && !string.Equals(x.RoadmapNode?.Status, "SKIPPED_PRUNED", StringComparison.OrdinalIgnoreCase))
            || priorityRoleBySkill.ContainsKey(x.Skill.SkillId);

        // 5. Thống kê tổng hợp 4 khối môn (luôn trả về để render 4 tab khối môn + tổng số ~1.410 node)
        var byDomain = enrichedAll.GroupBy(x => x.DomainKey).ToDictionary(g => g.Key, g => g.ToList());
        var domainSummaries = new List<DagDomainSummaryDto>(DomainDefinitions.Length);

        foreach (var (dKey, dLabel) in DomainDefinitions)
        {
            var list = byDomain.TryGetValue(dKey, out var found) ? found : new List<EnrichedSkill>();
            int completed = list.Count(x => x.Status == "COMPLETED");
            int inProg = list.Count(x => x.Status == "IN_PROGRESS");
            int inRm = list.Count(IsPersonalDagSkill);
            int chCount = list.Select(x => x.ChapterKey).Distinct().Count();
            int pct = list.Count > 0 ? (int)Math.Round(completed * 100.0 / list.Count) : 0;

            domainSummaries.Add(new DagDomainSummaryDto(
                DomainKey: dKey,
                Label: dLabel,
                TotalSkills: list.Count,
                CompletedSkills: completed,
                InProgressSkills: inProg,
                InRoadmapSkills: inRm,
                ChapterCount: chCount,
                CompletionPct: pct
            ));
        }

        // Xác định ActiveDomain (mặc định luôn mở Toán & Tư duy Logic nếu không truyền domain)
        string activeDomain = NormalizeDomainKey(request.Domain);
        if (string.IsNullOrEmpty(activeDomain))
        {
            activeDomain = "MATH";
        }

        string mode = string.Equals(request.Mode, "personal", StringComparison.OrdinalIgnoreCase)
            ? "personal"
            : "curriculum";

        var domainSkills = byDomain.TryGetValue(activeDomain, out var dList) ? dList : new List<EnrichedSkill>();

        // 6. Tầng 1: Dựng Chapter Overview DAG cho ActiveDomain (nhẹ, chỉ ~10–30 node Chương -> 60 FPS!)
        var chapterGroups = domainSkills
            .GroupBy(x => x.ChapterKey)
            .Select(g =>
            {
                var first = g.First();
                return new
                {
                    ChapterKey = g.Key,
                    first.DomainKey,
                    first.SubjectName,
                    first.GradeLevel,
                    first.ChapterName,
                    ChapterNum = ExtractChapterNumber(first.ChapterName),
                    Items = g.ToList()
                };
            })
            .OrderBy(c => c.SubjectName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.GradeLevel == 0 ? 99 : c.GradeLevel)
            .ThenBy(c => c.ChapterNum)
            .ThenBy(c => c.ChapterName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var skillToChapterKey = domainSkills.ToDictionary(x => x.Skill.SkillId, x => x.ChapterKey);
        var chapterNodes = new List<DagChapterNodeDto>(chapterGroups.Count);
        var prevChapterByTrack = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < chapterGroups.Count; i++)
        {
            var ch = chapterGroups[i];
            int total = ch.Items.Count;
            int comp = ch.Items.Count(x => x.Status == "COMPLETED");
            int prog = ch.Items.Count(x => x.Status == "IN_PROGRESS");
            int inRm = ch.Items.Count(x => x.InRoadmap);
            int priorityCnt = ch.Items.Count(x => priorityRoleBySkill.ContainsKey(x.Skill.SkillId));
            int prescriptionCnt = ch.Items.Count(x =>
                (x.RoadmapNode?.IsPrescriptionBoost ?? false)
                || string.Equals(x.RoadmapNode?.SourceType, "PRESCRIPTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(x.RoadmapNode?.SourceType, "REMEDIAL", StringComparison.OrdinalIgnoreCase));
            int avgM = total > 0 ? (int)Math.Round(ch.Items.Average(x => x.MasteryPlt) * 100.0) : 0;
            int lessonCount = ch.Items
                .Select(x => string.IsNullOrWhiteSpace(x.LessonName) ? x.ChapterName : x.LessonName.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            // Chia nhánh song song theo (Môn học + Khối lớp) để tránh chuỗi 18+ chương kéo dài 1 hàng ngang!
            string trackKey = $"{ch.SubjectName}::{ch.GradeLevel}";

            // Thu thập các chương tiên quyết từ cạnh SkillPrerequisites thật; nếu chưa có cạnh liên chương thì nối tuần tự cùng nhánh (Môn + Khối lớp)
            var prereqChapters = new HashSet<string>();
            foreach (var item in ch.Items)
            {
                if (item.Skill.PrerequisiteIds == null) continue;
                foreach (var pid in item.Skill.PrerequisiteIds)
                {
                    if (skillToChapterKey.TryGetValue(pid, out var pChKey) && pChKey != ch.ChapterKey)
                    {
                        prereqChapters.Add(pChKey);
                    }
                }
            }
            if (prereqChapters.Count == 0 && prevChapterByTrack.TryGetValue(trackKey, out var prevCh))
            {
                prereqChapters.Add(prevCh);
            }
            prevChapterByTrack[trackKey] = ch.ChapterKey;

            // Nguyên lý Kahn trên DAG:
            // - Chương đã hoàn thành hết -> COMPLETED
            // - Chương gốc đầu tiên của mỗi nhánh (Môn + Khối lớp, in-degree = 0) HOẶC đã có kỹ năng đang mở/hoàn thành -> tự động MỞ KHÓA (IN_PROGRESS)
            // - Chương phía sau -> tự động MỞ KHÓA khi toàn bộ chương tiên quyết đã COMPLETED; ngược lại -> LOCKED
            var completedChapterKeys = chapterNodes.Where(x => x.Status == "COMPLETED").Select(x => x.ChapterKey).ToHashSet();
            bool allPrereqChaptersDone = prereqChapters.Count == 0 || prereqChapters.All(pk => completedChapterKeys.Contains(pk));
            string chStatus = comp == total && total > 0
                ? "COMPLETED"
                : (prog > 0 || comp > 0 || allPrereqChaptersDone)
                    ? "IN_PROGRESS"
                    : "LOCKED";

            chapterNodes.Add(new DagChapterNodeDto(
                ChapterKey: ch.ChapterKey,
                DomainKey: ch.DomainKey,
                SubjectName: ch.SubjectName,
                GradeLevel: ch.GradeLevel,
                ChapterName: ch.ChapterName,
                TopoOrder: i + 1,
                LessonCount: lessonCount,
                TotalSkills: total,
                CompletedSkills: comp,
                InProgressSkills: prog,
                InRoadmapSkills: inRm,
                PrioritySkills: priorityCnt,
                AvgMasteryPct: avgM,
                Status: prescriptionCnt > 0 && chStatus == "LOCKED" ? "IN_PROGRESS" : chStatus,
                PrerequisiteChapterKeys: prereqChapters.ToList(),
                PrescriptionSkills: prescriptionCnt
            ));
        }

        // 7. Tầng 2: Xây Skill-level DAG (theo chapterKey yêu cầu HOẶC toàn bộ chặng cá nhân nếu mode == "personal")
        List<EnrichedSkill> targetSkills;
        string? activeChapterKey = request.ChapterKey;
        bool isChapterUnlocked = true;

        if (mode == "personal")
        {
            // Chế độ Cá nhân: LUÔN giữ toàn bộ bài học sinh đã hoàn thành + các chặng lộ trình đang mở + node lân cận ưu tiên!
            targetSkills = domainSkills
                .Where(IsPersonalDagSkill)
                .OrderBy(x => x.SubjectName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.RoadmapNode?.StepOrder ?? int.MaxValue)
                .ThenBy(x => x.GradeLevel == 0 ? 99 : x.GradeLevel)
                .ThenBy(x => ExtractChapterNumber(x.ChapterName))
                .ThenBy(x => x.LessonName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            activeChapterKey = null;
        }
        else if (!string.IsNullOrWhiteSpace(activeChapterKey))
        {
            var matchedCh = chapterNodes.FirstOrDefault(c => string.Equals(c.ChapterKey, activeChapterKey, StringComparison.Ordinal));
            isChapterUnlocked = matchedCh == null || matchedCh.Status != "LOCKED";
            targetSkills = domainSkills
                .Where(x => string.Equals(x.ChapterKey, activeChapterKey, StringComparison.Ordinal))
                .OrderBy(x => x.RoadmapNode?.StepOrder ?? int.MaxValue)
                .ThenBy(x => x.LessonName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        else
        {
            // Ở chế độ Chapter Overview (chưa chọn chương cụ thể): không gửi hàng trăm skill gây nặng payload
            targetSkills = new List<EnrichedSkill>();
        }

        var (skillNodes, skillEdges) = BuildSkillSubgraph(targetSkills, priorityRoleBySkill, expandedNeighborEdges, isChapterUnlocked);

        _logger.LogInformation(
            "[DAG] Student {StudentId} | Mode={Mode} | Domain={Domain} | TotalSkills={Total} | Chapters={ChCnt} | SkillNodes={SnCnt} | Acyclic={Acyclic}",
            request.StudentId, mode, activeDomain, enrichedAll.Count, chapterNodes.Count, skillNodes.Count, cycles.Count == 0);

        return Result<RoadmapDagResponseDto>.Success(new RoadmapDagResponseDto(
            StudentId: request.StudentId,
            RoadmapId: roadmap?.RoadmapId,
            Mode: mode,
            ActiveDomain: activeDomain,
            ActiveChapterKey: activeChapterKey,
            TotalCurriculumSkills: enrichedAll.Count,
            TotalPrerequisiteEdges: totalExplicitEdges,
            IsAcyclic: cycles.Count == 0,
            DetectedCycleCount: cycles.Count,
            DomainSummaries: domainSummaries,
            Chapters: chapterNodes,
            SkillNodes: skillNodes,
            SkillEdges: skillEdges
        ));
    }

    private static (List<DagSkillNodeDto> Nodes, List<DagEdgeDto> Edges) BuildSkillSubgraph(
        List<EnrichedSkill> items,
        Dictionary<Guid, string> priorityRoleBySkill,
        List<(Guid SrcId, Guid TgtId)> expandedNeighborEdges,
        bool isChapterUnlocked = true)
    {
        if (items.Count == 0)
        {
            return (new List<DagSkillNodeDto>(), new List<DagEdgeDto>());
        }

        var idSet = new HashSet<Guid>(items.Select(x => x.Skill.SkillId));
        var byId = items.ToDictionary(x => x.Skill.SkillId);
        var parents = items.ToDictionary(x => x.Skill.SkillId, _ => new List<Guid>());
        var children = items.ToDictionary(x => x.Skill.SkillId, _ => new List<Guid>());
        var edgeSet = new HashSet<(Guid, Guid)>();
        var edges = new List<DagEdgeDto>();

        // Kiểm tra DFS khả năng đi từ start tới target trên đồ thị hiện tại -> chặn TUYỆT ĐỐI mọi chu trình độ dài >= 2
        bool CanReach(Guid start, Guid target)
        {
            var stack = new Stack<Guid>();
            var seen = new HashSet<Guid>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var u = stack.Pop();
                if (u == target) return true;
                if (!seen.Add(u)) continue;
                foreach (var v in children[u])
                {
                    if (!seen.Contains(v)) stack.Push(v);
                }
            }
            return false;
        }

        void AddEdge(Guid src, Guid tgt, string edgeType)
        {
            if (src == tgt || !idSet.Contains(src) || !idSet.Contains(tgt)) return;
            if (edgeSet.Contains((src, tgt))) return;
            if (CanReach(tgt, src)) return; // Bảo đảm toán học 100% vô chu trình (chặn cả vòng 2, 3, ..., N đỉnh)
            edgeSet.Add((src, tgt));
            parents[tgt].Add(src);
            children[src].Add(tgt);
            edges.Add(new DagEdgeDto(src, tgt, edgeType));
        }

        // 1. Cạnh tiên quyết thật từ DB2 SkillPrerequisites
        foreach (var item in items)
        {
            if (item.Skill.PrerequisiteIds == null) continue;
            foreach (var pid in item.Skill.PrerequisiteIds)
            {
                AddEdge(pid, item.Skill.SkillId, "EXPLICIT_DB");
            }
        }

        // 1b. Cạnh lân cận ±1 (Tiên quyết trước -> Node lõi -> Kế tiếp sau) trong nhánh mở rộng
        foreach (var (srcId, tgtId) in expandedNeighborEdges)
        {
            AddEdge(srcId, tgtId, "NEIGHBOR_EXPANSION");
        }

        // 2. Nối tuần tự theo bài học đối với các node rời rạc chưa có cạnh (giữ đúng chiều PREREQ -> CORE -> NEXT, không đảo chiều gây vòng)
        int RoleRank(Guid id) => priorityRoleBySkill.TryGetValue(id, out var r)
            ? (r == "PREREQ" ? 0 : r == "CORE" ? 1 : 2)
            : 1;

        var byLesson = items
            .GroupBy(x => string.IsNullOrWhiteSpace(x.LessonName) ? x.ChapterKey : x.LessonName)
            .ToList();

        foreach (var grp in byLesson)
        {
            var ordered = grp
                .OrderBy(x => RoleRank(x.Skill.SkillId))
                .ThenBy(x => x.Skill.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            for (int i = 1; i < ordered.Count; i++)
            {
                var currId = ordered[i].Skill.SkillId;
                var prevId = ordered[i - 1].Skill.SkillId;
                if (parents[currId].Count == 0 && children[currId].Count == 0)
                {
                    AddEdge(prevId, currId, "TOPO_SEQUENCE");
                }
            }
        }

        // Tính tầng Topological (Longest path from roots)
        var layerOf = new Dictionary<Guid, int>();
        var visiting = new HashSet<Guid>();
        int GetLayer(Guid id)
        {
            if (layerOf.TryGetValue(id, out var cached)) return cached;
            if (!visiting.Add(id)) return 1;
            int layer = 1;
            foreach (var p in parents[id])
            {
                layer = Math.Max(layer, GetLayer(p) + 1);
            }
            visiting.Remove(id);
            layerOf[id] = layer;
            return layer;
        }
        foreach (var item in items) GetLayer(item.Skill.SkillId);

        var nodeDtos = new List<DagSkillNodeDto>(items.Count);
        foreach (var item in items)
        {
            var sid = item.Skill.SkillId;
            var pIds = parents[sid];
            var cIds = children[sid];

            // Áp dụng quy tắc Kahn in-degree = 0 & khóa tuần tự chuẩn DAG (>= 85%):
            // Trong chương đã mở khóa: chỉ MỞ KHÓA (IN_PROGRESS) khi KHÔNG có tiên quyết bên trái (pIds.Count == 0)
            // HOẶC toàn bộ nút tiên quyết bên trái đều đã COMPLETED / >= 85%; ngược lại bắt buộc LOCKED!
            bool allParentsDone = pIds.Count == 0 || pIds.All(pid => byId.TryGetValue(pid, out var p) && (p.Status == "COMPLETED" || p.MasteryPlt >= 0.85));
            string effectiveStatus = item.Status;
            if (effectiveStatus != "COMPLETED")
            {
                if (isChapterUnlocked && allParentsDone)
                {
                    effectiveStatus = "IN_PROGRESS";
                }
                else
                {
                    effectiveStatus = "LOCKED";
                }
            }

            string reason;

            if (effectiveStatus == "COMPLETED")
            {
                reason = $"Đạt {Math.Round(item.MasteryPlt * 100)}%";
            }
            else if (effectiveStatus == "IN_PROGRESS")
            {
                reason = "Đã mở khóa";
            }
            else if (!isChapterUnlocked)
            {
                reason = "Cần hoàn thành chương trước";
            }
            else if (pIds.Count > 0)
            {
                var unfinishedNames = pIds
                    .Where(pid => byId.TryGetValue(pid, out var p) && p.Status != "COMPLETED")
                    .Select(pid => byId[pid].Skill.Name)
                    .Take(2)
                    .ToList();
                reason = unfinishedNames.Count > 0
                    ? $"Cần đạt ≥85%: {string.Join(", ", unfinishedNames)}"
                    : "Chờ mở theo thứ tự lộ trình";
            }
            else
            {
                reason = "Đang khóa theo thứ tự lộ trình";
            }

            var prereqNames = pIds
                .Where(pid => byId.ContainsKey(pid))
                .Select(pid => byId[pid].Skill.Name)
                .ToList();

            nodeDtos.Add(new DagSkillNodeDto(
                SkillId: sid,
                RoadmapNodeId: item.RoadmapNode?.NodeId,
                StepOrder: item.RoadmapNode?.StepOrder ?? 0,
                Name: item.Skill.Name,
                DomainKey: item.DomainKey,
                SubjectName: item.SubjectName,
                GradeLevel: item.GradeLevel,
                ChapterKey: item.ChapterKey,
                ChapterName: item.ChapterName,
                LessonName: item.LessonName,
                TopoLayer: layerOf[sid],
                MasteryPlt: Math.Round(item.MasteryPlt, 4),
                Status: effectiveStatus,
                InRoadmap: item.InRoadmap,
                IsPruned: item.IsPruned,
                PriorityRole: priorityRoleBySkill.TryGetValue(sid, out var pRole) ? pRole : null,
                CurrentPlarStep: item.StageProgress?.CurrentStep,
                QuestionCount: item.Skill.QuestionCount,
                HasMaterial: item.Skill.MaterialId.HasValue || !string.IsNullOrWhiteSpace(item.Skill.VideoUrl),
                PrerequisiteSkillIds: pIds,
                PrerequisiteSkillNames: prereqNames,
                DependentSkillIds: cIds,
                UnlockReason: reason,
                IsPrescriptionBoost: item.RoadmapNode?.IsPrescriptionBoost ?? false,
                SourceType: item.RoadmapNode?.SourceType ?? "DIAGNOSTIC",
                ReopenedCount: item.RoadmapNode?.ReopenedCount ?? 0
            ));
        }

        return (nodeDtos, edges);
    }

    private static string NormalizeDomainKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var up = raw.Trim().ToUpperInvariant();
        if (up is "MATH" or "DOM_MATH") return "MATH";
        if (up is "LANG" or "DOM_LANG") return "LANG";
        if (up is "NAT_SCI" or "DOM_NAT_SCI") return "NAT_SCI";
        if (up is "SOC_SCI" or "DOM_SOC_SCI") return "SOC_SCI";
        return string.Empty;
    }

    private static string ClassifyDomain(SkillTreeNodeDto sk)
    {
        // 1. Ưu tiên tuyệt đối DomainCode chuẩn từ DB2 (tránh nhầm Ngữ văn có chữ "văn hóa/xã hội" sang KHXH)
        var code = (sk.DomainCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code is "DOM_SOC_SCI" or "SOC_SCI") return "SOC_SCI";
        if (code is "DOM_NAT_SCI" or "NAT_SCI") return "NAT_SCI";
        if (code is "DOM_LANG" or "LANG") return "LANG";
        if (code is "DOM_MATH" or "MATH") return "MATH";

        // 2. Tiếp theo ưu tiên SubjectName / DomainName
        var subjAndDom = $"{sk.DomainName} {sk.SubjectName}".ToLowerInvariant();
        if (subjAndDom.Contains("ngôn ngữ") || subjAndDom.Contains("tiếng việt") || subjAndDom.Contains("ngữ văn") || subjAndDom.Contains("tiếng anh") || subjAndDom.Contains("english"))
            return "LANG";
        if (subjAndDom.Contains("toán") || subjAndDom.Contains("logic") || subjAndDom.Contains("phân tích số liệu"))
            return "MATH";
        if (subjAndDom.Contains("tự nhiên") || subjAndDom.Contains("vật lý") || subjAndDom.Contains("vật lí") || subjAndDom.Contains("hóa học") || subjAndDom.Contains("hoá học") || subjAndDom.Contains("sinh học"))
            return "NAT_SCI";
        if (subjAndDom.Contains("xã hội") || subjAndDom.Contains("lịch sử") || subjAndDom.Contains("địa lý") || subjAndDom.Contains("địa lí") || subjAndDom.Contains("kinh tế") || subjAndDom.Contains("pháp luật") || subjAndDom.Contains("gdcd"))
            return "SOC_SCI";

        // 3. Fallback cuối cùng mới xét ChapterName / Name
        var raw = $"{sk.ChapterName} {sk.Name}".ToLowerInvariant();
        if (raw.Contains("tiếng anh") || raw.Contains("ngữ văn") || raw.Contains("tiếng việt")) return "LANG";
        if (raw.Contains("vật lý") || raw.Contains("vật lí") || raw.Contains("hóa học") || raw.Contains("sinh học")) return "NAT_SCI";
        if (raw.Contains("lịch sử") || raw.Contains("địa lý") || raw.Contains("địa lí") || raw.Contains("kinh tế") || raw.Contains("pháp luật")) return "SOC_SCI";
        return "MATH";
    }

    private static string ResolveChapterName(SkillTreeNodeDto sk, Dictionary<Guid, SkillTreeNodeDto> lookup)
    {
        if (!string.IsNullOrWhiteSpace(sk.ChapterName)) return sk.ChapterName;
        var cur = sk;
        int guard = 0;
        while (cur.ParentId.HasValue && lookup.TryGetValue(cur.ParentId.Value, out var parent) && guard++ < 5)
        {
            if (parent.Name.StartsWith("Chương", StringComparison.OrdinalIgnoreCase) || !parent.ParentId.HasValue)
                return parent.Name;
            cur = parent;
        }
        return !string.IsNullOrWhiteSpace(sk.DomainName) ? sk.DomainName : "Chuyên đề tổng hợp";
    }

    private static string ResolveSubjectName(SkillTreeNodeDto sk, string chapterName, string domainKey)
    {
        if (!string.IsNullOrWhiteSpace(sk.SubjectName)) return sk.SubjectName;
        var m = SubjectParenRegex.Match(chapterName);
        if (m.Success) return m.Groups[1].Value.Trim();
        return domainKey switch
        {
            "LANG" => "Ngôn ngữ",
            "NAT_SCI" => "Khoa học Tự nhiên",
            "SOC_SCI" => "Khoa học Xã hội",
            _ => "Toán học"
        };
    }

    private static int InferGrade(string chapter, string lesson, string name)
    {
        var t = $"{chapter} {lesson} {name}".ToLowerInvariant();
        if (t.Contains("lớp 10") || t.Contains("khối 10") || t.Contains("- 10)")) return 10;
        if (t.Contains("lớp 11") || t.Contains("khối 11") || t.Contains("- 11)")) return 11;
        if (t.Contains("lớp 12") || t.Contains("khối 12") || t.Contains("- 12)")) return 12;
        return 0;
    }

    private static int ExtractChapterNumber(string chapterName)
    {
        var m = ChapterNumRegex.Match(chapterName ?? string.Empty);
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) ? n : 999;
    }

    private static bool IsActivePlarStep(string? step)
    {
        if (string.IsNullOrWhiteSpace(step)) return false;
        var up = step.Trim().ToUpperInvariant();
        return up is "LEARN" or "APPLY" or "REFLECT" or "REMEDIAL";
    }

    private sealed record EnrichedSkill(
        SkillTreeNodeDto Skill,
        string DomainKey,
        string SubjectName,
        int GradeLevel,
        string ChapterKey,
        string ChapterName,
        string LessonName,
        RoadmapNode? RoadmapNode,
        StageProgress? StageProgress,
        double MasteryPlt,
        string Status,
        bool InRoadmap,
        bool IsPruned
    );
}
