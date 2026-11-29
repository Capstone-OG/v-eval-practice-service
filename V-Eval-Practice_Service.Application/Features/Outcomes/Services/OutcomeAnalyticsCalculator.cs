using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Outcomes.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Outcomes.Services;

/// <summary>
/// Bộ máy kiểm tra hợp lệ và tính toán chỉ số hiệu quả đào tạo sau kỳ thi thật (OS-01, BR-A -> BR-F).
/// </summary>
public static class OutcomeAnalyticsCalculator
{
    private static readonly HashSet<string> ForbiddenAdmissionFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "isAdmitted", "is_admitted",
        "admittedUniversity", "admitted_university",
        "universityId", "university_id",
        "universityCode", "university_code",
        "programId", "program_id",
        "admittedMajor", "admitted_major",
        "admissionStatus", "admission_status",
        "admissionResult", "admission_result"
    };

    private static readonly HashSet<string> ImmutableSnapshotFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "baselineScore", "baseline_score",
        "courseEndScore", "course_end_score",
        "courseEndScoreMin", "course_end_score_min",
        "courseEndScoreMax", "course_end_score_max"
    };

    public static Result<(DateOnly ExamDate, int ExamYear, string NormalizedPhase)> ValidateSubmissionRequest(
        SubmitRealExamResultRequestDto? request,
        DateOnly today)
    {
        if (request is null)
        {
            return Result.Failure<(DateOnly, int, string)>(
                Error.Validation("Outcome.EmptyPayload", "Dữ liệu gửi điểm thi thật không được để trống."));
        }

        // OS-01 & BR-A: Tuyệt đối không thu thập kết quả trúng tuyển đại học / ngành
        if (request.ExtensionData is { Count: > 0 })
        {
            foreach (var key in request.ExtensionData.Keys)
            {
                if (ForbiddenAdmissionFields.Contains(key))
                {
                    return Result.Failure<(DateOnly, int, string)>(
                        Error.Validation(
                            "Outcome.AdmissionTrackingForbidden",
                            "Hệ thống chỉ ghi nhận điểm thi ĐGNL chính thức; không thu thập thông tin xét tuyển đại học hoặc ngành học."));
                }

                // Chặn học sinh tự gửi điểm đầu vào hoặc dự báo cuối khóa
                if (ImmutableSnapshotFields.Contains(key))
                {
                    return Result.Failure<(DateOnly, int, string)>(
                        Error.Validation(
                            "Outcome.ImmutableSnapshots",
                            "Điểm đầu vào và điểm dự báo là dữ liệu mốc cố định của hệ thống, không thể chỉnh sửa thủ công."));
                }
            }
        }

        // Luồng ngoại lệ 4: Điểm ngoài khoảng 0 - 1200
        if (request.OfficialScore < 0 || request.OfficialScore > 1200)
        {
            return Result.Failure<(DateOnly, int, string)>(
                Error.Validation(
                    "Outcome.InvalidOfficialScore",
                    "Điểm thi ĐGNL chính thức không hợp lệ (phải nằm trong khoảng 0–1200 điểm)."));
        }

        // Kiểm tra ngày thi hợp lệ và không ở tương lai (Luồng ngoại lệ 4)
        if (string.IsNullOrWhiteSpace(request.ExamDate) ||
            !DateOnly.TryParseExact(
                request.ExamDate.Trim(),
                new[] { "yyyy-MM-dd", "dd/MM/yyyy" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedExamDate))
        {
            return Result.Failure<(DateOnly, int, string)>(
                Error.Validation(
                    "Outcome.InvalidExamDate",
                    "Ngày thi chính thức không đúng định dạng (YYYY-MM-DD)."));
        }

        if (parsedExamDate > today)
        {
            return Result.Failure<(DateOnly, int, string)>(
                Error.Validation(
                    "Outcome.FutureExamDate",
                    "Ngày thi chính thức không được nằm ở tương lai."));
        }

        int effectiveYear = request.ExamYear ?? parsedExamDate.Year;
        if (effectiveYear < 2020 || effectiveYear > today.Year + 1 || effectiveYear != parsedExamDate.Year)
        {
            effectiveYear = parsedExamDate.Year;
        }

        string? normalizedPhase = NormalizeExamPhase(request.ExamPhase);
        if (normalizedPhase is null)
        {
            return Result.Failure<(DateOnly, int, string)>(
                Error.Validation(
                    "Outcome.InvalidExamPhase",
                    "Đợt thi không hợp lệ. Chỉ chấp nhận Đợt 1 (PHASE_1) hoặc Đợt 2 (PHASE_2) của kỳ thi ĐGNL ĐHQG-HCM."));
        }

        if (request.CourseRating.HasValue && (request.CourseRating.Value < 1 || request.CourseRating.Value > 5))
        {
            return Result.Failure<(DateOnly, int, string)>(
                Error.Validation(
                    "Outcome.InvalidCourseRating",
                    "Đánh giá khóa học phải từ 1 đến 5 sao."));
        }

        return Result.Success((parsedExamDate, effectiveYear, normalizedPhase));
    }

    public static string? NormalizeExamPhase(string? rawPhase)
    {
        if (string.IsNullOrWhiteSpace(rawPhase))
            return "PHASE_1";

        string upper = rawPhase.Trim().ToUpperInvariant().Replace("-", "_").Replace(" ", "_");
        return upper switch
        {
            "PHASE_1" or "DOT_1" or "ĐỢT_1" or "1" => "PHASE_1",
            "PHASE_2" or "DOT_2" or "ĐỢT_2" or "2" => "PHASE_2",
            _ => null
        };
    }

    public static string FormatExamPhaseLabel(string? phase) =>
        string.Equals(phase, "PHASE_2", StringComparison.OrdinalIgnoreCase)
            ? "Đợt 2 ĐGNL ĐHQG-HCM"
            : "Đợt 1 ĐGNL ĐHQG-HCM";

    /// <summary>
    /// Tổng hợp chỉ số cho một nhóm học sinh (Khóa học / Cơ sở / Hệ thống), áp dụng nghiêm ngặt ngưỡng BR-E (N &gt;= 5).
    /// </summary>
    public static CohortMetricSummaryDto BuildCohortSummary(
        IReadOnlyList<RealExamResult> records,
        Guid? campusId = null,
        string? campusName = null,
        Guid? courseId = null,
        string? courseCode = null,
        string? courseName = null,
        int? cohortYear = null)
    {
        int totalN = records.Count;
        int minRequired = CohortOutcomeSummary.MinimumSampleThreshold;

        var dto = new CohortMetricSummaryDto
        {
            CampusId = campusId,
            CampusName = campusName,
            CourseId = courseId,
            CourseCode = courseCode,
            CourseName = courseName,
            CohortYear = cohortYear,
            SampleSize = totalN,
            MinimumRequiredSample = minRequired,
            SelfReportedCount = records.Count(r => r.IsSelfReported),
            WithProofCount = records.Count(r => !string.IsNullOrWhiteSpace(r.ProofImageUrl)),
            VerifiedCount = records.Count(r => r.IsVerified)
        };

        // Chỉ hiển thị số liệu tổng hợp khi nhóm có từ 5 học sinh trở lên
        if (totalN < minRequired)
        {
            dto.IsSuppressedByPrivacy = true;
            dto.SuppressionReason = totalN == 0
                ? "Chưa có học viên nào khai báo điểm thi ĐGNL chính thức trong nhóm này."
                : $"Hiện có {totalN}/{minRequired} học viên nộp điểm. Các chỉ số thống kê sẽ tự động hiển thị khi có từ {minRequired} học viên trở lên.";
            return dto;
        }

        dto.IsSuppressedByPrivacy = false;
        dto.AvgOfficialScore = Math.Round(records.Average(r => (double)r.OfficialScore), 1);

        var withBaseline = records.Where(r => r.BaselineScore.HasValue && r.ScoreGain.HasValue).ToList();
        dto.ScoreGainSampleSize = withBaseline.Count;
        dto.ScoreGainExcludedCount = totalN - withBaseline.Count;
        if (withBaseline.Count > 0)
        {
            dto.AvgBaselineScore = Math.Round(withBaseline.Average(r => (double)r.BaselineScore!.Value), 1);
            dto.AvgScoreGain = Math.Round(withBaseline.Average(r => (double)r.ScoreGain!.Value), 1);
        }

        var withGoal = records.Where(r => r.IsGoalMet.HasValue).ToList();
        dto.GoalSampleSize = withGoal.Count;
        dto.GoalExcludedCount = totalN - withGoal.Count;
        if (withGoal.Count > 0)
        {
            dto.GoalMetCount = withGoal.Count(r => r.IsGoalMet == true);
            dto.GoalAchievementRate = Math.Round((dto.GoalMetCount * 100.0) / withGoal.Count, 1);
        }

        // Chỉ số dự báo cuối đợt (BR-F & Luồng ngoại lệ 2: loại trừ học sinh thi trước ngày kết thúc khóa)
        var eligibleForecast = records
            .Where(r => r.IsEligibleForForecastEval && r.CourseEndScore.HasValue)
            .ToList();
        dto.ForecastSampleSize = eligibleForecast.Count;
        dto.ForecastExcludedCount = totalN - eligibleForecast.Count;
        if (eligibleForecast.Count > 0)
        {
            dto.MeanForecastError = Math.Round(
                eligibleForecast.Average(r => (double)(r.OfficialScore - r.CourseEndScore!.Value)), 1);
            dto.MeanAbsoluteError = Math.Round(
                eligibleForecast.Average(r => Math.Abs((double)(r.OfficialScore - r.CourseEndScore!.Value))), 1);

            var withSemBounds = eligibleForecast.Where(r => r.IsWithinForecastRange.HasValue).ToList();
            if (withSemBounds.Count > 0)
            {
                dto.ForecastWithinRangeCount = withSemBounds.Count(r => r.IsWithinForecastRange == true);
                dto.SemAccuracyRate = Math.Round((dto.ForecastWithinRangeCount * 100.0) / withSemBounds.Count, 1);
            }
        }

        var withRating = records.Where(r => r.CourseRating.HasValue).ToList();
        dto.RatingSampleSize = withRating.Count;
        if (withRating.Count > 0)
        {
            dto.AvgCourseRating = Math.Round(withRating.Average(r => (double)r.CourseRating!.Value), 2);
        }

        return dto;
    }
}
