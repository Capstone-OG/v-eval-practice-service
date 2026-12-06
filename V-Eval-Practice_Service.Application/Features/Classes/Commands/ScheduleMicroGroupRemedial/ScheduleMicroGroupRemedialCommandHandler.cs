using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Commands.ScheduleMicroGroupRemedial;

public class ScheduleMicroGroupRemedialCommandHandler
    : IRequestHandler<ScheduleMicroGroupRemedialCommand, Result<GroupRemedialScheduleDto>>
{
    private readonly IClassGroupRepository _classGroupRepository;

    public ScheduleMicroGroupRemedialCommandHandler(IClassGroupRepository classGroupRepository)
    {
        _classGroupRepository = classGroupRepository;
    }

    public async Task<Result<GroupRemedialScheduleDto>> Handle(
        ScheduleMicroGroupRemedialCommand request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Request.SessionDate))
        {
            return Result<GroupRemedialScheduleDto>.Failure(
                Error.Validation("ClassGroup.InvalidSessionDate", "Vui lòng chọn ngày tổ chức buổi phụ đạo."));
        }

        var group = await _classGroupRepository.GetGroupByIdAsync(request.GroupId, cancellationToken);
        if (group == null || group.ClassId != request.ClassId)
        {
            return Result<GroupRemedialScheduleDto>.Failure(
                Error.NotFound("ClassGroup.NotFound", $"Không tìm thấy nhóm học tập với ID {request.GroupId} trong lớp {request.ClassId}."));
        }

        int slotNo = request.Request.SlotNo.GetValueOrDefault(3);
        if (slotNo < 1 || slotNo > 6) slotNo = 3;

        string format = string.Equals(request.Request.Format?.Trim(), "ONLINE", StringComparison.OrdinalIgnoreCase)
            ? "ONLINE"
            : "OFFLINE";

        var dto = new GroupRemedialScheduleDto(
            SessionDate: request.Request.SessionDate.Trim(),
            SlotNo: slotNo,
            TimeSlot: string.IsNullOrWhiteSpace(request.Request.TimeSlot) ? $"Slot {slotNo}" : request.Request.TimeSlot.Trim(),
            StartTime: string.IsNullOrWhiteSpace(request.Request.StartTime) ? "13:00" : request.Request.StartTime.Trim(),
            EndTime: string.IsNullOrWhiteSpace(request.Request.EndTime) ? "15:00" : request.Request.EndTime.Trim(),
            Format: format,
            Room: string.IsNullOrWhiteSpace(request.Request.Room)
                ? (format == "ONLINE" ? "Trực tuyến (Live Q&A)" : "Phòng phụ đạo lớp")
                : request.Request.Room.Trim(),
            Notes: request.Request.Notes?.Trim(),
            ScheduledAt: DateTime.UtcNow
        );

        string json = JsonSerializer.Serialize(dto);
        bool saved = await _classGroupRepository.SaveRemedialScheduleAsync(request.GroupId, json, cancellationToken);
        if (!saved)
        {
            return Result<GroupRemedialScheduleDto>.Failure(
                Error.Failure("ClassGroup.ScheduleSaveFailed", "Không thể lưu lịch buổi phụ đạo cho nhóm."));
        }

        return Result<GroupRemedialScheduleDto>.Success(dto);
    }
}

