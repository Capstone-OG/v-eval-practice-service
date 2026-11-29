using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using V_Eval_Practice_Service.API.Controllers.Base;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Outcomes.DTOs;

namespace V_Eval_Practice_Service.API.Controllers;

/// <summary>
/// Theo dõi kết quả thi ĐGNL ĐHQG-HCM chính thức tự khai &amp; Đánh giá hiệu quả đào tạo (Schema v_eval_outcome - OS-01, BR-A -&gt; BR-F)
/// </summary>
[Route("api/v1/outcome")]
[Route("api/practice/outcome")]
public class OutcomesController : ApiControllerBase
{
    private readonly IOutcomeTrackingService _outcomeService;

    public OutcomesController(IOutcomeTrackingService outcomeService)
    {
        _outcomeService = outcomeService;
    }

    /// <summary>
    /// Học sinh gửi điểm thi ĐGNL chính thức của chính mình, tự động gắn 2 bản chụp cố định BASELINE &amp; COURSE_END
    /// </summary>
    [HttpPost("my-real-exam")]
    [ProducesResponseType(typeof(RealExamOutcomeItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SubmitMyRealExam(
        [FromBody] SubmitRealExamResultRequestDto request,
        CancellationToken ct = default)
    {
        Guid studentId = ResolveUserId();
        if (studentId == Guid.Empty)
        {
            return HandleResult(Result.Failure<RealExamOutcomeItemDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Cần đăng nhập tài khoản học sinh để nộp điểm thi ĐGNL chính thức.")));
        }

        string role = ResolveNormalizedRole();
        if (!string.IsNullOrEmpty(role) && role != "STUDENT")
        {
            return HandleResult(Result.Failure<RealExamOutcomeItemDto>(
                Error.Forbidden("Outcome.StudentRoleRequired", "Chỉ học sinh mới được phép gửi điểm thi ĐGNL chính thức của chính mình (BR-D).")));
        }

        var result = await _outcomeService.SubmitRealExamResultAsync(studentId, request, ct);
        return HandleResult(result);
    }

    /// <summary>
    /// Học sinh chỉnh sửa kết quả thi thật đã nộp của chính mình (giữ nguyên bản chụp cố định BASELINE &amp; COURSE_END theo BR-B)
    /// </summary>
    [HttpPut("my-real-exam/{examResultId:guid}")]
    [ProducesResponseType(typeof(RealExamOutcomeItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateMyRealExam(
        Guid examResultId,
        [FromBody] SubmitRealExamResultRequestDto request,
        CancellationToken ct = default)
    {
        Guid studentId = ResolveUserId();
        if (studentId == Guid.Empty)
        {
            return HandleResult(Result.Failure<RealExamOutcomeItemDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Cần đăng nhập tài khoản học sinh để chỉnh sửa điểm thi thật.")));
        }

        string role = ResolveNormalizedRole();
        if (!string.IsNullOrEmpty(role) && role != "STUDENT")
        {
            return HandleResult(Result.Failure<RealExamOutcomeItemDto>(
                Error.Forbidden("Outcome.StudentRoleRequired", "Chỉ học sinh mới được phép sửa kết quả thi thật của chính mình (BR-D).")));
        }

        var result = await _outcomeService.UpdateRealExamResultAsync(studentId, examResultId, request, ct);
        return HandleResult(result);
    }

    /// <summary>
    /// Học sinh xem lịch sử đối sánh điểm đầu vào, dự báo cuối đợt và điểm thi ĐGNL chính thức của chính mình
    /// </summary>
    [HttpGet("my-outcome")]
    [ProducesResponseType(typeof(MyExamOutcomeResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyOutcome(CancellationToken ct = default)
    {
        Guid studentId = ResolveUserId();
        if (studentId == Guid.Empty)
        {
            return HandleResult(Result.Failure<MyExamOutcomeResponseDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Cần đăng nhập tài khoản học sinh để tra cứu kết quả sau thi.")));
        }

        string role = ResolveNormalizedRole();
        if (!string.IsNullOrEmpty(role) && role != "STUDENT")
        {
            return HandleResult(Result.Failure<MyExamOutcomeResponseDto>(
                Error.Forbidden("Outcome.StudentRoleRequired", "Chỉ học sinh mới được xem trang kết quả thi thật cá nhân của chính mình (BR-D).")));
        }

        var result = await _outcomeService.GetMyOutcomeAsync(studentId, ct);
        return HandleResult(result);
    }

    /// <summary>
    /// Quản lý cơ sở (Academic Manager) xem thống kê tổng hợp hiệu quả đào tạo của cơ sở mình (BR-D, BR-E N &gt;= 5)
    /// </summary>
    [HttpGet("campus-report")]
    [ProducesResponseType(typeof(CampusOutcomeReportResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCampusReport(
        [FromQuery] Guid? campusId = null,
        [FromQuery] int? cohortYear = null,
        [FromQuery] Guid? courseId = null,
        CancellationToken ct = default)
    {
        Guid callerId = ResolveUserId();
        string role = ResolveNormalizedRole();

        if (callerId == Guid.Empty && string.IsNullOrEmpty(role))
        {
            return HandleResult(Result.Failure<CampusOutcomeReportResponseDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Cần đăng nhập để xem báo cáo hiệu quả đào tạo cơ sở.")));
        }

        if (!string.IsNullOrEmpty(role) &&
            role != "MANAGER" &&
            role != "DIRECTOR" &&
            role != "ADMIN")
        {
            return HandleResult(Result.Failure<CampusOutcomeReportResponseDto>(
                Error.Forbidden("Outcome.ManagerOrDirectorRequired", "Chỉ Quản lý cơ sở hoặc Giám đốc học thuật mới có quyền xem thống kê hiệu quả đào tạo (BR-D).")));
        }

        Guid? callerCampusId = ResolveCallerCampusId();

        // BR-D: Quản lý cơ sở chỉ được xem số liệu của đúng cơ sở mình phụ trách
        if (role == "MANAGER")
        {
            if (callerCampusId.HasValue && callerCampusId.Value != Guid.Empty)
            {
                if (campusId.HasValue && campusId.Value != Guid.Empty && campusId.Value != callerCampusId.Value)
                {
                    return HandleResult(Result.Failure<CampusOutcomeReportResponseDto>(
                        Error.Forbidden(
                            "Outcome.CrossCampusForbidden",
                            "Quản lý cơ sở chỉ được phép xem số liệu hiệu quả đào tạo của cơ sở mình phụ trách (BR-D).")));
                }

                campusId = callerCampusId.Value;
            }
            else if (!campusId.HasValue || campusId.Value == Guid.Empty)
            {
                return HandleResult(Result.Failure<CampusOutcomeReportResponseDto>(
                    Error.Forbidden(
                        "Outcome.CampusScopeMissing",
                        "Tài khoản Quản lý chưa được gắn cơ sở đào tạo phụ trách.")));
            }
        }

        Guid effectiveCampusId = campusId ?? callerCampusId ?? Guid.Empty;
        var result = await _outcomeService.GetCampusOutcomeReportAsync(effectiveCampusId, cohortYear, courseId, ct);
        return HandleResult(result);
    }

    /// <summary>
    /// Giám đốc học thuật (Academic Director) xem thống kê tổng hợp và đối sánh toàn hệ thống (BR-D, BR-E N &gt;= 5)
    /// </summary>
    [HttpGet("system-report")]
    [ProducesResponseType(typeof(SystemOutcomeReportResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetSystemReport(
        [FromQuery] int? cohortYear = null,
        [FromQuery] Guid? campusId = null,
        CancellationToken ct = default)
    {
        Guid callerId = ResolveUserId();
        string role = ResolveNormalizedRole();

        if (callerId == Guid.Empty && string.IsNullOrEmpty(role))
        {
            return HandleResult(Result.Failure<SystemOutcomeReportResponseDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Cần đăng nhập để xem báo cáo hiệu quả đào tạo toàn hệ thống.")));
        }

        if (!string.IsNullOrEmpty(role) && role != "DIRECTOR" && role != "ADMIN")
        {
            return HandleResult(Result.Failure<SystemOutcomeReportResponseDto>(
                Error.Forbidden(
                    "Outcome.DirectorRoleRequired",
                    "Chỉ Giám đốc học thuật (Academic Director) mới có quyền xem thống kê tổng hợp toàn hệ thống (BR-D).")));
        }

        var result = await _outcomeService.GetSystemOutcomeReportAsync(cohortYear, campusId, ct);
        return HandleResult(result);
    }

    /// <summary>
    /// Quản lý cơ sở hoặc Giám đốc học thuật xác thực / hủy xác thực giấy báo điểm đính kèm của học viên
    /// </summary>
    [HttpPatch("real-exams/{examResultId:guid}/verify")]
    [ProducesResponseType(typeof(RealExamOutcomeItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> VerifyStudentRealExam(
        Guid examResultId,
        [FromBody] VerifyRealExamResultRequestDto request,
        CancellationToken ct = default)
    {
        Guid callerId = ResolveUserId();
        string role = ResolveNormalizedRole();

        if (callerId == Guid.Empty && string.IsNullOrEmpty(role))
        {
            return HandleResult(Result.Failure<RealExamOutcomeItemDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Cần đăng nhập để xác thực giấy báo điểm.")));
        }

        if (!string.IsNullOrEmpty(role) &&
            role != "MANAGER" &&
            role != "DIRECTOR" &&
            role != "ADMIN")
        {
            return HandleResult(Result.Failure<RealExamOutcomeItemDto>(
                Error.Forbidden("Outcome.ManagerOrDirectorRequired", "Chỉ Quản lý cơ sở hoặc Giám đốc học thuật mới có quyền xác thực giấy báo điểm.")));
        }

        Guid? managerScope = role == "MANAGER" ? ResolveCallerCampusId() : null;
        var result = await _outcomeService.VerifyRealExamResultAsync(
            examResultId,
            request?.IsVerified ?? true,
            managerScope,
            ct);
        return HandleResult(result);
    }

    private string ResolveNormalizedRole()
    {
        string? rawRole = null;
        if (Request.Headers.TryGetValue("X-User-Role", out var roleHeader) && !string.IsNullOrWhiteSpace(roleHeader))
        {
            rawRole = roleHeader.ToString();
        }
        else if (User?.Identity?.IsAuthenticated == true)
        {
            var roles = User.FindAll("role")
                .Concat(User.FindAll(ClaimTypes.Role))
                .Select(c => c.Value)
                .ToList();
            rawRole = string.Join(",", roles);
        }

        if (string.IsNullOrWhiteSpace(rawRole))
            return string.Empty;

        string upper = rawRole.ToUpperInvariant().Replace("-", "_").Replace(" ", "_");
        if (upper.Contains("ADMIN")) return "ADMIN";
        if (upper.Contains("DIRECTOR")) return "DIRECTOR";
        if (upper.Contains("MANAGER")) return "MANAGER";
        if (upper.Contains("TEACHER") || upper.Contains("GIAOVIEN")) return "TEACHER";
        if (upper.Contains("PARENT") || upper.Contains("PHUHUYNH")) return "PARENT";
        if (upper.Contains("STUDENT")) return "STUDENT";
        return upper;
    }

    private Guid? ResolveCallerCampusId()
    {
        if (Request.Headers.TryGetValue("X-Campus-Id", out var campusHeader) &&
            Guid.TryParse(campusHeader, out var headerCampusId) &&
            headerCampusId != Guid.Empty)
        {
            return headerCampusId;
        }

        if (User?.Identity?.IsAuthenticated == true)
        {
            var claim = User.FindFirst("campus_id")?.Value;
            if (!string.IsNullOrWhiteSpace(claim) &&
                Guid.TryParse(claim, out var jwtCampusId) &&
                jwtCampusId != Guid.Empty)
            {
                return jwtCampusId;
            }
        }

        return null;
    }
}
