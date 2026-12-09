using System;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Commands.ScheduleMicroGroupRemedial;

public record ScheduleMicroGroupRemedialCommand(
    Guid ClassId,
    Guid GroupId,
    ScheduleMicroGroupRemedialRequestDto Request
) : IRequest<Result<GroupRemedialScheduleDto>>;

