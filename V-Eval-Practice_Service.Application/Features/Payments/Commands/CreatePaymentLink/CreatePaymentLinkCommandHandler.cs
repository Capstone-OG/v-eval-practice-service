using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Payments.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Payments.Commands.CreatePaymentLink;

public class CreatePaymentLinkCommandHandler : IRequestHandler<CreatePaymentLinkCommand, Result<CreatePaymentLinkResponseDto>>
{
    private readonly IPaymentRepository _paymentRepository;
    private readonly IPayOsPaymentService _payOsPaymentService;
    private readonly ILogger<CreatePaymentLinkCommandHandler> _logger;
    private readonly ITuitionQuoteService? _tuitionQuoteService;

    public CreatePaymentLinkCommandHandler(
        IPaymentRepository paymentRepository,
        IPayOsPaymentService payOsPaymentService,
        ILogger<CreatePaymentLinkCommandHandler> logger,
        ITuitionQuoteService? tuitionQuoteService = null)
    {
        _paymentRepository = paymentRepository;
        _payOsPaymentService = payOsPaymentService;
        _logger = logger;
        _tuitionQuoteService = tuitionQuoteService;
    }

    public async Task<Result<CreatePaymentLinkResponseDto>> Handle(
        CreatePaymentLinkCommand request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Khởi tạo yêu cầu thanh toán khóa học {CourseId} cho học sinh {StudentId}",
            request.CourseId, request.StudentId);

        // 1. Kiểm tra khóa học có tồn tại và đang mở không
        var course = await _paymentRepository.GetCourseByIdAsync(request.CourseId, cancellationToken);
        if (course == null || !course.IsActive)
        {
            return Result<CreatePaymentLinkResponseDto>.Failure(
                Error.NotFound("Course.NotFound", $"Khóa học {request.CourseId} không tồn tại hoặc đã ngừng hoạt động."));
        }

        // 2. Kiểm tra xem học sinh đã có đăng ký ACTIVE cho khóa học này chưa
        var existingActive = await _paymentRepository.GetActiveRegistrationAsync(request.StudentId, request.CourseId, cancellationToken);
        if (existingActive != null && existingActive.Status == "ACTIVE")
        {
            return Result<CreatePaymentLinkResponseDto>.Failure(
                Error.Conflict("Registration.AlreadyActive", $"Học sinh đã có đăng ký hoạt động cho khóa học {course.Name}."));
        }

        // 2.5. Tính báo giá động theo đồ thị kỹ năng & kiểm tra cổng tuyển sinh 30%
        TuitionQuoteResponseDto? quote = null;
        if (_tuitionQuoteService != null)
        {
            quote = await _tuitionQuoteService.CalculateQuoteAsync(request.StudentId, request.CourseId, cancellationToken);
            if (quote != null && quote.IsEnrollmentClosed)
            {
                return Result<CreatePaymentLinkResponseDto>.Failure(
                    Error.Validation(
                        "Course.EnrollmentClosed",
                        quote.BlockReason ?? $"Khóa học {course.Name} đã vượt ngưỡng tiến độ tuyển sinh {quote.MaxEnrollmentProgressPct:0.#}%."));
            }
        }

        decimal payableAmount = quote != null ? quote.FinalAmount : course.TuitionFee;
        if (payableAmount <= 0)
        {
            return Result<CreatePaymentLinkResponseDto>.Failure(
                Error.Validation(
                    "Payment.ZeroAmount",
                    "Học sinh đã đạt mức làm chủ miễn toàn bộ các buổi của khóa học, không cần tạo link thanh toán PayOS."));
        }

        int? normalizedTargetScore = request.TargetScore is >= 400 and <= 1200
            ? request.TargetScore
            : null;

        // 3. Tái sử dụng bản ghi PENDING_PAYMENT đang có (tránh lỗi trùng unique constraint uq_courseregistrations khi retry)
        var registration = await _paymentRepository.GetPendingRegistrationAsync(request.StudentId, request.CourseId, cancellationToken);
        if (registration == null)
        {
            int nextAttemptNo = await _paymentRepository.GetMaxAttemptNoAsync(request.StudentId, request.CourseId, cancellationToken) + 1;
            registration = new CourseRegistration
            {
                StudentId = request.StudentId,
                CourseId = request.CourseId,
                TermId = request.TermId,
                AttemptNo = Math.Max(1, nextAttemptNo),
                TargetScore = normalizedTargetScore,
                Status = "PENDING_PAYMENT",
                RegisteredAt = DateTime.UtcNow
            };
            await _paymentRepository.AddRegistrationAsync(registration, cancellationToken);
        }
        else if (normalizedTargetScore.HasValue)
        {
            registration.TargetScore = normalizedTargetScore;
        }

        // 4. Sinh orderCode an toàn theo chuẩn JavaScript (< 9007199254740991)
        long orderCode = Random.Shared.NextInt64(1000000000, 9007199254740991);

        // 5. Rút gọn nội dung mô tả chuyển khoản tối đa 25 ký tự không dấu
        var sanitizedCourseCode = string.IsNullOrWhiteSpace(course.Code) ? "CRS" : course.Code.Replace(" ", "");
        var description = $"VEVAL {sanitizedCourseCode} {orderCode}";
        if (description.Length > 25)
        {
            description = description.Substring(0, 25);
        }

        // 6. Tạo entity Payment kèm Quote Snapshot chống lệch tiền khi Webhook về
        var payment = new Payment
        {
            RegistrationId = registration.RegistrationId,
            ParentId = request.ParentId,
            PaymentType = "TUITION",
            Amount = payableAmount,
            UnitPrice = quote?.UnitPrice ?? (course.PricePerSession > 0 ? course.PricePerSession : null),
            TotalSessions = quote?.TotalSessions ?? (course.TotalSessions > 0 ? course.TotalSessions : null),
            CourseProgressPct = quote?.CourseProgressPct,
            RemainingSessions = quote?.RemainingSessions,
            ExemptSessions = quote?.ExemptSessions,
            MakeupSessions = quote?.MakeupSessions,
            PayableSessions = quote?.PayableSessions,
            TargetScore = normalizedTargetScore,
            QuoteBreakdownJson = quote != null ? JsonSerializer.Serialize(new
            {
                quote.CourseProgressPct,
                quote.TotalSessions,
                quote.PassedSessions,
                quote.RemainingSessions,
                quote.ExemptSessions,
                quote.MakeupSessions,
                quote.PayableSessions,
                quote.UnitPrice,
                quote.MakeupUnitPrice,
                quote.OriginalAmount,
                quote.FinalAmount,
                quote.ExemptSkills,
                quote.MakeupSkills,
                quote.PlacementPreview
            }) : null,
            Method = "PAYOS",
            Status = "PENDING",
            OrderCode = orderCode,
            CreatedAt = DateTime.UtcNow
        };

        // 7. Gọi PayOS tạo Payment Link VietQR
        try
        {
            var payOsResult = await _payOsPaymentService.CreatePaymentLinkAsync(
                orderCode,
                payableAmount,
                description,
                request.ReturnUrl,
                request.CancelUrl,
                cancellationToken);

            payment.CheckoutUrl = payOsResult.CheckoutUrl;
            payment.PaymentLinkId = payOsResult.PaymentLinkId;

            await _paymentRepository.AddPaymentAsync(payment, cancellationToken);
            await _paymentRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Tạo Payment Link PayOS thành công cho orderCode: {OrderCode}, Amount: {Amount}, PayableSessions: {Sessions}",
                orderCode, payableAmount, quote?.PayableSessions);

            return Result<CreatePaymentLinkResponseDto>.Success(new CreatePaymentLinkResponseDto(
                payment.PaymentId,
                orderCode,
                registration.RegistrationId,
                payment.Amount,
                payment.CheckoutUrl ?? string.Empty,
                payment.Status,
                quote?.PayableSessions,
                quote?.ExemptSessions,
                quote?.MakeupSessions,
                quote?.CourseProgressPct
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi gọi cổng thanh toán PayOS tạo link cho orderCode: {OrderCode}", orderCode);
            return Result<CreatePaymentLinkResponseDto>.Failure(
                Error.Failure("PayOS.CreateLinkFailed", $"Không thể tạo link thanh toán PayOS: {ex.Message}"));
        }
    }
}
