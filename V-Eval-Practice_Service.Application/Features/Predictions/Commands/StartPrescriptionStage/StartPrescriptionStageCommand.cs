using System;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Predictions.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Predictions.Commands.StartPrescriptionStage;

public record StartPrescriptionStageCommand(
    Guid EffectiveStudentId,
    StartPrescriptionStageRequestDto Request
) : IRequest<Result<StartPrescriptionStageResponseDto>>;
