using System;

namespace V_Eval_Practice_Service.Domain.Entities;

/// <summary>
/// Bảng tổng hợp hiệu quả đào tạo theo khóa học và cơ sở (Schema v_eval_outcome).
/// Áp dụng ngưỡng bảo mật k-anonymity N &gt;= 5 học sinh theo BR-E.
/// </summary>
public class CohortOutcomeSummary
{
    public const int MinimumSampleThreshold = 5;

    public Guid SummaryId { get; set; } = Guid.NewGuid();
    public Guid? CourseId { get; set; }
    public Guid CampusId { get; set; }
    public int CohortYear { get; set; }

    public int SampleSize { get; set; }
    public int ExcludedCount { get; set; }
    public bool IsKAnonymous { get; set; }

    public decimal? AvgBaselineScore { get; set; }
    public decimal? AvgOfficialScore { get; set; }
    public decimal? AvgScoreGain { get; set; }
    public decimal? GoalAchievementRate { get; set; }
    public decimal? MeanForecastError { get; set; }
    public decimal? MeanAbsoluteError { get; set; }
    public decimal? SemAccuracyRate { get; set; }

    public DateTime CalculatedAt { get; set; } = DateTime.UtcNow;
}
