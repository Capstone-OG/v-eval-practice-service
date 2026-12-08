using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.MockExams.DTOs;

namespace V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetTeacherMockSubmissions;

public record GetTeacherMockSubmissionsQuery(
    Guid? ClassId = null,
    Guid? RequestingTeacherId = null,
    bool IsTeacherOnly = false,
    bool FlaggedOnly = false) : IRequest<Result<IReadOnlyList<FlaggedMockExamDto>>>;

public class GetTeacherMockSubmissionsQueryHandler
    : IRequestHandler<GetTeacherMockSubmissionsQuery, Result<IReadOnlyList<FlaggedMockExamDto>>>
{
    private readonly IMockExamRepository _mockExamRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetTeacherMockSubmissionsQueryHandler> _logger;

    public GetTeacherMockSubmissionsQueryHandler(
        IMockExamRepository mockExamRepository,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetTeacherMockSubmissionsQueryHandler> logger)
    {
        _mockExamRepository = mockExamRepository;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<IReadOnlyList<FlaggedMockExamDto>>> Handle(
        GetTeacherMockSubmissionsQuery request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Giáo viên {TeacherId} truy vấn danh sách bài thi thử 120 câu của học sinh phụ trách (ClassId: {ClassId}, FlaggedOnly: {FlaggedOnly})",
            request.RequestingTeacherId, request.ClassId, request.FlaggedOnly);

        var classAccessError = await MockExamAccessGuard.EnsureClassAccessAsync(
            request.ClassId,
            request.RequestingTeacherId,
            request.IsTeacherOnly,
            _mockExamRepository,
            cancellationToken);
        if (classAccessError != null)
        {
            return Result<IReadOnlyList<FlaggedMockExamDto>>.Failure(classAccessError);
        }

        var submissions = await _mockExamRepository.GetTeacherClassSubmissionsAsync(
            request.ClassId,
            request.RequestingTeacherId,
            request.IsTeacherOnly,
            request.FlaggedOnly,
            cancellationToken);

        var dtos = await MockExamAccessGuard.MapSubmissionsToDtosAsync(
            submissions,
            _identityGrpcClient,
            _logger,
            cancellationToken);

        return Result<IReadOnlyList<FlaggedMockExamDto>>.Success(dtos);
    }
}

