using System;
using System.IO;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.API.Controllers.Base;
using V_Eval_Practice_Service.Application.Features.Payments.Commands.CreatePaymentLink;
using V_Eval_Practice_Service.Application.Features.Payments.Commands.ProcessPayOsWebhook;
using V_Eval_Practice_Service.Application.Features.Payments.Queries.GetPaymentStatus;
using V_Eval_Practice_Service.Application.Features.Payments.Queries.GetPaymentTransactions;
using V_Eval_Practice_Service.Application.Features.Payments.Queries.GetStudentPayments;
using V_Eval_Practice_Service.Application.Features.Payments.Queries.GetStudentTuitionStatus;
using V_Eval_Practice_Service.Application.Features.Payments.Queries.GetTuitionQuote;

namespace V_Eval_Practice_Service.API.Controllers;

[Route("api/practice/payments")]
public class PaymentsController : ApiControllerBase
{
    private readonly ILogger<PaymentsController> _logger;

    public PaymentsController(ILogger<PaymentsController> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Tính báo giá học phí cá nhân hóa theo đồ thị kỹ năng (miễn buổi đã vững từ 85%, bù lỗ hổng khi ghép ngang tối đa 30% tiến độ) và kiểm tra cổng tuyển sinh
    /// </summary>
    [HttpGet("quote")]
    public async Task<IActionResult> GetTuitionQuote(
        [FromQuery] Guid? studentId,
        [FromQuery] Guid courseId,
        CancellationToken cancellationToken)
    {
        var resolvedStudentId = ResolveStudentId(studentId);
        if (!resolvedStudentId.HasValue)
        {
            return BadRequest(new { message = "Không xác định được danh tính học sinh." });
        }

        var result = await Mediator.Send(new GetTuitionQuoteQuery(resolvedStudentId.Value, courseId), cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Tính báo giá học phí đồng loạt cho toàn bộ các khóa học đang mở theo cơ sở của học sinh
    /// </summary>
    [HttpGet("quotes")]
    public async Task<IActionResult> GetCourseQuotes(
        [FromQuery] Guid? studentId,
        [FromQuery] Guid? campusId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedStudentId = ResolveStudentId(studentId);
        if (!resolvedStudentId.HasValue)
        {
            return BadRequest(new { message = "Không xác định được danh tính học sinh." });
        }

        var result = await Mediator.Send(new GetCourseQuotesByStudentQuery(resolvedStudentId.Value, campusId), cancellationToken);
        return HandleResult(result);
    }

    private Guid? ResolveStudentId(Guid? studentId)
    {
        if (studentId.HasValue && studentId.Value != Guid.Empty) return studentId.Value;
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return !string.IsNullOrEmpty(userIdStr) && Guid.TryParse(userIdStr, out var parsed) && parsed != Guid.Empty
            ? parsed
            : null;
    }

    /// <summary>
    /// Khởi tạo đường link thanh toán PayOS (VietQR) cho học phí khóa học
    /// </summary>
    [HttpPost("create-link")]
    public async Task<IActionResult> CreatePaymentLink(
        [FromBody] CreatePaymentLinkApiRequest request,
        CancellationToken cancellationToken)
    {
        var parentId = request.ParentId;
        if (!parentId.HasValue || parentId == Guid.Empty)
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(userIdStr) && Guid.TryParse(userIdStr, out var parsedUserId))
            {
                parentId = parsedUserId;
            }
            else
            {
                parentId = request.StudentId;
            }
        }

        var command = new CreatePaymentLinkCommand(
            request.StudentId,
            parentId.Value,
            request.CourseId,
            request.ReturnUrl,
            request.CancelUrl,
            request.TermId,
            request.TargetScore
        );

        var result = await Mediator.Send(command, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Webhook IPN nhận kết quả thanh toán từ cổng thanh toán trực tuyến PayOS
    /// </summary>
    [HttpPost("payos-webhook")]
    [HttpPost("/api/payments/payos-webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> ProcessPayOsWebhook(CancellationToken cancellationToken)
    {
        try
        {
            using var reader = new StreamReader(Request.Body);
            var rawPayload = await reader.ReadToEndAsync(cancellationToken);
            var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();

            _logger.LogInformation("--- NHẬN WEBHOOK TỪ CỔNG THANH TOÁN PAYOS --- IP: {IpAddress}", ipAddress);

            var command = new ProcessPayOsWebhookCommand(rawPayload, ipAddress);
            var result = await Mediator.Send(command, cancellationToken);

            if (result.IsSuccess)
            {
                return Ok(new { success = true });
            }

            _logger.LogWarning("Webhook PayOS xử lý không thành công: {Error}", result.Error.Description);
            return Ok(new { success = false, message = result.Error.Description });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi ngoại lệ khi xử lý Webhook PayOS: {Message}", ex.Message);
            return Ok(new { success = false, message = ex.Message });
        }
    }

    /// <summary>
    /// Tra cứu trạng thái giao dịch thanh toán theo orderCode
    /// </summary>
    [HttpGet("status/{orderCode:long}")]
    public async Task<IActionResult> GetStatus(long orderCode, CancellationToken cancellationToken)
    {
        var query = new GetPaymentStatusQuery(orderCode);
        var result = await Mediator.Send(query, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Lấy danh sách lịch sử kiểm toán giao dịch (Audit Logs) của một thanh toán
    /// </summary>
    [HttpGet("transactions/{paymentId:guid}")]
    public async Task<IActionResult> GetTransactions(Guid paymentId, CancellationToken cancellationToken)
    {
        var query = new GetPaymentTransactionsQuery(paymentId);
        var result = await Mediator.Send(query, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Lấy toàn bộ lịch sử các giao dịch thanh toán của học sinh
    /// </summary>
    [HttpGet("student/{studentId:guid}")]
    public async Task<IActionResult> GetPaymentsByStudent(Guid studentId, CancellationToken cancellationToken)
    {
        var query = new GetStudentPaymentsQuery(studentId);
        var result = await Mediator.Send(query, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Lấy lịch sử giao dịch thanh toán của người dùng hiện tại
    /// </summary>
    [HttpGet("my-payments")]
    public async Task<IActionResult> GetMyPayments(
        [FromQuery] Guid? studentId,
        CancellationToken cancellationToken)
    {
        var targetStudentId = studentId;
        if (!targetStudentId.HasValue || targetStudentId == Guid.Empty)
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(userIdStr) && Guid.TryParse(userIdStr, out var parsedUserId))
            {
                targetStudentId = parsedUserId;
            }
        }

        if (!targetStudentId.HasValue || targetStudentId == Guid.Empty)
        {
            return BadRequest(new { message = "Không xác định được danh tính học sinh." });
        }

        var query = new GetStudentPaymentsQuery(targetStudentId.Value);
        var result = await Mediator.Send(query, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Tra cứu chi tiết trạng thái học phí, khóa học đang kích hoạt và danh sách quyền lợi mở khóa của học sinh
    /// </summary>
    [HttpGet("status-by-student/{studentId:guid}")]
    public async Task<IActionResult> GetTuitionStatusByStudent(Guid studentId, CancellationToken cancellationToken)
    {
        var query = new GetStudentTuitionStatusQuery(studentId);
        var result = await Mediator.Send(query, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Tra cứu chi tiết trạng thái học phí và quyền lợi mở khóa của người dùng hiện tại
    /// </summary>
    [HttpGet("my-status")]
    public async Task<IActionResult> GetMyTuitionStatus(
        [FromQuery] Guid? studentId,
        CancellationToken cancellationToken)
    {
        var targetStudentId = studentId;
        if (!targetStudentId.HasValue || targetStudentId == Guid.Empty)
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(userIdStr) && Guid.TryParse(userIdStr, out var parsedUserId))
            {
                targetStudentId = parsedUserId;
            }
        }

        if (!targetStudentId.HasValue || targetStudentId == Guid.Empty)
        {
            return BadRequest(new { message = "Không xác định được danh tính học sinh." });
        }

        var query = new GetStudentTuitionStatusQuery(targetStudentId.Value);
        var result = await Mediator.Send(query, cancellationToken);
        return HandleResult(result);
    }
}

public class CreatePaymentLinkApiRequest
{
    public Guid StudentId { get; set; }
    public Guid? ParentId { get; set; }
    public Guid CourseId { get; set; }
    public Guid? TermId { get; set; }
    public int? TargetScore { get; set; }
    public string ReturnUrl { get; set; } = string.Empty;
    public string CancelUrl { get; set; } = string.Empty;
}

