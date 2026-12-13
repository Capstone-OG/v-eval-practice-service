using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;

namespace V_Eval_Practice_Service.Infrastructure.Services;

/// <summary>
/// Tính năng đề xuất chuyển lớp tự động (ClassPromotionRecommendations) đã được ngưng áp dụng theo quyết định nghiệp vụ.
/// Giữ triển khai no-op an toàn để các luồng nộp bài/API cũ không phát sinh lỗi truy vấn bảng đã loại bỏ.
/// </summary>
public class ClassPromotionService : IClassPromotionService
{
    public Task<ClassPromotionRecommendationDto?> EvaluateAndCreatePromotionAsync(
        Guid studentId,
        Guid? sourceSubmissionId,
        CancellationToken ct = default)
        => Task.FromResult<ClassPromotionRecommendationDto?>(null);

    public Task<Result<IReadOnlyList<ClassPromotionRecommendationDto>>> GetRecommendationsAsync(
        Guid? campusId = null,
        Guid? teacherId = null,
        Guid? studentId = null,
        string? status = "PENDING",
        CancellationToken ct = default)
        => Task.FromResult(Result<IReadOnlyList<ClassPromotionRecommendationDto>>.Success(
            Array.Empty<ClassPromotionRecommendationDto>()));

    public Task<Result<ClassPromotionRecommendationDto>> ReviewRecommendationAsync(
        Guid recommendationId,
        Guid reviewerId,
        ReviewPromotionRequestDto request,
        CancellationToken ct = default)
        => Task.FromResult(Result<ClassPromotionRecommendationDto>.Failure(
            Error.NotFound("Promotion.Disabled", "Tính năng đề xuất lên lớp đã ngừng hỗ trợ trên hệ thống.")));
}
