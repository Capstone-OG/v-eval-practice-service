using System;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ConfirmCounseling;

public record ConfirmCounselingCommand(
    Guid AlertId,
    Guid EffectiveUserId,
    bool IsParentRole,
    ConfirmCounselingRequestDto Request) : IRequest<Result<ConfirmCounselingResponseDto>>;

