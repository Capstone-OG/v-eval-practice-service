using System;
using System.Collections.Generic;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Commands.MoveMicroGroupMember;

public record MoveMicroGroupMemberCommand(
    Guid ClassId,
    Guid StudentId,
    Guid TargetGroupId
) : IRequest<Result<List<ClassMicroGroupDto>>>;

