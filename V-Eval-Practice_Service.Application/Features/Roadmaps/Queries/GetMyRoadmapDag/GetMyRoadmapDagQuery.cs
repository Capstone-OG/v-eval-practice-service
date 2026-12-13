using System;
using System.Collections.Generic;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;

namespace V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetMyRoadmapDag;

/// <summary>
/// Truy vấn đồ thị DAG phân cấp 2 tầng (Chapter Overview DAG -> Skill Detail DAG)
/// dựa trên toàn bộ cây kỹ năng DB2 (đã cache IMemoryCache) kết hợp tiến độ thực tế DB3.
/// </summary>
public record GetMyRoadmapDagQuery(
    Guid StudentId,
    string? Domain = null,
    string? ChapterKey = null,
    string? Mode = "curriculum" // "curriculum" (toàn bộ khung DAG 2 tầng) | "personal" (chỉ RoadmapNodes cá nhân)
) : IRequest<Result<RoadmapDagResponseDto>>;

public record DagDomainSummaryDto(
    string DomainKey,
    string Label,
    int TotalSkills,
    int CompletedSkills,
    int InProgressSkills,
    int InRoadmapSkills,
    int ChapterCount,
    int CompletionPct
);

public record DagChapterNodeDto(
    string ChapterKey,
    string DomainKey,
    string SubjectName,
    int GradeLevel,
    string ChapterName,
    int TopoOrder,
    int LessonCount,
    int TotalSkills,
    int CompletedSkills,
    int InProgressSkills,
    int InRoadmapSkills,
    int PrioritySkills,
    int AvgMasteryPct,
    string Status, // COMPLETED | IN_PROGRESS | LOCKED | AVAILABLE
    IReadOnlyList<string> PrerequisiteChapterKeys,
    int PrescriptionSkills = 0
);

public record DagSkillNodeDto(
    Guid SkillId,
    Guid? RoadmapNodeId,
    int StepOrder,
    string Name,
    string DomainKey,
    string SubjectName,
    int GradeLevel,
    string ChapterKey,
    string ChapterName,
    string LessonName,
    int TopoLayer,
    double MasteryPlt,
    string Status, // COMPLETED | IN_PROGRESS | LOCKED | AVAILABLE
    bool InRoadmap,
    bool IsPruned,
    string? PriorityRole, // CORE | PREREQ | NEXT | null
    string? CurrentPlarStep,
    int QuestionCount,
    bool HasMaterial,
    IReadOnlyList<Guid> PrerequisiteSkillIds,
    IReadOnlyList<string> PrerequisiteSkillNames,
    IReadOnlyList<Guid> DependentSkillIds,
    string UnlockReason,
    bool IsPrescriptionBoost = false,
    string SourceType = "DIAGNOSTIC",
    int ReopenedCount = 0
);

public record DagEdgeDto(
    Guid SourceSkillId,
    Guid TargetSkillId,
    string EdgeType // EXPLICIT_DB | TOPO_SEQUENCE
);

public record RoadmapDagResponseDto(
    Guid StudentId,
    Guid? RoadmapId,
    string Mode,
    string ActiveDomain,
    string? ActiveChapterKey,
    int TotalCurriculumSkills,
    int TotalPrerequisiteEdges,
    bool IsAcyclic,
    int DetectedCycleCount,
    IReadOnlyList<DagDomainSummaryDto> DomainSummaries,
    IReadOnlyList<DagChapterNodeDto> Chapters,
    IReadOnlyList<DagSkillNodeDto> SkillNodes,
    IReadOnlyList<DagEdgeDto> SkillEdges
);
