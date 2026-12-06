using System;

namespace V_Eval_Practice_Service.Application.Features.Payments.DTOs;

public record PaymentLinkResultDto(
    long OrderCode,
    string? CheckoutUrl,
    string? PaymentLinkId,
    string Status,
    string? QrCode
);

public record PayOsWebhookDataDto(
    long OrderCode,
    long Amount,
    string Description,
    string AccountNumber,
    string Reference,
    string TransactionDateTime,
    string? CounterAccountBankName,
    string? CounterAccountName,
    string? CounterAccountNumber
);

public record VerifyWebhookResultDto(
    bool IsValid,
    PayOsWebhookDataDto? Data,
    string? RawPayload,
    string? ErrorReason
);

public record PaymentStatusResponseDto(
    Guid PaymentId,
    long? OrderCode,
    Guid RegistrationId,
    Guid StudentId,
    Guid CourseId,
    string CourseName,
    decimal Amount,
    string Status,
    string? CheckoutUrl,
    DateTime? PaidAt,
    string? CounterAccountBankName,
    string? CounterAccountName,
    string? CounterAccountNumber
);

public record CreatePaymentLinkResponseDto(
    Guid PaymentId,
    long OrderCode,
    Guid RegistrationId,
    decimal Amount,
    string CheckoutUrl,
    string Status,
    int? PayableSessions = null,
    int? ExemptSessions = null,
    int? MakeupSessions = null,
    decimal? CourseProgressPct = null
);

public record TuitionSkillItemDto(
    Guid SkillId,
    string SkillName,
    string DomainCode,
    double MasteryScore,
    int SessionIndex
);

public record KMeansPlacementPreviewDto(
    Guid? CandidateClassId,
    string? CandidateClassName,
    string DominantWeakDomainCode,
    string DominantWeakDomainName,
    string RecommendedTier,
    string RecommendedTierLabel,
    double DomainMasteryScore
);

public record SuggestedCourseDto(
    Guid CourseId,
    string Code,
    string Name,
    decimal ProgressPercent,
    decimal TuitionFee,
    int TotalSessions,
    decimal PricePerSession
);

public record TuitionQuoteResponseDto(
    Guid StudentId,
    Guid CourseId,
    string CourseCode,
    string CourseName,
    bool IsEnrollmentClosed,
    string? BlockReason,
    SuggestedCourseDto? SuggestedCourse,
    decimal CourseProgressPct,
    int TotalSessions,
    int PassedSessions,
    int RemainingSessions,
    int ExemptSessions,
    int MakeupSessions,
    int PayableSessions,
    decimal UnitPrice,
    decimal OriginalAmount,
    decimal DiscountAmount,
    decimal FinalAmount,
    decimal MaxEnrollmentProgressPct,
    decimal ExemptMasteryThreshold,
    bool HasDiagnosticBaseline,
    int AssessedSkillCount,
    IReadOnlyList<TuitionSkillItemDto> ExemptSkills,
    IReadOnlyList<TuitionSkillItemDto> MakeupSkills,
    KMeansPlacementPreviewDto? PlacementPreview,
    decimal? MakeupUnitPrice = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null
);

public record StudentPaymentItemDto(
    Guid PaymentId,
    long? OrderCode,
    Guid RegistrationId,
    Guid CourseId,
    string CourseName,
    string CourseCode,
    decimal Amount,
    string Status,
    string PaymentType,
    string Method,
    string? TransactionRef,
    string? CounterAccountBankName,
    string? CounterAccountName,
    string? CounterAccountNumber,
    DateTime? PaidAt,
    DateTime CreatedAt
);

public record StudentTuitionStatusDto(
    Guid StudentId,
    bool IsPaid,
    Guid? ActiveRegistrationId,
    Guid? ActiveCourseId,
    string? CourseName,
    string? CourseCode,
    string? PlanType,
    int DurationWeeks,
    DateOnly? StartDate,
    DateOnly? EndDate,
    Guid? AssignedClassId,
    string? AssignedClassName,
    Guid? CampusId,
    IReadOnlyList<string> UnlockedFeatures,
    IReadOnlyList<StudentPaymentItemDto> Payments
);
