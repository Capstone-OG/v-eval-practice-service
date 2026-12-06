using System;
using System.Collections.Generic;

namespace V_Eval_Practice_Service.Application.Features.Classes.DTOs;

public record AutoPartitionMicroGroupsRequestDto(
    int? PreferredGroupSize = 4,
    string? DomainCode = null,
    Guid? FocusSkillId = null,
    string? FocusSkillName = null,
    List<Guid>? TargetStudentIds = null
);

public record ClassGroupMemberDto(
    Guid GroupMemberId,
    Guid StudentId,
    DateTime JoinedAt,
    string? Name = null,
    double? Mastery = null,
    double? FocusMastery = null
);

public record GroupRemedialScheduleDto(
    string SessionDate,
    int SlotNo = 3,
    string? TimeSlot = null,
    string? StartTime = null,
    string? EndTime = null,
    string? Format = "OFFLINE",
    string? Room = null,
    string? Notes = null,
    DateTime? ScheduledAt = null
);

public record ClassMicroGroupDto(
    Guid GroupId,
    Guid ClassId,
    string GroupName,
    string? FocusArea,
    List<string> CommonWeakSkillIds,
    string? RecommendedWorksheetTitle,
    string? AssignedWorksheetId,
    string? AssignedWorksheetTitle,
    DateTime? WorksheetAssignedAt,
    DateTime CreatedAt,
    int MemberCount,
    List<ClassGroupMemberDto> Members,
    List<string>? CommonWeakSkillNames = null,
    GroupRemedialScheduleDto? RemedialSchedule = null
);

public record AutoPartitionMicroGroupsResponseDto(
    Guid ClassId,
    string ClassName,
    int TotalStudents,
    int TotalGroups,
    List<ClassMicroGroupDto> Groups,
    string Message
);

public record AssignWorksheetRequestDto(
    string? WorksheetId = null,
    string? WorksheetTitle = null,
    int? QuestionCount = 5,
    int? MinBloomLevel = 1,
    int? MaxBloomLevel = 3
);

public record AssignWorksheetResponseDto(
    Guid GroupId,
    string GroupName,
    string AssignedWorksheetId,
    string AssignedWorksheetTitle,
    DateTime WorksheetAssignedAt,
    string Message
);

public record StudentMicroWorksheetDto(
    Guid GroupId,
    Guid ClassId,
    string ClassName,
    string? DomainCode,
    string GroupName,
    string? FocusArea,
    List<string> CommonWeakSkillIds,
    List<string> CommonWeakSkillNames,
    string AssignedWorksheetId,
    string AssignedWorksheetTitle,
    DateTime? WorksheetAssignedAt
);

public record MoveMicroGroupMemberRequestDto(
    Guid StudentId,
    Guid TargetGroupId
);

public record ScheduleMicroGroupRemedialRequestDto(
    string SessionDate,
    int? SlotNo = 3,
    string? TimeSlot = null,
    string? StartTime = null,
    string? EndTime = null,
    string? Format = "OFFLINE",
    string? Room = null,
    string? Notes = null
);

public record ClassMicroRemedialSessionDto(
    Guid GroupId,
    Guid ClassId,
    string ClassName,
    string GroupName,
    string? FocusArea,
    string SessionDate,
    int SlotNo,
    string TimeSlot,
    string StartTime,
    string EndTime,
    string Format,
    string Room,
    string? Notes,
    DateTime? ScheduledAt,
    int StudentCount,
    List<ClassGroupMemberDto> Members,
    Guid? TeacherId = null
);
