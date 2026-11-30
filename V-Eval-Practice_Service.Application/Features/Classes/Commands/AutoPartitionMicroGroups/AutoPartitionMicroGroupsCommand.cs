using System;
using System.Collections.Generic;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Commands.AutoPartitionMicroGroups;

public record AutoPartitionMicroGroupsCommand(
    Guid ClassId,
    int? PreferredGroupSize = 4,
    Guid? RequestingTeacherId = null,
    bool IsTeacherOnly = false,
    string? DomainCode = null,
    Guid? FocusSkillId = null,
    string? FocusSkillName = null,
    List<Guid>? TargetStudentIds = null
) : IRequest<Result<AutoPartitionMicroGroupsResponseDto>>;
