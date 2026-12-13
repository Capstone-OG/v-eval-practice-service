using System;

namespace V_Eval_Practice_Service.Domain.Entities;

/// <summary>
/// Từng chuyên đề ưu tiên trong Toa bù điểm 0/1 Knapsack, gắn với ScorePrediction và RoadmapNode P-L-A-R.
/// </summary>
public class ScorePrescription
{
    public Guid PrescriptionItemId { get; set; } = Guid.NewGuid();
    public Guid PredictionId { get; set; }
    public Guid StudentId { get; set; }
    public Guid SkillId { get; set; }
    public Guid? RoadmapNodeId { get; set; }
    public decimal EstimatedHours { get; set; } = 1.0m;
    public decimal ExpectedScoreGain { get; set; } = 0.00m;
    public int PriorityRank { get; set; } = 1;

    /// <summary>
    /// RECOMMENDED, ADDED_TO_ROADMAP, IN_PROGRESS, RESOLVED, SUPERSEDED
    /// </summary>
    public string Status { get; set; } = "RECOMMENDED";
    public DateTime? AddedToRoadmapAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation Properties
    public virtual ScorePrediction? Prediction { get; set; }
    public virtual RoadmapNode? RoadmapNode { get; set; }
}
