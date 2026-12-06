using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Common.Graph;

/// <summary>
/// Chuẩn hóa và lọc miền năng lực / môn học cho phân hệ chia nhóm học tập vi mô.
/// </summary>
public static class MicroGroupDomainHelper
{
    public static List<string> ParseWeakSkillIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
        try
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("["))
            {
                return JsonSerializer.Deserialize<List<string>>(trimmed) ?? new List<string>();
            }

            return trimmed
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static string? NormalizeDomainCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string text = raw.Trim().ToLowerInvariant();
        if (text == "general" || text == "all" || text == "tổng hợp") return null;

        if (text.Contains("dom_lang") || text.Contains("language") || text.Contains("ngôn ngữ")
            || text.Contains("ngữ văn") || text.Contains("tiếng việt") || text.Contains("tiếng anh")
            || text.Contains("english") || text.Contains("văn học") || text == "lang")
        {
            return StudentKMeansClusterer.CodeLang;
        }

        if (text.Contains("dom_math") || text.Contains("math") || text.Contains("toán")
            || text.Contains("logic") || text.Contains("tư duy định lượng"))
        {
            return StudentKMeansClusterer.CodeMath;
        }

        if (text.Contains("dom_nat_sci") || text.Contains("nat_sci") || text.Contains("natural")
            || text.Contains("khtn") || text.Contains("tự nhiên") || text.Contains("vật lý")
            || text.Contains("vật lí") || text.Contains("hóa học") || text.Contains("hoá học")
            || text.Contains("sinh học") || text.Contains("physics") || text.Contains("chemistry")
            || text.Contains("biology"))
        {
            return StudentKMeansClusterer.CodeNatSci;
        }

        if (text.Contains("dom_soc_sci") || text.Contains("soc_sci") || text.Contains("social")
            || text.Contains("khxh") || text.Contains("xã hội") || text.Contains("lịch sử")
            || text.Contains("địa lý") || text.Contains("địa lí") || text.Contains("gdkt")
            || text.Contains("history") || text.Contains("geography"))
        {
            return StudentKMeansClusterer.CodeSocSci;
        }

        return null;
    }

    public static string? ResolveEffectiveDomainCode(
        string? explicitDomainCode,
        Class targetClass,
        string? teacherSpecialty,
        Guid? focusSkillId,
        IReadOnlyDictionary<Guid, string> skillDomainMap)
    {
        string? fromExplicit = NormalizeDomainCode(explicitDomainCode);
        if (fromExplicit != null) return fromExplicit;

        if (focusSkillId.HasValue && focusSkillId.Value != Guid.Empty
            && skillDomainMap.TryGetValue(focusSkillId.Value, out var focusDomain))
        {
            string? fromFocus = NormalizeDomainCode(focusDomain);
            if (fromFocus != null) return fromFocus;
        }

        string? fromClass = NormalizeDomainCode(targetClass.DomainCode);
        if (fromClass != null) return fromClass;

        string? fromTeacher = NormalizeDomainCode(teacherSpecialty);
        if (fromTeacher != null) return fromTeacher;

        return NormalizeDomainCode(targetClass.Name);
    }

    public static List<LearningProfile> FilterProfilesByDomain(
        IEnumerable<LearningProfile> profiles,
        string? effectiveDomainCode,
        IReadOnlyDictionary<Guid, string> skillDomainMap)
    {
        var list = profiles as List<LearningProfile> ?? profiles.ToList();
        if (string.IsNullOrEmpty(effectiveDomainCode) || skillDomainMap.Count == 0)
        {
            return list;
        }

        return list
            .Where(p => skillDomainMap.TryGetValue(p.SkillId, out var rawDomain)
                        && string.Equals(NormalizeDomainCode(rawDomain), effectiveDomainCode, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static int GetDomainSlotIndex(string? domainCode) => domainCode switch
    {
        StudentKMeansClusterer.CodeLang => 0,
        StudentKMeansClusterer.CodeMath => 1,
        StudentKMeansClusterer.CodeNatSci => 2,
        StudentKMeansClusterer.CodeSocSci => 3,
        _ => -1
    };

    public static string GetDomainLabel(string? domainCode) => domainCode switch
    {
        StudentKMeansClusterer.CodeLang => "Ngôn ngữ & Đọc hiểu",
        StudentKMeansClusterer.CodeMath => "Toán học & Tư duy Logic",
        StudentKMeansClusterer.CodeNatSci => "Khoa học Tự nhiên",
        StudentKMeansClusterer.CodeSocSci => "Khoa học Xã hội",
        _ => "Củng cố kiến thức trọng tâm"
    };

    public static async Task<string?> TryGetTeacherSpecialtyAsync(
        IIdentityGrpcClient identityGrpcClient,
        Guid? teacherId,
        ILogger logger,
        CancellationToken ct)
    {
        if (!teacherId.HasValue || teacherId.Value == Guid.Empty) return null;

        try
        {
            var profile = await identityGrpcClient.GetTeacherProfileAsync(teacherId.Value, ct);
            return profile.Exists && !string.IsNullOrWhiteSpace(profile.Specialty)
                ? profile.Specialty
                : null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không thể tra cứu chuyên môn giảng viên {TeacherId} từ Identity gRPC.", teacherId);
            return null;
        }
    }

    public static async Task<(Dictionary<Guid, string> NameMap, Dictionary<Guid, string> DomainMap)> TryLoadSkillMapsAsync(
        IContentGrpcClient contentGrpcClient,
        ILogger logger,
        CancellationToken ct)
    {
        var skillNameMap = new Dictionary<Guid, string>();
        var skillDomainMap = new Dictionary<Guid, string>();

        try
        {
            var skillsTree = await contentGrpcClient.GetSkillsTreeAsync(ct);
            foreach (var node in skillsTree)
            {
                if (!Guid.TryParse(node.SkillId.ToString(), out var gId)) continue;

                skillNameMap[gId] = node.Name;
                var normDomain = NormalizeDomainCode(node.SubjectName)
                    ?? NormalizeDomainCode(node.DomainCode)
                    ?? NormalizeDomainCode(node.DomainName)
                    ?? NormalizeDomainCode(node.Name);
                if (!string.IsNullOrEmpty(normDomain))
                {
                    skillDomainMap[gId] = normDomain;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không thể kết nối gRPC Content Service để lấy cây kỹ năng.");
        }

        return (skillNameMap, skillDomainMap);
    }

    public static async Task<(
        Dictionary<Guid, List<LearningProfile>> ScopedProfilesByStudent,
        HashSet<Guid> AllowedClassSkillIds)> LoadScopedClassSkillProfilesAsync(
        Guid classId,
        IReadOnlyCollection<Guid> studentIds,
        string? effectiveDomainCode,
        IReadOnlyDictionary<Guid, string> skillDomainMap,
        ILearningProfileRepository learningProfileRepository,
        IClassHeatmapRepository? classHeatmapRepository,
        CancellationToken ct)
    {
        var result = new Dictionary<Guid, List<LearningProfile>>();
        var allowedSkillIds = new HashSet<Guid>();
        if (studentIds.Count == 0)
        {
            return (result, allowedSkillIds);
        }

        string ResolveCanonicalDomain(Guid skillId, string? storedDomain) =>
            skillDomainMap.TryGetValue(skillId, out var mapped)
                ? mapped
                : (NormalizeDomainCode(storedDomain) ?? storedDomain ?? string.Empty);

        var mergedScoresByStudent = new Dictionary<Guid, Dictionary<Guid, (double Score, DateTime UpdatedAt)>>();

        if (classHeatmapRepository != null)
        {
            var summaries = await classHeatmapRepository.GetSummariesByClassIdAsync(classId, ct);
            var heatmapCells = await classHeatmapRepository.GetHeatmapsByClassIdAsync(classId, null, ct);

            if (!string.IsNullOrWhiteSpace(effectiveDomainCode))
            {
                summaries = summaries
                    .Where(s => string.Equals(ResolveCanonicalDomain(s.SkillId, s.DomainCode), effectiveDomainCode, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                heatmapCells = heatmapCells
                    .Where(c => string.Equals(ResolveCanonicalDomain(c.SkillId, c.DomainCode), effectiveDomainCode, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            foreach (var s in summaries) allowedSkillIds.Add(s.SkillId);
            foreach (var c in heatmapCells) allowedSkillIds.Add(c.SkillId);

            var studentSet = studentIds.ToHashSet();
            foreach (var cell in heatmapCells)
            {
                if (!studentSet.Contains(cell.StudentId)) continue;
                if (!mergedScoresByStudent.TryGetValue(cell.StudentId, out var skillMap))
                {
                    skillMap = new Dictionary<Guid, (double, DateTime)>();
                    mergedScoresByStudent[cell.StudentId] = skillMap;
                }
                skillMap[cell.SkillId] = (Math.Clamp(cell.PltValue, 0.0, 1.0), cell.UpdatedAt);
            }
        }

        var rawProfiles = await learningProfileRepository.GetByStudentIdsAsync(studentIds, ct);
        foreach (var prof in rawProfiles)
        {
            if (allowedSkillIds.Count > 0)
            {
                // Lớp đã có dữ liệu chuyên đề trên Heatmap: chỉ lấy các kỹ năng thuộc lớp đó để đồng bộ 100% số liệu
                if (!allowedSkillIds.Contains(prof.SkillId)) continue;
            }
            else if (!string.IsNullOrEmpty(effectiveDomainCode) && skillDomainMap.Count > 0)
            {
                if (!skillDomainMap.TryGetValue(prof.SkillId, out var rawDom)
                    || !string.Equals(NormalizeDomainCode(rawDom), effectiveDomainCode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            if (!mergedScoresByStudent.TryGetValue(prof.StudentId, out var skillMap))
            {
                skillMap = new Dictionary<Guid, (double, DateTime)>();
                mergedScoresByStudent[prof.StudentId] = skillMap;
            }

            if (!skillMap.ContainsKey(prof.SkillId))
            {
                skillMap[prof.SkillId] = (Math.Clamp(prof.MasteryScore, 0.0, 1.0), prof.LastUpdated);
            }
        }

        foreach (var kv in mergedScoresByStudent)
        {
            result[kv.Key] = kv.Value
                .Select(entry => new LearningProfile
                {
                    StudentId = kv.Key,
                    SkillId = entry.Key,
                    MasteryScore = entry.Value.Score,
                    LastUpdated = entry.Value.UpdatedAt
                })
                .ToList();
        }

        return (result, allowedSkillIds);
    }

    public static GroupRemedialScheduleDto? ParseRemedialSchedule(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<GroupRemedialScheduleDto>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return null;
        }
    }

    public static List<ClassMicroGroupDto> BuildGroupDtos(
        IEnumerable<ClassGroup> groups,
        IReadOnlyDictionary<Guid, string> studentNames,
        IReadOnlyDictionary<Guid, List<LearningProfile>> profilesByStudent,
        IReadOnlyDictionary<Guid, string> skillNameMap,
        IReadOnlyDictionary<Guid, string> skillDomainMap,
        string? effectiveDomainCode,
        IReadOnlySet<Guid>? allowedClassSkillIds = null)
    {
        return groups.Select((g, idx) =>
        {
            var rawWeakIds = !string.IsNullOrEmpty(g.CommonWeakSkillIds)
                ? JsonSerializer.Deserialize<List<string>>(g.CommonWeakSkillIds) ?? new List<string>()
                : new List<string>();

            var filteredWeakIds = rawWeakIds
                .Where(idStr =>
                {
                    if (!Guid.TryParse(idStr, out var gid)) return false;
                    if (allowedClassSkillIds is { Count: > 0 } && !allowedClassSkillIds.Contains(gid))
                        return false;
                    if (string.IsNullOrEmpty(effectiveDomainCode) || skillDomainMap.Count == 0) return true;
                    return skillDomainMap.TryGetValue(gid, out var dCode)
                        && string.Equals(dCode, effectiveDomainCode, StringComparison.OrdinalIgnoreCase);
                })
                .ToList();

            bool hadCrossDomainFiltered = rawWeakIds.Count > filteredWeakIds.Count;
            if (filteredWeakIds.Count == 0 && allowedClassSkillIds is { Count: > 0 })
            {
                // Nếu nhóm cũ chỉ chứa kỹ năng ngoài Heatmap lớp, tính lại top kỹ năng yếu < 0.50 trực tiếp từ dữ liệu thật của thành viên
                filteredWeakIds = g.Members
                    .SelectMany(m => profilesByStudent.TryGetValue(m.StudentId, out var list) ? list : Enumerable.Empty<LearningProfile>())
                    .Where(p => allowedClassSkillIds.Contains(p.SkillId))
                    .GroupBy(p => p.SkillId)
                    .Select(grp => new { SkillId = grp.Key, Avg = grp.Average(x => x.MasteryScore) })
                    .Where(x => x.Avg < 0.50)
                    .OrderBy(x => x.Avg)
                    .Take(2)
                    .Select(x => x.SkillId.ToString())
                    .ToList();
            }
            var weakNames = filteredWeakIds
                .Select(idStr => Guid.TryParse(idStr, out var gid) && skillNameMap.TryGetValue(gid, out var sName) ? sName : null)
                .Where(n => !string.IsNullOrEmpty(n))
                .Select(n => n!)
                .Distinct()
                .ToList();

            string storedFocusArea = g.FocusArea ?? string.Empty;
            bool focusNeedsRebuild = hadCrossDomainFiltered;
            if (!focusNeedsRebuild && !string.IsNullOrEmpty(effectiveDomainCode) && weakNames.Count > 0)
            {
                var topNames = weakNames.Take(2).ToList();
                bool matchesAllTop = topNames.All(wn => storedFocusArea.Contains(wn, StringComparison.OrdinalIgnoreCase));
                if (!matchesAllTop)
                {
                    focusNeedsRebuild = true;
                }
            }

            string effectiveFocusArea = storedFocusArea;
            string effectiveGroupName = g.GroupName ?? string.Empty;
            string? effectiveWorksheetTitle = g.RecommendedWorksheetTitle;

            if (focusNeedsRebuild)
            {
                effectiveFocusArea = weakNames.Count > 0
                    ? string.Join(" & ", weakNames.Take(2))
                    : GetDomainLabel(effectiveDomainCode);
                effectiveGroupName = $"Nhóm {idx + 1:D2} - Bàn trọng tâm: {effectiveFocusArea}";
                effectiveWorksheetTitle = $"Phiếu bài tập vi mô: Củng cố {effectiveFocusArea}";
            }

            var weakSkillGuids = filteredWeakIds
                .Select(idStr => Guid.TryParse(idStr, out var gid) ? gid : Guid.Empty)
                .Where(gid => gid != Guid.Empty)
                .ToList();
            var primaryFocusSkillSet = weakSkillGuids.Take(2).ToHashSet();
            var allWeakSkillSet = weakSkillGuids.ToHashSet();

            var memberDtos = g.Members.Select(m =>
                {
                    studentNames.TryGetValue(m.StudentId, out var sName);
                    double? mastery = null;
                    double? focusMastery = null;
                    if (profilesByStudent.TryGetValue(m.StudentId, out var sProfs))
                    {
                        var scoped = FilterProfilesByDomain(sProfs, effectiveDomainCode, skillDomainMap);
                        if (allowedClassSkillIds is { Count: > 0 })
                        {
                            scoped = scoped.Where(p => allowedClassSkillIds.Contains(p.SkillId)).ToList();
                        }
                        if (scoped.Count > 0)
                        {
                            mastery = Math.Round(scoped.Average(p => p.MasteryScore), 2);
                            if (primaryFocusSkillSet.Count > 0)
                            {
                                var primaryScores = scoped.Where(p => primaryFocusSkillSet.Contains(p.SkillId)).ToList();
                                if (primaryScores.Count > 0)
                                {
                                    focusMastery = Math.Round(primaryScores.Average(p => p.MasteryScore), 2);
                                }
                                else
                                {
                                    var anyWeakScores = scoped.Where(p => allWeakSkillSet.Contains(p.SkillId)).ToList();
                                    if (anyWeakScores.Count > 0)
                                    {
                                        focusMastery = Math.Round(anyWeakScores.Average(p => p.MasteryScore), 2);
                                    }
                                }
                            }
                        }
                    }

                    return new ClassGroupMemberDto(
                        GroupMemberId: m.GroupMemberId,
                        StudentId: m.StudentId,
                        JoinedAt: m.JoinedAt,
                        Name: sName,
                        Mastery: mastery,
                        FocusMastery: focusMastery
                    );
                })
                .OrderBy(m => m.FocusMastery ?? m.Mastery ?? double.MaxValue)
                .ThenBy(m => m.Mastery ?? double.MaxValue)
                .ThenBy(m => m.Name ?? string.Empty)
                .ToList();

            return new ClassMicroGroupDto(
                GroupId: g.GroupId,
                ClassId: g.ClassId,
                GroupName: effectiveGroupName,
                FocusArea: effectiveFocusArea,
                CommonWeakSkillIds: filteredWeakIds,
                RecommendedWorksheetTitle: effectiveWorksheetTitle,
                AssignedWorksheetId: g.AssignedWorksheetId,
                AssignedWorksheetTitle: g.AssignedWorksheetTitle,
                WorksheetAssignedAt: g.WorksheetAssignedAt,
                CreatedAt: g.CreatedAt,
                MemberCount: g.Members.Count,
                Members: memberDtos,
                CommonWeakSkillNames: weakNames,
                RemedialSchedule: ParseRemedialSchedule(g.RemedialScheduleJson)
            );
        }).ToList();
    }
}
