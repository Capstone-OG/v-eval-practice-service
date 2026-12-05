using System;
using System.Collections.Generic;
using System.Linq;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Features.Payments.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Payments;

public record CourseSkillAssessmentItem(
    Guid SkillId,
    string SkillName,
    string DomainCode,
    double? MasteryScore
);

public record CourseProgressMetrics(
    int CompletedSessions,
    int PlannedSessions,
    DateOnly? TermStartDate,
    DateOnly? TermEndDate,
    DateOnly TodayUtc
);

/// <summary>
/// Bộ tính toán báo giá học phí cá nhân hóa (Luồng 2):
///   - Đo tiến độ khóa/lớp và áp dụng cổng chặn ghép ngang > 30%.
///   - Quy đổi số buổi miễn (>= 85% trên tập buổi còn lại S_remain) và video record chữa đề buổi đã qua (< 70% trên tập buổi đã dạy S_passed):
///     Học phí = UnitPrice * (S_remain - Exempt) + (UnitPrice * 20%) * Makeup (video record chữa đề tính 20% đơn giá buổi trực tiếp).
///   - Xác định miền lỗ hổng & tầng năng lực K-Means (Cơ bản / Tăng tốc / Nâng cao).
/// </summary>
public static class TuitionQuoteCalculator
{
    public const decimal DefaultMaxEnrollmentProgressPct = 30.00m;
    public const decimal MakeupSessionPriceRatio = 0.20m;
    public const double DefaultExemptThreshold = 0.85;
    public const double WeakSkillThreshold = 0.70;
    public const double PromotionAdvancedThreshold = 0.80;

    public static decimal ComputeCourseProgressPercent(Course course, CourseProgressMetrics? metrics)
    {
        if (course.ProgressOverridePct.HasValue)
        {
            return Math.Round(Math.Clamp(course.ProgressOverridePct.Value, 0m, 100m), 2);
        }

        if (metrics != null && metrics.PlannedSessions > 0 && metrics.CompletedSessions > 0)
        {
            decimal ratio = (decimal)metrics.CompletedSessions / metrics.PlannedSessions * 100m;
            return Math.Round(Math.Clamp(ratio, 0m, 100m), 2);
        }

        if (metrics?.TermStartDate != null && metrics.TermEndDate != null && metrics.TermEndDate > metrics.TermStartDate)
        {
            int totalDays = metrics.TermEndDate.Value.DayNumber - metrics.TermStartDate.Value.DayNumber;
            int elapsedDays = metrics.TodayUtc.DayNumber - metrics.TermStartDate.Value.DayNumber;
            if (totalDays > 0)
            {
                decimal dayRatio = (decimal)Math.Clamp(elapsedDays, 0, totalDays) / totalDays * 100m;
                return Math.Round(dayRatio, 2);
            }
        }

        return 0m;
    }

    public static TuitionQuoteResponseDto Calculate(
        Guid studentId,
        Course course,
        CourseProgressMetrics? progressMetrics,
        IReadOnlyList<CourseSkillAssessmentItem> orderedSkills,
        double[]? domainVector4D = null,
        (Guid? ClassId, string? ClassName)? candidateClass = null,
        SuggestedCourseDto? suggestedCourse = null)
    {
        int totalSessions = course.TotalSessions > 0 ? course.TotalSessions : 40;
        decimal unitPrice = course.PricePerSession > 0
            ? course.PricePerSession
            : (course.TuitionFee > 0 && totalSessions > 0
                ? Math.Round(course.TuitionFee / totalSessions, 0, MidpointRounding.AwayFromZero)
                : 10000m);

        decimal maxProgressPct = course.MaxEnrollmentProgressPct > 0
            ? course.MaxEnrollmentProgressPct
            : DefaultMaxEnrollmentProgressPct;

        double exemptThreshold = course.ExemptMasteryThreshold > 0m && course.ExemptMasteryThreshold <= 1m
            ? (double)course.ExemptMasteryThreshold
            : DefaultExemptThreshold;

        decimal progressPct = ComputeCourseProgressPercent(course, progressMetrics);
        bool isEnrollmentClosed = progressPct > maxProgressPct;

        int passedSessions = Math.Clamp(
            (int)Math.Round(totalSessions * (progressPct / 100m), MidpointRounding.AwayFromZero),
            0,
            totalSessions);
        int remainingSessions = Math.Max(0, totalSessions - passedSessions);

        var assessedSkills = orderedSkills.Where(s => s.MasteryScore.HasValue).ToList();
        bool hasBaseline = assessedSkills.Count > 0;

        int exemptSessions = 0;
        int makeupSessions = 0;
        var exemptList = new List<TuitionSkillItemDto>();
        var makeupList = new List<TuitionSkillItemDto>();

        if (orderedSkills.Count > 0 && hasBaseline)
        {
            if (assessedSkills.Count >= totalSessions)
            {
                // Phân phối tuần tự tập kỹ năng đã đo vào N = TotalSessions buổi học
                var buckets = new List<CourseSkillAssessmentItem>[totalSessions];
                for (int i = 0; i < totalSessions; i++) buckets[i] = new List<CourseSkillAssessmentItem>();

                for (int idx = 0; idx < assessedSkills.Count; idx++)
                {
                    int bucketIdx = Math.Min(totalSessions - 1, idx * totalSessions / assessedSkills.Count);
                    buckets[bucketIdx].Add(assessedSkills[idx]);
                }

                // Tập buổi S_remain (chưa dạy): miễn nếu tất cả kỹ năng đã đo trong buổi đều >= 85%
                for (int b = passedSessions; b < totalSessions; b++)
                {
                    var assessedInBucket = buckets[b];
                    if (assessedInBucket.Count > 0 && assessedInBucket.All(s => s.MasteryScore!.Value >= exemptThreshold))
                    {
                        exemptSessions++;
                        var rep = assessedInBucket[0];
                        exemptList.Add(new TuitionSkillItemDto(
                            rep.SkillId,
                            rep.SkillName,
                            rep.DomainCode,
                            Math.Round(assessedInBucket.Average(x => x.MasteryScore!.Value), 4),
                            b + 1));
                    }
                }

                // Tập buổi S_passed (đã dạy <= 30%): cộng bù nếu có lỗ hổng < 70%
                for (int b = 0; b < passedSessions; b++)
                {
                    var weakInBucket = buckets[b]
                        .Where(s => s.MasteryScore!.Value < WeakSkillThreshold)
                        .ToList();
                    if (weakInBucket.Count > 0)
                    {
                        makeupSessions++;
                        var worst = weakInBucket.OrderBy(x => x.MasteryScore!.Value).First();
                        makeupList.Add(new TuitionSkillItemDto(
                            worst.SkillId,
                            worst.SkillName,
                            worst.DomainCode,
                            Math.Round(worst.MasteryScore!.Value, 4),
                            b + 1));
                    }
                }
            }
            else
            {
                // Khi số kỹ năng đã đánh giá trực tiếp ít hơn TotalSessions (ví dụ bài đầu vào 30 câu đo ~15-25 dạng):
                // Quy đổi tỷ lệ trực tiếp từ tập kỹ năng đã đo lên S_remain (miễn) và S_passed (bù).
                int masteryCount = assessedSkills.Count(s => s.MasteryScore!.Value >= exemptThreshold);
                int weakCount = assessedSkills.Count(s => s.MasteryScore!.Value < WeakSkillThreshold);
                double denom = assessedSkills.Count;

                int rawExempt = (int)Math.Round(remainingSessions * (masteryCount / denom), MidpointRounding.AwayFromZero);
                int rawMakeup = (int)Math.Round(passedSessions * (weakCount / denom), MidpointRounding.AwayFromZero);

                exemptSessions = Math.Clamp(rawExempt, 0, remainingSessions);
                makeupSessions = Math.Clamp(rawMakeup, 0, passedSessions);

                foreach (var sk in assessedSkills.Where(s => s.MasteryScore!.Value >= exemptThreshold))
                {
                    exemptList.Add(new TuitionSkillItemDto(sk.SkillId, sk.SkillName, sk.DomainCode, Math.Round(sk.MasteryScore!.Value, 4), 0));
                }
                foreach (var sk in assessedSkills.Where(s => s.MasteryScore!.Value < WeakSkillThreshold))
                {
                    makeupList.Add(new TuitionSkillItemDto(sk.SkillId, sk.SkillName, sk.DomainCode, Math.Round(sk.MasteryScore!.Value, 4), 0));
                }
            }
        }

        int mainPayableSessions = Math.Max(0, remainingSessions - exemptSessions);
        int payableSessions = mainPayableSessions + makeupSessions;
        decimal makeupUnitPrice = Math.Round(unitPrice * MakeupSessionPriceRatio, 0, MidpointRounding.AwayFromZero);
        decimal originalAmount = unitPrice * totalSessions;
        decimal finalAmount = isEnrollmentClosed
            ? 0m
            : (unitPrice * mainPayableSessions) + (makeupUnitPrice * makeupSessions);
        decimal discountAmount = isEnrollmentClosed ? 0m : Math.Max(0m, originalAmount - finalAmount);

        string? blockReason = null;
        if (isEnrollmentClosed)
        {
            blockReason = $"Khóa học '{course.Name}' đã triển khai {progressPct:0.#}% tiến độ (vượt ngưỡng tuyển sinh ghép ngang {maxProgressPct:0.#}%). Vui lòng chọn khóa mới để bảo đảm theo kịp lộ trình.";
        }

        KMeansPlacementPreviewDto? placementPreview = null;
        if (domainVector4D is { Length: 4 })
        {
            var domainInfo = new[]
            {
                (Index: 0, Code: StudentKMeansClusterer.CodeLang, Name: "Sử dụng Ngôn ngữ"),
                (Index: 1, Code: StudentKMeansClusterer.CodeMath, Name: "Toán & Tư duy Logic"),
                (Index: 2, Code: StudentKMeansClusterer.CodeNatSci, Name: "Khoa học Tự nhiên"),
                (Index: 3, Code: StudentKMeansClusterer.CodeSocSci, Name: "Khoa học Xã hội")
            };
            var weakest = domainInfo.OrderBy(d => domainVector4D[d.Index]).First();
            double weakScore = Math.Round(domainVector4D[weakest.Index], 4);
            string tier = weakScore < 0.50 ? "FOUNDATION" : (weakScore < PromotionAdvancedThreshold ? "ACCELERATED" : "ADVANCED");
            string tierLabel = tier switch
            {
                "FOUNDATION" => "Cơ bản (Lấp lỗ hổng nền)",
                "ACCELERATED" => "Tăng tốc (Củng cố & Vận dụng)",
                _ => "Nâng cao (Chuyên sâu > 80%)"
            };

            placementPreview = new KMeansPlacementPreviewDto(
                candidateClass?.ClassId,
                candidateClass?.ClassName,
                weakest.Code,
                weakest.Name,
                tier,
                tierLabel,
                weakScore);
        }

        return new TuitionQuoteResponseDto(
            StudentId: studentId,
            CourseId: course.CourseId,
            CourseCode: course.Code,
            CourseName: course.Name,
            IsEnrollmentClosed: isEnrollmentClosed,
            BlockReason: blockReason,
            SuggestedCourse: suggestedCourse,
            CourseProgressPct: progressPct,
            TotalSessions: totalSessions,
            PassedSessions: passedSessions,
            RemainingSessions: remainingSessions,
            ExemptSessions: exemptSessions,
            MakeupSessions: makeupSessions,
            PayableSessions: payableSessions,
            UnitPrice: unitPrice,
            OriginalAmount: originalAmount,
            DiscountAmount: discountAmount,
            FinalAmount: finalAmount,
            MaxEnrollmentProgressPct: maxProgressPct,
            ExemptMasteryThreshold: (decimal)exemptThreshold,
            HasDiagnosticBaseline: hasBaseline,
            AssessedSkillCount: assessedSkills.Count,
            ExemptSkills: exemptList,
            MakeupSkills: makeupList,
            PlacementPreview: placementPreview,
            MakeupUnitPrice: makeupUnitPrice);
    }

    public static double ResolveEffectiveDiagnosticMastery(
        double heatmapPltValue,
        string? lastAssessmentType,
        double? directDiagnosticMastery)
    {
        if (directDiagnosticMastery.HasValue
            && string.Equals(lastAssessmentType, "DIAGNOSTIC", StringComparison.OrdinalIgnoreCase))
        {
            return directDiagnosticMastery.Value;
        }

        return heatmapPltValue;
    }

    public static double EuclideanDistance(double[] a, double[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return double.MaxValue;
        double sumSq = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double diff = a[i] - b[i];
            sumSq += diff * diff;
        }
        return Math.Sqrt(sumSq);
    }
}

