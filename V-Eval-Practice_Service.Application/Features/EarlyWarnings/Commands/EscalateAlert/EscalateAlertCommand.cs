using System;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.EscalateAlert;

public record EscalateAlertCommand(
    Guid AlertId,
    Guid EffectiveTeacherId,
    EscalateAlertRequestDto Request) : IRequest<Result<EscalateAlertResponseDto>>;

