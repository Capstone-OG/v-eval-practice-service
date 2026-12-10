using System;
using System.Collections.Generic;
using System.Linq;

namespace V_Eval_Practice_Service.Application.Common.Graph;

/// <summary>
/// DTO đại diện cho một học sinh với hồ sơ kỹ năng phục vụ chia nhóm vi mô
/// </summary>
public class StudentSkillProfileItem
{
    public Guid StudentId { get; set; }
    public Dictionary<Guid, double> SkillScores { get; set; } = new();
    public double[] DomainFeatures { get; set; } = new double[4]; // [Lang, Math, NatSci, SocSci]
}

/// <summary>
/// Kết quả phân chia một nhóm học tập vi mô
/// </summary>
public class MicroGroupResult
{
    public int GroupIndex { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string FocusArea { get; set; } = string.Empty;
    public List<Guid> WeakSkillIds { get; set; } = new();
    public string RecommendedWorksheetTitle { get; set; } = string.Empty;
    public List<Guid> StudentIds { get; set; } = new();
}

public interface IClassMicroClusterer
{
    /// <summary>
    /// Phân chia học sinh trong một lớp thành các nhóm vi mô từ 3 đến 5 học sinh
    /// theo nguyên tắc đồng nhất năng lực & điểm nghẽn kiến thức (Homogeneous Ability & Weakness).
    /// </summary>
    List<MicroGroupResult> Partition(
        List<StudentSkillProfileItem> students,
        Dictionary<Guid, string>? skillNameMap = null,
        int preferredGroupSize = 4,
        string? targetDomainCode = null,
        Guid? focusSkillId = null,
        string? focusSkillName = null);
}

public class ClassMicroClusterer : IClassMicroClusterer
{
    public List<MicroGroupResult> Partition(
        List<StudentSkillProfileItem> students,
        Dictionary<Guid, string>? skillNameMap = null,
        int preferredGroupSize = 4,
        string? targetDomainCode = null,
        Guid? focusSkillId = null,
        string? focusSkillName = null)
    {
        bool hasExplicitFocus = (focusSkillId.HasValue && focusSkillId.Value != Guid.Empty)
            || !string.IsNullOrWhiteSpace(focusSkillName);

        if (students == null || students.Count == 0 || (!hasExplicitFocus && students.Count < 3))
        {
            throw new InvalidOperationException("Lớp học cần tối thiểu 3 học sinh để có thể chia nhóm học tập vi mô (3 - 5 bạn/nhóm).");
        }

        int n = students.Count;

        // 1. Tính các chỉ số đánh giá mức độ hổng kiến thức (< 50%) và năng lực tổng quát
        // Tách riêng kỹ năng cả lớp cùng làm (>= max(2, 25% sĩ số)) và kỹ năng lẻ chỉ 1–2 em mới chạm tới (nhiễu chẩn đoán 0%)
        int targetSlot = MicroGroupDomainHelper.GetDomainSlotIndex(targetDomainCode);
        var skillAssessedCounts = students
            .SelectMany(s => s.SkillScores.Keys)
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());
        int sharedSkillThreshold = n >= 4 ? Math.Max(2, (int)Math.Ceiling(n * 0.25)) : 1;
        bool hasClassSharedSkills = skillAssessedCounts.Values.Any(cnt => cnt >= sharedSkillThreshold);

        double ResolveStudentBaseline(StudentSkillProfileItem s)
        {
            if (s.SkillScores.Count > 0)
            {
                if (hasClassSharedSkills)
                {
                    var sharedVals = s.SkillScores
                        .Where(kv => skillAssessedCounts.TryGetValue(kv.Key, out var c) && c >= sharedSkillThreshold)
                        .Select(kv => kv.Value)
                        .ToList();
                    if (sharedVals.Count > 0) return sharedVals.Average();
                }
                return s.SkillScores.Values.Average();
            }
            if (targetSlot >= 0) return s.DomainFeatures[targetSlot];
            return s.DomainFeatures.Average();
        }

        double ResolveStudentMinSkill(StudentSkillProfileItem s)
        {
            if (hasExplicitFocus && focusSkillId.HasValue && focusSkillId.Value != Guid.Empty
                && s.SkillScores.TryGetValue(focusSkillId.Value, out var focusScore))
            {
                return focusScore;
            }
            if (s.SkillScores.Count > 0)
            {
                if (hasClassSharedSkills)
                {
                    var sharedVals = s.SkillScores
                        .Where(kv => skillAssessedCounts.TryGetValue(kv.Key, out var c) && c >= sharedSkillThreshold)
                        .Select(kv => kv.Value)
                        .ToList();
                    if (sharedVals.Count > 0) return sharedVals.Min();
                }
                return s.SkillScores.Values.Min();
            }
            return ResolveStudentBaseline(s);
        }

        double ResolveSharedWeakDeficit(StudentSkillProfileItem s)
        {
            if (hasExplicitFocus && focusSkillId.HasValue && focusSkillId.Value != Guid.Empty
                && s.SkillScores.TryGetValue(focusSkillId.Value, out var focusScore))
            {
                return focusScore < 0.50 ? (0.50 - focusScore) : 0.0;
            }
            if (s.SkillScores.Count > 0)
            {
                double sum = 0.0;
                foreach (var kv in s.SkillScores)
                {
                    bool isShared = !hasClassSharedSkills
                        || (skillAssessedCounts.TryGetValue(kv.Key, out var c) && c >= sharedSkillThreshold);
                    if (isShared && kv.Value < 0.50) sum += 0.50 - kv.Value;
                }
                if (sum > 0.0) return sum;
            }
            double fallback = targetSlot >= 0 ? s.DomainFeatures[targetSlot] : ResolveStudentBaseline(s);
            return fallback < 0.50 ? (0.50 - fallback) : 0.0;
        }

        double ResolveWeakDeficit(StudentSkillProfileItem s)
        {
            double shared = ResolveSharedWeakDeficit(s);
            if (shared > 0.0) return shared;
            if (!hasClassSharedSkills || s.SkillScores.Count == 0) return shared;

            double sparseSum = 0.0;
            foreach (var kv in s.SkillScores)
            {
                if (kv.Value < 0.50) sparseSum += (0.50 - kv.Value) * 0.15;
            }
            return sparseSum;
        }

        // Sắp xếp đa tầng tất định:
        // - Tầng 1: Học sinh hổng kỹ năng chung của lớp (< 50%) đi đầu theo độ hổng giảm dần -> kỹ năng yếu nhất tăng dần
        // - Tầng 2: Học sinh không hổng kỹ năng chung xếp theo tổng độ hổng -> điểm trung bình (Baseline) tăng dần
        List<StudentSkillProfileItem> OrderStudentsByRemedialPriority(IEnumerable<StudentSkillProfileItem> source) =>
            source
                .OrderByDescending(s => ResolveSharedWeakDeficit(s) > 0.0)
                .ThenByDescending(ResolveSharedWeakDeficit)
                .ThenByDescending(s => ResolveWeakDeficit(s) > 0.0)
                .ThenByDescending(ResolveWeakDeficit)
                .ThenBy(s => ResolveWeakDeficit(s) > 0.0 ? ResolveStudentMinSkill(s) : ResolveStudentBaseline(s))
                .ThenBy(ResolveStudentMinSkill)
                .ThenBy(ResolveStudentBaseline)
                .ThenBy(s => s.StudentId)
                .ToList();

        var orderedStudents = OrderStudentsByRemedialPriority(students);

        // Nếu số lượng học sinh từ 1 đến 5: Tạo chính xác 1 nhóm (đã sắp yếu -> khá)
        if (n <= 5)
        {
            var singleGroup = CreateGroupResult(
                groupIndex: 1,
                memberStudents: orderedStudents,
                skillNameMap: skillNameMap,
                targetDomainCode: targetDomainCode,
                focusSkillId: focusSkillId,
                focusSkillName: focusSkillName
            );
            return new List<MicroGroupResult> { singleGroup };
        }

        // 2. Tính số lượng nhóm M sao cho 3 <= n / M <= 5
        int minM = (int)Math.Ceiling(n / 5.0); // Không nhóm nào > 5
        int maxM = (int)Math.Floor(n / 3.0);   // Không nhóm nào < 3

        int targetSize = Math.Clamp(preferredGroupSize, 3, 5);
        int targetM = (int)Math.Round((double)n / targetSize);
        int m = Math.Clamp(targetM, minM, maxM);

        // 3. Tính kích thước mục tiêu cho từng nhóm: m nhóm, mỗi nhóm có kích thước base hoặc base+1
        int baseSize = n / m;
        int remainder = n % m;
        var groupQuotas = new int[m];
        for (int i = 0; i < m; i++)
        {
            groupQuotas[i] = i < remainder ? baseSize + 1 : baseSize;
        }

        // 4. Chuẩn hóa vector đặc trưng cho Balanced K-Means: ưu tiên độ hổng < 50% trên từng kỹ năng + kỹ năng yếu nhất
        var allSkillIds = orderedStudents
            .SelectMany(s => s.SkillScores.Keys)
            .Distinct()
            .ToList();

        double deficitScale = Math.Sqrt(Math.Max(1, allSkillIds.Count)) * 1.6;
        var featureVectors = new List<double[]>(n);
        foreach (var s in orderedStudents)
        {
            double baseline = ResolveStudentBaseline(s);
            double minSkill = ResolveStudentMinSkill(s);
            double weakDeficit = ResolveWeakDeficit(s);
            var vec = new List<double>(3 + 4 + allSkillIds.Count * 2)
            {
                weakDeficit * deficitScale,
                minSkill * 1.4,
                baseline * 1.0
            };
            vec.AddRange(s.DomainFeatures);

            foreach (var skId in allSkillIds)
            {
                bool hasScore = s.SkillScores.TryGetValue(skId, out var val);
                bool isSharedSkill = !hasClassSharedSkills
                    || (skillAssessedCounts.TryGetValue(skId, out var cnt) && cnt >= sharedSkillThreshold);
                double skillScale = isSharedSkill ? 1.0 : 0.25;
                // Nếu học sinh chưa làm kỹ năng này, giữ theo baseline thực tế của chính học sinh đó
                vec.Add((hasScore ? val : baseline) * skillScale);
                // Thành phần hổng chuyên đề (< 50%) giúp học sinh hổng cùng chuyên đề chung gom về chung bàn
                double perSkillDeficitWeight = hasExplicitFocus && focusSkillId == skId
                    ? 4.0
                    : (isSharedSkill ? 2.5 : 0.35);
                vec.Add(hasScore && val < 0.50 ? (0.50 - val) * perSkillDeficitWeight : 0.0);
            }
            featureVectors.Add(vec.ToArray());
        }

        int dim = featureVectors[0].Length;

        // 5. Balanced K-Means (bảo toàn đúng quota 3–5 học sinh/bàn):
        // Khởi tạo m cụm theo lát cắt ưu tiên bồi dưỡng, sau đó tối ưu hóa bằng hoán đổi cặp giảm SSE.
        var groupAssignments = new List<List<int>>(m);
        int cursor = 0;
        for (int g = 0; g < m; g++)
        {
            var members = new List<int>(groupQuotas[g]);
            for (int k = 0; k < groupQuotas[g] && cursor < n; k++)
            {
                members.Add(cursor++);
            }
            groupAssignments.Add(members);
        }

        double[] ComputeCentroid(List<int> memberIndices)
        {
            var c = new double[dim];
            if (memberIndices.Count == 0) return c;
            foreach (int idx in memberIndices)
            {
                for (int d = 0; d < dim; d++) c[d] += featureVectors[idx][d];
            }
            for (int d = 0; d < dim; d++) c[d] /= memberIndices.Count;
            return c;
        }

        var centroids = groupAssignments.Select(ComputeCentroid).ToList();

        // Tối ưu hoán đổi cặp (Balanced K-Means Swaps) để học sinh cùng điểm nghẽn vào chung bàn mà không phá quota
        for (int pass = 0; pass < 12; pass++)
        {
            bool swapped = false;
            for (int a = 0; a < m; a++)
            {
                for (int b = a + 1; b < m; b++)
                {
                    for (int ia = 0; ia < groupAssignments[a].Count; ia++)
                    {
                        for (int ib = 0; ib < groupAssignments[b].Count; ib++)
                        {
                            int sA = groupAssignments[a][ia];
                            int sB = groupAssignments[b][ib];

                            double curDistSq = SquaredDistance(featureVectors[sA], centroids[a])
                                             + SquaredDistance(featureVectors[sB], centroids[b]);
                            double newDistSq = SquaredDistance(featureVectors[sA], centroids[b])
                                             + SquaredDistance(featureVectors[sB], centroids[a]);

                            if (newDistSq + 1e-6 < curDistSq)
                            {
                                groupAssignments[a][ia] = sB;
                                groupAssignments[b][ib] = sA;
                                centroids[a] = ComputeCentroid(groupAssignments[a]);
                                centroids[b] = ComputeCentroid(groupAssignments[b]);
                                swapped = true;
                            }
                        }
                    }
                }
            }
            if (!swapped) break;
        }

        // Sắp xếp lại các nhóm theo thứ tự độ hổng kiến thức giảm dần -> năng lực trung bình tăng dần
        var orderedGroups = groupAssignments
            .Select(indices => new
            {
                Indices = indices,
                AvgDeficit = indices.Average(idx => ResolveWeakDeficit(orderedStudents[idx])),
                AvgBaseline = indices.Average(idx => ResolveStudentBaseline(orderedStudents[idx]))
            })
            .OrderByDescending(x => x.AvgDeficit)
            .ThenBy(x => x.AvgBaseline)
            .Select(x => x.Indices)
            .ToList();

        // 7. Xây dựng kết quả sư phạm cho từng nhóm vi mô (sắp thành viên yếu -> khá để giáo viên dễ theo dõi)
        var results = new List<MicroGroupResult>();
        for (int i = 0; i < m; i++)
        {
            var memberStudents = OrderStudentsByRemedialPriority(
                orderedGroups[i].Select(idx => orderedStudents[idx]));
            var groupRes = CreateGroupResult(
                groupIndex: i + 1,
                memberStudents: memberStudents,
                skillNameMap: skillNameMap,
                targetDomainCode: targetDomainCode,
                focusSkillId: focusSkillId,
                focusSkillName: focusSkillName
            );
            results.Add(groupRes);
        }

        return results;
    }

    private MicroGroupResult CreateGroupResult(
        int groupIndex,
        List<StudentSkillProfileItem> memberStudents,
        Dictionary<Guid, string>? skillNameMap,
        string? targetDomainCode = null,
        Guid? focusSkillId = null,
        string? focusSkillName = null)
    {
        bool hasExplicitFocus = (focusSkillId.HasValue && focusSkillId.Value != Guid.Empty)
            || !string.IsNullOrWhiteSpace(focusSkillName);

        if (hasExplicitFocus)
        {
            string resolvedFocus = !string.IsNullOrWhiteSpace(focusSkillName)
                ? focusSkillName.Trim()
                : (focusSkillId.HasValue && skillNameMap != null && skillNameMap.TryGetValue(focusSkillId.Value, out var fName)
                    ? fName
                    : MicroGroupDomainHelper.GetDomainLabel(targetDomainCode));

            var explicitWeakIds = focusSkillId.HasValue && focusSkillId.Value != Guid.Empty
                ? new List<Guid> { focusSkillId.Value }
                : new List<Guid>();

            return new MicroGroupResult
            {
                GroupIndex = groupIndex,
                GroupName = $"Nhóm {groupIndex:D2} - Bàn trọng tâm: {resolvedFocus}",
                FocusArea = resolvedFocus,
                WeakSkillIds = explicitWeakIds,
                RecommendedWorksheetTitle = $"Phiếu bài tập vi mô: Củng cố {resolvedFocus}",
                StudentIds = memberStudents.Select(s => s.StudentId).ToList()
            };
        }

        // 1. Tính điểm trung bình 4 miền (ưu tiên đúng miền của lớp nếu có)
        double avgLang = memberStudents.Average(s => s.DomainFeatures[0]);
        double avgMath = memberStudents.Average(s => s.DomainFeatures[1]);
        double avgNat = memberStudents.Average(s => s.DomainFeatures[2]);
        double avgSoc = memberStudents.Average(s => s.DomainFeatures[3]);

        var domainAverages = new (string Code, string Name, double Score)[]
        {
            ("DOM_LANG", "Ngôn ngữ & Đọc hiểu", avgLang),
            ("DOM_MATH", "Toán học & Tư duy Logic", avgMath),
            ("DOM_NAT_SCI", "Khoa học Tự nhiên", avgNat),
            ("DOM_SOC_SCI", "Khoa học Xã hội", avgSoc)
        };

        var lowestDomain = !string.IsNullOrEmpty(targetDomainCode)
            ? domainAverages.FirstOrDefault(d => string.Equals(d.Code, targetDomainCode, StringComparison.OrdinalIgnoreCase))
            : domainAverages.OrderBy(d => d.Score).First();
        if (string.IsNullOrEmpty(lowestDomain.Code))
        {
            lowestDomain = domainAverages.OrderBy(d => d.Score).First();
        }

        // 2. Phân tích các kỹ năng yếu thực sự trong nhóm theo chuẩn Heatmap (< 50% Chưa nắm vững trước, rồi mới < 60% nếu nhóm chưa đạt 68%)
        int targetSlot = MicroGroupDomainHelper.GetDomainSlotIndex(targetDomainCode);
        double groupOverallAvg = memberStudents.Average(s =>
            s.SkillScores.Count > 0
                ? s.SkillScores.Values.Average()
                : (targetSlot >= 0 ? s.DomainFeatures[targetSlot] : s.DomainFeatures.Average()));

        int minGroupCoverage = Math.Min(2, memberStudents.Count);
        var allSkillsInGroup = memberStudents
            .SelectMany(s => s.SkillScores)
            .GroupBy(kv => kv.Key)
            .Select(g => new
            {
                SkillId = g.Key,
                AssessedCount = g.Count(),
                StrugglingCount = g.Count(x => x.Value < 0.50),
                IsSharedInGroup = g.Count() >= minGroupCoverage,
                AvgScore = g.Average(x => x.Value),
                Below50Rate = g.Count(x => x.Value < 0.50) / (double)g.Count()
            })
            .OrderByDescending(x => x.IsSharedInGroup)
            .ThenByDescending(x => x.StrugglingCount)
            .ThenBy(x => x.AvgScore)
            .ThenByDescending(x => x.Below50Rate)
            .ToList();

        var criticalWeakSkills = allSkillsInGroup
            .Where(x => x.AvgScore < 0.50 || x.Below50Rate >= 0.40)
            .ToList();
        var sharedCriticalWeakSkills = criticalWeakSkills
            .Where(x => x.IsSharedInGroup)
            .ToList();

        var effectiveCriticalSkills = sharedCriticalWeakSkills.Count > 0
            ? sharedCriticalWeakSkills
            : criticalWeakSkills;

        var weakSkills = effectiveCriticalSkills.Count > 0
            ? effectiveCriticalSkills
            : (groupOverallAvg < 0.68
                ? allSkillsInGroup.Where(x => x.AvgScore < 0.60).ToList()
                : new());
        var weakSkillIds = weakSkills.Select(x => x.SkillId).ToList();

        string focusArea;
        if (weakSkills.Count > 0 && skillNameMap != null)
        {
            var topWeakNames = weakSkills
                .Take(2)
                .Select(ws => skillNameMap.TryGetValue(ws.SkillId, out var name) ? name : "Kỹ năng chuyên đề")
                .ToList();
            focusArea = string.Join(" & ", topWeakNames);
        }
        else if (!string.IsNullOrEmpty(targetDomainCode))
        {
            focusArea = lowestDomain.Score < 0.70 && groupOverallAvg < 0.68
                ? MicroGroupDomainHelper.GetDomainLabel(targetDomainCode)
                : $"Nâng cao chuyên đề {MicroGroupDomainHelper.GetDomainLabel(targetDomainCode)}";
        }
        else if (lowestDomain.Score < 0.70 && groupOverallAvg < 0.68)
        {
            focusArea = lowestDomain.Name;
        }
        else
        {
            focusArea = "Luyện đề Nâng cao & Vận dụng cao";
        }

        string groupName = $"Nhóm {groupIndex:D2} - Bàn trọng tâm: {focusArea}";
        string recommendedWorksheet = $"Phiếu bài tập vi mô: Củng cố {focusArea}";

        return new MicroGroupResult
        {
            GroupIndex = groupIndex,
            GroupName = groupName,
            FocusArea = focusArea,
            WeakSkillIds = weakSkillIds,
            RecommendedWorksheetTitle = recommendedWorksheet,
            StudentIds = memberStudents.Select(s => s.StudentId).ToList()
        };
    }

    private static double SquaredDistance(double[] a, double[] b)
    {
        double sum = 0.0;
        for (int i = 0; i < a.Length; i++)
        {
            double diff = a[i] - b[i];
            sum += diff * diff;
        }
        return sum;
    }
}
