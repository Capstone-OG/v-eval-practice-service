using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.API.Controllers.Base;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.AiTutor;
using V_Eval_Practice_Service.Infrastructure.HttpClients;

namespace V_Eval_Practice_Service.API.Controllers;

/// <summary>
/// Quản lý tương tác gia sư Socratic AI Tutor theo thời gian thực (Core Flow 4 - GraphRAG Tutor).
/// Hỗ trợ cả giao thức SSE Streaming (text/event-stream) và JSON đồng bộ.
/// </summary>
[ApiController]
[Route("api/practice/ai-tutor")]
[Route("api/v1/ai-tutor")]
[EnableRateLimiting("StrictTutorPolicy")]
public class AiTutorController : ApiControllerBase
{
    private readonly IAiTutorClient _aiTutorClient;
    private readonly ILogger<AiTutorController> _logger;
    private readonly IIdentityGrpcClient? _identityGrpcClient;
    private readonly IClassEnrollmentRepository? _classEnrollmentRepository;

    public AiTutorController(
        IAiTutorClient aiTutorClient,
        ILogger<AiTutorController> logger,
        IIdentityGrpcClient? identityGrpcClient = null,
        IClassEnrollmentRepository? classEnrollmentRepository = null)
    {
        _aiTutorClient = aiTutorClient;
        _logger = logger;
        _identityGrpcClient = identityGrpcClient;
        _classEnrollmentRepository = classEnrollmentRepository;
    }

    /// <summary>
    /// Stream lời dẫn Socratic theo thời gian thực qua Server-Sent Events (SSE).
    /// </summary>
    /// <remarks>
    /// - Yêu cầu xác thực học sinh qua Gateway Header `X-User-Id` hoặc trường `studentId` trong body.
    /// - Tích hợp Rate Limiting: Tối đa 10 requests / phút mỗi người dùng.
    /// - Kết quả được phát qua SSE với chuỗi `data: {"token": "..."}\n\n` và kết thúc bằng `data: [DONE]\n\n`.
    /// </remarks>
    [HttpPost("ask-stream")]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task GetSocraticStreamAsync(
        [FromBody] AskTutorRequest request,
        CancellationToken cancellationToken)
    {
        var studentId = ResolveStudentId(request.StudentId);
        if (studentId == Guid.Empty)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.ContentType = "application/json";
            await Response.WriteAsJsonAsync(new
            {
                error = "Không tìm thấy định danh học sinh (X-User-Id header hoặc studentId payload)."
            }, cancellationToken);
            return;
        }

        if (string.IsNullOrWhiteSpace(request.QuestionLatex) && string.IsNullOrWhiteSpace(request.StudentQuery))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            Response.ContentType = "application/json";
            await Response.WriteAsJsonAsync(new
            {
                error = "Vui lòng nhập nội dung câu hỏi hoặc thắc mắc."
            }, cancellationToken);
            return;
        }

        var resolvedQuestionLatex = !string.IsNullOrWhiteSpace(request.QuestionLatex)
            ? request.QuestionLatex.Trim()
            : (!string.IsNullOrWhiteSpace(request.StudentQuery) ? request.StudentQuery.Trim() : "Câu hỏi ôn tập ĐGNL");

        var resolvedQuestionId = (request.QuestionId.HasValue && request.QuestionId.Value != Guid.Empty)
            ? request.QuestionId.Value
            : Guid.NewGuid();

        Response.Headers.Append("Content-Type", "text/event-stream; charset=utf-8");
        Response.Headers.Append("Cache-Control", "no-cache, no-transform");
        Response.Headers.Append("Connection", "keep-alive");
        Response.Headers.Append("X-Accel-Buffering", "no");

        await using var writer = new StreamWriter(Response.Body, Encoding.UTF8, leaveOpen: true);

        var payload = new SocraticAskRequestPayload(
            StudentId: studentId,
            QuestionId: resolvedQuestionId,
            QuestionLatex: resolvedQuestionLatex,
            Options: request.Options ?? new Dictionary<string, string>(),
            StudentSelectedOption: string.IsNullOrWhiteSpace(request.StudentWrongOption) ? "NONE" : request.StudentWrongOption.Trim().ToUpper(),
            CorrectOption: string.IsNullOrWhiteSpace(request.CorrectOption) ? "NONE" : request.CorrectOption.Trim().ToUpper(),
            SkillId: request.SkillId,
            StudentQuery: request.StudentQuery,
            ConversationHistory: request.ConversationHistory
        );

        try
        {
            await foreach (var token in _aiTutorClient.StreamSocraticGuidanceAsync(payload, cancellationToken))
            {
                if (token.StartsWith(AiTutorClient.InteractionIdMarker, StringComparison.Ordinal))
                {
                    var interactionId = token.Substring(AiTutorClient.InteractionIdMarker.Length).Trim();
                    if (!string.IsNullOrEmpty(interactionId))
                    {
                        var metaPayload = JsonSerializer.Serialize(new { interaction_id = interactionId });
                        await writer.WriteAsync($"data: {metaPayload}\n\n");
                        await writer.FlushAsync(cancellationToken);
                    }
                    continue;
                }

                var eventPayload = JsonSerializer.Serialize(new { token });
                await writer.WriteAsync($"data: {eventPayload}\n\n");
                await writer.FlushAsync(cancellationToken);
            }

            await writer.WriteAsync("data: [DONE]\n\n");
            await writer.FlushAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Client đã hủy kết nối stream SSE Socratic Tutor (StudentId: {StudentId})", studentId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi xử lý stream SSE Socratic Tutor cho StudentId: {StudentId}", studentId);
            try
            {
                var errPayload = JsonSerializer.Serialize(new { error = ex.Message });
                await writer.WriteAsync($"data: {errPayload}\n\n");
                await writer.FlushAsync(cancellationToken);
            }
            catch
            {
                // Ignore secondary write failures when client is closed
            }
        }
    }

    /// <summary>
    /// Nhận lời dẫn Socratic dưới dạng JSON đồng bộ (dành cho kiểm thử hoặc client không hỗ trợ SSE).
    /// </summary>
    [HttpPost("ask")]
    [ProducesResponseType(typeof(SocraticAskResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> AskSocraticJsonAsync(
        [FromBody] AskTutorRequest request,
        CancellationToken cancellationToken)
    {
        var studentId = ResolveStudentId(request.StudentId);
        if (studentId == Guid.Empty)
        {
            return HandleResult(Result<SocraticAskResponseDto>.Failure(
                Error.Unauthorized("Auth.StudentIdRequired", "Không tìm thấy định danh học sinh (X-User-Id header hoặc studentId payload).")));
        }

        if (string.IsNullOrWhiteSpace(request.QuestionLatex) && string.IsNullOrWhiteSpace(request.StudentQuery))
        {
            return BadRequest(new { error = "Vui lòng nhập nội dung câu hỏi hoặc thắc mắc." });
        }

        var resolvedQuestionLatex = !string.IsNullOrWhiteSpace(request.QuestionLatex)
            ? request.QuestionLatex.Trim()
            : (!string.IsNullOrWhiteSpace(request.StudentQuery) ? request.StudentQuery.Trim() : "Câu hỏi ôn tập ĐGNL");

        var resolvedQuestionId = (request.QuestionId.HasValue && request.QuestionId.Value != Guid.Empty)
            ? request.QuestionId.Value
            : Guid.NewGuid();

        var payload = new SocraticAskRequestPayload(
            StudentId: studentId,
            QuestionId: resolvedQuestionId,
            QuestionLatex: resolvedQuestionLatex,
            Options: request.Options ?? new Dictionary<string, string>(),
            StudentSelectedOption: string.IsNullOrWhiteSpace(request.StudentWrongOption) ? "NONE" : request.StudentWrongOption.Trim().ToUpper(),
            CorrectOption: string.IsNullOrWhiteSpace(request.CorrectOption) ? "NONE" : request.CorrectOption.Trim().ToUpper(),
            SkillId: request.SkillId,
            StudentQuery: request.StudentQuery,
            ConversationHistory: request.ConversationHistory
        );

        var result = await _aiTutorClient.AskSocraticGuidanceAsync(payload, cancellationToken);
        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không nhận được phản hồi từ AI Tutor Engine." });
        }

        return Ok(result);
    }

    private Guid ResolveStudentId(Guid? requestStudentId)
    {
        if (Request.Headers.TryGetValue("X-User-Id", out var userIdHeader) && Guid.TryParse(userIdHeader, out var parsedId))
        {
            return parsedId;
        }

        if (requestStudentId.HasValue && requestStudentId.Value != Guid.Empty)
        {
            return requestStudentId.Value;
        }

        return Guid.Empty;
    }

    /// <summary>
    /// Học sinh báo cáo câu trả lời hoặc lời dẫn gia sư AI sai (Core Flow 4 - Giai đoạn 6).
    /// </summary>
    [HttpPost("report")]
    [ProducesResponseType(typeof(ReportInteractionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ReportInteractionAsync(
        [FromBody] ReportInteractionRequest request,
        CancellationToken cancellationToken)
    {
        if (request.InteractionId == Guid.Empty)
        {
            return BadRequest(new { error = "InteractionId không hợp lệ." });
        }

        var studentId = ResolveStudentId(request.StudentId);
        var result = await _aiTutorClient.ReportInteractionAsync(
            request.InteractionId,
            request.Reason,
            studentId != Guid.Empty ? studentId : null,
            cancellationToken);

        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không thể gửi báo cáo tới AI Tutor Engine." });
        }

        return Ok(result);
    }

    /// <summary>
    /// Học sinh xem lại lịch sử tương tác Gia sư AI của chính mình (bao gồm nội dung chỉnh sửa đã được Giảng viên &amp; Academic Manager duyệt).
    /// </summary>
    [HttpGet("my-interactions")]
    [ProducesResponseType(typeof(IReadOnlyList<TutorInteractionItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyInteractionsAsync(
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var studentId = ResolveUserId(null);
        if (studentId == Guid.Empty)
        {
            return Unauthorized(new { error = "Không tìm thấy định danh học sinh (X-User-Id)." });
        }

        var items = await AiTutorWorkflowService.GetStudentInteractionsAsync(
            _aiTutorClient,
            studentId,
            Math.Clamp(limit, 1, 200),
            Math.Max(0, offset),
            cancellationToken);

        return Ok(items);
    }

    /// <summary>
    /// Truy vấn danh sách lịch sử tương tác Socratic Tutor phục vụ Giáo viên, Quản lý và Giám đốc kiểm duyệt.
    /// Tự động làm giàu tên học sinh thật (Identity gRPC) và thông tin lớp/cơ sở (ClassEnrollments).
    /// </summary>
    [HttpGet("interactions")]
    [ProducesResponseType(typeof(IReadOnlyList<TutorInteractionItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetInteractionsAsync(
        [FromQuery] bool reportedOnly = false,
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var caller = ResolveCallerContext();
        if (caller.IsStudentOnly || caller.IsParent)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "Học sinh và Phụ huynh không có quyền truy cập dữ liệu kiểm duyệt Gia sư AI."
            });
        }

        // Giáo viên chỉ xem tương tác đã bị học sinh thuộc lớp phụ trách báo cáo;
        // Academic Manager chỉ xem các đề xuất từ Giảng viên (chờ duyệt / đã duyệt / đã trả lại).
        var effectiveReportedOnly = caller.IsTeacherOnly || caller.IsManagerOnly || reportedOnly;
        var fetchLimit = (caller.IsTeacherOnly || caller.IsManagerOnly) ? Math.Max(limit, 250) : limit;
        var enriched = await AiTutorWorkflowService.GetEnrichedInteractionsAsync(
            _aiTutorClient,
            _identityGrpcClient,
            _classEnrollmentRepository,
            effectiveReportedOnly,
            fetchLimit,
            offset,
            caller.IsTeacherOnly,
            caller.UserId,
            _logger,
            cancellationToken,
            caller.IsManagerOnly);

        if ((caller.IsTeacherOnly || caller.IsManagerOnly) && limit > 0 && enriched.Count > limit)
        {
            return Ok(enriched.Take(limit).ToList());
        }

        return Ok(enriched);
    }

    /// <summary>
    /// Giáo viên phụ trách xử lý báo cáo câu trả lời AI của học sinh và gửi báo cáo xử lý sang Quản lý (Manager) duyệt.
    /// </summary>
    [HttpPost("interactions/{interactionId:guid}/teacher-handle")]
    [ProducesResponseType(typeof(InteractionWorkflowResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> TeacherHandleInteractionAsync(
        Guid interactionId,
        [FromBody] TeacherHandleInteractionApiRequest request,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCallerContext(request.TeacherId);
        if (!caller.IsTeacherOnly && !caller.IsDirectorOrAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Chỉ Giảng viên phụ trách (hoặc Giám đốc chuyên môn) mới được chỉnh sửa và gửi đề xuất xử lý AI." });
        }

        if (caller.IsTeacherOnly && caller.UserId != Guid.Empty)
        {
            var canAccess = await AiTutorWorkflowService.VerifyTeacherInteractionAccessAsync(
                _aiTutorClient,
                _classEnrollmentRepository,
                caller.UserId,
                interactionId,
                cancellationToken);
            if (!canAccess)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "Bạn chỉ được phép xem và chỉnh sửa đoạn chat báo lỗi của học sinh thuộc lớp mình phụ trách." });
            }
        }

        var callerName = ResolveCallerDisplayName(request.TeacherName, caller.IsTeacherOnly ? "Giảng viên phụ trách" : "Cán bộ học vụ");
        var result = await AiTutorWorkflowService.SubmitTeacherHandlingAsync(
            _aiTutorClient,
            interactionId,
            caller.UserId != Guid.Empty ? caller.UserId : request.TeacherId,
            callerName,
            request.ActionType,
            request.TeacherNotes,
            request.GoldenSolution,
            request.SocraticSteps,
            request.CorrectOption,
            request.TrapCode,
            request.TrapName,
            request.TrapOption,
            request.TrapExplanation,
            request.TrapSocraticHint,
            request.SubmitToManager,
            cancellationToken);

        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không thể lưu phương án xử lý lên AI Tutor Engine." });
        }

        return Ok(result);
    }

    /// <summary>
    /// Quản lý (Academic Manager) / Giám đốc duyệt hoặc trả lại báo cáo AI đã được Giáo viên xử lý.
    /// </summary>
    [HttpPost("interactions/{interactionId:guid}/manager-review")]
    [ProducesResponseType(typeof(InteractionWorkflowResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> ManagerReviewInteractionAsync(
        Guid interactionId,
        [FromBody] ManagerReviewInteractionApiRequest request,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCallerContext(request.ManagerId);
        if (!caller.HasElevatedRole)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Chỉ Quản lý đào tạo hoặc Giám đốc mới có quyền phê duyệt báo cáo AI." });
        }

        var callerName = ResolveCallerDisplayName(request.ManagerName, "Quản lý học vụ");
        var (isValidDecision, result) = await AiTutorWorkflowService.SubmitManagerReviewAsync(
            _aiTutorClient,
            interactionId,
            request.Decision,
            caller.UserId != Guid.Empty ? caller.UserId : request.ManagerId,
            callerName,
            request.ManagerNotes,
            cancellationToken);

        if (!isValidDecision)
        {
            return BadRequest(new { error = "Quyết định duyệt phải là APPROVED hoặc REJECTED (khi trả lại cần nhập lý do tối thiểu 3 ký tự)." });
        }

        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không thể cập nhật kết quả duyệt lên AI Tutor Engine." });
        }

        return Ok(result);
    }

    /// <summary>
    /// Quản lý / Giám đốc đóng trực tiếp báo cáo AI (xác nhận AI trả lời đạt chuẩn).
    /// </summary>
    [HttpPost("interactions/{interactionId:guid}/resolve")]
    [ProducesResponseType(typeof(InteractionWorkflowResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> ResolveInteractionAsync(
        Guid interactionId,
        [FromBody] ResolveInteractionApiRequest request,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCallerContext(request.ReviewerId);
        if (!caller.IsDirectorOrAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Academic Manager chỉ thực hiện xét duyệt đề xuất từ Giảng viên; chỉ Giám đốc học thuật mới có quyền đóng trực tiếp." });
        }

        var callerName = ResolveCallerDisplayName(request.ReviewerName, "Quản lý học vụ");
        var result = await AiTutorWorkflowService.ResolveInteractionAsync(
            _aiTutorClient,
            interactionId,
            request.Resolution,
            request.Notes,
            caller.UserId != Guid.Empty ? caller.UserId : request.ReviewerId,
            callerName,
            cancellationToken);

        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không thể đóng báo cáo trên AI Tutor Engine." });
        }

        return Ok(result);
    }

    /// <summary>
    /// Quản lý / Giám đốc ghi đè lời giải mẫu chuẩn (Golden Exemplar) trực tiếp vào Knowledge Graph (có kiểm tra RBAC).
    /// </summary>
    [HttpPost("interactions/{interactionId:guid}/override-exemplar")]
    [ProducesResponseType(typeof(OverrideExemplarResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> OverrideExemplarAsync(
        Guid interactionId,
        [FromBody] OverrideExemplarApiRequest request,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCallerContext();
        if (!caller.IsDirectorOrAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "Academic Manager chỉ xét duyệt bản đề xuất của Giảng viên; chỉ Giám đốc học thuật mới có quyền cập nhật trực tiếp Knowledge Graph."
            });
        }

        var (isValid, result) = await AiTutorWorkflowService.SubmitOverrideExemplarAsync(
            _aiTutorClient,
            interactionId,
            request.GoldenSolution,
            request.QuestionLatex,
            request.CorrectOption,
            request.ExplanationSteps,
            request.ArchetypePatternId,
            cancellationToken);

        if (!isValid)
        {
            return BadRequest(new { error = "Lời giải mẫu chuẩn phải có ít nhất 5 ký tự." });
        }

        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không thể lưu Lời giải mẫu lên AI Tutor Engine." });
        }

        return Ok(result);
    }

    /// <summary>
    /// Quản lý / Giám đốc thêm Bẫy tư duy mới (Cognitive Trap) trực tiếp vào Knowledge Graph (có kiểm tra RBAC).
    /// </summary>
    [HttpPost("interactions/{interactionId:guid}/add-trap")]
    [ProducesResponseType(typeof(AddNewTrapResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> AddNewTrapAsync(
        Guid interactionId,
        [FromBody] AddNewTrapApiRequest request,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCallerContext();
        if (!caller.IsDirectorOrAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "Academic Manager chỉ xét duyệt bản đề xuất của Giảng viên; chỉ Giám đốc học thuật mới có quyền bổ sung trực tiếp Bẫy tư duy vào Knowledge Graph."
            });
        }

        var (isValid, result) = await AiTutorWorkflowService.SubmitAddNewTrapAsync(
            _aiTutorClient,
            interactionId,
            request.TrapName,
            request.MisconceptionExplanation,
            request.SocraticHint,
            request.WrongOption,
            request.TrapCode,
            request.ArchetypePatternId,
            cancellationToken);

        if (!isValid)
        {
            return BadRequest(new { error = "Vui lòng nhập đầy đủ Tên bẫy, Giải thích hiểu lầm và Câu gợi mở Socratic hợp lệ." });
        }

        if (result == null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không thể bổ sung Bẫy tư duy lên AI Tutor Engine." });
        }

        return Ok(result);
    }

    private string ResolveCallerDisplayName(string? explicitName, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(explicitName))
        {
            return explicitName.Trim();
        }

        var claimName = User?.FindFirstValue(ClaimTypes.Name)
            ?? User?.FindFirstValue("name")
            ?? User?.FindFirstValue("full_name");
        if (!string.IsNullOrWhiteSpace(claimName))
        {
            return claimName.Trim();
        }

        if (Request?.Headers.TryGetValue("X-User-Name", out var nameHeader) == true &&
            !string.IsNullOrWhiteSpace(nameHeader))
        {
            return nameHeader.ToString().Trim();
        }

        return fallback;
    }
}

public record TeacherHandleInteractionApiRequest(
    string ActionType = "PEDAGOGICAL_FIX",
    string? TeacherNotes = null,
    Guid? TeacherId = null,
    string? TeacherName = null,
    string? GoldenSolution = null,
    List<string>? SocraticSteps = null,
    string? CorrectOption = null,
    string? TrapCode = null,
    string? TrapName = null,
    string? TrapOption = null,
    string? TrapExplanation = null,
    string? TrapSocraticHint = null,
    bool SubmitToManager = true
);

public record ManagerReviewInteractionApiRequest(
    string Decision,
    string? ManagerNotes = null,
    Guid? ManagerId = null,
    string? ManagerName = null
);

public record ResolveInteractionApiRequest(
    string Resolution = "VERIFIED_ACCURATE",
    string? Notes = null,
    Guid? ReviewerId = null,
    string? ReviewerName = null
);

public record OverrideExemplarApiRequest(
    string GoldenSolution,
    string? QuestionLatex = null,
    string? CorrectOption = null,
    List<string>? ExplanationSteps = null,
    Guid? ArchetypePatternId = null
);

public record AddNewTrapApiRequest(
    string TrapName,
    string MisconceptionExplanation,
    string SocraticHint,
    string? WrongOption = null,
    string? TrapCode = null,
    Guid? ArchetypePatternId = null
);

/// <summary>
/// Yêu cầu hỏi gia sư Socrates cho câu hỏi bài tập vừa làm sai.
/// </summary>
public record AskTutorRequest(
    Guid? StudentId,
    Guid? QuestionId,
    string? QuestionLatex,
    Dictionary<string, string>? Options,
    string? StudentWrongOption = null,
    string? CorrectOption = null,
    Guid? SkillId = null,
    string? StudentQuery = null,
    List<ConversationTurnDto>? ConversationHistory = null
);

/// <summary>
/// Yêu cầu báo cáo câu trả lời gia sư AI sai từ học sinh.
/// </summary>
public record ReportInteractionRequest(
    Guid InteractionId,
    string? Reason,
    Guid? StudentId
);
