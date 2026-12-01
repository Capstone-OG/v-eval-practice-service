using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Analytics.Queries.GetStudentDashboard;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Analytics;

public class GetStudentDashboardQueryHandlerTests
{
    private static GetStudentDashboardQueryHandler CreateHandler(
        IReadOnlyList<ExamSubmission> submissions,
        List<ClassSkillHeatmap>? heatmaps = null,
        LearningRoadmap? roadmap = null,
        ScorePrediction? prediction = null,
        int profileTargetScore = 950)
    {
        var activityRepo = new Mock<IStudentActivityRepository>();
        activityRepo
            .Setup(r => r.GetRecentActivitiesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<StudentDailyActivity>());
        activityRepo
            .Setup(r => r.CalculateCurrentStreakAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        heatmapRepo
            .Setup(r => r.GetHeatmapsByStudentIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(heatmaps ?? new List<ClassSkillHeatmap>());

        var submissionRepo = new Mock<IExamSubmissionRepository>();
        submissionRepo
            .Setup(r => r.GetSummariesByStudentIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(submissions);

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo
            .Setup(r => r.GetActiveByStudentIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(roadmap);

        var identityGrpc = new Mock<IIdentityGrpcClient>();
        identityGrpc
            .Setup(r => r.GetStudentProfileAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, (string?)null, (string?)null, profileTargetScore));

        var predictionRepo = new Mock<IScorePredictionRepository>();
        predictionRepo
            .Setup(r => r.GetLatestByStudentIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(prediction);

        return new GetStudentDashboardQueryHandler(
            activityRepo.Object,
            heatmapRepo.Object,
            submissionRepo.Object,
            roadmapRepo.Object,
            identityGrpc.Object,
            NullLogger<GetStudentDashboardQueryHandler>.Instance,
            predictionRepo.Object);
    }

    [Fact]
    public async Task Handle_WhenZeroScoreMockExamExistsAfterDiagnostic30Questions_UsesDiagnosticScore()
    {
        var studentId = Guid.NewGuid();
        var submissions = new List<ExamSubmission>
        {
            new()
            {
                SubmissionId = Guid.NewGuid(),
                StudentId = studentId,
                ExamType = "MOCK_EXAM",
                Status = "COMPLETED",
                TotalQuestions = 120,
                TotalCorrect = 0,
                TotalScore = 0,
                CompletedAt = DateTime.UtcNow
            },
            new()
            {
                SubmissionId = Guid.NewGuid(),
                StudentId = studentId,
                ExamType = "DIAGNOSTIC",
                Status = "COMPLETED",
                TotalQuestions = 30,
                TotalCorrect = 20,
                TotalScore = 20,
                CompletedAt = DateTime.UtcNow.AddDays(-1)
            }
        };

        var handler = CreateHandler(submissions);
        var result = await handler.Handle(new GetStudentDashboardQuery(studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CurrentEstimatedScore.Should().Be(800);
        result.Value.ConfidenceInterval.Should().Be("755 - 845");
    }

    [Fact]
    public async Task Handle_WhenCompletedSubmissionHasZeroScore_FallsBackToActiveHeatmapMastery()
    {
        var studentId = Guid.NewGuid();
        var submissions = new List<ExamSubmission>
        {
            new()
            {
                SubmissionId = Guid.NewGuid(),
                StudentId = studentId,
                ExamType = "DIAGNOSTIC",
                Status = "COMPLETED",
                TotalQuestions = 30,
                TotalCorrect = 0,
                TotalScore = 0,
                CompletedAt = DateTime.UtcNow
            }
        };

        var heatmaps = new List<ClassSkillHeatmap>
        {
            new() { StudentId = studentId, DomainCode = "DOM_MATH", PltValue = 0.65 },
            new() { StudentId = studentId, DomainCode = "DOM_LANG", PltValue = 0.75 }
        };

        var handler = CreateHandler(submissions, heatmaps);
        var result = await handler.Handle(new GetStudentDashboardQuery(studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CurrentEstimatedScore.Should().Be(840);
        result.Value.ConfidenceInterval.Should().Be("805 - 875");
    }

    [Fact]
    public async Task Handle_PrioritizesIdentityTargetScoreAndFreshPredictionOverStaleRoadmapAndDiagnostic()
    {
        var studentId = Guid.NewGuid();
        var diagCompletedAt = DateTime.UtcNow.AddDays(-2);
        var submissions = new List<ExamSubmission>
        {
            new()
            {
                SubmissionId = Guid.NewGuid(),
                StudentId = studentId,
                ExamType = "DIAGNOSTIC",
                Status = "COMPLETED",
                TotalQuestions = 30,
                TotalCorrect = 28,
                TotalScore = 28,
                CompletedAt = diagCompletedAt
            }
        };

        var staleRoadmap = new LearningRoadmap
        {
            RoadmapId = Guid.NewGuid(),
            StudentId = studentId,
            TargetScore = 950,
            TotalMilestones = 20,
            CompletedMilestones = 14
        };

        var freshPrediction = new ScorePrediction
        {
            PredictionId = Guid.NewGuid(),
            StudentId = studentId,
            PredictedScore = 1135,
            PredictedScoreMin = 1100,
            PredictedScoreMax = 1170,
            SemScore = 18.0,
            CreatedAt = diagCompletedAt.AddHours(4)
        };

        var handler = CreateHandler(
            submissions,
            roadmap: staleRoadmap,
            prediction: freshPrediction,
            profileTargetScore: 940);

        var result = await handler.Handle(new GetStudentDashboardQuery(studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TargetScore.Should().Be(940);
        result.Value.CurrentEstimatedScore.Should().Be(1135);
        result.Value.ConfidenceInterval.Should().Be("1100 - 1170");
    }
}
