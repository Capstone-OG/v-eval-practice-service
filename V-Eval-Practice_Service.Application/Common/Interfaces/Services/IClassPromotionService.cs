using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using V_Eval_Practice_Service.Application.Common.Models;

namespace V_Eval_Practice_Service.Application.Common.Interfaces.Services;

public record ClassPromotionRecommendationDto(
    Guid RecommendationId,
    Guid StudentId,
    string StudentName,
    Guid CurrentClassId,
    string CurrentClassName,
    Guid? TargetClassId,
    string? TargetClassName,
    string? DomainCode,
    Guid? SourceSubmissionId,
    double MasteryScore,
    double ThresholdScore,
    string Reason,
    string Status,
    Guid? ReviewedBy,
    DateTime? ReviewedAt,
    string? ReviewNotes,
    DateTime CreatedAt
);

public record ReviewPromotionRequestDto(
    string Decision, // APPROVED | DISMISSED
    Guid? TargetClassId = null,
    string? ReviewNotes = null
);

/// <summary>
/// Tự động đánh giá và đề xuất chuyển học sinh lên nhóm/lớp Nâng cao khi các bài kiểm tra định kỳ đạt làm chủ > 80%.
/// </summary>
public interface IClassPromotionService
{
    Task<ClassPromotionRecommendationDto?> EvaluateAndCreatePromotionAsync(
        Guid studentId,
        Guid? sourceSubmissionId,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<ClassPromotionRecommendationDto>>> GetRecommendationsAsync(
        Guid? campusId = null,
        Guid? teacherId = null,
        Guid? studentId = null,
        string? status = "PENDING",
        CancellationToken ct = default);

    Task<Result<ClassPromotionRecommendationDto>> ReviewRecommendationAsync(
        Guid recommendationId,
        Guid reviewerId,
        ReviewPromotionRequestDto request,
        CancellationToken ct = default);
}

