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

namespace V_Eval_Practice_Service.Application.Features.Classes.Queries.GetStudentMicroWorksheets;

/// <summary>
/// Nạp danh sách phiếu bài tập vi mô đã phân phối cho học sinh từ PostgreSQL và ánh xạ tên kỹ năng qua Content gRPC.
/// </summary>
public class GetStudentMicroWorksheetsQueryHandler
    : IRequestHandler<GetStudentMicroWorksheetsQuery, Result<List<StudentMicroWorksheetDto>>>
{
    private readonly IClassGroupRepository _classGroupRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILogger<GetStudentMicroWorksheetsQueryHandler> _logger;

    public GetStudentMicroWorksheetsQueryHandler(
        IClassGroupRepository classGroupRepository,
        IContentGrpcClient contentGrpcClient,
        ILogger<GetStudentMicroWorksheetsQueryHandler> logger)
    {
        _classGroupRepository = classGroupRepository;
        _contentGrpcClient = contentGrpcClient;
        _logger = logger;
    }

    public async Task<Result<List<StudentMicroWorksheetDto>>> Handle(
        GetStudentMicroWorksheetsQuery request,
        CancellationToken cancellationToken)
    {
        if (request.StudentId == Guid.Empty)
        {
            return Result<List<StudentMicroWorksheetDto>>.Failure(
                Error.Validation("StudentId.Invalid", "Mã học sinh không hợp lệ."));
        }

        var assignedGroups = await _classGroupRepository.GetAssignedGroupsByStudentIdAsync(
            request.StudentId,
            cancellationToken);

        if (assignedGroups.Count == 0)
        {
            return Result<List<StudentMicroWorksheetDto>>.Success(new List<StudentMicroWorksheetDto>());
        }

        var (skillNameMap, _) = await MicroGroupDomainHelper.TryLoadSkillMapsAsync(
            _contentGrpcClient,
            _logger,
            cancellationToken);

        var items = assignedGroups
            .Where(g => !string.IsNullOrWhiteSpace(g.AssignedWorksheetId))
            .Select(g =>
            {
                var rawWeakIds = MicroGroupDomainHelper.ParseWeakSkillIds(g.CommonWeakSkillIds);
                var weakNames = rawWeakIds
                    .Select(idStr => Guid.TryParse(idStr, out var gid) && skillNameMap.TryGetValue(gid, out var sName) ? sName : null)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .Distinct()
                    .Take(5)
                    .ToList();

                return new StudentMicroWorksheetDto(
                    GroupId: g.GroupId,
                    ClassId: g.ClassId,
                    ClassName: g.Class?.Name ?? "Lớp học V-Eval",
                    DomainCode: g.Class?.DomainCode,
                    GroupName: g.GroupName,
                    FocusArea: g.FocusArea,
                    CommonWeakSkillIds: rawWeakIds,
                    CommonWeakSkillNames: weakNames,
                    AssignedWorksheetId: g.AssignedWorksheetId!,
                    AssignedWorksheetTitle: !string.IsNullOrWhiteSpace(g.AssignedWorksheetTitle)
                        ? g.AssignedWorksheetTitle!
                        : (g.RecommendedWorksheetTitle ?? $"Phiếu bài tập củng cố: {g.FocusArea ?? g.GroupName}"),
                    WorksheetAssignedAt: g.WorksheetAssignedAt
                );
            })
            .ToList();

        return Result<List<StudentMicroWorksheetDto>>.Success(items);
    }
}
