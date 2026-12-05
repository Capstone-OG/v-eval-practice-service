using System;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.EscalateAlert;

public class EscalateAlertCommandHandler : IRequestHandler<EscalateAlertCommand, Result<EscalateAlertResponseDto>>
{
    private readonly ISystemAlertRepository _alertRepository;

    public EscalateAlertCommandHandler(ISystemAlertRepository alertRepository)
    {
        _alertRepository = alertRepository;
    }

    public async Task<Result<EscalateAlertResponseDto>> Handle(
        EscalateAlertCommand command,
        CancellationToken cancellationToken)
    {
        var alert = await _alertRepository.GetByIdAsync(command.AlertId, cancellationToken);
        if (alert == null)
        {
            return Result<EscalateAlertResponseDto>.Failure(
                Error.NotFound("Alert.NotFound", "Không tìm thấy cảnh báo cần chuyển cấp."));
        }

        if (alert.ResolvedAt != null)
        {
            return Result<EscalateAlertResponseDto>.Failure(
                Error.Validation("Alert.AlreadyResolved", "Cảnh báo này đã được giải quyết xong."));
        }

        var notes = command.Request?.Notes?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(notes))
        {
            return Result<EscalateAlertResponseDto>.Failure(
                Error.Validation("Alert.NotesRequired", "Vui lòng nhập nội dung bàn giao khi chuyển cảnh báo lên Quản lý cơ sở."));
        }

        var teacherId = command.EffectiveTeacherId == Guid.Empty
            ? (alert.HandledBy ?? Guid.NewGuid())
            : command.EffectiveTeacherId;

        alert.EscalatedAt = DateTime.UtcNow;
        alert.EscalatedBy = teacherId;
        alert.EscalationNotes = notes;
        alert.HandledBy = teacherId;
        alert.IsRead = true;

        if (!alert.AlertType.Equals("RED", StringComparison.OrdinalIgnoreCase) &&
            !alert.AlertType.Equals("UNREALISTIC_GOAL", StringComparison.OrdinalIgnoreCase))
        {
            alert.AlertType = "RED";
        }

        await _alertRepository.UpdateAsync(alert, cancellationToken);

        return Result<EscalateAlertResponseDto>.Success(new EscalateAlertResponseDto
        {
            AlertId = alert.AlertId,
            StudentId = alert.StudentId,
            EscalatedAt = alert.EscalatedAt.Value,
            EscalatedBy = teacherId,
            EscalationNotes = notes,
            Status = "ESCALATED",
            Message = "Đã bàn giao hồ sơ cảnh báo lên Quản lý cơ sở thành công."
        });
    }
}

