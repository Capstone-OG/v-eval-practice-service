using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.MockExams.DTOs;

namespace V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetFlaggedSubmissions;

public record GetFlaggedSubmissionsQuery(
    Guid? ClassId = null,
    Guid? RequestingTeacherId = null,
    bool IsTeacherOnly = false) : IRequest<Result<IReadOnlyList<FlaggedMockExamDto>>>;

public class GetFlaggedSubmissionsQueryHandler : IRequestHandler<GetFlaggedSubmissionsQuery, Result<IReadOnlyList<FlaggedMockExamDto>>>
{
    private readonly IMockExamRepository _mockExamRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetFlaggedSubmissionsQueryHandler> _logger;

    public GetFlaggedSubmissionsQueryHandler(
        IMockExamRepository mockExamRepository,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetFlaggedSubmissionsQueryHandler> logger)
    {
        _mockExamRepository = mockExamRepository;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<IReadOnlyList<FlaggedMockExamDto>>> Handle(
        GetFlaggedSubmissionsQuery request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Truy vấn danh sách bài thi thử bị gắn cờ cần Mentor hậu kiểm (ClassId: {ClassId}, TeacherId: {TeacherId}, IsTeacherOnly: {IsTeacherOnly})",
            request.ClassId, request.RequestingTeacherId, request.IsTeacherOnly);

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

        var submissions = await _mockExamRepository.GetFlaggedSubmissionsAsync(
            request.ClassId,
            request.RequestingTeacherId,
            request.IsTeacherOnly,
            cancellationToken);

        var dtos = await MockExamAccessGuard.MapSubmissionsToDtosAsync(
            submissions,
            _identityGrpcClient,
            _logger,
            cancellationToken);

        return Result<IReadOnlyList<FlaggedMockExamDto>>.Success(dtos);
    }
}

