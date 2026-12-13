using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Predictions.Commands.RecalculatePrediction;
using V_Eval_Practice_Service.Application.Features.Predictions.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Predictions.Queries.GetMyForecast;

public class GetMyForecastQueryHandler : IRequestHandler<GetMyForecastQuery, Result<MyForecastResponseDto>>
{
    private const string LegacyPlaceholderSkillId = "a0000001-0000-0000-0000-000000000001";

    private readonly IScorePredictionRepository _predictionRepo;
    private readonly ISender _mediator;
    private readonly IIdentityGrpcClient? _identityGrpc;
    private readonly ILearningRoadmapRepository? _roadmapRepo;
    private readonly IExamSubmissionRepository? _examSubmissionRepo;
    private readonly IScorePrescriptionRepository? _prescriptionRepo;
    private readonly ILogger<GetMyForecastQueryHandler> _logger;

    public GetMyForecastQueryHandler(
        IScorePredictionRepository predictionRepo,
        ISender mediator,
        ILogger<GetMyForecastQueryHandler>? logger = null,
        IIdentityGrpcClient? identityGrpc = null,
        ILearningRoadmapRepository? roadmapRepo = null,
        IExamSubmissionRepository? examSubmissionRepo = null,
        IScorePrescriptionRepository? prescriptionRepo = null)
    {
        _predictionRepo = predictionRepo;
        _mediator = mediator;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<GetMyForecastQueryHandler>.Instance;
        _identityGrpc = identityGrpc;
        _roadmapRepo = roadmapRepo;
        _examSubmissionRepo = examSubmissionRepo;
        _prescriptionRepo = prescriptionRepo;
    }

    public async Task<Result<MyForecastResponseDto>> Handle(
        GetMyForecastQuery request,
        CancellationToken cancellationToken)
    {
        var latest = await _predictionRepo.GetLatestByStudentIdAsync(request.StudentId, cancellationToken);

        bool shouldRecalculate = latest == null || IsLegacySeededFallback(latest);
        if (!shouldRecalculate && latest != null)
        {
            shouldRecalculate = await HasUnderlyingDataDriftAsync(request.StudentId, latest, cancellationToken);
        }

        if (shouldRecalculate)
        {
            var reason = latest == null ? "chưa có dữ liệu" : "dữ liệu bài thi/mục tiêu vừa cập nhật";
            _logger.LogInformation(
                "[Flow 6] Học sinh {StudentId} cần tính lại dự báo ({Reason}), kích hoạt RecalculatePrediction.",
                request.StudentId, reason);

            var triggerSource = latest?.CalculationSource is { Length: > 0 } && !IsLegacySeededFallback(latest)
                ? "DATA_SYNC"
                : "AUTO_INIT";

            var recalcResult = await _mediator.Send(
                new RecalculatePredictionCommand(
                    request.StudentId,
                    new RecalculatePredictionRequestDto
                    {
                        StudentId = request.StudentId,
                        TriggerSource = triggerSource
                    }),
                cancellationToken);

            if (recalcResult.IsSuccess)
            {
                latest = await _predictionRepo.GetLatestByStudentIdAsync(request.StudentId, cancellationToken);
            }
        }

        if (latest == null)
        {
            return Result<MyForecastResponseDto>.Failure(
                Error.NotFound("Prediction.NotFound", "Không thể khởi tạo dữ liệu dự báo điểm cho học sinh."));
        }

        var prescriptions = DeserializePrescriptions(latest.PrescriptionItems);

        // Đồng bộ trạng thái thực tế từ bảng ScorePrescriptions và RoadmapNodes
        if (prescriptions.Count > 0)
        {
            Dictionary<Guid, ScorePrescription>? prescriptionRowsBySkill = null;
            if (_prescriptionRepo != null)
            {
                try
                {
                    var rows = await _prescriptionRepo.GetByPredictionIdAsync(latest.PredictionId, cancellationToken);
                    prescriptionRowsBySkill = rows
                        .GroupBy(r => r.SkillId)
                        .ToDictionary(g => g.Key, g => g.First());
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[Flow 6] Không thể tải ScorePrescriptions cho Prediction {PredictionId}.", latest.PredictionId);
                }
            }

            Dictionary<Guid, RoadmapNode>? roadmapNodeBySkill = null;
            if (_roadmapRepo != null)
            {
                try
                {
                    var roadmap = await _roadmapRepo.GetActiveByStudentIdAsync(request.StudentId, cancellationToken)
                                  ?? await _roadmapRepo.GetLatestByStudentIdAsync(request.StudentId, cancellationToken);
                    if (roadmap?.Nodes != null)
                    {
                        roadmapNodeBySkill = roadmap.Nodes
                            .GroupBy(n => n.SkillId)
                            .ToDictionary(g => g.Key, g => g.First());
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[Flow 6] Không thể tải RoadmapNodes để đồng bộ Toa bù điểm cho {StudentId}.", request.StudentId);
                }
            }

            foreach (var item in prescriptions)
            {
                ScorePrescription? row = null;
                prescriptionRowsBySkill?.TryGetValue(item.SkillId, out row);
                RoadmapNode? node = null;
                roadmapNodeBySkill?.TryGetValue(item.SkillId, out node);

                item.RoadmapNodeId = row?.RoadmapNodeId ?? node?.NodeId;
                item.IsInRoadmap = node != null;
                item.IsReopened = (node?.ReopenedCount ?? 0) > 0;

                if (row != null)
                {
                    item.PrescriptionStatus = row.Status;
                    if (string.Equals(row.Status, "RESOLVED", StringComparison.OrdinalIgnoreCase))
                    {
                        item.IsRemedied = true;
                    }
                }
                else
                {
                    item.PrescriptionStatus = item.IsRemedied
                        ? "RESOLVED"
                        : (node != null && node.IsPrescriptionBoost ? "IN_PROGRESS" : "RECOMMENDED");
                }
            }
        }
        var predicted = latest.PredictedScore ?? 0;
        var target = latest.TargetScore ?? 0;
        var deficit = Math.Max(0, target - predicted);
        var status = deficit == 0
            ? "ON_TRACK"
            : (deficit > 50 ? "CRITICAL" : "AT_RISK");
        var totalHours = Math.Round(prescriptions.Sum(p => p.StudyHoursNeeded), 1);

        return Result<MyForecastResponseDto>.Success(new MyForecastResponseDto
        {
            StudentId = latest.StudentId,
            Forecast = new ForecastDetailDto
            {
                PredictedScore = latest.PredictedScore,
                ScoreRange = new ScoreRangeDto
                {
                    Min = latest.PredictedScoreMin,
                    Max = latest.PredictedScoreMax
                },
                Sem = latest.SemScore,
                ConfidenceRate = latest.ConfidenceRate,
                TimeBudgetHours = totalHours > 0 ? Math.Max(6.0, totalHours) : 6.0,
                TotalRecommendedHours = totalHours,
                LastUpdated = latest.CreatedAt,
                CalculationSource = latest.CalculationSource
            },
            BalanceSheet = new BalanceSheetDto
            {
                TargetScore = latest.TargetScore,
                DeficitScore = deficit,
                Status = status
            },
            Prescriptions = prescriptions
        });
    }

    private static bool IsLegacySeededFallback(ScorePrediction prediction)
    {
        if (!string.IsNullOrWhiteSpace(prediction.PrescriptionItems) &&
            prediction.PrescriptionItems.Contains(LegacyPlaceholderSkillId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Nếu JSON PrescriptionItems cũ bị lỗi schema/rỗng tên + 0 điểm + 0 giờ -> tự tính lại Toa bù điểm mới
        var parsed = DeserializePrescriptions(prediction.PrescriptionItems);
        if (parsed.Count > 0 && parsed.All(p =>
                p.DeltaScore <= 0 &&
                p.StudyHoursNeeded <= 0 &&
                string.IsNullOrWhiteSpace(p.PatternName)))
        {
            return true;
        }

        return string.Equals(prediction.CalculationSource, "AUTO_INIT", StringComparison.OrdinalIgnoreCase)
               && prediction.PredictedScore == 800
               && prediction.TargetScore == 850
               && prediction.SemScore.HasValue
               && Math.Abs(prediction.SemScore.Value - 24.5) < 0.01;
    }

    private async Task<bool> HasUnderlyingDataDriftAsync(
        Guid studentId,
        ScorePrediction latest,
        CancellationToken ct)
    {
        try
        {
            if (_examSubmissionRepo != null)
            {
                var summaries = await _examSubmissionRepo.GetSummariesByStudentIdAsync(studentId, ct);
                if (summaries != null && summaries.Any(s =>
                        s.TotalQuestions > 0 &&
                        (s.CompletedAt != default ? s.CompletedAt : s.StartedAt) > latest.CreatedAt.AddSeconds(5)))
                {
                    return true;
                }
            }

            if (_identityGrpc != null)
            {
                var profile = await _identityGrpc.GetStudentProfileAsync(studentId, ct);
                if (profile.Exists && profile.TargetScore >= 400 && latest.TargetScore.HasValue &&
                    Math.Abs(profile.TargetScore - latest.TargetScore.Value) >= 5)
                {
                    return true;
                }
            }

            if (_roadmapRepo != null)
            {
                var roadmap = await _roadmapRepo.GetActiveByStudentIdAsync(studentId, ct);
                if (roadmap != null && roadmap.TargetScore >= 400 && latest.TargetScore.HasValue &&
                    Math.Abs(roadmap.TargetScore - latest.TargetScore.Value) >= 5)
                {
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "[Flow 6] Bỏ qua kiểm tra drift dữ liệu dự báo cho {StudentId}", studentId);
        }

        return false;
    }

    private static List<PrescriptionItemDto> DeserializePrescriptions(string? json)
        => PrescriptionItemDto.DeserializeList(json);
}
