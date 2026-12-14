using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Approval;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Roadmaps;

public class TeacherRoadmapScopingTests
{
    [Fact]
    public async Task GetRoadmapReviewQueue_WhenTeacherIdProvided_ShouldReturnOnlyAssignedStudentsAndAttachClassName()
    {
        var teacherA = Guid.NewGuid();
        var teacherB = Guid.NewGuid();
        var studentOfA = Guid.NewGuid();
        var studentOfB = Guid.NewGuid();
        var unassignedStudent = Guid.NewGuid();
        var classAId = Guid.NewGuid();
        var classBId = Guid.NewGuid();

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo
            .Setup(r => r.GetByStatusesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningRoadmap>
            {
                new() { RoadmapId = Guid.NewGuid(), StudentId = studentOfA, Status = "DRAFT_PENDING_TEACHER", TargetScore = 900 },
                new() { RoadmapId = Guid.NewGuid(), StudentId = studentOfB, Status = "ACTIVE", TargetScore = 920 },
                new() { RoadmapId = Guid.NewGuid(), StudentId = unassignedStudent, Status = "DRAFT_PENDING_TEACHER", TargetScore = 850 }
            });

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo
            .Setup(e => e.GetStudentClassContextsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid StudentId, Guid ClassId, string ClassName, Guid? CampusId, Guid? TeacherId)>
            {
                (studentOfA, classAId, "Toán & Tư duy Logic - Nâng cao 01", Guid.NewGuid(), teacherA),
                (studentOfB, classBId, "Khoa học Tự nhiên - Cơ bản 01", Guid.NewGuid(), teacherB)
            });

        var identityGrpc = new Mock<IIdentityGrpcClient>();
        identityGrpc
            .Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string>
            {
                [studentOfA] = "Học sinh Lớp A",
                [studentOfB] = "Học sinh Lớp B"
            });

        var handler = new GetRoadmapReviewQueueQueryHandler(
            roadmapRepo.Object,
            enrollmentRepo.Object,
            identityGrpc.Object,
            Mock.Of<ILogger<GetRoadmapReviewQueueQueryHandler>>());

        var res = await handler.Handle(new GetRoadmapReviewQueueQuery("ALL", CampusId: null, TeacherId: teacherA), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Should().HaveCount(1);
        res.Value[0].StudentId.Should().Be(studentOfA);
        res.Value[0].StudentName.Should().Be("Học sinh Lớp A");
        res.Value[0].ClassName.Should().Be("Toán & Tư duy Logic - Nâng cao 01");
    }

    [Fact]
    public async Task GetRoadmapReviewQueue_WhenTeacherHasNoAssignedStudents_ShouldReturnEmptyList()
    {
        var teacherWithoutClasses = Guid.NewGuid();
        var otherTeacher = Guid.NewGuid();
        var otherStudent = Guid.NewGuid();

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo
            .Setup(r => r.GetByStatusesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningRoadmap>
            {
                new() { RoadmapId = Guid.NewGuid(), StudentId = otherStudent, Status = "ACTIVE", TargetScore = 880 }
            });

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo
            .Setup(e => e.GetStudentClassContextsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid StudentId, Guid ClassId, string ClassName, Guid? CampusId, Guid? TeacherId)>
            {
                (otherStudent, Guid.NewGuid(), "Lớp khác", Guid.NewGuid(), otherTeacher)
            });

        var handler = new GetRoadmapReviewQueueQueryHandler(
            roadmapRepo.Object,
            enrollmentRepo.Object,
            Mock.Of<IIdentityGrpcClient>(),
            Mock.Of<ILogger<GetRoadmapReviewQueueQueryHandler>>());

        var res = await handler.Handle(new GetRoadmapReviewQueueQuery("ALL", CampusId: null, TeacherId: teacherWithoutClasses), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task TeacherRoadmapEndpoints_WhenTeacherDoesNotTeachStudent_ShouldReturnForbidden()
    {
        var teacherA = Guid.NewGuid();
        var teacherB = Guid.NewGuid();
        var studentOfB = Guid.NewGuid();
        var roadmapId = Guid.NewGuid();

        var roadmap = new LearningRoadmap
        {
            RoadmapId = roadmapId,
            StudentId = studentOfB,
            Status = "DRAFT_PENDING_TEACHER",
            TargetScore = 900
        };

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetByIdAsync(roadmapId, It.IsAny<CancellationToken>())).ReturnsAsync(roadmap);

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo
            .Setup(e => e.GetStudentClassContextsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid StudentId, Guid ClassId, string ClassName, Guid? CampusId, Guid? TeacherId)>
            {
                (studentOfB, Guid.NewGuid(), "Lớp của GV B", Guid.NewGuid(), teacherB)
            });

        var detailHandler = new GetRoadmapByIdQueryHandler(
            roadmapRepo.Object,
            Mock.Of<IClassHeatmapRepository>(),
            Mock.Of<IContentGrpcClient>(),
            Mock.Of<ILogger<GetRoadmapByIdQueryHandler>>(),
            enrollmentRepo.Object);

        var detailRes = await detailHandler.Handle(new GetRoadmapByIdQuery(roadmapId, RestrictToTeacherId: teacherA), CancellationToken.None);
        detailRes.IsFailure.Should().BeTrue();
        detailRes.Error.Type.Should().Be(ErrorType.Forbidden);

        var reviewHandler = new TeacherReviewRoadmapCommandHandler(
            roadmapRepo.Object,
            Mock.Of<ILogger<TeacherReviewRoadmapCommandHandler>>(),
            enrollmentRepo.Object);

        var reviewRes = await reviewHandler.Handle(
            new TeacherReviewRoadmapCommand(
                roadmapId,
                teacherA,
                new TeacherReviewRoadmapRequestDto(900, "Note", null, null, null, null, true),
                RestrictToTeacherId: teacherA),
            CancellationToken.None);
        reviewRes.IsFailure.Should().BeTrue();
        reviewRes.Error.Type.Should().Be(ErrorType.Forbidden);

        var approveHandler = new ApproveRoadmapCommandHandler(
            roadmapRepo.Object,
            Mock.Of<ILogger<ApproveRoadmapCommandHandler>>(),
            enrollmentRepo.Object);

        var approveRes = await approveHandler.Handle(
            new ApproveRoadmapCommand(roadmapId, teacherA, new ApproveRoadmapRequestDto("Kickoff", teacherA), RestrictToTeacherId: teacherA),
            CancellationToken.None);
        approveRes.IsFailure.Should().BeTrue();
        approveRes.Error.Type.Should().Be(ErrorType.Forbidden);
    }
}

