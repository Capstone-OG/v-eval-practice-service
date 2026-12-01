using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Roadmaps.DTOs;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetMyRoadmap;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Roadmaps;

public class GetMyRoadmapQueryHandlerTests
{
    private static GetMyRoadmapQueryHandler CreateHandler(
        LearningRoadmap roadmap,
        IIdentityGrpcClient? identityClient)
    {
        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo
            .Setup(r => r.GetLatestByStudentIdAsync(roadmap.StudentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(roadmap);

        var stageRepo = new Mock<IStageProgressRepository>();
        stageRepo
            .Setup(r => r.GetByStudentAndNodeIdsAsync(roadmap.StudentId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<StageProgress>());

        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        heatmapRepo
            .Setup(r => r.GetHeatmapsByStudentIdAsync(roadmap.StudentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassSkillHeatmap>());

        var contentClient = new Mock<IContentGrpcClient>();
        contentClient
            .Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>());

        return new GetMyRoadmapQueryHandler(
            roadmapRepo.Object,
            stageRepo.Object,
            heatmapRepo.Object,
            contentClient.Object,
            NullLogger<GetMyRoadmapQueryHandler>.Instance,
            identityClient);
    }

    [Fact]
    public async Task Handle_PrefersLiveIdentityTargetScoreOverStaleRoadmapTarget()
    {
        var studentId = Guid.NewGuid();
        var roadmap = new LearningRoadmap
        {
            RoadmapId = Guid.NewGuid(),
            StudentId = studentId,
            TargetScore = 850,
            Status = "ACTIVE",
            Nodes = new List<RoadmapNode>
            {
                new()
                {
                    NodeId = Guid.NewGuid(),
                    SkillId = Guid.NewGuid(),
                    StepOrder = 1,
                    Status = "UNLOCKED"
                }
            }
        };

        var identityClient = new Mock<IIdentityGrpcClient>();
        identityClient
            .Setup(c => c.GetStudentProfileAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, (string?)"campus-1", (string?)"CS1", 980));

        var handler = CreateHandler(roadmap, identityClient.Object);

        var result = await handler.Handle(new GetMyRoadmapQuery(studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TargetScore.Should().Be(980);
    }

    [Fact]
    public async Task Handle_FallsBackToRoadmapTargetScore_WhenIdentityProfileUnavailable()
    {
        var studentId = Guid.NewGuid();
        var roadmap = new LearningRoadmap
        {
            RoadmapId = Guid.NewGuid(),
            StudentId = studentId,
            TargetScore = 920,
            Status = "ACTIVE",
            Nodes = new List<RoadmapNode>()
        };

        var identityClient = new Mock<IIdentityGrpcClient>();
        identityClient
            .Setup(c => c.GetStudentProfileAsync(studentId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Identity gRPC unavailable"));

        var handler = CreateHandler(roadmap, identityClient.Object);

        var result = await handler.Handle(new GetMyRoadmapQuery(studentId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TargetScore.Should().Be(920);
    }
}

