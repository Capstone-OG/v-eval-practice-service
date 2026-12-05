using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Classes.Commands.AssignGroupWorksheet;
using V_Eval_Practice_Service.Application.Features.Classes.Queries.GetStudentMicroWorksheets;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Classes;

public class MicroGroupDomainScopingTests
{
    [Theory]
    [InlineData("DOM_LANG", "DOM_LANG")]
    [InlineData("Sử dụng Ngôn ngữ - Cơ bản 01", "DOM_LANG")]
    [InlineData("Ngữ văn", "DOM_LANG")]
    [InlineData("Toán học & Tư duy Logic", "DOM_MATH")]
    [InlineData("Tư duy Logic & Phân tích số liệu", "DOM_MATH")]
    [InlineData("Toán · Tối ưu hóa lộ trình", "DOM_MATH")]
    [InlineData("Vật lý", "DOM_NAT_SCI")]
    [InlineData("Khoa học Xã hội", "DOM_SOC_SCI")]
    [InlineData("GENERAL", null)]
    [InlineData("", null)]
    public void NormalizeDomainCode_MapsExpectedDomains(string input, string? expected)
    {
        Assert.Equal(expected, MicroGroupDomainHelper.NormalizeDomainCode(input));
    }

    [Fact]
    public void BuildGroupDtos_RebuildsStaleCrossDomainTitlesFromFilteredSkills()
    {
        var mathSkill1 = Guid.NewGuid();
        var mathSkill2 = Guid.NewGuid();
        var englishSkill = Guid.NewGuid();
        var studentId = Guid.NewGuid();

        var skillNameMap = new Dictionary<Guid, string>
        {
            [mathSkill1] = "Bài toán tối ưu thực tiễn",
            [mathSkill2] = "Biểu diễn miền nghiệm BPT",
            [englishSkill] = "Pattern 1: Core Grammar Mastery"
        };

        var skillDomainMap = new Dictionary<Guid, string>
        {
            [mathSkill1] = "DOM_MATH",
            [mathSkill2] = "DOM_MATH",
            [englishSkill] = "DOM_LANG"
        };

        var staleGroup = new ClassGroup
        {
            GroupId = Guid.NewGuid(),
            ClassId = Guid.NewGuid(),
            GroupName = "Nhóm 01 - Bàn trọng tâm: Pattern 1: Core Grammar Mastery & Bài toán tối ưu thực tiễn",
            FocusArea = "Pattern 1: Core Grammar Mastery & Bài toán tối ưu thực tiễn",
            CommonWeakSkillIds = System.Text.Json.JsonSerializer.Serialize(new[]
            {
                englishSkill.ToString(),
                mathSkill1.ToString(),
                mathSkill2.ToString()
            }),
            RecommendedWorksheetTitle = "Phiếu bài tập vi mô: Pattern 1: Core Grammar Mastery",
            Members = new List<ClassGroupMember>
            {
                new() { GroupMemberId = Guid.NewGuid(), StudentId = studentId, JoinedAt = DateTime.UtcNow }
            }
        };

        var dtos = MicroGroupDomainHelper.BuildGroupDtos(
            new[] { staleGroup },
            new Dictionary<Guid, string> { [studentId] = "Vũ Bảo Hân" },
            new Dictionary<Guid, List<LearningProfile>>(),
            skillNameMap,
            skillDomainMap,
            "DOM_MATH"
        );

        Assert.Single(dtos);
        Assert.DoesNotContain("Pattern 1", dtos[0].GroupName);
        Assert.DoesNotContain("Pattern 1", dtos[0].FocusArea);
        Assert.Contains("Bài toán tối ưu thực tiễn", dtos[0].FocusArea);
        Assert.Equal(2, dtos[0].CommonWeakSkillIds.Count);
    }

    [Fact]
    public void ResolveEffectiveDomainCode_PrioritizesClassDomainOrTeacherSpecialty()
    {
        var cls = new Class
        {
            ClassId = Guid.NewGuid(),
            Name = "Lớp Nền tảng 01",
            DomainCode = null
        };

        string? resolvedFromTeacher = MicroGroupDomainHelper.ResolveEffectiveDomainCode(
            explicitDomainCode: null,
            targetClass: cls,
            teacherSpecialty: "Sử dụng Ngôn ngữ",
            focusSkillId: null,
            skillDomainMap: new Dictionary<Guid, string>()
        );

        Assert.Equal("DOM_LANG", resolvedFromTeacher);

        cls.DomainCode = "DOM_MATH";
        string? resolvedFromClass = MicroGroupDomainHelper.ResolveEffectiveDomainCode(
            explicitDomainCode: null,
            targetClass: cls,
            teacherSpecialty: "Sử dụng Ngôn ngữ",
            focusSkillId: null,
            skillDomainMap: new Dictionary<Guid, string>()
        );

        Assert.Equal("DOM_MATH", resolvedFromClass);
    }

    [Fact]
    public void FilterProfilesByDomain_ExcludesCrossDomainSkills()
    {
        var langSkill = Guid.NewGuid();
        var mathSkill = Guid.NewGuid();
        var physSkill = Guid.NewGuid();

        var skillDomainMap = new Dictionary<Guid, string>
        {
            [langSkill] = "DOM_LANG",
            [mathSkill] = "DOM_MATH",
            [physSkill] = "DOM_NAT_SCI"
        };

        var profiles = new List<LearningProfile>
        {
            new() { StudentId = Guid.NewGuid(), SkillId = langSkill, MasteryScore = 0.42 },
            new() { StudentId = Guid.NewGuid(), SkillId = mathSkill, MasteryScore = 0.15 },
            new() { StudentId = Guid.NewGuid(), SkillId = physSkill, MasteryScore = 0.20 }
        };

        var filtered = MicroGroupDomainHelper.FilterProfilesByDomain(profiles, "DOM_LANG", skillDomainMap);

        Assert.Single(filtered);
        Assert.Equal(langSkill, filtered[0].SkillId);
    }

    [Fact]
    public void Partition_WithTargetDomainAndNoWeakSkills_FallsBackToTargetDomainLabel()
    {
        var clusterer = new ClassMicroClusterer();
        var students = new List<StudentSkillProfileItem>();
        for (int i = 0; i < 4; i++)
        {
            students.Add(new StudentSkillProfileItem
            {
                StudentId = Guid.NewGuid(),
                DomainFeatures = new[] { 0.65, 0.10, 0.10, 0.10 } // Even if Math/Sci look lower, DOM_LANG must be used
            });
        }

        var groups = clusterer.Partition(
            students,
            skillNameMap: new Dictionary<Guid, string>(),
            preferredGroupSize: 4,
            targetDomainCode: "DOM_LANG"
        );

        Assert.Single(groups);
        Assert.Equal("Ngôn ngữ & Đọc hiểu", groups[0].FocusArea);
    }

    [Fact]
    public void Partition_WithExplicitFocusSkill_SupportsSmallTargetedGroup()
    {
        var clusterer = new ClassMicroClusterer();
        var focusId = Guid.NewGuid();
        var students = new List<StudentSkillProfileItem>
        {
            new() { StudentId = Guid.NewGuid(), DomainFeatures = new[] { 0.35, 0.0, 0.0, 0.0 } },
            new() { StudentId = Guid.NewGuid(), DomainFeatures = new[] { 0.40, 0.0, 0.0, 0.0 } }
        };

        var groups = clusterer.Partition(
            students,
            skillNameMap: new Dictionary<Guid, string> { [focusId] = "Đọc hiểu văn bản thông tin" },
            preferredGroupSize: 4,
            targetDomainCode: "DOM_LANG",
            focusSkillId: focusId,
            focusSkillName: "Đọc hiểu văn bản thông tin"
        );

        Assert.Single(groups);
        Assert.Equal("Đọc hiểu văn bản thông tin", groups[0].FocusArea);
        Assert.Contains(focusId, groups[0].WeakSkillIds);
        Assert.Equal(2, groups[0].StudentIds.Count);
    }

    [Fact]
    public async Task AssignGroupWorksheet_ForwardsBloomRangeToContentAndPersistsExamId()
    {
        var classId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var skillId = Guid.NewGuid();
        var generatedExamId = Guid.NewGuid();

        var group = new ClassGroup
        {
            GroupId = groupId,
            ClassId = classId,
            GroupName = "Nhóm 01 - Bàn trọng tâm: Đọc hiểu Suy luận",
            FocusArea = "Đọc hiểu Suy luận",
            CommonWeakSkillIds = $"[\"{skillId}\"]",
            RecommendedWorksheetTitle = "Phiếu bài tập vi mô: Củng cố Đọc hiểu Suy luận",
            Members = new List<ClassGroupMember>()
        };

        var repoMock = new Mock<IClassGroupRepository>();
        repoMock.Setup(r => r.GetGroupByIdAsync(groupId, It.IsAny<CancellationToken>())).ReturnsAsync(group);
        repoMock.Setup(r => r.AssignWorksheetAsync(groupId, generatedExamId.ToString(), "Phiếu mức Trung bình", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        CreateAdaptiveQuizRequest? capturedReq = null;
        var contentMock = new Mock<IContentHttpClient>();
        contentMock.Setup(c => c.CreateAdaptiveQuizAsync(It.IsAny<CreateAdaptiveQuizRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateAdaptiveQuizRequest, CancellationToken>((req, _) => capturedReq = req)
            .ReturnsAsync(new CreateAdaptiveQuizResponse(
                generatedExamId,
                "Phiếu mức Trung bình",
                10,
                5,
                "QUIZ",
                new List<Guid> { skillId },
                DateTime.UtcNow,
                "OK"));

        var handler = new AssignGroupWorksheetCommandHandler(
            repoMock.Object,
            contentMock.Object,
            NullLogger<AssignGroupWorksheetCommandHandler>.Instance);

        var result = await handler.Handle(
            new AssignGroupWorksheetCommand(classId, groupId, null, "Phiếu mức Trung bình", 5, MinBloomLevel: 2, MaxBloomLevel: 3),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(generatedExamId.ToString(), result.Value.AssignedWorksheetId);
        Assert.NotNull(capturedReq);
        Assert.Equal(2, capturedReq!.MinBloomLevel);
        Assert.Equal(3, capturedReq.MaxBloomLevel);
        Assert.Equal(5, capturedReq.QuestionCount);
    }

    [Fact]
    public async Task GetStudentMicroWorksheets_ReturnsAssignedWorksheetsWithResolvedSkillNames()
    {
        var studentId = Guid.NewGuid();
        var classId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var skillId = Guid.NewGuid();
        var examId = Guid.NewGuid().ToString();

        var assignedGroup = new ClassGroup
        {
            GroupId = groupId,
            ClassId = classId,
            GroupName = "Nhóm 01 - Bàn trọng tâm: Đọc hiểu Suy luận",
            FocusArea = "Đọc hiểu Suy luận",
            CommonWeakSkillIds = $"[\"{skillId}\"]",
            AssignedWorksheetId = examId,
            AssignedWorksheetTitle = "Phiếu bài tập vi mô: Củng cố Đọc hiểu Suy luận",
            WorksheetAssignedAt = DateTime.UtcNow,
            Class = new Class
            {
                ClassId = classId,
                Name = "Sử dụng Ngôn ngữ - Cơ bản 01",
                DomainCode = "DOM_LANG"
            }
        };

        var repoMock = new Mock<IClassGroupRepository>();
        repoMock.Setup(r => r.GetAssignedGroupsByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassGroup> { assignedGroup });

        var contentGrpcMock = new Mock<IContentGrpcClient>();
        contentGrpcMock.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new(
                    SkillId: skillId,
                    Name: "Đọc hiểu Suy luận",
                    Weight: 1.0,
                    PrerequisiteIds: Array.Empty<Guid>(),
                    DomainName: "Sử dụng Ngôn ngữ",
                    DomainCode: "DOM_LANG",
                    Level: "PATTERN",
                    SubjectName: "Ngữ văn")
            });

        var handler = new GetStudentMicroWorksheetsQueryHandler(
            repoMock.Object,
            contentGrpcMock.Object,
            NullLogger<GetStudentMicroWorksheetsQueryHandler>.Instance);

        var result = await handler.Handle(new GetStudentMicroWorksheetsQuery(studentId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value);
        Assert.Equal(examId, result.Value[0].AssignedWorksheetId);
        Assert.Equal("Sử dụng Ngôn ngữ - Cơ bản 01", result.Value[0].ClassName);
        Assert.Contains("Đọc hiểu Suy luận", result.Value[0].CommonWeakSkillNames);
    }
}

