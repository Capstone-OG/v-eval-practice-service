using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions.Commands.SubmitDiagnostic;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions.DTOs;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions.Queries.GetDiagnosticSubmissionById;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.DiagnosticSubmissions;

public class DiagnosticRapidGuessTests
{
    [Theory]
    [InlineData("A", 0, true)]
    [InlineData("B", 4, true)]
    [InlineData("C", 5, false)]
    [InlineData("D", 25, false)]
    [InlineData(null, 0, false)]
    [InlineData("   ", 2, false)]
    public void IsRapidGuess_FollowsFiveSecondThresholdForAnsweredItemsOnly(
        string? selectedOption,
        int timeSpentSeconds,
        bool expected)
    {
        DiagnosticRapidGuessRules.IsRapidGuess(selectedOption, timeSpentSeconds)
            .Should().Be(expected);
    }

    [Fact]
    public async Task SubmitDiagnostic_WhenRapidGuessCorrectAndAiUnavailable_PenalizesSkillPriorsHeatmapAndFallbackTheta()
    {
        var studentId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();
        var q3Unanswered = Guid.NewGuid();
        var skillId = Guid.NewGuid();
        var classId = Guid.NewGuid();

        var submissionRepo = new Mock<IExamSubmissionRepository>();
        var learningProfileRepo = new Mock<ILearningProfileRepository>();
        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        var activityRepo = new Mock<IStudentActivityRepository>();
        var identityGrpc = new Mock<IIdentityGrpcClient>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        var aiClient = new Mock<IAiDiagnosticClient>();
        var mediator = new Mock<ISender>();

        List<(Guid SkillId, double MasteryScore)> capturedPriors = new();
        List<ClassSkillHeatmap> capturedHeatmaps = new();

        identityGrpc.Setup(x => x.GetStudentProfileAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, "campus-1", "Cơ sở 1", 900));

        contentGrpc.Setup(x => x.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ExamQuestionKeyDto>
            {
                [q1] = new(q1, 1, "A", skillId.ToString(), 3, "Hàm số", "DOM_MATH", "Toán & Logic"),
                [q2] = new(q2, 2, "B", skillId.ToString(), 4, "Hàm số", "DOM_MATH", "Toán & Logic"),
                [q3Unanswered] = new(q3Unanswered, 3, "C", skillId.ToString(), 2, "Hàm số", "DOM_MATH", "Toán & Logic")
            });

        contentGrpc.Setup(x => x.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<SkillTreeNodeDto>());

        aiClient.Setup(x => x.AnalyzeDiagnosticAsync(It.IsAny<DiagnosticAnalyzeRequestPayload>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("AI offline"));

        learningProfileRepo
            .Setup(x => x.UpsertSkillPriorsAsync(studentId, It.IsAny<IEnumerable<(Guid SkillId, double MasteryScore)>>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IEnumerable<(Guid SkillId, double MasteryScore)>, CancellationToken>((_, priors, _) => capturedPriors = priors.ToList())
            .Returns(Task.CompletedTask);

        enrollmentRepo
            .Setup(x => x.EnrollStudentAsync(studentId, "campus-1", It.IsAny<string>(), It.IsAny<Guid>(), "Cơ sở 1", It.IsAny<CancellationToken>()))
            .ReturnsAsync((classId, "Foundation-A1", Guid.NewGuid()));

        heatmapRepo
            .Setup(x => x.BatchUpsertHeatmapCellsAsync(It.IsAny<IEnumerable<ClassSkillHeatmap>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ClassSkillHeatmap>, CancellationToken>((cells, _) => capturedHeatmaps = cells.ToList())
            .Returns(Task.CompletedTask);

        var handler = new SubmitDiagnosticCommandHandler(
            submissionRepo.Object,
            learningProfileRepo.Object,
            enrollmentRepo.Object,
            heatmapRepo.Object,
            activityRepo.Object,
            identityGrpc.Object,
            contentGrpc.Object,
            aiClient.Object,
            mediator.Object,
            NullLogger<SubmitDiagnosticCommandHandler>.Instance);

        var command = new SubmitDiagnosticCommand(
            StudentId: studentId,
            ExamId: examId,
            StartedAt: DateTime.UtcNow.AddMinutes(-1),
            Answers: new List<QuestionAnswerInputDto>
            {
                new() { QuestionId = q1, SelectedOption = "A", TimeSpentSeconds = 2 },
                new() { QuestionId = q2, SelectedOption = "B", TimeSpentSeconds = 3 },
                new() { QuestionId = q3Unanswered, SelectedOption = null, TimeSpentSeconds = 0 }
            });

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var dto = result.Value;

        // Chỉ 2 câu có chọn đáp án (< 5s) bị đánh dấu RapidGuess; câu bỏ trống 0s không bị gắn cờ
        dto.RapidGuessCount.Should().Be(2);
        dto.Questions.Should().ContainSingle(q => q.QuestionId == q1 && q.IsRapidGuess);
        dto.Questions.Should().ContainSingle(q => q.QuestionId == q2 && q.IsRapidGuess);
        dto.Questions.Should().ContainSingle(q => q.QuestionId == q3Unanswered && !q.IsRapidGuess);

        // Điểm thô vẫn là 2/3, nhưng fallbackTheta0 & kỹ năng bị giảm trọng số về (0.25 + 0.25 + 0) / 3 = 0.1667
        dto.TotalCorrect.Should().Be(2);
        dto.Theta0.Should().BeApproximately(Math.Round(Math.Log((1.0 / 6.0) / (5.0 / 6.0)), 2), 0.01);
        dto.PlacementClass.Should().Be("FOUNDATION");
        dto.AiCommentary.Should().Contain("dưới 5 giây");

        dto.SkillBreakdowns.Should().ContainSingle(s => s.RapidGuessCount == 2 && s.IsWeak);
        capturedPriors.Should().ContainSingle(p => p.SkillId == skillId && Math.Abs(p.MasteryScore - 0.1667) < 0.001);
        capturedHeatmaps.Should().ContainSingle(c => c.SkillId == skillId && c.MasteryLevel == "CRITICAL");
    }

    [Fact]
    public async Task GetDiagnosticSubmissionById_MarksRapidGuessesAndAppliesEffectivePriorWeight()
    {
        var submissionId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var skillId = Guid.NewGuid().ToString();

        var submission = new ExamSubmission
        {
            SubmissionId = submissionId,
            StudentId = studentId,
            ExamId = examId,
            ExamType = "DIAGNOSTIC",
            Status = "COMPLETED",
            TotalScore = 1,
            TotalCorrect = 1,
            TotalQuestions = 1,
            TotalTimeSpentSeconds = 3,
            Theta0 = -0.8,
            PlacementClass = "FOUNDATION",
            Answers = new List<SubmissionAnswer>
            {
                new()
                {
                    AnswerId = Guid.NewGuid(),
                    SubmissionId = submissionId,
                    QuestionId = q1,
                    SelectedOption = "A",
                    IsCorrect = true,
                    TimeSpentSeconds = 3
                }
            }
        };

        var submissionRepo = new Mock<IExamSubmissionRepository>();
        submissionRepo.Setup(x => x.GetByIdAsync(submissionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(submission);

        var contentGrpc = new Mock<IContentGrpcClient>();
        contentGrpc.Setup(x => x.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ExamQuestionKeyDto>
            {
                [q1] = new(q1, 1, "A", skillId, 3, "Tích phân", "DOM_MATH", "Toán & Logic")
            });

        var handler = new GetDiagnosticSubmissionByIdHandler(
            submissionRepo.Object,
            contentGrpc.Object);

        var result = await handler.Handle(new GetDiagnosticSubmissionByIdQuery(submissionId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.RapidGuessCount.Should().Be(1);
        result.Value.Questions.Should().ContainSingle(q => q.QuestionId == q1 && q.IsRapidGuess);
        result.Value.SkillBreakdowns.Should().ContainSingle(s => s.RapidGuessCount == 1 && s.IsWeak);
        result.Value.SkillPriors.Should().ContainSingle(sp => sp.SkillId == skillId && Math.Abs(sp.PL0 - 0.25) < 0.001);
    }

    [Fact]
    public async Task SubmitDiagnostic_ForwardsPerItemDiscriminationAToAiPayload()
    {
        var studentId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var skillId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();

        var submissionRepo = new Mock<IExamSubmissionRepository>();
        var learningProfileRepo = new Mock<ILearningProfileRepository>();
        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        var activityRepo = new Mock<IStudentActivityRepository>();
        var identityGrpc = new Mock<IIdentityGrpcClient>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        var aiClient = new Mock<IAiDiagnosticClient>();
        var mediator = new Mock<ISender>();
        DiagnosticAnalyzeRequestPayload? capturedAiPayload = null;

        identityGrpc.Setup(x => x.GetStudentProfileAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, "campus-1", "Cơ sở 1", 900));

        contentGrpc.Setup(x => x.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ExamQuestionKeyDto>
            {
                [q1] = new(q1, 1, "A", skillId.ToString(), 2, "Nhận biết", "DOM_MATH", "Toán & Logic", ItemDiscriminationA: 0.65),
                [q2] = new(q2, 2, "B", skillId.ToString(), 4, "Phân tích", "DOM_MATH", "Toán & Logic", ItemDiscriminationA: 1.85)
            });

        contentGrpc.Setup(x => x.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<SkillTreeNodeDto>());

        aiClient.Setup(x => x.AnalyzeDiagnosticAsync(It.IsAny<DiagnosticAnalyzeRequestPayload>(), It.IsAny<CancellationToken>()))
            .Callback<DiagnosticAnalyzeRequestPayload, CancellationToken>((p, _) => capturedAiPayload = p)
            .ReturnsAsync(new DiagnosticAnalyzeResponsePayload(
                studentId.ToString(),
                Guid.NewGuid().ToString(),
                0.75,
                "BREAKTHROUGH",
                new List<DiagnosticDomainScoreResult>(),
                new List<DiagnosticSkillPriorResult>(),
                new List<DiagnosticRadarAxisResult>(),
                "Phân tích IRT chuẩn xác."));

        enrollmentRepo
            .Setup(x => x.EnrollStudentAsync(studentId, "campus-1", It.IsAny<string>(), It.IsAny<Guid>(), "Cơ sở 1", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid.NewGuid(), "Breakthrough-A1", Guid.NewGuid()));

        var handler = new SubmitDiagnosticCommandHandler(
            submissionRepo.Object,
            learningProfileRepo.Object,
            enrollmentRepo.Object,
            heatmapRepo.Object,
            activityRepo.Object,
            identityGrpc.Object,
            contentGrpc.Object,
            aiClient.Object,
            mediator.Object,
            NullLogger<SubmitDiagnosticCommandHandler>.Instance);

        var result = await handler.Handle(new SubmitDiagnosticCommand(
            StudentId: studentId,
            ExamId: examId,
            StartedAt: DateTime.UtcNow.AddMinutes(-2),
            Answers: new List<QuestionAnswerInputDto>
            {
                new() { QuestionId = q1, SelectedOption = "A", TimeSpentSeconds = 20 },
                new() { QuestionId = q2, SelectedOption = "B", TimeSpentSeconds = 40 }
            }), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        capturedAiPayload.Should().NotBeNull();
        capturedAiPayload!.Answers.Should().ContainSingle(a => a.QuestionId == q1.ToString() && Math.Abs(a.ItemDiscriminationA - 0.65) < 0.001);
        capturedAiPayload!.Answers.Should().ContainSingle(a => a.QuestionId == q2.ToString() && Math.Abs(a.ItemDiscriminationA - 1.85) < 0.001);
    }

    [Fact]
    public async Task SubmitDiagnostic_WhenAiReturnsSkillPriors_PreservesIrtPl0WithoutRawAccuracyOverwrite()
    {
        var studentId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();
        var skillTested = Guid.NewGuid();
        var skillUntested = Guid.NewGuid();

        var submissionRepo = new Mock<IExamSubmissionRepository>();
        var learningProfileRepo = new Mock<ILearningProfileRepository>();
        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        var activityRepo = new Mock<IStudentActivityRepository>();
        var identityGrpc = new Mock<IIdentityGrpcClient>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        var aiClient = new Mock<IAiDiagnosticClient>();
        var mediator = new Mock<ISender>();

        List<(Guid SkillId, double MasteryScore)> capturedPriors = new();
        List<ClassSkillHeatmap> capturedHeatmaps = new();

        identityGrpc.Setup(x => x.GetStudentProfileAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, "campus-1", "Cơ sở 1", 900));

        contentGrpc.Setup(x => x.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ExamQuestionKeyDto>
            {
                [q1] = new(q1, 1, "A", skillTested.ToString(), 1, "Ngữ pháp", "DOM_LANG", "Sử dụng Ngôn ngữ"),
                [q2] = new(q2, 2, "B", Guid.NewGuid().ToString(), 2, "Đọc hiểu", "DOM_LANG", "Sử dụng Ngôn ngữ")
            });

        contentGrpc.Setup(x => x.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new(skillTested, "Ngữ pháp", 0.1, Array.Empty<Guid>(), DomainId: Guid.NewGuid(), DomainName: "Sử dụng Ngôn ngữ", DomainCode: "DOM_LANG"),
                new(skillUntested, "Đọc hiểu nâng cao", 0.1, Array.Empty<Guid>(), DomainId: Guid.NewGuid(), DomainName: "Sử dụng Ngôn ngữ", DomainCode: "DOM_LANG")
            });

        aiClient.Setup(x => x.AnalyzeDiagnosticAsync(It.IsAny<DiagnosticAnalyzeRequestPayload>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DiagnosticAnalyzeResponsePayload(
                studentId.ToString(),
                Guid.NewGuid().ToString(),
                -3.0,
                "FOUNDATION",
                new List<DiagnosticDomainScoreResult>(),
                new List<DiagnosticSkillPriorResult>
                {
                    new(skillTested.ToString(), "DOM_LANG", -2.7, 0.0630, "measured"),
                    new(skillUntested.ToString(), "DOM_LANG", -3.0, 0.0500, "inferred_from_domain")
                },
                new List<DiagnosticRadarAxisResult>(),
                "Nhận xét từ AI Engine."));

        learningProfileRepo
            .Setup(x => x.UpsertSkillPriorsAsync(studentId, It.IsAny<IEnumerable<(Guid SkillId, double MasteryScore)>>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IEnumerable<(Guid SkillId, double MasteryScore)>, CancellationToken>((_, priors, _) => capturedPriors = priors.ToList())
            .Returns(Task.CompletedTask);

        enrollmentRepo
            .Setup(x => x.EnrollStudentAsync(studentId, "campus-1", It.IsAny<string>(), It.IsAny<Guid>(), "Cơ sở 1", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid.NewGuid(), "Foundation-A1", Guid.NewGuid()));

        heatmapRepo
            .Setup(x => x.BatchUpsertHeatmapCellsAsync(It.IsAny<IEnumerable<ClassSkillHeatmap>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ClassSkillHeatmap>, CancellationToken>((cells, _) => capturedHeatmaps = cells.ToList())
            .Returns(Task.CompletedTask);

        var handler = new SubmitDiagnosticCommandHandler(
            submissionRepo.Object,
            learningProfileRepo.Object,
            enrollmentRepo.Object,
            heatmapRepo.Object,
            activityRepo.Object,
            identityGrpc.Object,
            contentGrpc.Object,
            aiClient.Object,
            mediator.Object,
            NullLogger<SubmitDiagnosticCommandHandler>.Instance);

        var result = await handler.Handle(new SubmitDiagnosticCommand(
            StudentId: studentId,
            ExamId: examId,
            StartedAt: DateTime.UtcNow.AddMinutes(-2),
            Answers: new List<QuestionAnswerInputDto>
            {
                new() { QuestionId = q1, SelectedOption = "A", TimeSpentSeconds = 10 },
                new() { QuestionId = q2, SelectedOption = "C", TimeSpentSeconds = 12 }
            }), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Theta0.Should().Be(-3.0);
        // Raw breakdown still reports 1/1 = 100% accurately, while LearningProfiles & Heatmap preserve IRT P(L0) = 0.0630
        result.Value.SkillBreakdowns.Should().ContainSingle(s => s.SkillId == skillTested.ToString() && s.AccuracyPercentage == 100.0);
        capturedPriors.Should().ContainSingle(p => p.SkillId == skillTested && Math.Abs(p.MasteryScore - 0.0630) < 0.0001);
        capturedPriors.Should().ContainSingle(p => p.SkillId == skillUntested && Math.Abs(p.MasteryScore - 0.0500) < 0.0001);
        capturedHeatmaps.Should().ContainSingle(h => h.SkillId == skillTested && Math.Abs(h.PltValue - 0.0630) < 0.0001);
    }
}
