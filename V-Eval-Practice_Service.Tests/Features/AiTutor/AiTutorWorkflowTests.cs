using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.AiTutor;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.AiTutor;

public class AiTutorWorkflowTests
{
    private static TutorInteractionItemDto BuildRawItem(Guid studentId) => new(
        Id: Guid.NewGuid().ToString(),
        StudentId: studentId.ToString(),
        QuestionId: Guid.NewGuid().ToString(),
        ArchetypePatternId: Guid.NewGuid().ToString(),
        StudentSelectedOption: "A",
        CorrectOption: "B",
        MatchedTrapId: null,
        AiGuidanceTranscript: new List<TutorInteractionTranscriptItemDto>(),
        ValidationStatus: "PASSED",
        StudentReported: true,
        MentorResolution: null,
        CreatedAt: "2026-12-05T10:00:00Z",
        PatternCode: "TOAN-01",
        PatternName: "Hệ phương trình bậc nhất",
        CoreTheoryLatex: "ax + b = 0",
        TrapCode: null,
        TrapName: null,
        MisconceptionExplanation: null,
        ReportReason: "AI giải thích bước 2 bị ngược dấu",
        WorkflowStatus: "PENDING_TEACHER_REVIEW"
    );

    [Fact]
    public async Task GetEnrichedInteractions_WhenTeacherOnly_ShouldPreferTeachersOwnClassAndEnrichNames()
    {
        var studentId = Guid.NewGuid();
        var teacherA = Guid.NewGuid();
        var teacherB = Guid.NewGuid();
        var classA = Guid.NewGuid();
        var classB = Guid.NewGuid();
        var campusA = Guid.NewGuid();
        var campusB = Guid.NewGuid();

        var aiClient = new Mock<IAiTutorClient>();
        aiClient.Setup(c => c.GetInteractionsAsync(true, 50, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TutorInteractionItemDto> { BuildRawItem(studentId) });

        var identityClient = new Mock<IIdentityGrpcClient>();
        identityClient.Setup(c => c.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { [studentId] = "Nguyễn Văn An" });

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo.Setup(r => r.GetStudentClassContextsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid StudentId, Guid ClassId, string ClassName, Guid? CampusId, Guid? TeacherId)>
            {
                (studentId, classB, "Toán B", campusB, teacherB),
                (studentId, classA, "Toán A - Cơ bản 01", campusA, teacherA)
            });

        var result = await AiTutorWorkflowService.GetEnrichedInteractionsAsync(
            aiClient.Object,
            identityClient.Object,
            enrollmentRepo.Object,
            reportedOnly: true,
            limit: 50,
            offset: 0,
            isTeacherOnly: true,
            callerUserId: teacherA,
            logger: Mock.Of<ILogger>(),
            CancellationToken.None);

        result.Should().HaveCount(1);
        result[0].StudentName.Should().Be("Nguyễn Văn An");
        result[0].ClassId.Should().Be(classA.ToString());
        result[0].ClassName.Should().Be("Toán A - Cơ bản 01");
        result[0].CampusId.Should().Be(campusA.ToString());
    }

    [Fact]
    public async Task GetEnrichedInteractions_WhenGrpcOrRepoThrows_ShouldGracefullyReturnRawItems()
    {
        var studentId = Guid.NewGuid();
        var aiClient = new Mock<IAiTutorClient>();
        aiClient.Setup(c => c.GetInteractionsAsync(false, 20, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TutorInteractionItemDto> { BuildRawItem(studentId) });

        var identityClient = new Mock<IIdentityGrpcClient>();
        identityClient.Setup(c => c.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("gRPC unavailable"));

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo.Setup(r => r.GetStudentClassContextsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("DB timeout"));

        var result = await AiTutorWorkflowService.GetEnrichedInteractionsAsync(
            aiClient.Object,
            identityClient.Object,
            enrollmentRepo.Object,
            reportedOnly: false,
            limit: 20,
            offset: 0,
            isTeacherOnly: false,
            callerUserId: Guid.Empty,
            logger: Mock.Of<ILogger>(),
            CancellationToken.None);

        result.Should().HaveCount(1);
        result[0].StudentId.Should().Be(studentId.ToString());
        result[0].WorkflowStatus.Should().Be("PENDING_TEACHER_REVIEW");
    }

    [Fact]
    public async Task SubmitTeacherHandling_WhenActionTypeBlank_ShouldDefaultToPedagogicalFixAndForward()
    {
        var interactionId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        TeacherHandleInteractionRequestPayload? captured = null;

        var aiClient = new Mock<IAiTutorClient>();
        aiClient.Setup(c => c.TeacherHandleInteractionAsync(
                interactionId,
                It.IsAny<TeacherHandleInteractionRequestPayload>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, TeacherHandleInteractionRequestPayload, CancellationToken>((_, p, _) => captured = p)
            .ReturnsAsync(new InteractionWorkflowResponseDto(
                interactionId.ToString(),
                "PENDING_MANAGER_REVIEW",
                null,
                "PEDAGOGICAL_FIX",
                "Đặng Minh Khôi",
                "Đã bổ sung lời giải chuẩn",
                null,
                null,
                null,
                "Submitted"));

        var res = await AiTutorWorkflowService.SubmitTeacherHandlingAsync(
            aiClient.Object,
            interactionId,
            teacherId,
            "Đặng Minh Khôi",
            actionType: "   ",
            teacherNotes: "Đã bổ sung lời giải chuẩn",
            goldenSolution: "Bước 1...",
            socraticSteps: new List<string> { "Gợi ý 1" },
            correctOption: "B",
            trapCode: null,
            trapName: null,
            trapOption: null,
            trapExplanation: null,
            trapSocraticHint: null,
            submitToManager: true,
            CancellationToken.None);

        res.Should().NotBeNull();
        res!.WorkflowStatus.Should().Be("PENDING_MANAGER_REVIEW");
        captured.Should().NotBeNull();
        captured!.ActionType.Should().Be("PEDAGOGICAL_FIX");
        captured.SubmitToManager.Should().BeTrue();
    }

    [Fact]
    public async Task SubmitManagerReview_ShouldRejectInvalidDecisionAndNormalizeApproved()
    {
        var interactionId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var aiClient = new Mock<IAiTutorClient>();

        var invalid = await AiTutorWorkflowService.SubmitManagerReviewAsync(
            aiClient.Object,
            interactionId,
            decision: "MAYBE",
            managerId,
            "Nguyễn Thị Minh Châu",
            "Note",
            CancellationToken.None);

        invalid.IsValidDecision.Should().BeFalse();
        invalid.Result.Should().BeNull();
        aiClient.Verify(
            c => c.ManagerReviewInteractionAsync(It.IsAny<Guid>(), It.IsAny<ManagerReviewInteractionRequestPayload>(), It.IsAny<CancellationToken>()),
            Times.Never);

        aiClient.Setup(c => c.ManagerReviewInteractionAsync(
                interactionId,
                It.Is<ManagerReviewInteractionRequestPayload>(p => p.Decision == "APPROVED" && p.ManagerId == managerId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InteractionWorkflowResponseDto(
                interactionId.ToString(),
                "APPROVED_BY_MANAGER",
                "MANAGER_APPROVED_FIX",
                "PEDAGOGICAL_FIX",
                "Đặng Minh Khôi",
                "Đã sửa",
                "APPROVED",
                "Nguyễn Thị Minh Châu",
                "Duyệt",
                "Approved"));

        var valid = await AiTutorWorkflowService.SubmitManagerReviewAsync(
            aiClient.Object,
            interactionId,
            decision: " approved ",
            managerId,
            "Nguyễn Thị Minh Châu",
            "Duyệt",
            CancellationToken.None);

        valid.IsValidDecision.Should().BeTrue();
        valid.Result.Should().NotBeNull();
        valid.Result!.WorkflowStatus.Should().Be("APPROVED_BY_MANAGER");
    }

    [Fact]
    public async Task GetEnrichedInteractions_WhenTeacherOnly_ShouldForceReportedOnlyAndFilterOutUnreportedOrOtherClassStudents()
    {
        var teacherA = Guid.NewGuid();
        var teacherB = Guid.NewGuid();
        var studentInClassA = Guid.NewGuid();
        var studentInClassB = Guid.NewGuid();
        var classA = Guid.NewGuid();
        var classB = Guid.NewGuid();
        var campusId = Guid.NewGuid();

        var reportedStudentA = BuildRawItem(studentInClassA) with { StudentReported = true };
        var unreportedStudentA = BuildRawItem(studentInClassA) with
        {
            StudentReported = false,
            WorkflowStatus = null,
            MentorResolution = null
        };
        var reportedStudentB = BuildRawItem(studentInClassB) with { StudentReported = true };

        var aiClient = new Mock<IAiTutorClient>();
        // Even if caller passes reportedOnly: false, Teacher role MUST force reportedOnly: true
        aiClient.Setup(c => c.GetInteractionsAsync(true, 50, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TutorInteractionItemDto> { reportedStudentA, unreportedStudentA, reportedStudentB });

        var identityClient = new Mock<IIdentityGrpcClient>();
        identityClient.Setup(c => c.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string>
            {
                [studentInClassA] = "Học sinh Lớp A",
                [studentInClassB] = "Học sinh Lớp B"
            });

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo.Setup(r => r.GetStudentClassContextsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid StudentId, Guid ClassId, string ClassName, Guid? CampusId, Guid? TeacherId)>
            {
                (studentInClassA, classA, "Lớp Toán A", campusId, teacherA),
                (studentInClassB, classB, "Lớp Toán B", campusId, teacherB)
            });

        var result = await AiTutorWorkflowService.GetEnrichedInteractionsAsync(
            aiClient.Object,
            identityClient.Object,
            enrollmentRepo.Object,
            reportedOnly: false,
            limit: 50,
            offset: 0,
            isTeacherOnly: true,
            callerUserId: teacherA,
            logger: Mock.Of<ILogger>(),
            CancellationToken.None);

        aiClient.Verify(c => c.GetInteractionsAsync(true, 50, 0, It.IsAny<CancellationToken>()), Times.Once);
        result.Should().HaveCount(1);
        result[0].StudentId.Should().Be(studentInClassA.ToString());
        result[0].ClassId.Should().Be(classA.ToString());
    }

    [Fact]
    public async Task SubmitOverrideExemplarAndAddNewTrap_ShouldValidateAndForwardPayloads()
    {
        var interactionId = Guid.NewGuid();
        var archetypeId = Guid.NewGuid();
        var aiClient = new Mock<IAiTutorClient>();

        var invalidEx = await AiTutorWorkflowService.SubmitOverrideExemplarAsync(
            aiClient.Object, interactionId, "abc", null, "a", null, archetypeId, CancellationToken.None);
        invalidEx.IsValid.Should().BeFalse();

        var invalidTrap = await AiTutorWorkflowService.SubmitAddNewTrapAsync(
            aiClient.Object, interactionId, "T", "short", "hi", "B", "TRAP_1", archetypeId, CancellationToken.None);
        invalidTrap.IsValid.Should().BeFalse();

        aiClient.Setup(c => c.OverrideExemplarAsync(
                interactionId,
                It.Is<OverrideExemplarRequestPayload>(p => p.GoldenSolution == "Bước 1: ..." && p.CorrectOption == "B" && p.ArchetypePatternId == archetypeId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OverrideExemplarResponseDto(Guid.NewGuid().ToString(), archetypeId.ToString(), "Saved"));

        aiClient.Setup(c => c.AddNewTrapAsync(
                interactionId,
                It.Is<AddNewTrapRequestPayload>(p => p.TrapName == "Nhầm dấu" && p.WrongOption == "B" && p.ArchetypePatternId == archetypeId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AddNewTrapResponseDto(Guid.NewGuid().ToString(), "TRAP_01", archetypeId.ToString(), "Added"));

        var okEx = await AiTutorWorkflowService.SubmitOverrideExemplarAsync(
            aiClient.Object, interactionId, " Bước 1: ... ", "Đề bài", " b ", new List<string> { "B1" }, archetypeId, CancellationToken.None);
        okEx.IsValid.Should().BeTrue();
        okEx.Result!.Message.Should().Be("Saved");

        var okTrap = await AiTutorWorkflowService.SubmitAddNewTrapAsync(
            aiClient.Object, interactionId, " Nhầm dấu ", "Quên đổi dấu khi chuyển vế", "Kiểm tra lại dấu nhé", " b ", "TRAP_01", archetypeId, CancellationToken.None);
        okTrap.IsValid.Should().BeTrue();
        okTrap.Result!.TrapCode.Should().Be("TRAP_01");
    }

    [Fact]
    public async Task GetEnrichedInteractions_WhenManagerOnly_ShouldExcludeRawUnsubmittedItems()
    {
        var studentA = Guid.NewGuid();
        var pendingTeacher = BuildRawItem(studentA) with { WorkflowStatus = "PENDING_TEACHER_REVIEW" };
        var pendingManager = BuildRawItem(studentA) with { WorkflowStatus = "PENDING_MANAGER_REVIEW" };
        var rejectedBack = BuildRawItem(studentA) with { WorkflowStatus = "REJECTED_RETURN_TO_TEACHER" };
        var approved = BuildRawItem(studentA) with { WorkflowStatus = "APPROVED_BY_MANAGER" };

        var aiClient = new Mock<IAiTutorClient>();
        aiClient.Setup(c => c.GetInteractionsAsync(true, 50, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TutorInteractionItemDto> { pendingTeacher, pendingManager, rejectedBack, approved });

        var result = await AiTutorWorkflowService.GetEnrichedInteractionsAsync(
            aiClient.Object,
            identityGrpcClient: null,
            classEnrollmentRepository: null,
            reportedOnly: false,
            limit: 50,
            offset: 0,
            isTeacherOnly: false,
            callerUserId: Guid.NewGuid(),
            logger: Mock.Of<ILogger>(),
            CancellationToken.None,
            isManagerOnly: true);

        result.Should().HaveCount(3);
        result.Should().NotContain(r => r.WorkflowStatus == "PENDING_TEACHER_REVIEW");
    }

    [Fact]
    public async Task SubmitManagerReview_WhenRejectedWithoutReason_ShouldFailValidation()
    {
        var aiClient = new Mock<IAiTutorClient>();
        var res = await AiTutorWorkflowService.SubmitManagerReviewAsync(
            aiClient.Object,
            Guid.NewGuid(),
            decision: "REJECTED",
            managerId: Guid.NewGuid(),
            managerName: "Academic Manager",
            managerNotes: "  ",
            CancellationToken.None);

        res.IsValidDecision.Should().BeFalse();
        aiClient.Verify(
            c => c.ManagerReviewInteractionAsync(It.IsAny<Guid>(), It.IsAny<ManagerReviewInteractionRequestPayload>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task VerifyTeacherInteractionAccess_ShouldAllowOwnStudentAndBlockOtherStudent()
    {
        var teacherA = Guid.NewGuid();
        var teacherB = Guid.NewGuid();
        var studentA = Guid.NewGuid();
        var studentB = Guid.NewGuid();
        var ownItem = BuildRawItem(studentA);
        var otherItem = BuildRawItem(studentB);

        var aiClient = new Mock<IAiTutorClient>();
        aiClient.Setup(c => c.GetInteractionsAsync(true, 250, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TutorInteractionItemDto> { ownItem, otherItem });

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        enrollmentRepo.Setup(r => r.GetStudentClassContextsAsync(It.Is<IEnumerable<Guid>>(ids => ids.Contains(studentA)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, Guid, string, Guid?, Guid?)> { (studentA, Guid.NewGuid(), "Lớp A", null, teacherA) });
        enrollmentRepo.Setup(r => r.GetStudentClassContextsAsync(It.Is<IEnumerable<Guid>>(ids => ids.Contains(studentB)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, Guid, string, Guid?, Guid?)> { (studentB, Guid.NewGuid(), "Lớp B", null, teacherB) });

        var allowOwn = await AiTutorWorkflowService.VerifyTeacherInteractionAccessAsync(
            aiClient.Object, enrollmentRepo.Object, teacherA, Guid.Parse(ownItem.Id));
        var blockOther = await AiTutorWorkflowService.VerifyTeacherInteractionAccessAsync(
            aiClient.Object, enrollmentRepo.Object, teacherA, Guid.Parse(otherItem.Id));

        allowOwn.Should().BeTrue();
        blockOther.Should().BeFalse();
    }
}
