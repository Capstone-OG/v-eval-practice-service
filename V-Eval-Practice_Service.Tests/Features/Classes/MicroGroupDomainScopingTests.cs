using System;
using System.Collections.Generic;
using V_Eval_Practice_Service.Application.Common.Graph;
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
}

