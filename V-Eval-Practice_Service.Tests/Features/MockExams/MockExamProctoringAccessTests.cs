using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.MockExams.Commands.LogTabDeparture;
using V_Eval_Practice_Service.Application.Features.MockExams.Commands.MentorReview;
using V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetFlaggedSubmissions;
using V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetMockExamSnapshots;
using V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetTeacherMockSubmissions;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.MockExams;

public class MockExamProctoringAccessTests
{
    [Fact]
    public async Task LogTabDeparture_OnThirdDeparture_FlagsSubmissionForReview()
    {
        var submissionId = Guid.NewGuid();
        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            Status = "IN_PROGRESS",
            TabDepartureCount = 2,
            IntegrityStatus = "NORMAL"
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.GetByIdAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);

        var handler = new LogTabDepartureCommandHandler(
            repoMock.Object,
            NullLogger<LogTabDepartureCommandHandler>.Instance);

        var result = await handler.Handle(new LogTabDepartureCommand(submissionId, "Rời tab lần 3"), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TabDepartureCount.Should().Be(3);
        result.Value.IsFlagged.Should().BeTrue();
        result.Value.IntegrityStatus.Should().Be("FLAGGED_FOR_REVIEW");
        submission.IntegrityStatus.Should().Be("FLAGGED_FOR_REVIEW");
    }

    [Fact]
    public async Task GetMockExamSnapshots_WhenTeacherManagesStudent_ReturnsOrderedSnapshotsAndStudentName()
    {
        var submissionId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var classId = Guid.NewGuid();
        var olderTime = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
        var newerTime = new DateTime(2026, 12, 3, 10, 5, 0, DateTimeKind.Utc);

        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            ExamId = Guid.NewGuid(),
            StudentId = studentId,
            EnrolledClassId = classId,
            Status = "COMPLETED",
            IntegrityStatus = "NORMAL",
            MentorVerdict = "APPROVED",
            ProctoringSnapshots = new List<ProctoringSnapshot>
            {
                new() { Id = Guid.NewGuid(), SubmissionId = submissionId, SnapshotUrl = "data:image/jpeg;base64,second", CapturedAt = newerTime, FaceDetected = true },
                new() { Id = Guid.NewGuid(), SubmissionId = submissionId, SnapshotUrl = "data:image/jpeg;base64,first", CapturedAt = olderTime, FaceDetected = false }
            }
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.GetByIdWithDetailsAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);
        repoMock.Setup(r => r.CanTeacherAccessStudentAsync(teacherId, studentId, classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var identityMock = new Mock<IIdentityGrpcClient>();
        identityMock.Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { [studentId] = "Nguyễn Minh Anh" });

        var handler = new GetMockExamSnapshotsQueryHandler(
            repoMock.Object,
            identityMock.Object,
            NullLogger<GetMockExamSnapshotsQueryHandler>.Instance);

        var result = await handler.Handle(
            new GetMockExamSnapshotsQuery(submissionId, RequestingUserId: teacherId, IsTeacherOnly: true),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.StudentName.Should().Be("Nguyễn Minh Anh");
        result.Value.TotalSnapshotsCount.Should().Be(2);
        result.Value.Snapshots.Should().HaveCount(2);
        result.Value.Snapshots[0].SnapshotUrl.Should().Be("data:image/jpeg;base64,first");
        result.Value.Snapshots[0].FaceDetected.Should().BeFalse();
        result.Value.Snapshots[1].SnapshotUrl.Should().Be("data:image/jpeg;base64,second");
    }

    [Fact]
    public async Task GetMockExamSnapshots_WhenStudentQueriesAnotherStudentsSubmission_ReturnsForbidden()
    {
        var submissionId = Guid.NewGuid();
        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            StudentId = Guid.NewGuid(),
            Status = "COMPLETED"
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.GetByIdWithDetailsAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);

        var handler = new GetMockExamSnapshotsQueryHandler(
            repoMock.Object,
            Mock.Of<IIdentityGrpcClient>(),
            NullLogger<GetMockExamSnapshotsQueryHandler>.Instance);

        var result = await handler.Handle(
            new GetMockExamSnapshotsQuery(submissionId, RequestingUserId: Guid.NewGuid(), IsStudentOnly: true),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("MockExam.Forbidden");
    }

    [Fact]
    public async Task GetTeacherMockSubmissions_WhenTeacherQueriesUnauthorizedClass_ReturnsForbidden()
    {
        var classId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.IsClassManagedByTeacherAsync(classId, teacherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var handler = new GetTeacherMockSubmissionsQueryHandler(
            repoMock.Object,
            Mock.Of<IIdentityGrpcClient>(),
            NullLogger<GetTeacherMockSubmissionsQueryHandler>.Instance);

        var result = await handler.Handle(
            new GetTeacherMockSubmissionsQuery(classId, RequestingTeacherId: teacherId, IsTeacherOnly: true),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("MockExam.ClassForbidden");
    }

    [Fact]
    public async Task GetFlaggedSubmissions_WhenTeacherManagesClass_ReturnsClassScopedSubmissionsWithSnapshotCounts()
    {
        var classId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var submissionId = Guid.NewGuid();

        var submissions = new List<ExamSubmission>
        {
            new()
            {
                SubmissionId = submissionId,
                ExamId = Guid.NewGuid(),
                StudentId = studentId,
                EnrolledClassId = classId,
                Status = "UNDER_REVIEW",
                IntegrityStatus = "FLAGGED_FOR_REVIEW",
                TabDepartureCount = 3,
                ProctoringSnapshots = new List<ProctoringSnapshot>
                {
                    new() { Id = Guid.NewGuid(), SnapshotUrl = "data:image/jpeg;base64,a" },
                    new() { Id = Guid.NewGuid(), SnapshotUrl = "data:image/jpeg;base64,b" }
                }
            }
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.IsClassManagedByTeacherAsync(classId, teacherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        repoMock.Setup(r => r.GetFlaggedSubmissionsAsync(classId, teacherId, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submissions);

        var identityMock = new Mock<IIdentityGrpcClient>();
        identityMock.Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { [studentId] = "Trần Quốc Bảo" });

        var handler = new GetFlaggedSubmissionsQueryHandler(
            repoMock.Object,
            identityMock.Object,
            NullLogger<GetFlaggedSubmissionsQueryHandler>.Instance);

        var result = await handler.Handle(
            new GetFlaggedSubmissionsQuery(classId, RequestingTeacherId: teacherId, IsTeacherOnly: true),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().HaveCount(1);
        result.Value![0].SnapshotsCount.Should().Be(2);
        result.Value[0].StudentName.Should().Be("Trần Quốc Bảo");
    }

    [Fact]
    public async Task MentorReview_WhenTeacherDoesNotManageStudent_ReturnsForbidden()
    {
        var submissionId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();

        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            StudentId = studentId,
            Status = "UNDER_REVIEW"
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.GetByIdAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);
        repoMock.Setup(r => r.CanTeacherAccessStudentAsync(teacherId, studentId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var handler = new MentorReviewCommandHandler(
            repoMock.Object,
            NullLogger<MentorReviewCommandHandler>.Instance);

        var result = await handler.Handle(
            new MentorReviewCommand(submissionId, "APPROVED", "OK", RequestingTeacherId: teacherId, IsTeacherOnly: true),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("MockExam.Forbidden");
    }
}

