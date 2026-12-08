using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using V_Eval_Practice_Service.Application.Features.Payments.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Common.Interfaces.Services;

/// <summary>
/// Dịch vụ tính toán báo giá học phí cá nhân hóa theo đồ thị kỹ năng, cổng tuyển sinh 30%,
/// đồng bộ mục tiêu điểm số và xếp lớp K-Means tự động sau khi thanh toán PayOS thành công.
/// </summary>
public interface ITuitionQuoteService
{
    Task<TuitionQuoteResponseDto?> CalculateQuoteAsync(
        Guid studentId,
        Guid courseId,
        CancellationToken ct = default);

    Task<IReadOnlyList<TuitionQuoteResponseDto>> CalculateQuotesForStudentAsync(
        Guid studentId,
        Guid? campusId = null,
        CancellationToken ct = default);

    Task<Class?> SelectBestClassByKMeansAsync(
        Guid studentId,
        Guid courseId,
        CancellationToken ct = default);

    Task SyncStudentTargetScoreAsync(
        Guid studentId,
        int targetScore,
        CancellationToken ct = default);
}

