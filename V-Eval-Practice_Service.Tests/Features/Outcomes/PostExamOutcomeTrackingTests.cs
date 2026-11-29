using System;
using System.Collections.Generic;
using System.Text.Json;
using FluentAssertions;
using V_Eval_Practice_Service.Application.Features.Outcomes.DTOs;
using V_Eval_Practice_Service.Application.Features.Outcomes.Services;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.Outcomes;

public class PostExamOutcomeTrackingTests
{
    private static readonly DateOnly FixedToday = new(2026, 11, 29);

    [Theory]
    [InlineData(-1)]
    [InlineData(-50)]
    [InlineData(1201)]
    [InlineData(1500)]
    public void ValidateSubmissionRequest_OutOfRangeScore_ShouldFailValidation(int invalidScore)
    {
        var req = new SubmitRealExamResultRequestDto
        {
            ExamPhase = "PHASE_1",
            ExamDate = "2026-04-05",
            OfficialScore = invalidScore
        };

        var result = OutcomeAnalyticsCalculator.ValidateSubmissionRequest(req, FixedToday);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Outcome.InvalidOfficialScore");
    }

    [Fact]
    public void ValidateSubmissionRequest_FutureExamDate_ShouldFailValidation()
    {
        var req = new SubmitRealExamResultRequestDto
        {
            ExamPhase = "PHASE_1",
            ExamDate = "2026-12-15",
            OfficialScore = 860
        };

        var result = OutcomeAnalyticsCalculator.ValidateSubmissionRequest(req, FixedToday);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Outcome.FutureExamDate");
    }

    [Fact]
    public void ValidateSubmissionRequest_ForbiddenAdmissionFields_ShouldRejectPerOs01AndBrA()
    {
        const string rawJson = """
        {
          "examPhase": "PHASE_1",
          "examDate": "2026-04-05",
          "officialScore": 910,
          "isAdmitted": true,
          "admittedUniversity": "HCMUT"
        }
        """;

        var req = JsonSerializer.Deserialize<SubmitRealExamResultRequestDto>(
            rawJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        var result = OutcomeAnalyticsCalculator.ValidateSubmissionRequest(req, FixedToday);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Outcome.AdmissionTrackingForbidden");
    }

    [Fact]
    public void ValidateSubmissionRequest_SpoofedSnapshotFields_ShouldRejectPerBrB()
    {
        const string rawJson = """
        {
          "examPhase": "PHASE_1",
          "examDate": "2026-04-05",
          "officialScore": 900,
          "baselineScore": 400
        }
        """;

        var req = JsonSerializer.Deserialize<SubmitRealExamResultRequestDto>(
            rawJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        var result = OutcomeAnalyticsCalculator.ValidateSubmissionRequest(req, FixedToday);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Outcome.ImmutableSnapshots");
    }

    [Fact]
    public void RealExamResult_MissingBaseline_ShouldSaveScoreWithoutComputingGain_AndMarkSelfReported()
    {
        var entity = new RealExamResult
        {
            StudentId = Guid.NewGuid(),
            ExamYear = 2026,
            ExamPhase = "PHASE_1",
            ExamDate = new DateOnly(2026, 4, 5),
            TargetScore = 800,
            BaselineScore = null,
            CourseEndScore = 790,
            CourseEndScoreMin = 760,
            CourseEndScoreMax = 820,
            OfficialScore = 810
        };

        entity.RecalculateDerivedMetrics(courseEndDate: new DateOnly(2026, 3, 30));

        entity.ScoreGain.Should().BeNull();
        entity.IsGoalMet.Should().BeTrue();
        entity.IsEligibleForForecastEval.Should().BeTrue();
        entity.IsWithinForecastRange.Should().BeTrue();
        entity.IsSelfReported.Should().BeTrue();
    }

    [Fact]
    public void RealExamResult_ExamBeforeCourseEnd_ShouldExcludeFromForecastIndicator()
    {
        var entity = new RealExamResult
        {
            StudentId = Guid.NewGuid(),
            ExamYear = 2026,
            ExamPhase = "PHASE_1",
            ExamDate = new DateOnly(2026, 3, 20), // Trước ngày bế giảng khóa 2026-04-10
            TargetScore = 850,
            BaselineScore = 650,
            CourseEndScore = 800,
            CourseEndScoreMin = 770,
            CourseEndScoreMax = 830,
            OfficialScore = 790
        };

        entity.RecalculateDerivedMetrics(courseEndDate: new DateOnly(2026, 4, 10));

        entity.ScoreGain.Should().Be(140);
        entity.IsGoalMet.Should().BeFalse();
        entity.IsEligibleForForecastEval.Should().BeFalse();
        entity.IsWithinForecastRange.Should().BeNull();
    }

    [Fact]
    public void BuildCohortSummary_SampleUnderFive_ShouldSuppressAllAggregatesPerBrE()
    {
        var records = new List<RealExamResult>();
        for (int i = 0; i < 4; i++)
        {
            var r = new RealExamResult
            {
                StudentId = Guid.NewGuid(),
                ExamYear = 2026,
                ExamDate = new DateOnly(2026, 4, 5),
                BaselineScore = 600,
                TargetScore = 750,
                CourseEndScore = 760,
                CourseEndScoreMin = 730,
                CourseEndScoreMax = 790,
                OfficialScore = 780
            };
            r.RecalculateDerivedMetrics(new DateOnly(2026, 3, 31));
            records.Add(r);
        }

        var summary = OutcomeAnalyticsCalculator.BuildCohortSummary(records);

        summary.SampleSize.Should().Be(4);
        summary.IsSuppressedByPrivacy.Should().BeTrue();
        summary.AvgScoreGain.Should().BeNull();
        summary.GoalAchievementRate.Should().BeNull();
        summary.SemAccuracyRate.Should().BeNull();
        summary.MeanAbsoluteError.Should().BeNull();
    }

    [Fact]
    public void BuildCohortSummary_FiveOrMoreStudents_ShouldComputeExactMetricsAndTrackExclusions()
    {
        var courseEnd = new DateOnly(2026, 3, 31);
        var records = new List<RealExamResult>
        {
            // HS 1: Đủ đầu vào, đạt mục tiêu, trong khoảng SEM
            CreateEvaluatedRecord(baseline: 600, target: 750, forecast: 760, min: 730, max: 790, official: 780, examDate: new DateOnly(2026, 4, 5), courseEnd),
            // HS 2: Đủ đầu vào, đạt mục tiêu, trong khoảng SEM
            CreateEvaluatedRecord(baseline: 650, target: 800, forecast: 810, min: 780, max: 840, official: 820, examDate: new DateOnly(2026, 4, 5), courseEnd),
            // HS 3: Đủ đầu vào, KHÔNG đạt mục tiêu, ngoài khoảng SEM
            CreateEvaluatedRecord(baseline: 580, target: 780, forecast: 750, min: 720, max: 780, official: 700, examDate: new DateOnly(2026, 4, 5), courseEnd),
            // HS 4: Thiếu đầu vào (Loại khỏi mức tăng điểm), đạt mục tiêu, trong khoảng SEM
            CreateEvaluatedRecord(baseline: null, target: 720, forecast: 740, min: 710, max: 770, official: 750, examDate: new DateOnly(2026, 4, 5), courseEnd),
            // HS 5: Thi trước ngày bế giảng (Loại khỏi chỉ số dự báo), đạt mục tiêu
            CreateEvaluatedRecord(baseline: 700, target: 820, forecast: 830, min: 800, max: 860, official: 850, examDate: new DateOnly(2026, 3, 15), courseEnd)
        };

        var summary = OutcomeAnalyticsCalculator.BuildCohortSummary(records);

        summary.SampleSize.Should().Be(5);
        summary.IsSuppressedByPrivacy.Should().BeFalse();

        // Score Gain: HS1(+180), HS2(+170), HS3(+120), HS5(+150) => TB = +155.0, n=4, loại 1
        summary.ScoreGainSampleSize.Should().Be(4);
        summary.ScoreGainExcludedCount.Should().Be(1);
        summary.AvgScoreGain.Should().Be(155.0);

        // Goal Achievement: 4/5 đạt => 80.0%
        summary.GoalSampleSize.Should().Be(5);
        summary.GoalMetCount.Should().Be(4);
        summary.GoalAchievementRate.Should().Be(80.0);

        // Forecast Eval: HS1..HS4 đủ điều kiện (n=4, loại HS5 thi sớm = 1). Trong khoảng SEM: HS1, HS2, HS4 => 3/4 = 75.0%
        summary.ForecastSampleSize.Should().Be(4);
        summary.ForecastExcludedCount.Should().Be(1);
        summary.SemAccuracyRate.Should().Be(75.0);
    }

    private static RealExamResult CreateEvaluatedRecord(
        int? baseline,
        int? target,
        int? forecast,
        int? min,
        int? max,
        int official,
        DateOnly examDate,
        DateOnly courseEnd)
    {
        var r = new RealExamResult
        {
            StudentId = Guid.NewGuid(),
            ExamYear = examDate.Year,
            ExamPhase = "PHASE_1",
            ExamDate = examDate,
            BaselineScore = baseline,
            TargetScore = target,
            CourseEndScore = forecast,
            CourseEndScoreMin = min,
            CourseEndScoreMax = max,
            OfficialScore = official
        };
        r.RecalculateDerivedMetrics(courseEnd);
        return r;
    }
}
