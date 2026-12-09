using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Features.Classes.Commands.AssignGroupWorksheet;
using V_Eval_Practice_Service.Application.Features.Classes.Commands.MoveMicroGroupMember;
using V_Eval_Practice_Service.Application.Features.Classes.Commands.ScheduleMicroGroupRemedial;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;
using V_Eval_Practice_Service.Application.Features.Classes.Queries.GetClassHeatmap;
using V_Eval_Practice_Service.Application.Features.Classes.Queries.GetRemedialSessions;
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

    [Fact]
    public async Task LoadScopedClassSkillProfiles_IgnoresOffClassProfilesAndMatchesHeatmapCells()
    {
        var classId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var classSkill1 = Guid.NewGuid();
        var classSkill2 = Guid.NewGuid();
        var offClassSkill = Guid.NewGuid();

        var skillDomainMap = new Dictionary<Guid, string>
        {
            [classSkill1] = StudentKMeansClusterer.CodeNatSci,
            [classSkill2] = StudentKMeansClusterer.CodeNatSci,
            [offClassSkill] = StudentKMeansClusterer.CodeNatSci
        };
        var skillNameMap = new Dictionary<Guid, string>
        {
            [classSkill1] = "Áp dụng định luật I nhiệt động lực học",
            [classSkill2] = "Ăn mòn hoá học",
            [offClassSkill] = "Điện dung tụ điện"
        };

        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        heatmapRepo.Setup(r => r.GetSummariesByClassIdAsync(classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassHeatmapSummary>
            {
                new() { ClassId = classId, SkillId = classSkill1, SkillName = "Nhiệt động lực học", DomainCode = StudentKMeansClusterer.CodeNatSci },
                new() { ClassId = classId, SkillId = classSkill2, SkillName = "Ăn mòn hoá học", DomainCode = StudentKMeansClusterer.CodeNatSci }
            });
        heatmapRepo.Setup(r => r.GetHeatmapsByClassIdAsync(classId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassSkillHeatmap>
            {
                new() { ClassId = classId, StudentId = studentId, SkillId = classSkill1, PltValue = 0.32, DomainCode = StudentKMeansClusterer.CodeNatSci },
                new() { ClassId = classId, StudentId = studentId, SkillId = classSkill2, PltValue = 0.77, DomainCode = StudentKMeansClusterer.CodeNatSci }
            });

        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile>
            {
                new() { StudentId = studentId, SkillId = offClassSkill, MasteryScore = 0.05 } // Kỹ năng ngoài lớp không được kéo % lớp xuống 15%
            });

        var (profilesByStudent, allowedSkillIds) = await MicroGroupDomainHelper.LoadScopedClassSkillProfilesAsync(
            classId,
            new[] { studentId },
            StudentKMeansClusterer.CodeNatSci,
            skillDomainMap,
            profileRepo.Object,
            heatmapRepo.Object,
            CancellationToken.None);

        Assert.Equal(2, allowedSkillIds.Count);
        Assert.DoesNotContain(offClassSkill, allowedSkillIds);
        Assert.Equal(2, profilesByStudent[studentId].Count);

        var staleGroup = new ClassGroup
        {
            GroupId = Guid.NewGuid(),
            ClassId = classId,
            GroupName = "Nhóm 01 - Bàn trọng tâm: Điện dung tụ điện",
            FocusArea = "Điện dung tụ điện",
            CommonWeakSkillIds = System.Text.Json.JsonSerializer.Serialize(new[] { offClassSkill.ToString(), classSkill1.ToString() }),
            Members = new List<ClassGroupMember> { new() { StudentId = studentId, GroupMemberId = Guid.NewGuid() } }
        };

        var dtos = MicroGroupDomainHelper.BuildGroupDtos(
            new[] { staleGroup },
            new Dictionary<Guid, string> { [studentId] = "Trần Ngọc Khánh Vy" },
            profilesByStudent,
            skillNameMap,
            skillDomainMap,
            StudentKMeansClusterer.CodeNatSci,
            allowedSkillIds);

        Assert.Single(dtos);
        Assert.Equal(0.55, dtos[0].Members[0].Mastery); // (0.32 + 0.77) / 2 = 0.545 -> 0.55 thay vì bị kéo bởi 0.05 ngoài lớp
        Assert.Equal(0.32, dtos[0].Members[0].FocusMastery); // Mức làm chủ đúng trên chuyên đề trọng tâm đang yếu
        Assert.DoesNotContain("Điện dung", dtos[0].FocusArea);
        Assert.Contains("Áp dụng định luật I nhiệt động lực học", dtos[0].FocusArea);
    }

    [Fact]
    public void Partition_AlignsStrugglingStudentsWithWeakSkillAndSeparatesHighTierGroup()
    {
        var skill1 = Guid.NewGuid(); // Cột yếu nhất lớp < 50% ở 6 bạn yếu
        var skill2 = Guid.NewGuid();
        var skill3 = Guid.NewGuid();
        var skillNameMap = new Dictionary<Guid, string>
        {
            [skill1] = "Áp dụng định luật I nhiệt động lực học",
            [skill2] = "Ăn mòn hoá học",
            [skill3] = "Bảo toàn electron"
        };

        var students = new List<StudentSkillProfileItem>();
        var weakIds = new HashSet<Guid>();
        for (int i = 0; i < 6; i++)
        {
            var id = Guid.NewGuid();
            weakIds.Add(id);
            students.Add(new StudentSkillProfileItem
            {
                StudentId = id,
                DomainFeatures = new[] { 0.0, 0.0, 0.52, 0.0 },
                SkillScores = new Dictionary<Guid, double>
                {
                    [skill1] = 0.32 + i * 0.03, // 32% .. 47%
                    [skill2] = 0.55,
                    [skill3] = 0.65
                }
            });
        }
        var strongIds = new HashSet<Guid>();
        for (int i = 0; i < 6; i++)
        {
            var id = Guid.NewGuid();
            strongIds.Add(id);
            students.Add(new StudentSkillProfileItem
            {
                StudentId = id,
                DomainFeatures = new[] { 0.0, 0.0, 0.73, 0.0 },
                SkillScores = new Dictionary<Guid, double>
                {
                    [skill1] = 0.54 + i * 0.02, // 54% .. 64%
                    [skill2] = 0.75,
                    [skill3] = 0.88
                }
            });
        }

        var clusterer = new ClassMicroClusterer();
        var groups = clusterer.Partition(
            students,
            skillNameMap,
            preferredGroupSize: 4,
            targetDomainCode: StudentKMeansClusterer.CodeNatSci);

        Assert.Equal(3, groups.Count);
        // Nhóm yếu nhất (Nhóm 01) phải chứa các bạn yếu nhất và nhận đúng trọng tâm Định luật I nhiệt động lực học
        Assert.Contains(groups[0].StudentIds, id => weakIds.Contains(id));
        Assert.Contains("Áp dụng định luật I nhiệt động lực học", groups[0].FocusArea);
        // Nhóm cao nhất (Nhóm 03) chứa các bạn 70%+ và không lấy nhầm tên bàn trọng tâm yếu nhất lớp
        Assert.True(groups[2].StudentIds.All(id => strongIds.Contains(id)));
        Assert.DoesNotContain("Áp dụng định luật I", groups[2].FocusArea);
    }

    [Fact]
    public void Partition_PrioritizesLowestCriticalSkillStudentsOverSparseOrHigherAvgProfiles()
    {
        var skill1 = Guid.NewGuid(); // Chuyên đề đỏ: Định luật I nhiệt động lực học
        var skill2 = Guid.NewGuid();
        var skill3 = Guid.NewGuid();
        var skill4 = Guid.NewGuid();
        var skill5 = Guid.NewGuid();
        var skill6 = Guid.NewGuid();

        var skillNameMap = new Dictionary<Guid, string>
        {
            [skill1] = "Áp dụng định luật I nhiệt động lực học $\\Delta U = A + Q$",
            [skill2] = "Ăn mòn hoá học",
            [skill3] = "Bảo toàn electron",
            [skill4] = "Van't Hoff",
            [skill5] = "Le Chatelier",
            [skill6] = "Tốc độ phản ứng"
        };

        StudentSkillProfileItem MakeStudent(Guid id, double s1, double s2, double s3, double s4, double s5, double s6) => new()
        {
            StudentId = id,
            DomainFeatures = new[] { 0.0, 0.0, (s1 + s2 + s3 + s4 + s5 + s6) / 6.0, 0.0 },
            SkillScores = new Dictionary<Guid, double>
            {
                [skill1] = s1,
                [skill2] = s2,
                [skill3] = s3,
                [skill4] = s4,
                [skill5] = s5,
                [skill6] = s6
            }
        };

        var vy = Guid.NewGuid();    // 32% ở skill1 nhưng TB 64% -> trước đây bị đẩy khỏi Nhóm 01
        var truc = Guid.NewGuid();  // 35% ở skill1, TB 62%
        var quynh = Guid.NewGuid(); // 36% ở skill1, TB 61%
        var diep = Guid.NewGuid();  // 41% ở skill1, TB 62%
        var han = Guid.NewGuid();   // 43% ở skill1 nhưng TB 63% -> trước đây bị đẩy khỏi Nhóm 01
        var nguyen = Guid.NewGuid(); // 47% ở skill1, TB 62%
        var nguyenVanA = Guid.NewGuid(); // Chỉ có 1 kỹ năng 50% (chưa bị đỏ < 50%), TB 50%
        var huy = Guid.NewGuid();
        var thaoVy = Guid.NewGuid();
        var yenNhi = Guid.NewGuid();
        var giaHan = Guid.NewGuid();
        var anhKiet = Guid.NewGuid();
        var phuongNghi = Guid.NewGuid();
        var thienAn = Guid.NewGuid();

        var students = new List<StudentSkillProfileItem>
        {
            MakeStudent(quynh, 0.36, 0.55, 0.72, 0.63, 0.71, 0.67),
            MakeStudent(nguyen, 0.47, 0.71, 0.53, 0.64, 0.74, 0.60),
            MakeStudent(truc, 0.35, 0.72, 0.55, 0.62, 0.67, 0.79),
            MakeStudent(diep, 0.41, 0.55, 0.63, 0.73, 0.70, 0.71),
            MakeStudent(han, 0.43, 0.52, 0.65, 0.69, 0.77, 0.74),
            MakeStudent(vy, 0.32, 0.77, 0.72, 0.59, 0.76, 0.66),
            MakeStudent(huy, 0.50, 0.64, 0.64, 0.64, 0.68, 0.73),
            MakeStudent(thaoVy, 0.58, 0.63, 0.70, 0.64, 0.60, 0.78),
            MakeStudent(yenNhi, 0.57, 0.76, 0.71, 0.72, 0.67, 0.73),
            MakeStudent(giaHan, 0.56, 0.66, 0.69, 0.78, 0.68, 0.84),
            MakeStudent(anhKiet, 0.54, 0.70, 0.66, 0.72, 0.67, 0.94),
            MakeStudent(phuongNghi, 0.52, 0.71, 0.70, 0.69, 0.75, 0.96),
            MakeStudent(thienAn, 0.70, 0.77, 0.74, 0.67, 0.71, 0.89),
            new()
            {
                StudentId = nguyenVanA,
                DomainFeatures = new[] { 0.0, 0.0, 0.50, 0.0 },
                SkillScores = new Dictionary<Guid, double> { [skill2] = 0.50 }
            }
        };

        var clusterer = new ClassMicroClusterer();
        var groups = clusterer.Partition(
            students,
            skillNameMap,
            preferredGroupSize: 5,
            targetDomainCode: StudentKMeansClusterer.CodeNatSci);

        Assert.Equal(3, groups.Count);
        // Nhóm 01 (5 em) phải gom đủ 5 em có điểm hổng nặng nhất (< 45%) thay vì bị Nguyễn Văn A chiếm chỗ
        Assert.Equal(5, groups[0].StudentIds.Count);
        Assert.Contains(vy, groups[0].StudentIds);
        Assert.Contains(truc, groups[0].StudentIds);
        Assert.Contains(quynh, groups[0].StudentIds);
        Assert.Contains(diep, groups[0].StudentIds);
        Assert.Contains(han, groups[0].StudentIds);
        Assert.DoesNotContain(nguyenVanA, groups[0].StudentIds);
        Assert.Equal(vy, groups[0].StudentIds[0]); // Vy (32%) yếu nhất được xếp đầu Nhóm 01

        // Nhóm 03 (4 em) phải là nhóm giỏi nhất (70% - 75%)
        Assert.Equal(4, groups[2].StudentIds.Count);
        Assert.Contains(thienAn, groups[2].StudentIds);
        Assert.Contains(phuongNghi, groups[2].StudentIds);
    }

    [Fact]
    public void Partition_PrioritizesClassSharedWeakSkillsOverSingleStudentSparseNoise()
    {
        var sharedWeakSkill = Guid.NewGuid();
        var sparseSkills = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToList();
        var skillNameMap = new Dictionary<Guid, string>
        {
            [sharedWeakSkill] = "Bài toán tối ưu thực tiễn ứng dụng GTLN - GTNN"
        };
        foreach (var sp in sparseSkills)
        {
            skillNameMap[sp] = $"Chuyên đề lẻ {sp.ToString()[..4]}";
        }

        // 11 học sinh đúng như lớp Toán & Tư duy Logic - Tăng tốc 01
        var students = new List<StudentSkillProfileItem>();
        var coreWeakIds = new List<Guid>();
        double[] sharedScores = { 0.34, 0.37, 0.39, 0.41, 0.47, 0.50, 0.53, 0.55, 0.62, 0.68, 0.73 };

        for (int i = 0; i < sharedScores.Length; i++)
        {
            var id = Guid.NewGuid();
            if (sharedScores[i] < 0.50) coreWeakIds.Add(id);
            var scores = new Dictionary<Guid, double> { [sharedWeakSkill] = sharedScores[i] };
            // 2 bạn có thêm các ô 0% lẻ chỉ riêng 1 em làm (không đại diện cả lớp)
            if (i == 0)
            {
                foreach (var sp in sparseSkills.Take(6)) scores[sp] = 0.0;
            }
            else if (i == 9)
            {
                // Bạn này giỏi chuyên đề chung (68%) nhưng chạm 1 chuyên đề lẻ = 5%
                scores[sparseSkills[7]] = 0.05;
            }

            students.Add(new StudentSkillProfileItem
            {
                StudentId = id,
                DomainFeatures = new[] { 0.0, sharedScores[i], 0.0, 0.0 },
                SkillScores = scores
            });
        }

        var clusterer = new ClassMicroClusterer();
        var groups = clusterer.Partition(
            students,
            skillNameMap,
            preferredGroupSize: 4,
            targetDomainCode: StudentKMeansClusterer.CodeMath);

        // Bắt buộc chia 11 học sinh thành 3 bàn chuẩn 3–5 bạn/bàn, KHÔNG bao giờ ra bàn 2 bạn
        Assert.Equal(3, groups.Count);
        Assert.Equal(11, groups.Sum(g => g.StudentIds.Count));
        Assert.All(groups, g => Assert.InRange(g.StudentIds.Count, 3, 5));

        // Nhóm 01 phải gom 4 em yếu nhất ở chuyên đề chung thay vì bị chuyên đề lẻ 5% kéo bạn 68% vào
        Assert.True(groups[0].StudentIds.All(id => coreWeakIds.Contains(id)));
        Assert.Contains("Bài toán tối ưu thực tiễn", groups[0].FocusArea);
    }

    [Fact]
    public async Task GetClassHeatmap_DoesNotEscalateSparseSingleStudentZeroToCriticalRed()
    {
        var classId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var coreWeakSkill = Guid.NewGuid();
        var sparseZeroSkill = Guid.NewGuid();
        var studentIds = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToList();

        var enrollments = studentIds.Select(sid => new ClassEnrollment
        {
            EnrollmentId = Guid.NewGuid(),
            ClassId = classId,
            StudentId = sid
        }).ToList();

        var summaries = new List<ClassHeatmapSummary>
        {
            new() { ClassId = classId, SkillId = sparseZeroSkill, SkillName = "Góc giữa hai vectơ", DomainCode = StudentKMeansClusterer.CodeMath, AveragePlt = 0.0, StrugglingCount = 1, StrugglingRate = 1.0, AlertStatus = "CRITICAL_RED" },
            new() { ClassId = classId, SkillId = coreWeakSkill, SkillName = "Bài toán tối ưu thực tiễn GTLN - GTNN", DomainCode = StudentKMeansClusterer.CodeMath, AveragePlt = 0.42, StrugglingCount = 5, StrugglingRate = 0.625, AlertStatus = "CRITICAL_RED" }
        };

        var cells = new List<ClassSkillHeatmap>
        {
            // Chuyên đề lẻ chỉ đúng 1 em = 0%, 10 em còn lại chưa làm
            new() { ClassId = classId, StudentId = studentIds[0], SkillId = sparseZeroSkill, PltValue = 0.0, MasteryLevel = "CRITICAL", DomainCode = StudentKMeansClusterer.CodeMath }
        };
        // Chuyên đề chung có 8 em làm bài (5 em < 50%)
        double[] corePlts = { 0.34, 0.37, 0.39, 0.41, 0.47, 0.53, 0.55, 0.73 };
        for (int i = 0; i < corePlts.Length; i++)
        {
            cells.Add(new ClassSkillHeatmap
            {
                ClassId = classId,
                StudentId = studentIds[i],
                SkillId = coreWeakSkill,
                PltValue = corePlts[i],
                MasteryLevel = corePlts[i] < 0.50 ? "WEAK" : "DEVELOPING",
                DomainCode = StudentKMeansClusterer.CodeMath
            });
        }

        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        heatmapRepo.Setup(r => r.GetClassByIdAsync(classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Class { ClassId = classId, TeacherId = teacherId, Name = "Toán & Tư duy Logic - Tăng tốc 01", DomainCode = StudentKMeansClusterer.CodeMath });
        heatmapRepo.Setup(r => r.GetSummariesByClassIdAsync(classId, It.IsAny<CancellationToken>())).ReturnsAsync(summaries);
        heatmapRepo.Setup(r => r.GetClassEnrollmentsAsync(classId, It.IsAny<CancellationToken>())).ReturnsAsync(enrollments);
        heatmapRepo.Setup(r => r.GetHeatmapsByClassIdAsync(classId, null, It.IsAny<CancellationToken>())).ReturnsAsync(cells);

        var cacheMock = new Mock<IClassHeatmapCacheService>();
        cacheMock.Setup(c => c.GetAsync<ClassHeatmapResponseDto>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ClassHeatmapResponseDto?)null);

        var identityMock = new Mock<IIdentityGrpcClient>();
        identityMock.Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(studentIds.ToDictionary(id => id, id => $"HS {id.ToString()[..4]}"));

        var contentMock = new Mock<IContentGrpcClient>();
        contentMock.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new(sparseZeroSkill, "Góc giữa hai vectơ", 1.0, Array.Empty<Guid>(), DomainName: "Toán", DomainCode: StudentKMeansClusterer.CodeMath, Level: "PATTERN", SubjectName: "Toán"),
                new(coreWeakSkill, "Bài toán tối ưu thực tiễn GTLN - GTNN", 1.0, Array.Empty<Guid>(), DomainName: "Toán", DomainCode: StudentKMeansClusterer.CodeMath, Level: "PATTERN", SubjectName: "Toán")
            });

        var profileRepo = new Mock<ILearningProfileRepository>();
        profileRepo.Setup(r => r.GetByStudentIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile>());

        var handler = new GetClassHeatmapQueryHandler(
            heatmapRepo.Object,
            new Mock<IStudentActivityRepository>().Object,
            cacheMock.Object,
            new Mock<IClassHeatmapAggregatorService>().Object,
            identityMock.Object,
            contentMock.Object,
            profileRepo.Object,
            NullLogger<GetClassHeatmapQueryHandler>.Instance);

        var res = await handler.Handle(new GetClassHeatmapQuery(classId), CancellationToken.None);

        Assert.True(res.IsSuccess);
        // Cột đầu tiên phải là chuyên đề nhiều học sinh yếu (coreWeakSkill), không phải cột lẻ 1 em 0%
        Assert.Equal(coreWeakSkill, res.Value.Columns[0].SkillId);
        Assert.Equal("CRITICAL_RED", res.Value.Columns[0].AlertStatus);
        // Cột chỉ có 1/11 học sinh 0% không được kích hoạt CRITICAL_RED hay lọt vào PedagogicalAlerts
        var sparseCol = res.Value.Columns.Single(c => c.SkillId == sparseZeroSkill);
        Assert.NotEqual("CRITICAL_RED", sparseCol.AlertStatus);
        Assert.Single(res.Value.PedagogicalAlerts);
        Assert.Equal(coreWeakSkill, res.Value.PedagogicalAlerts[0].SkillId);
    }

    [Fact]
    public void BuildGroupDtos_AlignsFocusMasteryWithTopDisplayedFocusSkillsNotHiddenColumns()
    {
        var skill1 = Guid.NewGuid();
        var skill2 = Guid.NewGuid();
        var skill3 = Guid.NewGuid();
        var studentId = Guid.NewGuid();

        var group = new ClassGroup
        {
            GroupId = Guid.NewGuid(),
            ClassId = Guid.NewGuid(),
            GroupName = "Nhóm 01 - Bàn trọng tâm: Modals & Thuyết minh",
            FocusArea = "Modals & Thuyết minh",
            CommonWeakSkillIds = System.Text.Json.JsonSerializer.Serialize(new[]
            {
                skill1.ToString(),
                skill2.ToString(),
                skill3.ToString()
            }),
            Members = new List<ClassGroupMember>
            {
                new() { GroupMemberId = Guid.NewGuid(), StudentId = studentId }
            }
        };

        var profilesByStudent = new Dictionary<Guid, List<LearningProfile>>
        {
            [studentId] = new List<LearningProfile>
            {
                new() { StudentId = studentId, SkillId = skill1, MasteryScore = 0.0 },
                new() { StudentId = studentId, SkillId = skill2, MasteryScore = 0.0 },
                new() { StudentId = studentId, SkillId = skill3, MasteryScore = 0.42 }
            }
        };

        var skillNameMap = new Dictionary<Guid, string>
        {
            [skill1] = "Modals",
            [skill2] = "Thuyết minh",
            [skill3] = "Passive"
        };
        var skillDomainMap = new Dictionary<Guid, string>
        {
            [skill1] = StudentKMeansClusterer.CodeLang,
            [skill2] = StudentKMeansClusterer.CodeLang,
            [skill3] = StudentKMeansClusterer.CodeLang
        };

        var dtos = MicroGroupDomainHelper.BuildGroupDtos(
            new[] { group },
            new Dictionary<Guid, string> { [studentId] = "Phạm Minh Thư" },
            profilesByStudent,
            skillNameMap,
            skillDomainMap,
            StudentKMeansClusterer.CodeLang);

        Assert.Single(dtos);
        Assert.Equal(0.0, dtos[0].Members[0].FocusMastery);
        Assert.Equal(0.14, dtos[0].Members[0].Mastery);
        Assert.Equal(3, dtos[0].CommonWeakSkillNames!.Count);
    }

    [Fact]
    public async Task AssignGroupWorksheet_WithAdvancedGroupNoWeakSkills_UsesClassHeatmapSkillsAndBloomRange()
    {
        var classId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var advSkill1 = Guid.NewGuid();
        var advSkill2 = Guid.NewGuid();
        var generatedExamId = Guid.NewGuid();

        var advancedGroup = new ClassGroup
        {
            GroupId = groupId,
            ClassId = classId,
            GroupName = "Nhóm 03 - Bàn trọng tâm: Nâng cao chuyên đề Khoa học Tự nhiên",
            FocusArea = "Nâng cao chuyên đề Khoa học Tự nhiên",
            CommonWeakSkillIds = "[]",
            Members = new List<ClassGroupMember>()
        };

        var repoMock = new Mock<IClassGroupRepository>();
        repoMock.Setup(r => r.GetGroupByIdAsync(groupId, It.IsAny<CancellationToken>())).ReturnsAsync(advancedGroup);
        repoMock.Setup(r => r.AssignWorksheetAsync(groupId, generatedExamId.ToString(), "Phiếu Nâng cao", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var heatmapMock = new Mock<IClassHeatmapRepository>();
        heatmapMock.Setup(h => h.GetClassByIdAsync(classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Class { ClassId = classId, Name = "Khoa học Tự nhiên - Tăng tốc 01", DomainCode = StudentKMeansClusterer.CodeNatSci });
        heatmapMock.Setup(h => h.GetSummariesByClassIdAsync(classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassHeatmapSummary>
            {
                new() { ClassId = classId, SkillId = advSkill1, DomainCode = StudentKMeansClusterer.CodeNatSci, AveragePlt = 0.72 },
                new() { ClassId = classId, SkillId = advSkill2, DomainCode = StudentKMeansClusterer.CodeNatSci, AveragePlt = 0.78 }
            });

        CreateAdaptiveQuizRequest? capturedReq = null;
        var contentMock = new Mock<IContentHttpClient>();
        contentMock.Setup(c => c.CreateAdaptiveQuizAsync(It.IsAny<CreateAdaptiveQuizRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateAdaptiveQuizRequest, CancellationToken>((req, _) => capturedReq = req)
            .ReturnsAsync(new CreateAdaptiveQuizResponse(generatedExamId, "Phiếu Nâng cao", 15, 5, "QUIZ", new List<Guid> { advSkill1, advSkill2 }, DateTime.UtcNow, "OK"));

        var handler = new AssignGroupWorksheetCommandHandler(
            repoMock.Object,
            contentMock.Object,
            NullLogger<AssignGroupWorksheetCommandHandler>.Instance,
            heatmapMock.Object);

        var res = await handler.Handle(
            new AssignGroupWorksheetCommand(classId, groupId, null, "Phiếu Nâng cao", 5, MinBloomLevel: 4, MaxBloomLevel: 5),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.NotNull(capturedReq);
        Assert.Equal(4, capturedReq!.MinBloomLevel);
        Assert.Equal(5, capturedReq.MaxBloomLevel);
        Assert.Contains(advSkill1, capturedReq.SkillIds);
        Assert.Contains(advSkill2, capturedReq.SkillIds);
    }

    [Fact]
    public async Task MoveMember_And_ScheduleRemedial_PersistAndReturnExpectedDtos()
    {
        var classId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var group1Id = Guid.NewGuid();
        var group2Id = Guid.NewGuid();
        var studentId = Guid.NewGuid();

        var group1 = new ClassGroup
        {
            GroupId = group1Id,
            ClassId = classId,
            GroupName = "Nhóm 01",
            CommonWeakSkillIds = "[]",
            Members = new List<ClassGroupMember>()
        };
        var group2 = new ClassGroup
        {
            GroupId = group2Id,
            ClassId = classId,
            GroupName = "Nhóm 02",
            CommonWeakSkillIds = "[]",
            Members = new List<ClassGroupMember>
            {
                new() { GroupMemberId = Guid.NewGuid(), GroupId = group2Id, StudentId = studentId }
            }
        };

        string? persistedJson = null;
        var repoMock = new Mock<IClassGroupRepository>();
        repoMock.Setup(r => r.MoveMemberAsync(classId, studentId, group2Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        repoMock.Setup(r => r.GetGroupsByClassIdAsync(classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassGroup> { group1, group2 });
        repoMock.Setup(r => r.GetGroupByIdAsync(group2Id, It.IsAny<CancellationToken>())).ReturnsAsync(group2);
        repoMock.Setup(r => r.SaveRemedialScheduleAsync(group2Id, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, string, CancellationToken>((_, json, _) =>
            {
                persistedJson = json;
                group2.RemedialScheduleJson = json;
                group2.Class = new Class { ClassId = classId, TeacherId = teacherId, Name = "Lớp Test" };
            })
            .ReturnsAsync(true);
        repoMock.Setup(r => r.GetScheduledGroupsByTeacherIdAsync(teacherId, classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new List<ClassGroup> { group2 });
        repoMock.Setup(r => r.GetScheduledGroupsByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new List<ClassGroup> { group2 });

        var enrollMock = new Mock<IClassEnrollmentRepository>();
        enrollMock.Setup(e => e.GetClassByIdAsync(classId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Class { ClassId = classId, TeacherId = teacherId, Name = "Lớp Test", DomainCode = StudentKMeansClusterer.CodeMath });

        var identityMock = new Mock<IIdentityGrpcClient>();
        identityMock.Setup(i => i.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { [studentId] = "Trần Ngọc Khánh Vy" });

        var contentMock = new Mock<IContentGrpcClient>();
        contentMock.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<SkillTreeNodeDto>());

        var profileMock = new Mock<ILearningProfileRepository>();
        profileMock.Setup(p => p.GetByStudentIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile>());

        var moveHandler = new MoveMicroGroupMemberCommandHandler(
            repoMock.Object,
            enrollMock.Object,
            identityMock.Object,
            contentMock.Object,
            profileMock.Object,
            NullLogger<MoveMicroGroupMemberCommandHandler>.Instance);

        var moveRes = await moveHandler.Handle(new MoveMicroGroupMemberCommand(classId, studentId, group2Id), CancellationToken.None);
        Assert.True(moveRes.IsSuccess);
        Assert.Contains(moveRes.Value[1].Members, m => m.StudentId == studentId);

        var schedHandler = new ScheduleMicroGroupRemedialCommandHandler(repoMock.Object);
        var schedRes = await schedHandler.Handle(
            new ScheduleMicroGroupRemedialCommand(classId, group2Id, new ScheduleMicroGroupRemedialRequestDto("2026-12-08", 2, "Slot 2: 09:45 - 11:45", "09:45", "11:45", "ONLINE", "Zoom", "Ôn tập")),
            CancellationToken.None);
        Assert.True(schedRes.IsSuccess);
        Assert.NotNull(persistedJson);

        var teacherSchedHandler = new GetTeacherRemedialSessionsQueryHandler(
            repoMock.Object, identityMock.Object, NullLogger<GetTeacherRemedialSessionsQueryHandler>.Instance);
        var tRes = await teacherSchedHandler.Handle(new GetTeacherRemedialSessionsQuery(teacherId, classId), CancellationToken.None);
        Assert.True(tRes.IsSuccess);
        Assert.Single(tRes.Value);
        Assert.Equal("2026-12-08", tRes.Value[0].SessionDate);

        var studentSchedHandler = new GetStudentRemedialSessionsQueryHandler(
            repoMock.Object, identityMock.Object, NullLogger<GetStudentRemedialSessionsQueryHandler>.Instance);
        var sRes = await studentSchedHandler.Handle(new GetStudentRemedialSessionsQuery(studentId), CancellationToken.None);
        Assert.True(sRes.IsSuccess);
        Assert.Single(sRes.Value);
        Assert.Equal("ONLINE", sRes.Value[0].Format);
    }
}

