using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace V_Eval_Practice_Service.Application.Features.Outcomes.DTOs;

/// <summary>
/// Payload học sinh gửi hoặc cập nhật điểm thi ĐGNL ĐHQG-HCM chính thức (Tuân thủ OS-01, BR-A, BR-B, BR-C).
/// </summary>
public class SubmitRealExamResultRequestDto
{
    public int? ExamYear { get; set; }
    public string ExamPhase { get; set; } = "PHASE_1";
    public string ExamDate { get; set; } = string.Empty;
    public int OfficialScore { get; set; }
    public string? ProofImageUrl { get; set; }
    public short? CourseRating { get; set; }
    public string? CourseFeedback { get; set; }

    /// <summary>
    /// Cho phép cập nhật bản ghi đã nộp của cùng đợt thi (mặc định false để chặn nộp trùng theo Luồng ngoại lệ 3).
    /// </summary>
    public bool AllowUpdateExisting { get; set; } = false;

    /// <summary>
    /// Thu giữ các trường ngoài hợp đồng để chặn tuyệt đối việc gửi thông tin trúng tuyển đại học/ngành (OS-01, BR-A).
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Bản ghi kết quả thi thật cá nhân kèm 2 bản chụp điểm mốc bất biến (BASELINE &amp; COURSE_END).
/// </summary>
public class RealExamOutcomeItemDto
{
    public Guid ExamResultId { get; set; }
    public Guid StudentId { get; set; }
    public string? StudentName { get; set; }
    public string? StudentEmail { get; set; }
    public string? SchoolName { get; set; }
    public Guid? RegistrationId { get; set; }
    public Guid? CourseId { get; set; }
    public string? CourseCode { get; set; }
    public string? CourseName { get; set; }
    public Guid? CampusId { get; set; }
    public string? CampusName { get; set; }

    public int ExamYear { get; set; }
    public string ExamPhase { get; set; } = "PHASE_1";
    public string ExamPhaseLabel { get; set; } = "Đợt 1";
    public string ExamDate { get; set; } = string.Empty;

    public int? TargetScore { get; set; }
    public int? BaselineScore { get; set; }
    public int? CourseEndScore { get; set; }
    public int? CourseEndScoreMin { get; set; }
    public int? CourseEndScoreMax { get; set; }

    public int OfficialScore { get; set; }
    public int? ScoreGain { get; set; }
    public bool? IsGoalMet { get; set; }
    public bool IsEligibleForForecastEval { get; set; }
    public bool? IsWithinForecastRange { get; set; }

    public bool IsSelfReported { get; set; } = true;
    public bool HasProofAttachment { get; set; }
    public bool IsVerified { get; set; }
    public string DataSourceLabel { get; set; } = "Dữ liệu tự khai";
    public string? ProofImageUrl { get; set; }

    public short? CourseRating { get; set; }
    public string? CourseFeedback { get; set; }
    public string? ForecastEvalNote { get; set; }

    public DateTime RecordedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Phản hồi danh sách kết quả thi thật và mốc tham chiếu của riêng học sinh đang đăng nhập.
/// </summary>
public class MyExamOutcomeResponseDto
{
    public Guid StudentId { get; set; }
    public Guid? ActiveRegistrationId { get; set; }
    public Guid? ActiveCourseId { get; set; }
    public string? ActiveCourseName { get; set; }
    public string? ActiveCourseEndDate { get; set; }

    public int? CurrentTargetScore { get; set; }
    public int? ImmutableBaselineScore { get; set; }
    public int? ImmutableCourseEndScore { get; set; }
    public int? ImmutableCourseEndMin { get; set; }
    public int? ImmutableCourseEndMax { get; set; }

    public string ScopeDisclaimer { get; set; } =
        "Chỉ theo dõi điểm thi ĐGNL ĐHQG-HCM chính thức tự khai để đánh giá tiến bộ so với đầu vào; không thu thập kết quả trúng tuyển đại học và không tư vấn chọn trường/ngành (OS-01, BR-A, BR-F).";

    public IReadOnlyList<RealExamOutcomeItemDto> Results { get; set; } = Array.Empty<RealExamOutcomeItemDto>();
}

/// <summary>
/// Thống kê tổng hợp hiệu quả đào tạo của một nhóm (Khóa học / Cơ sở / Toàn hệ thống), tuân thủ BR-E (N &gt;= 5) &amp; BR-F.
/// </summary>
public class CohortMetricSummaryDto
{
    public Guid? CampusId { get; set; }
    public string? CampusName { get; set; }
    public Guid? CourseId { get; set; }
    public string? CourseCode { get; set; }
    public string? CourseName { get; set; }
    public int? CohortYear { get; set; }

    public int SampleSize { get; set; }
    public int MinimumRequiredSample { get; set; } = 5;
    public bool IsSuppressedByPrivacy { get; set; }
    public string? SuppressionReason { get; set; }

    public double? AvgBaselineScore { get; set; }
    public double? AvgOfficialScore { get; set; }

    // Chỉ số 1: Mức tăng điểm (Điểm thi thật - Điểm đầu vào)
    public double? AvgScoreGain { get; set; }
    public int ScoreGainSampleSize { get; set; }
    public int ScoreGainExcludedCount { get; set; }

    // Chỉ số 2: Tỷ lệ đạt điểm mục tiêu (Điểm thi thật >= Điểm mục tiêu)
    public double? GoalAchievementRate { get; set; }
    public int GoalMetCount { get; set; }
    public int GoalSampleSize { get; set; }
    public int GoalExcludedCount { get; set; }

    // Chỉ số 3: Độ khớp dự báo cuối đợt (Tham khảo - BR-F)
    public double? MeanForecastError { get; set; }
    public double? MeanAbsoluteError { get; set; }
    public double? SemAccuracyRate { get; set; }
    public int ForecastWithinRangeCount { get; set; }
    public int ForecastSampleSize { get; set; }
    public int ForecastExcludedCount { get; set; }

    // Đánh giá khóa học tùy chọn & minh chứng
    public int SelfReportedCount { get; set; }
    public int WithProofCount { get; set; }
    public int VerifiedCount { get; set; }
    public double? AvgCourseRating { get; set; }
    public int RatingSampleSize { get; set; }
}

public class VerifyRealExamResultRequestDto
{
    public bool IsVerified { get; set; } = true;
}

/// <summary>
/// Báo cáo hiệu quả đào tạo cấp Cơ sở dành cho Academic Manager.
/// </summary>
public class CampusOutcomeReportResponseDto
{
    public Guid CampusId { get; set; }
    public string? CampusName { get; set; }
    public int? CohortYear { get; set; }
    public CohortMetricSummaryDto Overview { get; set; } = new();
    public IReadOnlyList<CohortMetricSummaryDto> ByCourse { get; set; } = Array.Empty<CohortMetricSummaryDto>();
    public IReadOnlyList<RealExamOutcomeItemDto> StudentResults { get; set; } = Array.Empty<RealExamOutcomeItemDto>();
    public string MethodologicalDisclaimer { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Báo cáo đối sánh hiệu quả đào tạo toàn hệ thống dành cho Academic Director.
/// </summary>
public class SystemOutcomeReportResponseDto
{
    public int? CohortYear { get; set; }
    public CohortMetricSummaryDto SystemOverview { get; set; } = new();
    public IReadOnlyList<CohortMetricSummaryDto> ByCampus { get; set; } = Array.Empty<CohortMetricSummaryDto>();
    public IReadOnlyList<CohortMetricSummaryDto> ByCourse { get; set; } = Array.Empty<CohortMetricSummaryDto>();
    public IReadOnlyList<RealExamOutcomeItemDto> StudentResults { get; set; } = Array.Empty<RealExamOutcomeItemDto>();
    public string MethodologicalDisclaimer { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}
