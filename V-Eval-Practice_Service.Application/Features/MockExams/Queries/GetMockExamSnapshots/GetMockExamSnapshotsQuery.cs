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

namespace V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetMockExamSnapshots;

public record GetMockExamSnapshotsResponseDto(
    Guid SubmissionId,
    Guid ExamId,
    Guid StudentId,
    Guid? EnrolledClassId,
    string StudentName,
    int TabDepartureCount,
    string IntegrityStatus,
    string MentorVerdict,
    string Status,
    int TotalSnapshotsCount,
    IReadOnlyList<MockExamSnapshotDto> Snapshots
);

public record GetMockExamSnapshotsQuery(
    Guid SubmissionId,
    Guid? RequestingUserId = null,
    bool IsStudentOnly = false,
    bool IsTeacherOnly = false) : IRequest<Result<GetMockExamSnapshotsResponseDto>>;

public class GetMockExamSnapshotsQueryHandler
    : IRequestHandler<GetMockExamSnapshotsQuery, Result<GetMockExamSnapshotsResponseDto>>
{
    private readonly IMockExamRepository _mockExamRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetMockExamSnapshotsQueryHandler> _logger;

    public GetMockExamSnapshotsQueryHandler(
        IMockExamRepository mockExamRepository,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetMockExamSnapshotsQueryHandler> logger)
    {
        _mockExamRepository = mockExamRepository;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<GetMockExamSnapshotsResponseDto>> Handle(
        GetMockExamSnapshotsQuery request,
        CancellationToken cancellationToken)
    {
        if (request.SubmissionId == Guid.Empty)
        {
            return Result<GetMockExamSnapshotsResponseDto>.Failure(
                Error.Validation("Submission.InvalidId", "Mã bài thi thử (SubmissionId) không hợp lệ."));
        }

        var submission = await _mockExamRepository.GetByIdWithDetailsAsync(request.SubmissionId, cancellationToken);
        if (submission == null)
        {
            return Result<GetMockExamSnapshotsResponseDto>.Failure(
                Error.NotFound("Submission.NotFound", $"Không tìm thấy phiên làm bài thi thử với ID {request.SubmissionId}."));
        }

        var accessError = await MockExamAccessGuard.AuthorizeSubmissionAccessAsync(
            submission,
            request.RequestingUserId,
            request.IsStudentOnly,
            request.IsTeacherOnly,
            _mockExamRepository,
            cancellationToken);
        if (accessError != null)
        {
            return Result<GetMockExamSnapshotsResponseDto>.Failure(accessError);
        }

        var snapshotDtos = MockExamAccessGuard.MapSnapshots(submission.ProctoringSnapshots);
        string studentName = await MockExamAccessGuard.ResolveStudentNameAsync(
            submission.StudentId,
            _identityGrpcClient,
            _logger,
            cancellationToken);

        return Result<GetMockExamSnapshotsResponseDto>.Success(new GetMockExamSnapshotsResponseDto(
            SubmissionId: submission.SubmissionId,
            ExamId: submission.ExamId,
            StudentId: submission.StudentId,
            EnrolledClassId: submission.EnrolledClassId,
            StudentName: studentName,
            TabDepartureCount: submission.TabDepartureCount,
            IntegrityStatus: submission.IntegrityStatus,
            MentorVerdict: submission.MentorVerdict,
            Status: submission.Status,
            TotalSnapshotsCount: snapshotDtos.Count,
            Snapshots: snapshotDtos
        ));
    }
}
