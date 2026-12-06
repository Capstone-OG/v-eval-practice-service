using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Classes.Queries.GetRemedialSessions;

internal static class RemedialSessionDtoMapper
{
    public static async Task<List<ClassMicroRemedialSessionDto>> MapAsync(
        IReadOnlyList<ClassGroup> groups,
        IIdentityGrpcClient identityGrpcClient,
        ILogger logger,
        CancellationToken ct)
    {
        var studentIds = groups.SelectMany(g => g.Members.Select(m => m.StudentId)).Distinct().ToList();
        var studentNames = new Dictionary<Guid, string>();
        if (studentIds.Count > 0)
        {
            try
            {
                studentNames = await identityGrpcClient.GetStudentNamesAsync(studentIds, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Không thể lấy họ tên học sinh từ Identity qua gRPC khi nạp lịch phụ đạo.");
            }
        }

        var list = new List<ClassMicroRemedialSessionDto>();
        foreach (var g in groups)
        {
            var schedule = MicroGroupDomainHelper.ParseRemedialSchedule(g.RemedialScheduleJson);
            if (schedule == null || string.IsNullOrWhiteSpace(schedule.SessionDate)) continue;

            var members = g.Members
                .Select(m =>
                {
                    studentNames.TryGetValue(m.StudentId, out var name);
                    return new ClassGroupMemberDto(m.GroupMemberId, m.StudentId, m.JoinedAt, name);
                })
                .ToList();

            list.Add(new ClassMicroRemedialSessionDto(
                GroupId: g.GroupId,
                ClassId: g.ClassId,
                ClassName: g.Class?.Name ?? "Lớp phụ trách",
                GroupName: g.GroupName,
                FocusArea: g.FocusArea,
                SessionDate: schedule.SessionDate,
                SlotNo: schedule.SlotNo,
                TimeSlot: schedule.TimeSlot ?? $"Slot {schedule.SlotNo}",
                StartTime: schedule.StartTime ?? "13:00",
                EndTime: schedule.EndTime ?? "15:00",
                Format: schedule.Format ?? "OFFLINE",
                Room: schedule.Room ?? "Phòng học của lớp",
                Notes: schedule.Notes,
                ScheduledAt: schedule.ScheduledAt,
                StudentCount: members.Count,
                Members: members,
                TeacherId: g.Class?.TeacherId
            ));
        }

        return list
            .OrderBy(x => x.SessionDate)
            .ThenBy(x => x.StartTime)
            .ToList();
    }
}

public class GetTeacherRemedialSessionsQueryHandler
    : IRequestHandler<GetTeacherRemedialSessionsQuery, Result<List<ClassMicroRemedialSessionDto>>>
{
    private readonly IClassGroupRepository _classGroupRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetTeacherRemedialSessionsQueryHandler> _logger;

    public GetTeacherRemedialSessionsQueryHandler(
        IClassGroupRepository classGroupRepository,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetTeacherRemedialSessionsQueryHandler> logger)
    {
        _classGroupRepository = classGroupRepository;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<List<ClassMicroRemedialSessionDto>>> Handle(
        GetTeacherRemedialSessionsQuery request,
        CancellationToken cancellationToken)
    {
        var groups = await _classGroupRepository.GetScheduledGroupsByTeacherIdAsync(
            request.TeacherId, request.ClassId, cancellationToken);
        var dtos = await RemedialSessionDtoMapper.MapAsync(groups, _identityGrpcClient, _logger, cancellationToken);
        return Result<List<ClassMicroRemedialSessionDto>>.Success(dtos);
    }
}

public class GetStudentRemedialSessionsQueryHandler
    : IRequestHandler<GetStudentRemedialSessionsQuery, Result<List<ClassMicroRemedialSessionDto>>>
{
    private readonly IClassGroupRepository _classGroupRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetStudentRemedialSessionsQueryHandler> _logger;

    public GetStudentRemedialSessionsQueryHandler(
        IClassGroupRepository classGroupRepository,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetStudentRemedialSessionsQueryHandler> logger)
    {
        _classGroupRepository = classGroupRepository;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<List<ClassMicroRemedialSessionDto>>> Handle(
        GetStudentRemedialSessionsQuery request,
        CancellationToken cancellationToken)
    {
        if (request.StudentId == Guid.Empty)
        {
            return Result<List<ClassMicroRemedialSessionDto>>.Failure(
                Error.Validation("Student.InvalidId", "Mã học sinh không hợp lệ."));
        }

        var groups = await _classGroupRepository.GetScheduledGroupsByStudentIdAsync(request.StudentId, cancellationToken);
        var dtos = await RemedialSessionDtoMapper.MapAsync(groups, _identityGrpcClient, _logger, cancellationToken);
        return Result<List<ClassMicroRemedialSessionDto>>.Success(dtos);
    }
}

