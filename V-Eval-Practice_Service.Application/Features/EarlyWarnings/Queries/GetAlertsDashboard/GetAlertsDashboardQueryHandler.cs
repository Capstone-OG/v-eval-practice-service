using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;

namespace V_Eval_Practice_Service.Application.Features.EarlyWarnings.Queries.GetAlertsDashboard;

public class GetAlertsDashboardQueryHandler : IRequestHandler<GetAlertsDashboardQuery, Result<EarlyWarningsDashboardResponseDto>>
{
    private readonly ISystemAlertRepository _alertRepository;
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly IScorePredictionRepository _predictionRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly IStudentActivityRepository? _activityRepository;
    private readonly IExamSubmissionRepository? _examSubmissionRepository;

    public GetAlertsDashboardQueryHandler(
        ISystemAlertRepository alertRepository,
        IClassEnrollmentRepository classEnrollmentRepository,
        IScorePredictionRepository predictionRepository,
        IIdentityGrpcClient identityGrpcClient,
        IStudentActivityRepository? activityRepository = null,
        IExamSubmissionRepository? examSubmissionRepository = null)
    {
        _alertRepository = alertRepository;
        _classEnrollmentRepository = classEnrollmentRepository;
        _predictionRepository = predictionRepository;
        _identityGrpcClient = identityGrpcClient;
        _activityRepository = activityRepository;
        _examSubmissionRepository = examSubmissionRepository;
    }

    public async Task<Result<EarlyWarningsDashboardResponseDto>> Handle(
        GetAlertsDashboardQuery query,
        CancellationToken cancellationToken)
    {
        Guid? effectiveClassId = query.ClassId;
        string className = "Tất cả học sinh";

        // 1. Xác định lớp học cần tra cứu nếu có
        if (effectiveClassId.HasValue && effectiveClassId.Value != Guid.Empty)
        {
            var targetClass = await _classEnrollmentRepository.GetClassByIdAsync(effectiveClassId.Value, cancellationToken);
            if (targetClass != null)
            {
                className = targetClass.Name;
            }
        }

        // 2. Truy xuất danh sách cảnh báo
        List<Domain.Entities.SystemAlert> allAlerts;
        if (effectiveClassId.HasValue && effectiveClassId.Value != Guid.Empty)
        {
            allAlerts = await _alertRepository.GetAlertsByClassAsync(
                effectiveClassId.Value,
                alertType: null,
                isResolved: null,
                ct: cancellationToken);
        }
        else
        {
            // Nếu không giới hạn theo lớp, lấy toàn bộ cảnh báo trong hệ thống
            allAlerts = await _alertRepository.GetAllAlertsAsync(
                alertType: null,
                isResolved: null,
                ct: cancellationToken);
        }

        // 2b. Tự động nâng cấp cảnh báo Cấp 2 (YELLOW) tồn đọng quá 7 ngày chưa xử lý lên Cấp 3 (RED - TIER_3_CRITICAL) theo MGR_19 / BR-24
        var escalationCutoff = DateTime.UtcNow.AddDays(-7);
        foreach (var staleAlert in allAlerts.Where(a =>
                     a.ResolvedAt == null &&
                     a.AlertType.Equals("YELLOW", StringComparison.OrdinalIgnoreCase) &&
                     a.CreatedAt <= escalationCutoff))
        {
            staleAlert.AlertType = "RED";
            if (!staleAlert.Message.Contains("[TIER_3_CRITICAL", StringComparison.OrdinalIgnoreCase))
            {
                staleAlert.Message = $"[TIER_3_CRITICAL - Tự động nâng cấp do quá hạn 7 ngày] {staleAlert.Message}";
            }
            await _alertRepository.UpdateAsync(staleAlert, cancellationToken);
        }

        // 3. Áp dụng bộ lọc IsResolved và AlertType cho danh sách chi tiết
        var filtered = allAlerts.AsEnumerable();
        if (query.IsResolved == true)
        {
            filtered = filtered.Where(a => a.ResolvedAt != null);
        }
        else if (query.IsResolved == false)
        {
            filtered = filtered.Where(a => a.ResolvedAt == null);
        }

        if (!string.IsNullOrWhiteSpace(query.AlertType))
        {
            var normType = query.AlertType.Trim().ToUpperInvariant();
            filtered = filtered.Where(a => a.AlertType.Equals(normType, StringComparison.OrdinalIgnoreCase));
        }

        // 3b. Khử trùng lặp: Mỗi học sinh chỉ giữ lại 1 cảnh báo mới nhất cho mỗi phân loại cảnh báo
        var filteredList = filtered
            .GroupBy(a => new { a.StudentId, a.AlertType })
            .Select(g => g.OrderByDescending(a => a.CreatedAt).First())
            .OrderByDescending(a => a.CreatedAt)
            .ToList();

        var studentIds = filteredList.Select(a => a.StudentId).Distinct().ToList();

        // 4. Lấy điểm dự báo mới nhất của từng học sinh theo batch (tránh N+1 query; giữ fallback cho mock test cũ)
        var predictionsDict = studentIds.Count > 0
            ? (await _predictionRepository.GetLatestByStudentIdsAsync(studentIds, cancellationToken) ?? new Dictionary<Guid, Domain.Entities.ScorePrediction>())
            : new Dictionary<Guid, Domain.Entities.ScorePrediction>();
        if (predictionsDict.Count == 0 && studentIds.Count > 0)
        {
            foreach (var sid in studentIds)
            {
                var p = await _predictionRepository.GetLatestByStudentIdAsync(sid, cancellationToken);
                if (p != null) predictionsDict[sid] = p;
            }
        }

        // 4b. Truy vấn chỉ số từ PracticeDbContext tuần tự (EF Core DbContext không thread-safe),
        // còn các lời gọi Identity gRPC chạy song song để tối ưu latency.
        var studyHoursDict = _activityRepository != null && studentIds.Count > 0
            ? await _activityRepository.GetStudyHoursBatchAsync(studentIds, days: 7, cancellationToken)
            : new Dictionary<Guid, double>();
        var attendanceDict = _activityRepository != null && studentIds.Count > 0
            ? await _activityRepository.GetAttendanceRateBatchAsync(studentIds, cancellationToken)
            : new Dictionary<Guid, double?>();
        var flaggedDict = _examSubmissionRepository != null && studentIds.Count > 0
            ? await _examSubmissionRepository.GetFlaggedCountBatchAsync(studentIds, cancellationToken)
            : new Dictionary<Guid, int>();

        var studentNamesTask = studentIds.Count > 0
            ? _identityGrpcClient.GetStudentNamesAsync(studentIds, cancellationToken)
            : Task.FromResult(new Dictionary<Guid, string>());

        var committedTask = Task.Run(async () =>
        {
            var dict = new Dictionary<Guid, double>();
            if (studentIds.Count == 0) return dict;
            using var sem = new SemaphoreSlim(8);
            var tasks = studentIds.Select(async sid =>
            {
                await sem.WaitAsync(cancellationToken);
                try
                {
                    var hrs = await _identityGrpcClient.GetStudentWeeklyCommittedHoursAsync(sid, cancellationToken);
                    return (sid, hrs);
                }
                catch
                {
                    return (sid, 10.0);
                }
                finally
                {
                    sem.Release();
                }
            });
            var results = await Task.WhenAll(tasks);
            foreach (var (sid, hrs) in results) dict[sid] = hrs;
            return dict;
        }, cancellationToken);

        await Task.WhenAll(studentNamesTask, committedTask);

        var studentNamesDict = await studentNamesTask;
        var committedDict = await committedTask;

        var alertItems = filteredList.Select(a =>
        {
            predictionsDict.TryGetValue(a.StudentId, out var p);
            var studentName = studentNamesDict.TryGetValue(a.StudentId, out var resolvedName) && !string.IsNullOrWhiteSpace(resolvedName)
                ? resolvedName
                : $"Học sinh {a.StudentId.ToString()[..8].ToUpperInvariant()}";

            double? weeklyHours = studyHoursDict.TryGetValue(a.StudentId, out var wh) ? wh : null;
            double? committedHours = committedDict.TryGetValue(a.StudentId, out var ch) ? ch : null;
            double? commitPct = weeklyHours.HasValue && committedHours is > 0
                ? Math.Round(Math.Clamp(weeklyHours.Value / committedHours.Value * 100.0, 0.0, 200.0), 1)
                : null;
            double? attRate = attendanceDict.TryGetValue(a.StudentId, out var ar) ? ar : null;
            int flaggedCount = flaggedDict.TryGetValue(a.StudentId, out var fc) ? fc : 0;
            int tier = EarlyWarningTierEvaluator.InferAlertTier(
                a.AlertType,
                p?.DeficitScore,
                commitPct,
                flaggedCount,
                a.EscalatedAt != null);

            return new AlertDashboardItemDto
            {
                AlertId = a.AlertId,
                StudentId = a.StudentId,
                StudentName = studentName,
                AlertType = a.AlertType,
                Message = a.Message,
                IsRead = a.IsRead,
                CurrentPredictedScore = p?.PredictedScore,
                TargetScore = p?.TargetScore,
                DeficitScore = p?.DeficitScore,
                WeeklyStudyHours = weeklyHours,
                CommittedStudyHours = committedHours,
                StudyCommitmentPct = commitPct,
                AttendanceRate = attRate,
                FlaggedSubmissionsCount = flaggedCount,
                AlertTier = tier,
                HandledBy = a.HandledBy,
                ResolutionNotes = a.ResolutionNotes,
                ResolvedAt = a.ResolvedAt,
                CreatedAt = a.CreatedAt,
                EscalatedAt = a.EscalatedAt,
                EscalatedBy = a.EscalatedBy,
                EscalationNotes = a.EscalationNotes,
                CounselingDate = a.CounselingDate,
                CounselingFormat = a.CounselingFormat,
                CounselingLocation = a.CounselingLocation,
                ProposedTargetScore = a.ProposedTargetScore,
                CounselingStatus = a.CounselingStatus,
                ParentConfirmedAt = a.ParentConfirmedAt,
                ParentNotes = a.ParentNotes
            };
        }).ToList();

        var response = new EarlyWarningsDashboardResponseDto
        {
            ClassId = effectiveClassId,
            ClassName = className,
            TotalAlerts = allAlerts.Count,
            ActiveAlertsCount = allAlerts.Count(a => a.ResolvedAt == null),
            RedAlertsCount = allAlerts.Count(a => a.AlertType.Equals("RED", StringComparison.OrdinalIgnoreCase)),
            YellowAlertsCount = allAlerts.Count(a => a.AlertType.Equals("YELLOW", StringComparison.OrdinalIgnoreCase)),
            UnrealisticGoalCount = allAlerts.Count(a => a.AlertType.Equals("UNREALISTIC_GOAL", StringComparison.OrdinalIgnoreCase)),
            ResolvedAlertsCount = allAlerts.Count(a => a.ResolvedAt != null),
            Alerts = alertItems
        };

        return Result<EarlyWarningsDashboardResponseDto>.Success(response);
    }
}
