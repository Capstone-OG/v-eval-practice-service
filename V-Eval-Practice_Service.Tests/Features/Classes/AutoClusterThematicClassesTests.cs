using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Classes.Commands.AutoClusterThematicClasses;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Classes;

public class AutoClusterThematicClassesTests
{
    private static (
        AutoClusterThematicClassesCommandHandler Handler,
        Mock<IClassEnrollmentRepository> EnrollmentRepo,
        Mock<ILearningProfileRepository> ProfileRepo,
        Mock<IContentGrpcClient> ContentGrpc
    ) BuildSut()
    {
        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        var profileRepo = new Mock<ILearningProfileRepository>();
        var contentGrpc = new Mock<IContentGrpcClient>();
        var kmeans = new Mock<IStudentKMeansClusterer>();
        var logger = new Mock<ILogger<AutoClusterThematicClassesCommandHandler>>();

        enrollmentRepo
            .Setup(r => r.GetActiveDomainClassesWithStudentsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid ClassId, string ClassName, string DomainCode, List<Guid> StudentIds)>());

        var handler = new AutoClusterThematicClassesCommandHandler(
            enrollmentRepo.Object,
            profileRepo.Object,
            contentGrpc.Object,
            kmeans.Object,
            logger.Object);

        return (handler, enrollmentRepo, profileRepo, contentGrpc);
    }

    [Fact]
    public async Task Handle_WhenManagerCampusDoesNotMatchTargetCampus_ShouldReturnForbidden()
    {
        var (handler, _, _, _) = BuildSut();
        var cmd = new AutoClusterThematicClassesCommand(
            CampusId: Guid.NewGuid(),
            ManagerCampusId: Guid.NewGuid());

        var res = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Campus.AccessDenied", res.Error.Code);
    }

    [Theory]
    [InlineData(0, 20, "Cohort.InvalidMinCapacity")]
    [InlineData(5, 25, "Cohort.InvalidMaxCapacity")]
    [InlineData(10, 5, "Cohort.InvalidMaxCapacity")]
    public async Task Handle_WhenCapacityBoundsAreInvalid_ShouldReturnValidationError(int minCap, int maxCap, string expectedCode)
    {
        var (handler, _, _, _) = BuildSut();
        var cmd = new AutoClusterThematicClassesCommand(
            CampusId: Guid.NewGuid(),
            MinCapacity: minCap,
            MaxCapacity: maxCap);

        var res = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal(expectedCode, res.Error.Code);
    }

    [Fact]
    public async Task Handle_WhenCampusHasNoStudents_ShouldReturnNotFound()
    {
        var (handler, enrollmentRepo, _, _) = BuildSut();
        var campusId = Guid.NewGuid();
        enrollmentRepo
            .Setup(r => r.GetEnrolledStudentIdsByCampusIdAsync(campusId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid>());

        var res = await handler.Handle(new AutoClusterThematicClassesCommand(campusId), CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Campus.NoStudents", res.Error.Code);
    }

    [Fact]
    public async Task Handle_DryRun_ShouldStratify4DomainsBy3TiersExcludeUndiagnosedAndComputeWcss()
    {
        var (handler, enrollmentRepo, profileRepo, contentGrpc) = BuildSut();
        var campusId = Guid.NewGuid();
        var mathSkill = Guid.NewGuid();
        var langSkill = Guid.NewGuid();
        var natSkill = Guid.NewGuid();
        var socSkill = Guid.NewGuid();

        // 5 Foundation students (<0.50), 1 Accelerated (0.60), 1 Advanced (0.85), 1 Undiagnosed
        var students = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToList();
        var undiagnosed = students[7];

        enrollmentRepo
            .Setup(r => r.GetEnrolledStudentIdsByCampusIdAsync(campusId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(students);

        contentGrpc
            .Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new SkillTreeNodeDto(mathSkill, "Toán 1", 1.0, Array.Empty<Guid>(), DomainCode: "DOM_MATH"),
                new SkillTreeNodeDto(langSkill, "Ngôn ngữ 1", 1.0, Array.Empty<Guid>(), DomainCode: "DOM_LANG"),
                new SkillTreeNodeDto(natSkill, "KHTN 1", 1.0, Array.Empty<Guid>(), DomainCode: "DOM_NAT_SCI"),
                new SkillTreeNodeDto(socSkill, "KHXH 1", 1.0, Array.Empty<Guid>(), DomainCode: "DOM_SOC_SCI")
            });

        var profiles = new List<LearningProfile>();
        for (int i = 0; i < 5; i++)
        {
            double score = 0.25 + i * 0.04; // < 0.50 -> FOUNDATION
            profiles.Add(new LearningProfile { StudentId = students[i], SkillId = mathSkill, MasteryScore = score });
            profiles.Add(new LearningProfile { StudentId = students[i], SkillId = langSkill, MasteryScore = 0.60 });
            profiles.Add(new LearningProfile { StudentId = students[i], SkillId = natSkill, MasteryScore = 0.82 });
            profiles.Add(new LearningProfile { StudentId = students[i], SkillId = socSkill, MasteryScore = 0.40 });
        }
        profiles.Add(new LearningProfile { StudentId = students[5], SkillId = mathSkill, MasteryScore = 0.62 });
        profiles.Add(new LearningProfile { StudentId = students[6], SkillId = mathSkill, MasteryScore = 0.88 });

        profileRepo
            .Setup(r => r.GetByStudentIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(profiles);

        var cmd = new AutoClusterThematicClassesCommand(
            CampusId: campusId,
            MinCapacity: 5,
            MaxCapacity: 20,
            DryRun: true);

        var res = await handler.Handle(cmd, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal(7, res.Value!.TotalStudents);
        Assert.Equal(1, res.Value.ExcludedUndiagnosedCount);
        Assert.True(res.Value.IsDryRun);

        var mathFoundation = res.Value.Clusters.Single(c => c.DomainCode == "DOM_MATH" && c.TierCode == "FOUNDATION");
        Assert.Equal(5, mathFoundation.StudentCount);
        Assert.Equal("READY", mathFoundation.ClassStatus);
        Assert.True(mathFoundation.Wcss >= 0);

        var mathAdvanced = res.Value.Clusters.Single(c => c.DomainCode == "DOM_MATH" && c.TierCode == "ADVANCED");
        Assert.Equal(1, mathAdvanced.StudentCount);
        Assert.Equal("PENDING_MIN_CAPACITY", mathAdvanced.ClassStatus);

        enrollmentRepo.Verify(r => r.CreateThematicClassWithEnrollmentsAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenTierExceedsMaxCapacity20_ShouldSplitIntoOverflowClass()
    {
        var (handler, enrollmentRepo, profileRepo, contentGrpc) = BuildSut();
        var campusId = Guid.NewGuid();
        var mathSkill = Guid.NewGuid();

        var students = Enumerable.Range(0, 22).Select(_ => Guid.NewGuid()).ToList();
        enrollmentRepo
            .Setup(r => r.GetEnrolledStudentIdsByCampusIdAsync(campusId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(students);

        contentGrpc
            .Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new SkillTreeNodeDto(mathSkill, "Toán 1", 1.0, Array.Empty<Guid>(), DomainCode: "DOM_MATH")
            });

        var profiles = students.Select((sid, idx) => new LearningProfile
        {
            StudentId = sid,
            SkillId = mathSkill,
            MasteryScore = 0.20 + (idx % 5) * 0.05 // All < 0.50 -> FOUNDATION
        }).ToList();

        profileRepo
            .Setup(r => r.GetByStudentIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(profiles);

        var res = await handler.Handle(
            new AutoClusterThematicClassesCommand(campusId, MinCapacity: 5, MaxCapacity: 20, DryRun: true, IncludeEmptyClasses: false),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        var mathFoundClasses = res.Value!.Clusters
            .Where(c => c.DomainCode == "DOM_MATH" && c.TierCode == "FOUNDATION")
            .OrderByDescending(c => c.StudentCount)
            .ToList();

        Assert.Equal(2, mathFoundClasses.Count);
        Assert.Equal(20, mathFoundClasses[0].StudentCount);
        Assert.Equal("READY", mathFoundClasses[0].ClassStatus);
        Assert.Equal(2, mathFoundClasses[1].StudentCount);
        Assert.Equal("PENDING_MIN_CAPACITY", mathFoundClasses[1].ClassStatus);
    }
}
