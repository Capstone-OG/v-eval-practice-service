using System;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings;

public record EarlyWarningEvaluationInput(
    double StudyHours7Days,
    double StudyHoursPrev7Days,
    double CommittedWeeklyHours,
    int PredictedScore,
    int TargetScore,
    double? ReadinessIndex,
    double? AttendanceRatePct,
    int FlaggedExamsCount);

public record EarlyWarningEvaluationResult(
    int Tier, // 0 = Safe, 1 = YELLOW (Cấp 1), 2 = UNREALISTIC_GOAL / YELLOW Cấp 2, 3 = RED (Cấp 3)
    string AlertType,
    double CommitmentPct,
    int DeficitScore,
    string ReasonMessage);

/// <summary>
/// Bộ phân tầng cảnh báo sớm 3 cấp dựa trên % giờ tự học 7 ngày thực tế, khoảng thâm hụt dự báo và liêm chính thi cử (Core Flow 6 / BR-04).
/// </summary>
public static class EarlyWarningTierEvaluator
{
    public static EarlyWarningEvaluationResult Evaluate(EarlyWarningEvaluationInput input)
    {
        double committed = input.CommittedWeeklyHours > 0 ? input.CommittedWeeklyHours : 10.0;
        double commitmentPct = Math.Round(Math.Clamp(input.StudyHours7Days / committed * 100.0, 0.0, 200.0), 1);
        double prevCommitmentPct = input.StudyHoursPrev7Days > 0
            ? Math.Round(Math.Clamp(input.StudyHoursPrev7Days / committed * 100.0, 0.0, 200.0), 1)
            : commitmentPct;

        int deficit = Math.Max(0, input.TargetScore - input.PredictedScore);
        string attLabel = input.AttendanceRatePct.HasValue
            ? $" · Chuyên cần {input.AttendanceRatePct.Value:F0}%"
            : string.Empty;

        // CẤP 3 (RED - Nghiêm trọng): Giờ học < 40% cam kết (hoặc 2 tuần < 40%), có cờ thi thử vi phạm, tụt >= 200đ, hoặc readiness < 40
        bool severeTwoWeekDrop = commitmentPct < 40.0 && prevCommitmentPct < 40.0;
        bool severeHoursDrop = commitmentPct < 40.0;
        bool flaggedCritical = input.FlaggedExamsCount > 0 && (deficit >= 30 || commitmentPct < 60.0);
        bool lowReadiness = input.ReadinessIndex.HasValue && input.ReadinessIndex.Value < 40.0;

        if (severeTwoWeekDrop || (severeHoursDrop && deficit >= 50) || flaggedCritical || deficit >= 200 || lowReadiness || severeHoursDrop)
        {
            string flagPart = input.FlaggedExamsCount > 0 ? $" · {input.FlaggedExamsCount} bài thi thử bị gắn cờ vi phạm" : string.Empty;
            string deficitPart = deficit > 0 ? $" · Điểm dự báo tụt {deficit} điểm so với mục tiêu {input.TargetScore}" : string.Empty;
            string durationLabel = severeTwoWeekDrop ? "trong 2 tuần liên tiếp" : "tuần qua";

            return new EarlyWarningEvaluationResult(
                Tier: 3,
                AlertType: "RED",
                CommitmentPct: commitmentPct,
                DeficitScore: deficit,
                ReasonMessage:
                $"[Cấp 3 – Nghiêm trọng] Học sinh chỉ đạt {input.StudyHours7Days:F1}/{committed:F1} giờ tự học ({commitmentPct:F0}% cam kết) {durationLabel}{attLabel}{deficitPart}{flagPart}. Đề nghị chuyển Quản lý cơ sở chủ trì họp 3 bên cùng Phụ huynh.");
        }

        // CẤP 2 (Nguy cơ trung bình): Giờ học đạt 40% - 59% cam kết hoặc điểm dự báo tụt >= 30 điểm so với mục tiêu
        if ((commitmentPct >= 40.0 && commitmentPct < 60.0) || deficit >= 30)
        {
            return new EarlyWarningEvaluationResult(
                Tier: 2,
                AlertType: "UNREALISTIC_GOAL",
                CommitmentPct: commitmentPct,
                DeficitScore: deficit,
                ReasonMessage:
                $"[Cấp 2 – Nguy cơ trung bình] Giờ tự học đạt {input.StudyHours7Days:F1}/{committed:F1} giờ ({commitmentPct:F0}% cam kết), điểm dự báo {input.PredictedScore}/{input.TargetScore} đang hụt {deficit} điểm{attLabel}. Giảng viên kích hoạt Toa bù điểm Knapsack ROI và theo dõi sát.");
        }

        // CẤP 1 (YELLOW - Nhắc nhở nhẹ): Giờ học đạt 60% - 79% cam kết hoặc độ sẵn sàng dưới 65
        if ((commitmentPct >= 60.0 && commitmentPct < 80.0) || (input.ReadinessIndex.HasValue && input.ReadinessIndex.Value < 65.0))
        {
            return new EarlyWarningEvaluationResult(
                Tier: 1,
                AlertType: "YELLOW",
                CommitmentPct: commitmentPct,
                DeficitScore: deficit,
                ReasonMessage:
                $"[Cấp 1 – Nhắc nhở nhẹ] Thời lượng tự học 7 ngày qua đạt {input.StudyHours7Days:F1}/{committed:F1} giờ ({commitmentPct:F0}% cam kết), điểm dự báo vẫn ổn định ({input.PredictedScore}/{input.TargetScore}){attLabel}. Giảng viên gửi nhắc nhở nhẹ trực tiếp.");
        }

        return new EarlyWarningEvaluationResult(
            Tier: 0,
            AlertType: "GREEN",
            CommitmentPct: commitmentPct,
            DeficitScore: deficit,
            ReasonMessage: string.Empty);
    }

    public static int InferAlertTier(string alertType, int? deficitScore, double? studyCommitmentPct, int flaggedCount, bool isEscalated)
    {
        if (isEscalated || string.Equals(alertType, "RED", StringComparison.OrdinalIgnoreCase) || flaggedCount > 0)
        {
            return 3;
        }

        if (string.Equals(alertType, "UNREALISTIC_GOAL", StringComparison.OrdinalIgnoreCase)
            || (deficitScore is >= 30)
            || (studyCommitmentPct is >= 40.0 and < 60.0))
        {
            return 2;
        }

        return 1;
    }
}

