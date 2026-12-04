using System;

namespace V_Eval_Practice_Service.Domain.Entities;

/// <summary>
/// Đề xuất chuyển học sinh lên nhóm/lớp Nâng cao khi các bài kiểm tra định kỳ sau đăng ký đạt mức làm chủ > 80%.
/// Schema: v_eval_practice."ClassPromotionRecommendations"
/// </summary>
public class ClassPromotionRecommendation
{
    public Guid RecommendationId { get; set; } = Guid.NewGuid();
    public Guid StudentId { get; set; }
    public Guid CurrentClassId { get; set; }
    public Guid? TargetClassId { get; set; }
    public string? DomainCode { get; set; }
    public Guid? SourceSubmissionId { get; set; }
    public double MasteryScore { get; set; }
    public double ThresholdScore { get; set; } = 0.80;
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = "PENDING"; // PENDING, APPROVED, DISMISSED
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNotes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public virtual Class? CurrentClass { get; set; }
    public virtual Class? TargetClass { get; set; }
}

