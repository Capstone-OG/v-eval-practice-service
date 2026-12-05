using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ConfirmCounseling;

public class ConfirmCounselingCommandHandler : IRequestHandler<ConfirmCounselingCommand, Result<ConfirmCounselingResponseDto>>
{
    private readonly ISystemAlertRepository _alertRepository;
    private readonly IIdentityGrpcClient? _identityGrpcClient;

    public ConfirmCounselingCommandHandler(
        ISystemAlertRepository alertRepository,
        IIdentityGrpcClient? identityGrpcClient = null)
    {
        _alertRepository = alertRepository;
        _identityGrpcClient = identityGrpcClient;
    }

    public async Task<Result<ConfirmCounselingResponseDto>> Handle(
        ConfirmCounselingCommand command,
        CancellationToken cancellationToken)
    {
        var alert = await _alertRepository.GetByIdAsync(command.AlertId, cancellationToken);
        if (alert == null)
        {
            return Result<ConfirmCounselingResponseDto>.Failure(
                Error.NotFound("Alert.NotFound", "Không tìm thấy cảnh báo tương ứng."));
        }

        if (alert.CounselingDate == null && string.IsNullOrWhiteSpace(alert.CounselingLocation))
        {
            return Result<ConfirmCounselingResponseDto>.Failure(
                Error.Validation("Counseling.NotScheduled", "Quản lý cơ sở chưa thiết lập lịch họp 3 bên cho cảnh báo này."));
        }

        if (command.IsParentRole && _identityGrpcClient != null && command.EffectiveUserId != Guid.Empty)
        {
            var linkedStudents = await _identityGrpcClient.GetParentStudentsAsync(command.EffectiveUserId, cancellationToken);
            if (linkedStudents.Count > 0 && linkedStudents.All(s => s.StudentId != alert.StudentId))
            {
                return Result<ConfirmCounselingResponseDto>.Failure(
                    Error.Forbidden("Counseling.ParentForbidden", "Bạn không có quyền xác nhận lịch họp cho học sinh không thuộc phạm vi giám hộ."));
            }
        }
        else if (command.Request?.StudentId is Guid reqStudentId && reqStudentId != Guid.Empty && reqStudentId != alert.StudentId)
        {
            return Result<ConfirmCounselingResponseDto>.Failure(
                Error.Validation("Counseling.StudentMismatch", "Mã học sinh không khớp với cảnh báo đang xác nhận."));
        }

        alert.CounselingStatus = "PARENT_CONFIRMED";
        alert.ParentConfirmedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(command.Request?.ParentNotes))
        {
            alert.ParentNotes = command.Request.ParentNotes.Trim();
        }
        alert.IsRead = true;

        await _alertRepository.UpdateAsync(alert, cancellationToken);

        return Result<ConfirmCounselingResponseDto>.Success(new ConfirmCounselingResponseDto
        {
            AlertId = alert.AlertId,
            StudentId = alert.StudentId,
            CounselingStatus = alert.CounselingStatus,
            ParentConfirmedAt = alert.ParentConfirmedAt.Value,
            ParentNotes = alert.ParentNotes,
            Message = "Phụ huynh đã xác nhận tham dự buổi họp 3 bên thành công."
        });
    }
}

