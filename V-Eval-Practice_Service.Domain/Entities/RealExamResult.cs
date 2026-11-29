using System;

namespace V_Eval_Practice_Service.Domain.Entities;

/// <summary>
/// Điểm thi ĐGNL ĐHQG-HCM chính thức tự khai của học sinh, gắn tự động 2 bản chụp cố định (BASELINE &amp; COURSE_END).
/// Tuân thủ nghiêm ngặt phạm vi OS-01 và quy tắc BR-A, BR-B, BR-C:
/// - Chỉ dùng điểm thi thật làm cơ sở, không thu thập kết quả trúng tuyển đại học.
/// - Điểm đầu vào (Baseline) và dự báo cuối đợt (CourseEnd) là bản chụp bất biến.
/// - Điểm thi thật được gắn nhãn dữ liệu tự khai (IsSelfReported = true).
/// </summary>
public class RealExamResult
{
    public Guid ExamResultId { get; set; } = Guid.NewGuid();
    public Guid StudentId { get; set; }
    public Guid? RegistrationId { get; set; }
    public Guid? CourseId { get; set; }
    public Guid? CampusId { get; set; }

    public int ExamYear { get; set; }
    public string ExamPhase { get; set; } = "PHASE_1";
    public DateOnly ExamDate { get; set; }

    public int? TargetScore { get; set; }
    public int? BaselineScore { get; set; }
    public int? CourseEndScore { get; set; }
    public int? CourseEndScoreMin { get; set; }
    public int? CourseEndScoreMax { get; set; }

    public int OfficialScore { get; set; }
    public int? ScoreGain { get; set; }
    public bool? IsGoalMet { get; set; }
    public bool IsEligibleForForecastEval { get; set; } = true;
    public bool? IsWithinForecastRange { get; set; }

    public bool IsSelfReported { get; set; } = true;
    public bool IsVerified { get; set; } = false;
    public string? ProofImageUrl { get; set; }
    public short? CourseRating { get; set; }
    public string? CourseFeedback { get; set; }

    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? RecordedBy { get; set; }

    /// <summary>
    /// Tính toán lại các chỉ số dẫn xuất từ điểm thi thật và 2 bản chụp bất biến (BR-B, BR-F, Luồng ngoại lệ 1 &amp; 2).
    /// </summary>
    public void RecalculateDerivedMetrics(DateOnly? courseEndDate)
    {
        // Luồng ngoại lệ 1: Chưa có điểm đầu vào -> lưu điểm thật nhưng không tính mức tăng điểm
        ScoreGain = BaselineScore.HasValue ? OfficialScore - BaselineScore.Value : null;

        // Đạt điểm mục tiêu: OfficialScore >= TargetScore
        IsGoalMet = TargetScore.HasValue && TargetScore.Value > 0
            ? OfficialScore >= TargetScore.Value
            : null;

        // Luồng ngoại lệ 2: Học sinh thi trước ngày kết thúc khóa -> không đưa vào chỉ số dự báo
        IsEligibleForForecastEval = !courseEndDate.HasValue || ExamDate >= courseEndDate.Value;

        if (IsEligibleForForecastEval &&
            CourseEndScore.HasValue &&
            CourseEndScoreMin.HasValue &&
            CourseEndScoreMax.HasValue)
        {
            IsWithinForecastRange = OfficialScore >= CourseEndScoreMin.Value &&
                                    OfficialScore <= CourseEndScoreMax.Value;
        }
        else
        {
            IsWithinForecastRange = null;
        }

        // BR-C: Dữ liệu học sinh nộp luôn đánh dấu tự khai
        IsSelfReported = true;
    }
}
