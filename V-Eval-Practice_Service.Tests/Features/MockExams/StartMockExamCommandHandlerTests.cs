using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.MockExams.Commands.StartMockExam;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.MockExams;

public class StartMockExamCommandHandlerTests
{
    private readonly Mock<IMockExamRepository> _repoMock = new();
    private readonly Mock<IContentGrpcClient> _grpcMock = new();
    private readonly Mock<IClassEnrollmentRepository> _enrollmentRepoMock = new();

    private StartMockExamCommandHandler CreateHandler() =>
        new(_repoMock.Object, _grpcMock.Object, _enrollmentRepoMock.Object, NullLogger<StartMockExamCommandHandler>.Instance);

    [Fact]
    public async Task Handle_WhenContentReturns120Questions_PreservesAll120WithDurationAndPassages()
    {
        var examId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var skillId = Guid.NewGuid();

        var questions = Enumerable.Range(1, 120).Select(i => new MilestoneQuizQuestionDto(
            QuestionId: Guid.NewGuid(),
            QuestionOrder: i,
            Content: $"Câu hỏi thật {i}",
            Options: new List<MilestoneQuizQuestionOptionDto>
            {
                new("A", "Opt A"),
                new("B", "Opt B"),
                new("C", "Opt C"),
                new("D", "Opt D")
            },
            DifficultyLevel: 2,
            SkillId: skillId,
            SkillName: "Tư duy Toán học",
            PassageTitle: i <= 5 ? "Bài đọc 1" : string.Empty,
            PassageContent: i <= 5 ? "Ngữ liệu đọc hiểu V-ACT" : string.Empty
        )).ToList();

        _repoMock.Setup(r => r.GetActiveSubmissionAsync(studentId, examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ExamSubmission?)null);

        _grpcMock.Setup(g => g.GetMilestoneQuizReadOnlyAsync(Guid.Empty, examId, 120, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MilestoneQuizResultDto(examId, "Đề Minh Họa V-ACT 2025", 150, 120, questions));

        var result = await CreateHandler().Handle(new StartMockExamCommand(examId, studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalQuestions.Should().Be(120);
        result.Value.DurationMinutes.Should().Be(150);
        result.Value.ExamTitle.Should().Be("Đề Minh Họa V-ACT 2025");
        result.Value.Questions.Should().HaveCount(120);
        result.Value.Questions[0].PassageTitle.Should().Be("Bài đọc 1");
        result.Value.Questions[0].PassageContent.Should().Be("Ngữ liệu đọc hiểu V-ACT");

        _repoMock.Verify(r => r.AddAsync(It.Is<ExamSubmission>(s => s.TotalQuestions == 120), It.IsAny<CancellationToken>()), Times.Once);
        _repoMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenExistingActiveHadLegacy10QuestionFallback_HealsTotalQuestionsTo120()
    {
        var examId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var active = new ExamSubmission
        {
            SubmissionId = Guid.NewGuid(),
            ExamId = examId,
            StudentId = studentId,
            ExamType = "MOCK_EXAM",
            Status = "IN_PROGRESS",
            TotalQuestions = 10,
            StartedAt = DateTime.UtcNow.AddMinutes(-5)
        };

        var questions = Enumerable.Range(1, 120).Select(i => new MilestoneQuizQuestionDto(
            Guid.NewGuid(), i, $"Câu {i}",
            new List<MilestoneQuizQuestionOptionDto> { new("A", "1"), new("B", "2"), new("C", "3"), new("D", "4") },
            2, Guid.NewGuid(), "Kỹ năng")).ToList();

        _repoMock.Setup(r => r.GetActiveSubmissionAsync(studentId, examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(active);
        _grpcMock.Setup(g => g.GetMilestoneQuizReadOnlyAsync(Guid.Empty, examId, 120, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MilestoneQuizResultDto(examId, "Đề V-ACT", 150, 120, questions));

        var result = await CreateHandler().Handle(new StartMockExamCommand(examId, studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalQuestions.Should().Be(120);
        result.Value.Questions.Should().HaveCount(120);
        active.TotalQuestions.Should().Be(120);
        _repoMock.Verify(r => r.UpdateAsync(active, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenContentGrpcFails_ReturnsFailureInsteadOf10SimulatedQuestions()
    {
        var examId = Guid.NewGuid();
        var studentId = Guid.NewGuid();

        _repoMock.Setup(r => r.GetActiveSubmissionAsync(studentId, examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ExamSubmission?)null);
        _grpcMock.Setup(g => g.GetMilestoneQuizReadOnlyAsync(Guid.Empty, examId, 120, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("gRPC unavailable"));

        var result = await CreateHandler().Handle(new StartMockExamCommand(examId, studentId), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("MockExam.ContentServiceUnavailable");
        _repoMock.Verify(r => r.AddAsync(It.IsAny<ExamSubmission>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenStudentIsEnrolledInClass_AssignsEnrolledClassIdOnSubmission()
    {
        var examId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var classId = Guid.NewGuid();
        var questions = new List<MilestoneQuizQuestionDto>
        {
            new(Guid.NewGuid(), 1, "Câu 1",
                new List<MilestoneQuizQuestionOptionDto> { new("A", "1"), new("B", "2"), new("C", "3"), new("D", "4") },
                2, Guid.NewGuid(), "Kỹ năng")
        };

        _repoMock.Setup(r => r.GetActiveSubmissionAsync(studentId, examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ExamSubmission?)null);
        _grpcMock.Setup(g => g.GetMilestoneQuizReadOnlyAsync(Guid.Empty, examId, 120, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MilestoneQuizResultDto(examId, "Đề V-ACT", 150, 1, questions));
        _enrollmentRepoMock.Setup(e => e.GetEnrollmentByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClassEnrollment { EnrollmentId = Guid.NewGuid(), ClassId = classId, StudentId = studentId, Status = "ENROLLED" });

        var result = await CreateHandler().Handle(new StartMockExamCommand(examId, studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _repoMock.Verify(
            r => r.AddAsync(It.Is<ExamSubmission>(s => s.EnrolledClassId == classId), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
