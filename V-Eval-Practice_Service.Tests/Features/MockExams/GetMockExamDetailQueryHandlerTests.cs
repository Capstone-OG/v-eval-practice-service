using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetMockExamDetail;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.MockExams;

public class GetMockExamDetailQueryHandlerTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(116)]
    [InlineData(119)]
    [InlineData(120)]
    public async Task Handle_PreservesAttemptQuestionCountWithoutAddingCatalogQuestions(int questionCount)
    {
        var submissionId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var keys = Enumerable.Range(1, 120).Select(i => new ExamQuestionKeyDto(
            Guid.NewGuid(), i, "A", Guid.NewGuid().ToString(), 2, DomainCode: "DOM_LANG"))
            .ToDictionary(k => k.QuestionId);
        var submission = new ExamSubmission
        {
            SubmissionId = submissionId, ExamId = examId, StudentId = Guid.NewGuid(),
            ExamType = "MOCK_EXAM", TotalQuestions = questionCount, TotalCorrect = 22, TotalScore = 880,
            Answers = keys.Values.Take(questionCount).Select(k => new SubmissionAnswer
            {
                AnswerId = Guid.NewGuid(), QuestionId = k.QuestionId,
                SelectedOption = "A", IsCorrect = k.QuestionOrder <= 22
            }).ToList()
        };
        var repo = new Mock<IMockExamRepository>();
        repo.Setup(r => r.GetByIdWithDetailsAsync(submissionId, It.IsAny<CancellationToken>())).ReturnsAsync(submission);
        var content = new Mock<IContentGrpcClient>();
        content.Setup(c => c.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>())).ReturnsAsync(keys);
        var identity = new Mock<IIdentityGrpcClient>();
        identity.Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string>());
        var handler = new GetMockExamDetailQueryHandler(repo.Object, content.Object, identity.Object,
            NullLogger<GetMockExamDetailQueryHandler>.Instance);
        var result = await handler.Handle(new GetMockExamDetailQuery(submissionId), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalQuestions.Should().Be(questionCount);
        result.Value.Answers.Should().HaveCount(questionCount);
        result.Value.Answers.Should().OnlyContain(a => a.HasRecordedAnswer && a.DomainCode == "DOM_LANG");
        result.Value.TotalScore.Should().Be(880);
        result.Value.TotalCorrect.Should().Be(22);
        submission.Answers.Should().HaveCount(questionCount);
        submission.TotalQuestions.Should().Be(questionCount);
    }

    [Fact]
    public async Task Handle_WhenSubmissionContainsDuplicateAnswerRows_DeduplicatesByQuestionIdAndIncludesPassages()
    {
        var submissionId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();

        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            ExamId = examId,
            StudentId = studentId,
            ExamType = "MOCK_EXAM",
            TotalQuestions = 2,
            TotalCorrect = 1,
            TotalScore = 10,
            Status = "COMPLETED",
            Answers = new List<SubmissionAnswer>
            {
                new() { AnswerId = Guid.NewGuid(), QuestionId = q1, SelectedOption = null, IsCorrect = false, TimeSpentSeconds = 0 },
                new() { AnswerId = Guid.NewGuid(), QuestionId = q1, SelectedOption = "A", IsCorrect = true, TimeSpentSeconds = 20 },
                new() { AnswerId = Guid.NewGuid(), QuestionId = q2, SelectedOption = "B", IsCorrect = false, TimeSpentSeconds = 12 },
                new() { AnswerId = Guid.NewGuid(), QuestionId = q2, SelectedOption = "B", IsCorrect = false, TimeSpentSeconds = 12 }
            }
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.GetByIdWithDetailsAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);

        var contentMock = new Mock<IContentGrpcClient>();
        contentMock.Setup(c => c.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ExamQuestionKeyDto>
            {
                [q1] = new(q1, 1, "A", Guid.NewGuid().ToString(), 2, "Kỹ năng 1", "", "", "Nội dung 1", new[] { "Opt A", "Opt B" }, "Giải thích 1", "Ngữ liệu văn học", "Đoạn đọc 1", DomainCode: "DOM_LANG", SubjectName: "Language"),
                [q2] = new(q2, 2, "C", Guid.NewGuid().ToString(), 2, "Kỹ năng 2", "", "", "Nội dung 2", new[] { "Opt A", "Opt B", "Opt C" }, "Giải thích 2")
            });

        var identityMock = new Mock<IIdentityGrpcClient>();
        identityMock.Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { [studentId] = "Lê Hoàng Nam" });

        var handler = new GetMockExamDetailQueryHandler(
            repoMock.Object,
            contentMock.Object,
            identityMock.Object,
            NullLogger<GetMockExamDetailQueryHandler>.Instance);

        var result = await handler.Handle(new GetMockExamDetailQuery(submissionId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Answers.Should().HaveCount(2);
        result.Value.Answers[0].QuestionId.Should().Be(q1);
        result.Value.Answers[0].SelectedOption.Should().Be("A");
        result.Value.Answers[0].PassageTitle.Should().Be("Đoạn đọc 1");
        result.Value.Answers[0].PassageContent.Should().Be("Ngữ liệu văn học");
        result.Value.Answers[0].DomainCode.Should().Be("DOM_LANG");
        result.Value.Answers[0].SubjectName.Should().Be("Language");
        result.Value.Answers[0].SkillId.Should().NotBeNullOrEmpty();
        result.Value.Answers[1].QuestionId.Should().Be(q2);
    }

    [Fact]
    public async Task Handle_WhenTeacherDoesNotManageStudentClass_ReturnsForbidden()
    {
        var submissionId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var classId = Guid.NewGuid();

        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            ExamId = Guid.NewGuid(),
            StudentId = studentId,
            EnrolledClassId = classId,
            ExamType = "MOCK_EXAM",
            Status = "COMPLETED"
        };

        var repoMock = new Mock<IMockExamRepository>();
        repoMock.Setup(r => r.GetByIdWithDetailsAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);
        repoMock.Setup(r => r.CanTeacherAccessStudentAsync(teacherId, studentId, classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var handler = new GetMockExamDetailQueryHandler(
            repoMock.Object,
            Mock.Of<IContentGrpcClient>(),
            Mock.Of<IIdentityGrpcClient>(),
            NullLogger<GetMockExamDetailQueryHandler>.Instance);

        var result = await handler.Handle(
            new GetMockExamDetailQuery(submissionId, RequestingUserId: teacherId, IsTeacherOnly: true),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("MockExam.Forbidden");
    }
}
