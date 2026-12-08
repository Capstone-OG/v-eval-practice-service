using System;
using System.Collections.Generic;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;

public class SystemAlertDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public string AlertType { get; set; } = string.Empty; // GREEN, YELLOW, RED, UNREALISTIC_GOAL
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public Guid? HandledBy { get; set; }
    public string? ResolutionNotes { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? EscalatedAt { get; set; }
    public Guid? EscalatedBy { get; set; }
    public string? EscalationNotes { get; set; }
    public DateTime? CounselingDate { get; set; }
    public string? CounselingFormat { get; set; }
    public string? CounselingLocation { get; set; }
    public int? ProposedTargetScore { get; set; }
    public string? CounselingStatus { get; set; }
    public DateTime? ParentConfirmedAt { get; set; }
    public string? ParentNotes { get; set; }
}

public class MyAlertsResponseDto
{
    public Guid StudentId { get; set; }
    public int TotalAlerts { get; set; }
    public int UnreadCount { get; set; }
    public int RedAlertsCount { get; set; }
    public int YellowAlertsCount { get; set; }
    public List<SystemAlertDto> Alerts { get; set; } = new();
}

public class MarkAlertAsReadResponseDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class AlertDashboardItemDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string AlertType { get; set; } = string.Empty; // RED, YELLOW, UNREALISTIC_GOAL
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public int? CurrentPredictedScore { get; set; }
    public int? TargetScore { get; set; }
    public int? DeficitScore { get; set; }
    public double? WeeklyStudyHours { get; set; }
    public double? CommittedStudyHours { get; set; }
    public double? StudyCommitmentPct { get; set; }
    public double? AttendanceRate { get; set; }
    public int FlaggedSubmissionsCount { get; set; }
    public int AlertTier { get; set; } = 2;
    public Guid? HandledBy { get; set; }
    public string? ResolutionNotes { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? EscalatedAt { get; set; }
    public Guid? EscalatedBy { get; set; }
    public string? EscalationNotes { get; set; }
    public DateTime? CounselingDate { get; set; }
    public string? CounselingFormat { get; set; }
    public string? CounselingLocation { get; set; }
    public int? ProposedTargetScore { get; set; }
    public string? CounselingStatus { get; set; }
    public DateTime? ParentConfirmedAt { get; set; }
    public string? ParentNotes { get; set; }
}

public class EarlyWarningsDashboardResponseDto
{
    public Guid? ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int TotalAlerts { get; set; }
    public int ActiveAlertsCount { get; set; }
    public int RedAlertsCount { get; set; }
    public int YellowAlertsCount { get; set; }
    public int UnrealisticGoalCount { get; set; }
    public int ResolvedAlertsCount { get; set; }
    public List<AlertDashboardItemDto> Alerts { get; set; } = new();
}

public class ResolveAlertRequestDto
{
    [System.Text.Json.Serialization.JsonPropertyName("mentor_id")]
    public Guid? MentorId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("resolution_notes")]
    public string ResolutionNotes { get; set; } = string.Empty;
}

public class ResolveAlertResponseDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public string AlertType { get; set; } = string.Empty;
    public bool IsResolved { get; set; }
    public Guid? HandledBy { get; set; }
    public string? ResolutionNotes { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class ScheduleCounselingRequestDto
{
    [System.Text.Json.Serialization.JsonPropertyName("mentor_id")]
    public Guid? MentorId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("counseling_date")]
    public DateTime CounselingDate { get; set; } = DateTime.UtcNow.AddDays(2);

    [System.Text.Json.Serialization.JsonPropertyName("counseling_location")]
    public string CounselingLocation { get; set; } = "Phòng Tư Vấn Học Đường - Cơ sở chính";

    [System.Text.Json.Serialization.JsonPropertyName("counseling_format")]
    public string CounselingFormat { get; set; } = "OFFLINE";

    [System.Text.Json.Serialization.JsonPropertyName("proposed_target_score")]
    public int ProposedTargetScore { get; set; } = 850;

    [System.Text.Json.Serialization.JsonPropertyName("mentor_notes")]
    public string MentorNotes { get; set; } = string.Empty;
}

public class ScheduleCounselingResponseDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime CounselingDate { get; set; }
    public string CounselingFormat { get; set; } = "OFFLINE";
    public string CounselingLocation { get; set; } = string.Empty;
    public int ProposedTargetScore { get; set; }
    public string CounselingStatus { get; set; } = "PENDING_PARENT_CONFIRM";
    public Guid MentorId { get; set; }
    public string Status { get; set; } = "PENDING_PARENT_CONFIRM";
    public string Message { get; set; } = string.Empty;
}

public class EscalateAlertRequestDto
{
    [System.Text.Json.Serialization.JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("target_recipient")]
    public string TargetRecipient { get; set; } = "CAMPUS_MANAGER";
}

public class EscalateAlertResponseDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public DateTime EscalatedAt { get; set; }
    public Guid EscalatedBy { get; set; }
    public string EscalationNotes { get; set; } = string.Empty;
    public string Status { get; set; } = "ESCALATED";
    public string Message { get; set; } = string.Empty;
}

public class ConfirmCounselingRequestDto
{
    [System.Text.Json.Serialization.JsonPropertyName("student_id")]
    public Guid? StudentId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("parent_notes")]
    public string? ParentNotes { get; set; }
}

public class ConfirmCounselingResponseDto
{
    public Guid AlertId { get; set; }
    public Guid StudentId { get; set; }
    public string CounselingStatus { get; set; } = "PARENT_CONFIRMED";
    public DateTime ParentConfirmedAt { get; set; }
    public string? ParentNotes { get; set; }
    public string Message { get; set; } = string.Empty;
}




