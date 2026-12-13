using System;

namespace V_Eval_Practice_Service.Domain.Entities;

/// <summary>
/// Đại diện cho một chặng học (Milestone) trong lộ trình tích hợp: Video, Quiz, và Live Session / PLAR Daily
/// </summary>
public class RoadmapNode
{
    public Guid NodeId { get; set; } = Guid.NewGuid();
    public Guid RoadmapId { get; set; }
    public Guid SkillId { get; set; }
    public int StepOrder { get; set; }

    // Các thành phần chính của một chặng học:
    // Thành phần 1: Bài giảng lý thuyết (content.Materials)
    public Guid? MaterialId { get; set; }
    // Thành phần 2: Bài Quiz củng cố 5-10 câu
    public Guid? QuizExamId { get; set; }
    // Thành phần 3: Bài luyện tập hàng ngày (PLAR Daily Exam)
    public Guid? DailyExamId { get; set; }

    public string Status { get; set; } = "LOCKED"; // LOCKED, IN_PROGRESS, COMPLETED, SKIPPED_PRUNED
    public bool IsPruned { get; set; } = false;
    public DateTime? UnlockedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    // Tiến độ học video bài giảng lý thuyết (Core Flow 2 - API 4)
    public int VideoWatchedSeconds { get; set; } = 0;
    public int VideoTotalSeconds { get; set; } = 0;
    public bool IsVideoCompleted { get; set; } = false;

    // Kết quả bài Quiz củng cố chuyên đề (Core Flow 2 - API 6)
    public double? QuizScore { get; set; } = 0.0;
    public bool IsQuizPassed { get; set; } = false;

    // Tích hợp Toa bù điểm 0/1 Knapsack -> Chặng học P-L-A-R
    public string SourceType { get; set; } = "DIAGNOSTIC"; // DIAGNOSTIC, PRESCRIPTION, CURRICULUM, TEACHER_ADDED
    public bool IsPrescriptionBoost { get; set; } = false;
    public int ReopenedCount { get; set; } = 0;
    public DateTime? LastReopenedAt { get; set; }

    // Navigation Properties
    public virtual LearningRoadmap Roadmap { get; set; } = null!;
}
