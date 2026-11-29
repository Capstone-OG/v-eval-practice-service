using System;
using System.Threading;
using System.Threading.Tasks;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Outcomes.DTOs;

namespace V_Eval_Practice_Service.Application.Common.Interfaces.Services;

public interface IOutcomeTrackingService
{
    Task<Result<RealExamOutcomeItemDto>> SubmitRealExamResultAsync(
        Guid studentId,
        SubmitRealExamResultRequestDto request,
        CancellationToken ct = default);

    Task<Result<RealExamOutcomeItemDto>> UpdateRealExamResultAsync(
        Guid studentId,
        Guid examResultId,
        SubmitRealExamResultRequestDto request,
        CancellationToken ct = default);

    Task<Result<MyExamOutcomeResponseDto>> GetMyOutcomeAsync(
        Guid studentId,
        CancellationToken ct = default);

    Task<Result<CampusOutcomeReportResponseDto>> GetCampusOutcomeReportAsync(
        Guid campusId,
        int? cohortYear = null,
        Guid? courseId = null,
        CancellationToken ct = default);

    Task<Result<SystemOutcomeReportResponseDto>> GetSystemOutcomeReportAsync(
        int? cohortYear = null,
        Guid? campusId = null,
        CancellationToken ct = default);

    Task<Result<RealExamOutcomeItemDto>> VerifyRealExamResultAsync(
        Guid examResultId,
        bool isVerified,
        Guid? managerCampusScopeId = null,
        CancellationToken ct = default);
}
