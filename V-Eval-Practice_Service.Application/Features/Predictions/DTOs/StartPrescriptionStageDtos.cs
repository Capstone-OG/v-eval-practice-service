using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace V_Eval_Practice_Service.Application.Features.Predictions.DTOs;

public class StartPrescriptionStageRequestDto
{
    [JsonPropertyName("skill_id")]
    public Guid SkillId { get; set; }

    [JsonPropertyName("pattern_id")]
    public string? PatternId { get; set; }

    [JsonPropertyName("student_id")]
    public Guid? StudentId { get; set; }

    /// <summary>
    /// Nếu true, tự động mở khóa thêm các chặng kiến thức nền tiên quyết chưa đạt >= 85% (nếu đã có trong lộ trình).
    /// </summary>
    [JsonPropertyName("unlock_prerequisites")]
    public bool UnlockPrerequisites { get; set; } = true;
}

public class UnmasteredPrerequisiteDto
{
    [JsonPropertyName("skill_id")]
    public Guid SkillId { get; set; }

    [JsonPropertyName("skill_name")]
    public string SkillName { get; set; } = string.Empty;

    [JsonPropertyName("current_mastery")]
    public double CurrentMastery { get; set; }

    [JsonPropertyName("roadmap_node_id")]
    public Guid? RoadmapNodeId { get; set; }

    [JsonPropertyName("unlocked_for_study")]
    public bool UnlockedForStudy { get; set; }
}

public class StartPrescriptionStageResponseDto
{
    [JsonPropertyName("roadmap_id")]
    public Guid RoadmapId { get; set; }

    [JsonPropertyName("roadmap_node_id")]
    public Guid RoadmapNodeId { get; set; }

    [JsonPropertyName("stage_progress_id")]
    public Guid? StageProgressId { get; set; }

    [JsonPropertyName("skill_id")]
    public Guid SkillId { get; set; }

    [JsonPropertyName("action")]
    public string Action { get; set; } = "BOOSTED_EXISTING"; // CREATED_NEW, BOOSTED_EXISTING, REOPENED

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = "PRESCRIPTION";

    [JsonPropertyName("is_prescription_boost")]
    public bool IsPrescriptionBoost { get; set; } = true;

    [JsonPropertyName("reopened_count")]
    public int ReopenedCount { get; set; }

    [JsonPropertyName("attempt_no")]
    public int AttemptNo { get; set; } = 1;

    [JsonPropertyName("is_teacher_approved")]
    public bool IsTeacherApproved { get; set; }

    [JsonPropertyName("unmastered_prerequisites")]
    public List<UnmasteredPrerequisiteDto> UnmasteredPrerequisites { get; set; } = new();

    [JsonPropertyName("domain_code")]
    public string? DomainCode { get; set; }

    [JsonPropertyName("target_node_locked")]
    public bool TargetNodeLocked { get; set; }

    [JsonPropertyName("recommended_start_node_id")]
    public Guid? RecommendedStartNodeId { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}
