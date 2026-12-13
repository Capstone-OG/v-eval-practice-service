using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Predictions.Commands.StartPrescriptionStage;
using V_Eval_Practice_Service.Application.Features.Predictions.DTOs;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Predictions;

public class StartPrescriptionStageTests
{
    [Fact]
    public async Task Handle_WhenSkillAlreadyExistsInRoadmap_ShouldBoostWithoutDuplicateAndKeepTeacherApproved()
    {
        var studentId = Guid.NewGuid();
        var skillA = Guid.NewGuid();
        var skillB = Guid.NewGuid();
        var roadmapId = Guid.NewGuid();

        var existingNode = new RoadmapNode
        {
            NodeId = Guid.NewGuid(),
            RoadmapId = roadmapId,
            SkillId = skillB,
            StepOrder = 2,
            Status = "LOCKED",
            SourceType = "DIAGNOSTIC",
            IsPrescriptionBoost = false
        };

        var roadmap = new LearningRoadmap
        {
            RoadmapId = roadmapId,
            StudentId = studentId,
            Status = "ACTIVE",
            IsTeacherApproved = true,
            Nodes = new List<RoadmapNode>
            {
                new RoadmapNode { NodeId = Guid.NewGuid(), RoadmapId = roadmapId, SkillId = skillA, StepOrder = 1, Status = "IN_PROGRESS" },
                existingNode
            }
        };

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync(roadmap);

        var stageRepo = new Mock<IStageProgressRepository>();
        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync(new List<LearningProfile>());

        var predRepo = new Mock<IScorePredictionRepository>();
        var prescRepo = new Mock<IScorePrescriptionRepository>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        contentGrpc.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<SkillTreeNodeDto>());

        var handler = new StartPrescriptionStageCommandHandler(
            roadmapRepo.Object, stageRepo.Object, profileRepo.Object, predRepo.Object, prescRepo.Object, contentGrpc.Object);

        var res = await handler.Handle(
            new StartPrescriptionStageCommand(studentId, new StartPrescriptionStageRequestDto { SkillId = skillB }),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal("BOOSTED_EXISTING", res.Value!.Action);
        Assert.Equal(existingNode.NodeId, res.Value.RoadmapNodeId);
        Assert.Equal(2, roadmap.Nodes.Count); // Không tạo trùng
        Assert.True(existingNode.IsPrescriptionBoost);
        Assert.Equal("IN_PROGRESS", existingNode.Status);
        Assert.Equal(1, existingNode.StepOrder); // Được đẩy lên đầu nhóm ưu tiên
        Assert.True(roadmap.IsTeacherApproved); // Không đẩy lộ trình quay lại chờ duyệt
        roadmapRepo.Verify(r => r.AddNodeAsync(It.IsAny<RoadmapNode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenSkillNotInRoadmap_ShouldCreateNewPrescriptionNodeAndUnlockUnmasteredPrereq()
    {
        var studentId = Guid.NewGuid();
        var prereqSkill = Guid.NewGuid();
        var targetSkill = Guid.NewGuid();
        var roadmapId = Guid.NewGuid();

        var prereqNode = new RoadmapNode
        {
            NodeId = Guid.NewGuid(),
            RoadmapId = roadmapId,
            SkillId = prereqSkill,
            StepOrder = 1,
            Status = "LOCKED"
        };

        var roadmap = new LearningRoadmap
        {
            RoadmapId = roadmapId,
            StudentId = studentId,
            Status = "ACTIVE",
            IsTeacherApproved = true,
            Nodes = new List<RoadmapNode> { prereqNode }
        };

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync(roadmap);

        var stageRepo = new Mock<IStageProgressRepository>();
        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile> { new LearningProfile { StudentId = studentId, SkillId = prereqSkill, MasteryScore = 0.40 } });

        var predRepo = new Mock<IScorePredictionRepository>();
        var prescRepo = new Mock<IScorePrescriptionRepository>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        contentGrpc.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<SkillTreeNodeDto>
        {
            new SkillTreeNodeDto(prereqSkill, "Hàm số cơ bản", 1.0, Array.Empty<Guid>()),
            new SkillTreeNodeDto(targetSkill, "Cực trị hàm hợp", 1.0, new[] { prereqSkill })
        });

        var handler = new StartPrescriptionStageCommandHandler(
            roadmapRepo.Object, stageRepo.Object, profileRepo.Object, predRepo.Object, prescRepo.Object, contentGrpc.Object);

        var res = await handler.Handle(
            new StartPrescriptionStageCommand(studentId, new StartPrescriptionStageRequestDto { SkillId = targetSkill, UnlockPrerequisites = true }),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal("CREATED_NEW", res.Value!.Action);
        Assert.Equal("PRESCRIPTION", res.Value.SourceType);
        Assert.True(res.Value.IsPrescriptionBoost);
        Assert.Equal(2, roadmap.Nodes.Count);
        Assert.True(roadmap.IsTeacherApproved);
        Assert.Single(res.Value.UnmasteredPrerequisites);
        Assert.Equal("IN_PROGRESS", prereqNode.Status);
        roadmapRepo.Verify(r => r.AddNodeAsync(It.IsAny<RoadmapNode>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenCompletedSkillRelapses_ShouldReopenAndCreateNextAttemptProgress()
    {
        var studentId = Guid.NewGuid();
        var skillId = Guid.NewGuid();
        var roadmapId = Guid.NewGuid();
        var nodeId = Guid.NewGuid();

        var completedNode = new RoadmapNode
        {
            NodeId = nodeId,
            RoadmapId = roadmapId,
            SkillId = skillId,
            StepOrder = 1,
            Status = "COMPLETED",
            ReopenedCount = 0
        };

        var roadmap = new LearningRoadmap
        {
            RoadmapId = roadmapId,
            StudentId = studentId,
            Status = "ACTIVE",
            IsTeacherApproved = true,
            Nodes = new List<RoadmapNode> { completedNode }
        };

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync(roadmap);

        var stageRepo = new Mock<IStageProgressRepository>();
        stageRepo.Setup(r => r.GetByStudentAndNodeAsync(studentId, nodeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StageProgress { Id = Guid.NewGuid(), StudentId = studentId, RoadmapNodeId = nodeId, AttemptNo = 1, Status = "COMPLETED" });

        StageProgress? addedProgress = null;
        stageRepo.Setup(r => r.AddAsync(It.IsAny<StageProgress>(), It.IsAny<CancellationToken>()))
            .Callback<StageProgress, CancellationToken>((p, _) => addedProgress = p)
            .Returns(Task.CompletedTask);

        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile> { new LearningProfile { StudentId = studentId, SkillId = skillId, MasteryScore = 0.45 } });

        var predRepo = new Mock<IScorePredictionRepository>();
        var prescRepo = new Mock<IScorePrescriptionRepository>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        contentGrpc.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<SkillTreeNodeDto>());

        var handler = new StartPrescriptionStageCommandHandler(
            roadmapRepo.Object, stageRepo.Object, profileRepo.Object, predRepo.Object, prescRepo.Object, contentGrpc.Object);

        var res = await handler.Handle(
            new StartPrescriptionStageCommand(studentId, new StartPrescriptionStageRequestDto { SkillId = skillId }),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal("REOPENED", res.Value!.Action);
        Assert.Equal(1, completedNode.ReopenedCount);
        Assert.Equal("IN_PROGRESS", completedNode.Status);
        Assert.Equal(2, res.Value.AttemptNo);
        Assert.NotNull(addedProgress);
        Assert.Equal(2, addedProgress!.AttemptNo);
        Assert.Equal("PREVIEW", addedProgress.CurrentStep);
    }

    [Fact]
    public async Task Handle_WhenUnmasteredPrerequisiteAndSuccessorExist_ShouldUnlockOnlyPrereqAndLockTargetAndSuccessor()
    {
        var studentId = Guid.NewGuid();
        var prereqSkillId = Guid.NewGuid();
        var targetSkillId = Guid.NewGuid();
        var succSkillId = Guid.NewGuid();
        var roadmapId = Guid.NewGuid();

        var roadmap = new LearningRoadmap
        {
            RoadmapId = roadmapId,
            StudentId = studentId,
            Status = "ACTIVE",
            IsTeacherApproved = true,
            Nodes = new List<RoadmapNode>()
        };

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync(roadmap);

        var stageRepo = new Mock<IStageProgressRepository>();
        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile>
            {
                new LearningProfile { StudentId = studentId, SkillId = prereqSkillId, MasteryScore = 0.40 },
                new LearningProfile { StudentId = studentId, SkillId = targetSkillId, MasteryScore = 0.30 }
            });

        var predRepo = new Mock<IScorePredictionRepository>();
        var prescRepo = new Mock<IScorePrescriptionRepository>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        contentGrpc.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new SkillTreeNodeDto(prereqSkillId, "Nền tảng A", 0.3, new List<Guid>(), DomainCode: "DOM_MATH", SubjectName: "Toán", ChapterName: "Chương 1", LessonName: "Bài 1"),
                new SkillTreeNodeDto(targetSkillId, "Toa bù điểm B", 0.5, new List<Guid> { prereqSkillId }, DomainCode: "DOM_MATH", SubjectName: "Toán", ChapterName: "Chương 1", LessonName: "Bài 2"),
                new SkillTreeNodeDto(succSkillId, "Kế tiếp C", 0.5, new List<Guid> { targetSkillId }, DomainCode: "DOM_MATH", SubjectName: "Toán", ChapterName: "Chương 1", LessonName: "Bài 3")
            });

        var handler = new StartPrescriptionStageCommandHandler(
            roadmapRepo.Object, stageRepo.Object, profileRepo.Object, predRepo.Object, prescRepo.Object, contentGrpc.Object);

        var res = await handler.Handle(
            new StartPrescriptionStageCommand(studentId, new StartPrescriptionStageRequestDto { SkillId = targetSkillId, UnlockPrerequisites = true }),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.True(res.Value!.TargetNodeLocked);
        Assert.Equal("DOM_MATH", res.Value.DomainCode);

        var prereqNode = roadmap.Nodes.Single(n => n.SkillId == prereqSkillId);
        var targetNode = roadmap.Nodes.Single(n => n.SkillId == targetSkillId);
        var succNode = roadmap.Nodes.Single(n => n.SkillId == succSkillId);

        Assert.Equal("IN_PROGRESS", prereqNode.Status);
        Assert.Equal("LOCKED", targetNode.Status);
        Assert.Equal("LOCKED", succNode.Status);
        Assert.Equal(prereqNode.NodeId, res.Value.RecommendedStartNodeId);
    }

    [Fact]
    public async Task Handle_WhenNoExplicitPrerequisitesExist_ShouldUnlockTargetWithoutCreatingFakeAlphabeticalLinks()
    {
        var studentId = Guid.NewGuid();
        var unrelatedPrevSkillId = Guid.NewGuid();
        var targetSkillId = Guid.NewGuid();
        var roadmapId = Guid.NewGuid();

        var roadmap = new LearningRoadmap
        {
            RoadmapId = roadmapId,
            StudentId = studentId,
            Status = "ACTIVE",
            IsTeacherApproved = true,
            Nodes = new List<RoadmapNode>()
        };

        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync(roadmap);

        var stageRepo = new Mock<IStageProgressRepository>();
        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile>
            {
                new LearningProfile { StudentId = studentId, SkillId = targetSkillId, MasteryScore = 0.35 }
            });

        var predRepo = new Mock<IScorePredictionRepository>();
        var prescRepo = new Mock<IScorePrescriptionRepository>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        contentGrpc.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new SkillTreeNodeDto(unrelatedPrevSkillId, "Bài A không liên quan", 0.3, new List<Guid>(), DomainCode: "DOM_NAT_SCI", SubjectName: "Sinh học", ChapterName: "Chương 1", LessonName: "Bài 1"),
                new SkillTreeNodeDto(targetSkillId, "Bài B độc lập", 0.5, new List<Guid>(), DomainCode: "DOM_NAT_SCI", SubjectName: "Sinh học", ChapterName: "Chương 1", LessonName: "Bài 2")
            });

        var handler = new StartPrescriptionStageCommandHandler(
            roadmapRepo.Object, stageRepo.Object, profileRepo.Object, predRepo.Object, prescRepo.Object, contentGrpc.Object);

        var res = await handler.Handle(
            new StartPrescriptionStageCommand(studentId, new StartPrescriptionStageRequestDto { SkillId = targetSkillId, UnlockPrerequisites = true }),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.False(res.Value!.TargetNodeLocked);
        Assert.Empty(res.Value.UnmasteredPrerequisites);
        var onlyNode = Assert.Single(roadmap.Nodes);
        Assert.Equal("IN_PROGRESS", onlyNode.Status);
        Assert.Equal(targetSkillId, onlyNode.SkillId);
    }
}
