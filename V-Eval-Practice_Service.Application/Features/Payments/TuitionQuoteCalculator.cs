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
/// Bộ tính toán báo giá học phí (Luồng 2):
///   - Đo tiến độ khóa/lớp và áp dụng cổng chặn ghép ngang > 30%.
///   - Khóa mới (0% tiến độ): tính nguyên giá theo tổng số buổi (TotalSessions * UnitPrice).
///   - Khóa đang chạy (<= 30%): trừ thẳng số buổi đã qua (PassedSessions * UnitPrice), chỉ thu số buổi còn lại (RemainingSessions * UnitPrice).
///   - Không áp dụng miễn giảm 85% hay phụ thu video record buổi đã qua.
///   - Xác định miền lỗ hổng & tầng năng lực K-Means (Cơ bản / Tăng tốc / Nâng cao).
/// </summary>
public static class TuitionQuoteCalculator
{
    public const decimal DefaultMaxEnrollmentProgressPct = 30.00m;
    public const decimal MakeupSessionPriceRatio = 0.00m;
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

    public static decimal ResolveUnitPrice(Course course, int totalSessions)
    {
        int safeSessions = totalSessions > 0 ? totalSessions : 40;
        if (course.TuitionFee > 0 && safeSessions > 0)
        {
            decimal derived = Math.Round(course.TuitionFee / safeSessions, 0, MidpointRounding.AwayFromZero);
            if (course.PricePerSession <= 0 || Math.Abs(course.PricePerSession * safeSessions - course.TuitionFee) > safeSessions)
            {
                return derived;
            }
            return course.PricePerSession;
        }

        return course.PricePerSession > 0 ? course.PricePerSession : 10000m;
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
        decimal unitPrice = ResolveUnitPrice(course, totalSessions);

        decimal maxProgressPct = course.MaxEnrollmentProgressPct > 0
            ? course.MaxEnrollmentProgressPct
            : DefaultMaxEnrollmentProgressPct;

        decimal progressPct = ComputeCourseProgressPercent(course, progressMetrics);
        bool isEnrollmentClosed = progressPct > maxProgressPct;

        int passedSessions = Math.Clamp(
            (int)Math.Round(totalSessions * (progressPct / 100m), MidpointRounding.AwayFromZero),
            0,
            totalSessions);
        int remainingSessions = Math.Max(0, totalSessions - passedSessions);

        var assessedSkills = orderedSkills.Where(s => s.MasteryScore.HasValue).ToList();
        bool hasBaseline = assessedSkills.Count > 0;

        // Không còn tính miễn giảm >= 85% và không tính phí video record buổi đã qua:
        // Khóa mới (passedSessions = 0) giữ nguyên giá; khóa đang học trừ thẳng các buổi đã qua.
        const int exemptSessions = 0;
        const int makeupSessions = 0;
        var exemptList = Array.Empty<TuitionSkillItemDto>();
        var makeupList = Array.Empty<TuitionSkillItemDto>();

        int payableSessions = remainingSessions;
        const decimal makeupUnitPrice = 0m;
        decimal originalAmount = course.TuitionFee > 0 && Math.Abs(unitPrice * totalSessions - course.TuitionFee) <= totalSessions
            ? course.TuitionFee
            : unitPrice * totalSessions;
        decimal finalAmount = passedSessions == 0
            ? originalAmount
            : Math.Min(originalAmount, unitPrice * remainingSessions);
        decimal discountAmount = Math.Max(0m, originalAmount - finalAmount);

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
            ExemptMasteryThreshold: 0m,
            HasDiagnosticBaseline: hasBaseline,
            AssessedSkillCount: assessedSkills.Count,
            ExemptSkills: exemptList,
            MakeupSkills: makeupList,
            PlacementPreview: placementPreview,
            MakeupUnitPrice: makeupUnitPrice,
            StartDate: progressMetrics?.TermStartDate,
            EndDate: progressMetrics?.TermEndDate);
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

