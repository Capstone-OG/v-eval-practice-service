using Microsoft.EntityFrameworkCore;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Infrastructure.Persistence;

public class PracticeDbContext : DbContext
{
    public PracticeDbContext(DbContextOptions<PracticeDbContext> options)
        : base(options)
    {
    }

    public DbSet<ExamSubmission> ExamSubmissions => Set<ExamSubmission>();
    public DbSet<SubmissionAnswer> SubmissionAnswers => Set<SubmissionAnswer>();
    public DbSet<LearningProfile> LearningProfiles => Set<LearningProfile>();
    public DbSet<Class> Classes => Set<Class>();
    public DbSet<ClassEnrollment> ClassEnrollments => Set<ClassEnrollment>();
    public DbSet<LearningRoadmap> LearningRoadmaps => Set<LearningRoadmap>();
    public DbSet<RoadmapNode> RoadmapNodes => Set<RoadmapNode>();
    public DbSet<StageProgress> StageProgresses => Set<StageProgress>();
    public DbSet<AdaptiveQuizAttempt> AdaptiveQuizAttempts => Set<AdaptiveQuizAttempt>();
    public DbSet<ClassGroup> ClassGroups => Set<ClassGroup>();
    public DbSet<ClassGroupMember> ClassGroupMembers => Set<ClassGroupMember>();
    public DbSet<MistakeNotebook> MistakeNotebooks => Set<MistakeNotebook>();
    public DbSet<ProctoringSnapshot> ProctoringSnapshots => Set<ProctoringSnapshot>();
    public DbSet<ScorePrediction> ScorePredictions => Set<ScorePrediction>();
    public DbSet<ScorePrescription> ScorePrescriptions => Set<ScorePrescription>();
    public DbSet<SystemAlert> SystemAlerts => Set<SystemAlert>();

    // Core Flow 5: Analytics & Class Heatmap
    public DbSet<ClassSkillHeatmap> ClassSkillHeatmaps => Set<ClassSkillHeatmap>();
    public DbSet<ClassHeatmapSummary> ClassHeatmapSummaries => Set<ClassHeatmapSummary>();
    public DbSet<StudentDailyActivity> StudentDailyActivities => Set<StudentDailyActivity>();
    public DbSet<StudentReadinessMetric> StudentReadinessMetrics => Set<StudentReadinessMetric>();

    // Enrollment, Academic Terms & Payment (v_eval_enrollment)
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseRegistration> CourseRegistrations => Set<CourseRegistration>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<ClassPromotionRecommendation> ClassPromotionRecommendations => Set<ClassPromotionRecommendation>();

    // Class Schedules, Sessions & Attendances (v_eval_practice)
    public DbSet<ClassSchedule> ClassSchedules => Set<ClassSchedule>();
    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();
    public DbSet<SessionAttendance> SessionAttendances => Set<SessionAttendance>();

    // Post-Exam Outcome Tracking (v_eval_outcome - 2 Core Tables per OS-01)
    public DbSet<RealExamResult> RealExamResults => Set<RealExamResult>();
    public DbSet<CohortOutcomeSummary> CohortOutcomeSummaries => Set<CohortOutcomeSummary>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("v_eval_practice");

        // Cấu hình bảng exam_submissions thuộc schema v_eval_practice
        modelBuilder.Entity<ExamSubmission>(entity =>
        {
            entity.ToTable("ExamSubmissions", "v_eval_practice");
            entity.HasKey(e => e.SubmissionId);

            entity.Property(e => e.SubmissionId).HasColumnName("submission_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.ExamId).HasColumnName("exam_id").IsRequired();
            entity.Property(e => e.ExamType).HasColumnName("exam_type").HasMaxLength(50).IsRequired();
            entity.Property(e => e.TotalScore).HasColumnName("total_score");
            entity.Property(e => e.TotalCorrect).HasColumnName("total_correct");
            entity.Property(e => e.TotalQuestions).HasColumnName("total_questions");
            entity.Property(e => e.TotalTimeSpentSeconds).HasColumnName("total_time_spent_seconds");
            entity.Property(e => e.StartedAt).HasColumnName("started_at");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).IsRequired();

            entity.Property(e => e.Theta0).HasColumnName("theta_0");
            entity.Property(e => e.PlacementClass).HasColumnName("placement_class").HasMaxLength(50);
            entity.Property(e => e.AiCommentary).HasColumnName("ai_commentary");
            entity.Property(e => e.EnrolledClassId).HasColumnName("enrolled_class_id");

            // Module 3: Proctoring & Integrity fields
            entity.Property(e => e.TabDepartureCount).HasColumnName("tab_departure_count");
            entity.Property(e => e.IntegrityStatus).HasColumnName("integrity_status").HasMaxLength(50);
            entity.Property(e => e.MentorVerdict).HasColumnName("mentor_verdict").HasMaxLength(50);
            entity.Property(e => e.MentorNotes).HasColumnName("mentor_notes");

            entity.HasMany(e => e.Answers)
                  .WithOne(a => a.Submission)
                  .HasForeignKey(a => a.SubmissionId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.ProctoringSnapshots)
                  .WithOne(p => p.Submission)
                  .HasForeignKey(p => p.SubmissionId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng submission_answers thuộc schema v_eval_practice
        modelBuilder.Entity<SubmissionAnswer>(entity =>
        {
            entity.ToTable("SubmissionAnswers", "v_eval_practice");
            entity.HasKey(e => e.AnswerId);

            entity.Property(e => e.AnswerId).HasColumnName("answer_id");
            entity.Property(e => e.SubmissionId).HasColumnName("submission_id").IsRequired();
            entity.Property(e => e.QuestionId).HasColumnName("question_id").IsRequired();
            entity.Property(e => e.SelectedOption).HasColumnName("selected_option").HasMaxLength(10);
            entity.Property(e => e.IsCorrect).HasColumnName("is_correct");
            entity.Property(e => e.TimeSpentSeconds).HasColumnName("time_spent_seconds");
        });

        // Cấu hình bảng LearningProfiles lưu tiên nghiệm BKT P(L0)
        modelBuilder.Entity<LearningProfile>(entity =>
        {
            entity.ToTable("LearningProfiles");
            entity.HasKey(e => e.ProfileId);

            entity.Property(e => e.ProfileId).HasColumnName("profile_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.SkillId).HasColumnName("skill_id").IsRequired();
            entity.Property(e => e.MasteryScore).HasColumnName("mastery_score");
            entity.Property(e => e.LastUpdated).HasColumnName("last_updated");
        });

        // Cấu hình bảng Classes
        modelBuilder.Entity<Class>(entity =>
        {
            entity.ToTable("Classes", "v_eval_practice");
            entity.HasKey(e => e.ClassId);

            entity.Property(e => e.ClassId).HasColumnName("class_id");
            entity.Property(e => e.CampusId).HasColumnName("campus_id").IsRequired();
            entity.Property(e => e.TermId).HasColumnName("term_id");
            entity.Property(e => e.CourseId).HasColumnName("course_id");
            entity.Property(e => e.TeacherId).HasColumnName("teacher_id");
            entity.Property(e => e.AssignedBy).HasColumnName("assigned_by");
            entity.Property(e => e.Name).HasColumnName("name").IsRequired();
            entity.Property(e => e.AcademicYear).HasColumnName("academic_year").HasMaxLength(20);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50);
            entity.Property(e => e.MaxCapacity).HasColumnName("max_capacity").HasDefaultValue(20);
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.EndDate).HasColumnName("end_date");
            entity.Property(e => e.AssignedAt).HasColumnName("assigned_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.Property(e => e.ClassType).HasColumnName("class_type").HasDefaultValue(0);
            entity.Property(e => e.DomainId).HasColumnName("domain_id");
            entity.Property(e => e.DomainCode).HasColumnName("domain_code").HasMaxLength(50);
            entity.Property(e => e.ClusterIndex).HasColumnName("cluster_index");

            entity.HasOne(e => e.Term)
                  .WithMany(t => t.Classes)
                  .HasForeignKey(e => e.TermId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.Course)
                  .WithMany()
                  .HasForeignKey(e => e.CourseId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Cấu hình bảng ClassEnrollments
        modelBuilder.Entity<ClassEnrollment>(entity =>
        {
            entity.ToTable("ClassEnrollments", "v_eval_practice");
            entity.HasKey(e => e.EnrollmentId);

            entity.Property(e => e.EnrollmentId).HasColumnName("enrollment_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.RegistrationId).HasColumnName("registration_id");
            entity.Property(e => e.DiagnosticSubmissionId).HasColumnName("diagnostic_submission_id");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50);
            entity.Property(e => e.EnrolledAt).HasColumnName("enrolled_at");

            entity.HasOne(e => e.Class)
                  .WithMany(c => c.Enrollments)
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // Cấu hình bảng ClassSchedules (Khung lịch tuần định kỳ của lớp)
        modelBuilder.Entity<ClassSchedule>(entity =>
        {
            entity.ToTable("ClassSchedules", "v_eval_practice");
            entity.HasKey(e => e.ScheduleId);

            entity.Property(e => e.ScheduleId).HasColumnName("schedule_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.DayOfWeek).HasColumnName("day_of_week").IsRequired();
            entity.Property(e => e.SlotNumber).HasColumnName("slot_number").HasDefaultValue(1);
            entity.Property(e => e.StartTime).HasColumnName("start_time").IsRequired();
            entity.Property(e => e.EndTime).HasColumnName("end_time").IsRequired();
            entity.Property(e => e.Room).HasColumnName("room").HasMaxLength(100);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasOne(e => e.Class)
                  .WithMany(c => c.Schedules)
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.ClassId, e.DayOfWeek, e.StartTime })
                  .IsUnique()
                  .HasDatabaseName("uq_classschedules");
        });

        // Cấu hình bảng ClassSessions (Buổi học / Ca lên lớp cụ thể từng ngày)
        modelBuilder.Entity<ClassSession>(entity =>
        {
            entity.ToTable("ClassSessions", "v_eval_practice");
            entity.HasKey(e => e.SessionId);

            entity.Property(e => e.SessionId).HasColumnName("session_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.ScheduleId).HasColumnName("schedule_id");
            entity.Property(e => e.SessionNo).HasColumnName("session_no").HasDefaultValue(1);
            entity.Property(e => e.SkillId).HasColumnName("skill_id");
            entity.Property(e => e.TopicTitle).HasColumnName("topic_title").HasMaxLength(255);
            entity.Property(e => e.TeacherId).HasColumnName("teacher_id");
            entity.Property(e => e.SessionDate).HasColumnName("session_date").IsRequired();
            entity.Property(e => e.StartTime).HasColumnName("start_time").IsRequired();
            entity.Property(e => e.EndTime).HasColumnName("end_time").IsRequired();
            entity.Property(e => e.Room).HasColumnName("room").HasMaxLength(100);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue("SCHEDULED");
            entity.Property(e => e.RescheduledFromId).HasColumnName("rescheduled_from_id");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasOne(e => e.Class)
                  .WithMany(c => c.Sessions)
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Schedule)
                  .WithMany(s => s.GeneratedSessions)
                  .HasForeignKey(e => e.ScheduleId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.RescheduledFromSession)
                  .WithMany(s => s.MakeupSessions)
                  .HasForeignKey(e => e.RescheduledFromId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.ClassId, e.SessionDate, e.StartTime })
                  .IsUnique()
                  .HasDatabaseName("uq_classsessions");
        });

        // Cấu hình bảng SessionAttendances (Điểm danh chuyên cần học sinh theo buổi học)
        modelBuilder.Entity<SessionAttendance>(entity =>
        {
            entity.ToTable("SessionAttendances", "v_eval_practice");
            entity.HasKey(e => e.AttendanceId);

            entity.Property(e => e.AttendanceId).HasColumnName("attendance_id");
            entity.Property(e => e.SessionId).HasColumnName("session_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.EnrollmentId).HasColumnName("enrollment_id");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue("PRESENT");
            entity.Property(e => e.CheckInAt).HasColumnName("check_in_at");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasOne(e => e.Session)
                  .WithMany(s => s.Attendances)
                  .HasForeignKey(e => e.SessionId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Enrollment)
                  .WithMany()
                  .HasForeignKey(e => e.EnrollmentId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.SessionId, e.StudentId })
                  .IsUnique()
                  .HasDatabaseName("uq_sessionattendances");
        });

        // Cấu hình bảng ClassGroups (Nhóm học tập vi mô 3 - 5 học sinh)
        modelBuilder.Entity<ClassGroup>(entity =>
        {
            entity.ToTable("ClassGroups");
            entity.HasKey(e => e.GroupId);

            entity.Property(e => e.GroupId).HasColumnName("group_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.GroupName).HasColumnName("group_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.FocusArea).HasColumnName("focus_area").HasMaxLength(255);
            entity.Property(e => e.CommonWeakSkillIds).HasColumnName("common_weak_skill_ids");
            entity.Property(e => e.RecommendedWorksheetTitle).HasColumnName("recommended_worksheet_title").HasMaxLength(255);
            entity.Property(e => e.AssignedWorksheetId).HasColumnName("assigned_worksheet_id").HasMaxLength(100);
            entity.Property(e => e.AssignedWorksheetTitle).HasColumnName("assigned_worksheet_title").HasMaxLength(255);
            entity.Property(e => e.WorksheetAssignedAt).HasColumnName("worksheet_assigned_at");
            entity.Property(e => e.RemedialScheduleJson).HasColumnName("remedial_schedule_json");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasOne(e => e.Class)
                  .WithMany(c => c.Groups)
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.Members)
                  .WithOne(m => m.Group)
                  .HasForeignKey(m => m.GroupId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng ClassGroupMembers
        modelBuilder.Entity<ClassGroupMember>(entity =>
        {
            entity.ToTable("ClassGroupMembers");
            entity.HasKey(e => e.GroupMemberId);

            entity.Property(e => e.GroupMemberId).HasColumnName("group_member_id");
            entity.Property(e => e.GroupId).HasColumnName("group_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.JoinedAt).HasColumnName("joined_at");
        });

        // Cấu hình bảng LearningRoadmaps (Core Flow 2)
        modelBuilder.Entity<LearningRoadmap>(entity =>
        {
            entity.ToTable("LearningRoadmaps");
            entity.HasKey(e => e.RoadmapId);

            entity.Property(e => e.RoadmapId).HasColumnName("roadmap_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.DiagnosticSubmissionId).HasColumnName("diagnostic_submission_id");
            entity.Property(e => e.TargetScore).HasColumnName("target_score");
            entity.Property(e => e.TotalMilestones).HasColumnName("total_milestones");
            entity.Property(e => e.CompletedMilestones).HasColumnName("completed_milestones");
            entity.Property(e => e.IsPruned).HasColumnName("is_pruned");
            entity.Property(e => e.PrunedReason).HasColumnName("pruned_reason");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).IsRequired();
            entity.Property(e => e.IsTeacherApproved).HasColumnName("is_teacher_approved").HasDefaultValue(false);
            entity.Property(e => e.ApprovedByTeacherId).HasColumnName("approved_by_teacher_id");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.TeacherKickoffNote).HasColumnName("teacher_kickoff_note");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasOne(e => e.DiagnosticSubmission)
                  .WithMany()
                  .HasForeignKey(e => e.DiagnosticSubmissionId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(e => e.Nodes)
                  .WithOne(n => n.Roadmap)
                  .HasForeignKey(n => n.RoadmapId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng RoadmapNodes (Milestones tích hợp 3 thành phần)
        modelBuilder.Entity<RoadmapNode>(entity =>
        {
            entity.ToTable("RoadmapNodes");
            entity.HasKey(e => e.NodeId);

            entity.Property(e => e.NodeId).HasColumnName("node_id");
            entity.Property(e => e.RoadmapId).HasColumnName("roadmap_id").IsRequired();
            entity.Property(e => e.SkillId).HasColumnName("skill_id").IsRequired();
            entity.Property(e => e.StepOrder).HasColumnName("step_order").IsRequired();
            entity.Property(e => e.MaterialId).HasColumnName("material_id");
            entity.Property(e => e.QuizExamId).HasColumnName("quiz_exam_id");
            entity.Property(e => e.DailyExamId).HasColumnName("daily_exam_id");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).IsRequired();
            entity.Property(e => e.IsPruned).HasColumnName("is_pruned");
            entity.Property(e => e.UnlockedAt).HasColumnName("unlocked_at");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.VideoWatchedSeconds).HasColumnName("video_watched_seconds");
            entity.Property(e => e.VideoTotalSeconds).HasColumnName("video_total_seconds");
            entity.Property(e => e.IsVideoCompleted).HasColumnName("is_video_completed");
            entity.Property(e => e.QuizScore).HasColumnName("quiz_score");
            entity.Property(e => e.IsQuizPassed).HasColumnName("is_quiz_passed");
            entity.Property(e => e.SourceType).HasColumnName("source_type").HasMaxLength(30).HasDefaultValue("DIAGNOSTIC");
            entity.Property(e => e.IsPrescriptionBoost).HasColumnName("is_prescription_boost").HasDefaultValue(false);
            entity.Property(e => e.ReopenedCount).HasColumnName("reopened_count").HasDefaultValue(0);
            entity.Property(e => e.LastReopenedAt).HasColumnName("last_reopened_at");

            entity.HasIndex(e => new { e.RoadmapId, e.SkillId })
                  .IsUnique()
                  .HasDatabaseName("uq_roadmapnodes_roadmap_skill");
        });

        // Cấu hình bảng ClassGroups (Nhóm vi mô bàn học 3-5 bạn)
        modelBuilder.Entity<ClassGroup>(entity =>
        {
            entity.ToTable("ClassGroups", "v_eval_practice");
            entity.HasKey(e => e.GroupId);

            entity.Property(e => e.GroupId).HasColumnName("group_id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.GroupName).HasColumnName("group_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.FocusArea).HasColumnName("focus_area").HasMaxLength(255);
            entity.Property(e => e.CommonWeakSkillIds).HasColumnName("common_weak_skill_ids");
            entity.Property(e => e.RecommendedWorksheetTitle).HasColumnName("recommended_worksheet_title").HasMaxLength(255);
            entity.Property(e => e.AssignedWorksheetId).HasColumnName("assigned_worksheet_id").HasMaxLength(100);
            entity.Property(e => e.AssignedWorksheetTitle).HasColumnName("assigned_worksheet_title").HasMaxLength(255);
            entity.Property(e => e.WorksheetAssignedAt).HasColumnName("worksheet_assigned_at");
            entity.Property(e => e.RemedialScheduleJson).HasColumnName("remedial_schedule_json");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasOne(e => e.Class)
                  .WithMany(c => c.Groups)
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng ClassGroupMembers (Thành viên nhóm vi mô)
        modelBuilder.Entity<ClassGroupMember>(entity =>
        {
            entity.ToTable("ClassGroupMembers", "v_eval_practice");
            entity.HasKey(e => e.GroupMemberId);

            entity.Property(e => e.GroupMemberId).HasColumnName("group_member_id");
            entity.Property(e => e.GroupId).HasColumnName("group_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.JoinedAt).HasColumnName("joined_at");

            entity.HasOne(e => e.Group)
                  .WithMany(g => g.Members)
                  .HasForeignKey(e => e.GroupId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng StageProgress (Core Flow 3 - Tiến trình chặng học P-L-A-R)
        modelBuilder.Entity<StageProgress>(entity =>
        {
            entity.ToTable("StageProgress");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.RoadmapNodeId).HasColumnName("roadmap_node_id").IsRequired();
            entity.Property(e => e.AttemptNo).HasColumnName("attempt_no").HasDefaultValue(1);
            entity.Property(e => e.CurrentStep).HasColumnName("current_step").HasMaxLength(20).IsRequired();
            entity.Property(e => e.VideoWatchPercentage).HasColumnName("video_watch_percentage").HasPrecision(5, 2);
            entity.Property(e => e.BktMasteryPlt).HasColumnName("bkt_mastery_plt");
            entity.Property(e => e.ConsecutiveAdvancedCorrect).HasColumnName("consecutive_advanced_correct");
            entity.Property(e => e.ConsecutiveIncorrect).HasColumnName("consecutive_incorrect");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.ConfidenceRating).HasColumnName("confidence_rating");
            entity.Property(e => e.LearnedSummary).HasColumnName("learned_summary");
            entity.Property(e => e.MistakeNotes).HasColumnName("mistake_notes");
            entity.Property(e => e.PreviewSubmissionJson).HasColumnName("preview_submission_json");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasOne(e => e.RoadmapNode)
                  .WithMany()
                  .HasForeignKey(e => e.RoadmapNodeId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.AdaptiveAttempts)
                  .WithOne(a => a.StageProgress)
                  .HasForeignKey(a => a.StageProgressId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.StudentId, e.RoadmapNodeId, e.AttemptNo })
                  .IsUnique()
                  .HasDatabaseName("uq_stageprogress_student_node_attempt");
        });

        // Cấu hình bảng AdaptiveQuizAttempt (Core Flow 3 - Nhật ký trả lời câu hỏi thích ứng)
        modelBuilder.Entity<AdaptiveQuizAttempt>(entity =>
        {
            entity.ToTable("AdaptiveQuizAttempts");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.StageProgressId).HasColumnName("stage_progress_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.QuestionId).HasColumnName("question_id").IsRequired();
            entity.Property(e => e.PatternId).HasColumnName("pattern_id").HasMaxLength(100);
            entity.Property(e => e.SelectedOption).HasColumnName("selected_option").HasMaxLength(10);
            entity.Property(e => e.IsCorrect).HasColumnName("is_correct");
            entity.Property(e => e.TimeSpentSeconds).HasColumnName("time_spent_seconds");
            entity.Property(e => e.ItemDifficultyB).HasColumnName("item_difficulty_b");
            entity.Property(e => e.ItemDiscriminationA).HasColumnName("item_discrimination_a");
            entity.Property(e => e.IsLuckyGuess).HasColumnName("is_lucky_guess");
            entity.Property(e => e.PriorPlt).HasColumnName("prior_plt");
            entity.Property(e => e.PosteriorPlt).HasColumnName("posterior_plt");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        });

        // Cấu hình bảng MistakeNotebooks (Core Flow 3 - Sổ tay lỗi sai & Lặp lại ngắt quãng SM-2)
        modelBuilder.Entity<MistakeNotebook>(entity =>
        {
            entity.ToTable("MistakeNotebooks");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.QuestionId).HasColumnName("question_id").IsRequired();
            entity.Property(e => e.SkillId).HasColumnName("skill_id").IsRequired();
            entity.Property(e => e.PatternId).HasColumnName("pattern_id").HasMaxLength(100);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("NEW_MISTAKE");
            entity.Property(e => e.CognitiveErrorTag).HasColumnName("cognitive_error_tag").HasMaxLength(50);
            entity.Property(e => e.StudentNotes).HasColumnName("student_notes");
            entity.Property(e => e.NextReviewDate).HasColumnName("next_review_date").HasColumnType("date");
            entity.Property(e => e.ReviewCount).HasColumnName("review_count");
            entity.Property(e => e.ConsecutiveCorrectReviews).HasColumnName("consecutive_correct_reviews");
            entity.Property(e => e.IntervalDays).HasColumnName("interval_days");
            entity.Property(e => e.EaseFactor).HasColumnName("ease_factor");
            entity.Property(e => e.IsMastered).HasColumnName("is_mastered");
            entity.Property(e => e.LastReviewedAt).HasColumnName("last_reviewed_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // Cấu hình bảng ProctoringSnapshots (Core Flow 3 - Module 3 Ảnh chụp webcam giám sát thi thử)
        modelBuilder.Entity<ProctoringSnapshot>(entity =>
        {
            entity.ToTable("ProctoringSnapshots");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.SubmissionId).HasColumnName("submission_id").IsRequired();
            entity.Property(e => e.SnapshotUrl).HasColumnName("snapshot_url").IsRequired();
            entity.Property(e => e.CapturedAt).HasColumnName("captured_at");
            entity.Property(e => e.FaceDetected).HasColumnName("face_detected");
        });

        // Cấu hình bảng ClassSkillHeatmaps (Core Flow 5 - Từng ô ma trận nhiệt lớp học)
        modelBuilder.Entity<ClassSkillHeatmap>(entity =>
        {
            entity.ToTable("ClassSkillHeatmaps", "v_eval_practice");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.SkillId).HasColumnName("skill_id").IsRequired();
            entity.Property(e => e.SkillName).HasColumnName("skill_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.DomainCode).HasColumnName("domain_code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.PltValue).HasColumnName("plt_value");
            entity.Property(e => e.MasteryLevel).HasColumnName("mastery_level").HasMaxLength(30).IsRequired();
            entity.Property(e => e.LastAssessmentType).HasColumnName("last_assessment_type").HasMaxLength(50).IsRequired();
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasIndex(e => new { e.ClassId, e.StudentId, e.SkillId })
                  .IsUnique()
                  .HasDatabaseName("uq_class_student_skill");

            entity.HasIndex(e => e.ClassId)
                  .HasDatabaseName("idx_heatmaps_class_id");

            entity.HasIndex(e => e.StudentId)
                  .HasDatabaseName("idx_heatmaps_student_id");

            entity.HasOne(e => e.Class)
                  .WithMany()
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng ClassHeatmapSummaries (Core Flow 5 - Tổng hợp cột kỹ năng lớp học)
        modelBuilder.Entity<ClassHeatmapSummary>(entity =>
        {
            entity.ToTable("ClassHeatmapSummaries", "v_eval_practice");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ClassId).HasColumnName("class_id").IsRequired();
            entity.Property(e => e.SkillId).HasColumnName("skill_id").IsRequired();
            entity.Property(e => e.SkillName).HasColumnName("skill_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.DomainCode).HasColumnName("domain_code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.AveragePlt).HasColumnName("average_plt");
            entity.Property(e => e.StrugglingCount).HasColumnName("struggling_count");
            entity.Property(e => e.TotalStudents).HasColumnName("total_students");
            entity.Property(e => e.StrugglingRate).HasColumnName("struggling_rate");
            entity.Property(e => e.StdDevPlt).HasColumnName("std_dev_plt");
            entity.Property(e => e.AlertStatus).HasColumnName("alert_status").HasMaxLength(30).IsRequired();
            entity.Property(e => e.IsBimodal).HasColumnName("is_bimodal");
            entity.Property(e => e.CalculatedAt).HasColumnName("calculated_at");

            entity.HasIndex(e => new { e.ClassId, e.SkillId })
                  .IsUnique()
                  .HasDatabaseName("uq_class_skill_summary");

            entity.HasIndex(e => new { e.ClassId, e.AlertStatus })
                  .HasDatabaseName("idx_heatmap_summaries_class_status");

            entity.HasOne(e => e.Class)
                  .WithMany()
                  .HasForeignKey(e => e.ClassId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Cấu hình bảng StudentDailyActivities (Core Flow 5 - Chuyên cần & Streak)
        modelBuilder.Entity<StudentDailyActivity>(entity =>
        {
            entity.ToTable("StudentDailyActivities", "v_eval_practice");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.ActivityDate).HasColumnName("activity_date").HasColumnType("date").IsRequired();
            entity.Property(e => e.StudyTimeMinutes).HasColumnName("study_time_minutes");
            entity.Property(e => e.PracticeQuestionsSolved).HasColumnName("practice_questions_solved");
            entity.Property(e => e.VideoMinutesWatched).HasColumnName("video_minutes_watched");
            entity.Property(e => e.MockExamsTaken).HasColumnName("mock_exams_taken");
            entity.Property(e => e.IsStreakCounted).HasColumnName("is_streak_counted");
            entity.Property(e => e.IsFrozen).HasColumnName("is_frozen");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasIndex(e => new { e.StudentId, e.ActivityDate })
                  .IsUnique()
                  .HasDatabaseName("uq_student_activity_date");

            entity.HasIndex(e => new { e.StudentId, e.ActivityDate })
                  .HasDatabaseName("idx_student_activity_date");
        });

        // Cấu hình bảng StudentReadinessMetrics (Core Flow 5 - Chỉ số sẵn sàng thi)
        modelBuilder.Entity<StudentReadinessMetric>(entity =>
        {
            entity.ToTable("StudentReadinessMetrics", "v_eval_practice");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.NormalizedTheta).HasColumnName("normalized_theta");
            entity.Property(e => e.SkillCoveragePlt).HasColumnName("skill_coverage_plt");
            entity.Property(e => e.ConsistencyScore).HasColumnName("consistency_score");
            entity.Property(e => e.ExamReadinessIndex).HasColumnName("exam_readiness_index");
            entity.Property(e => e.ReadinessTier).HasColumnName("readiness_tier").HasMaxLength(30).IsRequired();
            entity.Property(e => e.StudyHoursThisWeek).HasColumnName("study_hours_this_week");
            entity.Property(e => e.CurrentStreakDays).HasColumnName("current_streak_days");
            entity.Property(e => e.CalculatedAt).HasColumnName("calculated_at");

            entity.HasIndex(e => e.StudentId)
                  .IsUnique()
                  .HasDatabaseName("idx_readiness_student_id");
        });

        // Cấu hình bảng ScorePredictions (Core Flow 6: Dự báo khoảng điểm & Toa thuốc Knapsack)
        modelBuilder.Entity<ScorePrediction>(entity =>
        {
            entity.ToTable("ScorePredictions");
            entity.HasKey(e => e.PredictionId);

            entity.Property(e => e.PredictionId).HasColumnName("prediction_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.PredictedScore).HasColumnName("predicted_score");
            entity.Property(e => e.PredictedScoreMin).HasColumnName("predicted_score_min");
            entity.Property(e => e.PredictedScoreMax).HasColumnName("predicted_score_max");
            entity.Property(e => e.ConfidenceRate).HasColumnName("confidence_rate");
            entity.Property(e => e.TargetScore).HasColumnName("target_score");
            entity.Property(e => e.DeficitScore).HasColumnName("deficit_score");
            entity.Property(e => e.SemScore).HasColumnName("sem_score");
            entity.Property(e => e.PrescriptionItems).HasColumnName("prescription_items").HasColumnType("jsonb");
            entity.Property(e => e.CalculationSource).HasColumnName("calculation_source").HasMaxLength(50);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        });

        // Cấu hình bảng ScorePrescriptions (Toa bù điểm 0/1 Knapsack nối sang chặng học P-L-A-R)
        modelBuilder.Entity<ScorePrescription>(entity =>
        {
            entity.ToTable("ScorePrescriptions", "v_eval_practice");
            entity.HasKey(e => e.PrescriptionItemId);

            entity.Property(e => e.PrescriptionItemId).HasColumnName("prescription_item_id");
            entity.Property(e => e.PredictionId).HasColumnName("prediction_id").IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.SkillId).HasColumnName("skill_id").IsRequired();
            entity.Property(e => e.RoadmapNodeId).HasColumnName("roadmap_node_id");
            entity.Property(e => e.EstimatedHours).HasColumnName("estimated_hours").HasColumnType("numeric(4,1)").HasDefaultValue(1.0m);
            entity.Property(e => e.ExpectedScoreGain).HasColumnName("expected_score_gain").HasColumnType("numeric(5,2)").HasDefaultValue(0.00m);
            entity.Property(e => e.PriorityRank).HasColumnName("priority_rank").HasDefaultValue(1);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue("RECOMMENDED").IsRequired();
            entity.Property(e => e.AddedToRoadmapAt).HasColumnName("added_to_roadmap_at");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasOne(e => e.Prediction)
                  .WithMany()
                  .HasForeignKey(e => e.PredictionId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.RoadmapNode)
                  .WithMany()
                  .HasForeignKey(e => e.RoadmapNodeId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.PredictionId, e.SkillId })
                  .IsUnique()
                  .HasDatabaseName("uq_scoreprescriptions_prediction_skill");
        });

        // Cấu hình bảng SystemAlerts (Core Flow 6: Hệ thống cảnh báo sớm 3 cấp BR-04)
        modelBuilder.Entity<SystemAlert>(entity =>
        {
            entity.ToTable("SystemAlerts");
            entity.HasKey(e => e.AlertId);

            entity.Property(e => e.AlertId).HasColumnName("alert_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.AlertType).HasColumnName("alert_type").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Message).HasColumnName("message").IsRequired();
            entity.Property(e => e.IsRead).HasColumnName("is_read");
            entity.Property(e => e.HandledBy).HasColumnName("handled_by");
            entity.Property(e => e.ResolutionNotes).HasColumnName("resolution_notes");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.EscalatedAt).HasColumnName("escalated_at");
            entity.Property(e => e.EscalatedBy).HasColumnName("escalated_by");
            entity.Property(e => e.EscalationNotes).HasColumnName("escalation_notes");
            entity.Property(e => e.CounselingDate).HasColumnName("counseling_date");
            entity.Property(e => e.CounselingFormat).HasColumnName("counseling_format").HasMaxLength(30);
            entity.Property(e => e.CounselingLocation).HasColumnName("counseling_location");
            entity.Property(e => e.ProposedTargetScore).HasColumnName("proposed_target_score");
            entity.Property(e => e.CounselingStatus).HasColumnName("counseling_status").HasMaxLength(50);
            entity.Property(e => e.ParentConfirmedAt).HasColumnName("parent_confirmed_at");
            entity.Property(e => e.ParentNotes).HasColumnName("parent_notes");
        });

        // ==========================================
        // SCHEMA: v_eval_enrollment (AcademicTerms, Courses, Registrations, Payments, PaymentTransactions)
        // ==========================================
        modelBuilder.Entity<AcademicTerm>(entity =>
        {
            entity.ToTable("AcademicTerms", "v_eval_enrollment");
            entity.HasKey(e => e.TermId);

            entity.Property(e => e.TermId).HasColumnName("term_id");
            entity.Property(e => e.CampusId).HasColumnName("campus_id").IsRequired();
            entity.Property(e => e.Code).HasColumnName("code").HasMaxLength(30).IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.AcademicYear).HasColumnName("academic_year").HasMaxLength(20).IsRequired();
            entity.Property(e => e.TermOrder).HasColumnName("term_order").IsRequired();
            entity.Property(e => e.StartDate).HasColumnName("start_date").IsRequired();
            entity.Property(e => e.EndDate).HasColumnName("end_date").IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasIndex(e => e.Code).IsUnique();
        });

        modelBuilder.Entity<Course>(entity =>
        {
            entity.ToTable("Courses", "v_eval_enrollment");
            entity.HasKey(e => e.CourseId);

            entity.Property(e => e.CourseId).HasColumnName("course_id");
            entity.Property(e => e.CampusId).HasColumnName("campus_id").IsRequired();
            entity.Property(e => e.Code).HasColumnName("code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.PlanType).HasColumnName("plan_type").HasMaxLength(20).IsRequired();
            entity.Property(e => e.DurationWeeks).HasColumnName("duration_weeks").IsRequired();
            entity.Property(e => e.TuitionFee).HasColumnName("tuition_fee").HasColumnType("numeric(12,2)").IsRequired();
            entity.Property(e => e.TotalSessions).HasColumnName("total_sessions").HasDefaultValue(40);
            entity.Property(e => e.PricePerSession).HasColumnName("price_per_session").HasColumnType("numeric(12,2)").HasDefaultValue(10000m);
            entity.Property(e => e.MaxEnrollmentProgressPct).HasColumnName("max_enrollment_progress_pct").HasColumnType("numeric(5,2)").HasDefaultValue(30.00m);
            entity.Property(e => e.ExemptMasteryThreshold).HasColumnName("exempt_mastery_threshold").HasColumnType("numeric(5,2)").HasDefaultValue(0.85m);
            entity.Property(e => e.ProgressOverridePct).HasColumnName("progress_override_pct").HasColumnType("numeric(5,2)");
            entity.Property(e => e.RetakePolicy).HasColumnName("retake_policy").HasMaxLength(20).IsRequired();
            entity.Property(e => e.RetakeFee).HasColumnName("retake_fee").HasColumnType("numeric(12,2)").IsRequired();
            entity.Property(e => e.MaxClassSize).HasColumnName("max_class_size").IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("is_active").IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasIndex(e => e.Code).IsUnique();
        });

        modelBuilder.Entity<CourseRegistration>(entity =>
        {
            entity.ToTable("CourseRegistrations", "v_eval_enrollment");
            entity.HasKey(e => e.RegistrationId);

            entity.Property(e => e.RegistrationId).HasColumnName("registration_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.CourseId).HasColumnName("course_id").IsRequired();
            entity.Property(e => e.TermId).HasColumnName("term_id");
            entity.Property(e => e.PreviousRegistrationId).HasColumnName("previous_registration_id");
            entity.Property(e => e.AttemptNo).HasColumnName("attempt_no").IsRequired();
            entity.Property(e => e.TargetScore).HasColumnName("target_score");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).IsRequired();
            entity.Property(e => e.RegisteredAt).HasColumnName("registered_at");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.EndDate).HasColumnName("end_date");

            entity.HasOne(e => e.Course)
                  .WithMany(c => c.Registrations)
                  .HasForeignKey(e => e.CourseId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.Term)
                  .WithMany(t => t.Registrations)
                  .HasForeignKey(e => e.TermId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.PreviousRegistration)
                  .WithMany()
                  .HasForeignKey(e => e.PreviousRegistrationId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.StudentId, e.CourseId, e.AttemptNo })
                  .IsUnique()
                  .HasDatabaseName("uq_courseregistrations");
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.ToTable("Payments", "v_eval_enrollment");
            entity.HasKey(e => e.PaymentId);

            entity.Property(e => e.PaymentId).HasColumnName("payment_id");
            entity.Property(e => e.RegistrationId).HasColumnName("registration_id").IsRequired();
            entity.Property(e => e.ParentId).HasColumnName("parent_id").IsRequired();
            entity.Property(e => e.PaymentType).HasColumnName("payment_type").HasMaxLength(20).IsRequired();
            entity.Property(e => e.Amount).HasColumnName("amount").HasColumnType("numeric(12,2)").IsRequired();
            entity.Property(e => e.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(12,2)");
            entity.Property(e => e.TotalSessions).HasColumnName("total_sessions");
            entity.Property(e => e.CourseProgressPct).HasColumnName("course_progress_pct").HasColumnType("numeric(5,2)");
            entity.Property(e => e.RemainingSessions).HasColumnName("remaining_sessions");
            entity.Property(e => e.ExemptSessions).HasColumnName("exempt_sessions");
            entity.Property(e => e.MakeupSessions).HasColumnName("makeup_sessions");
            entity.Property(e => e.PayableSessions).HasColumnName("payable_sessions");
            entity.Property(e => e.TargetScore).HasColumnName("target_score");
            entity.Property(e => e.QuoteBreakdownJson).HasColumnName("quote_breakdown_json");
            entity.Property(e => e.Method).HasColumnName("method").HasMaxLength(30).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.TransactionRef).HasColumnName("transaction_ref").HasMaxLength(100);
            entity.Property(e => e.OrderCode).HasColumnName("order_code");
            entity.Property(e => e.CheckoutUrl).HasColumnName("checkout_url");
            entity.Property(e => e.PaymentLinkId).HasColumnName("payment_link_id").HasMaxLength(100);
            entity.Property(e => e.CounterAccountBankName).HasColumnName("counter_account_bank_name").HasMaxLength(100);
            entity.Property(e => e.CounterAccountName).HasColumnName("counter_account_name").HasMaxLength(255);
            entity.Property(e => e.CounterAccountNumber).HasColumnName("counter_account_number").HasMaxLength(100);
            entity.Property(e => e.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);
            entity.Property(e => e.PaidAt).HasColumnName("paid_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasIndex(e => e.OrderCode).IsUnique();
            entity.HasIndex(e => e.TransactionRef).IsUnique();
            entity.HasIndex(e => e.IdempotencyKey).IsUnique();

            entity.HasOne(e => e.Registration)
                  .WithMany(r => r.Payments)
                  .HasForeignKey(e => e.RegistrationId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(e => e.Transactions)
                  .WithOne(t => t.Payment)
                  .HasForeignKey(t => t.PaymentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PaymentTransaction>(entity =>
        {
            entity.ToTable("PaymentTransactions", "v_eval_enrollment");
            entity.HasKey(e => e.TransactionId);

            entity.Property(e => e.TransactionId).HasColumnName("transaction_id");
            entity.Property(e => e.PaymentId).HasColumnName("payment_id").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(50).IsRequired();
            entity.Property(e => e.RawPayload).HasColumnName("raw_payload");
            entity.Property(e => e.Signature).HasColumnName("signature");
            entity.Property(e => e.IpAddress).HasColumnName("ip_address").HasMaxLength(50);
            entity.Property(e => e.LoggedAt).HasColumnName("logged_at");
        });

        // ==========================================
        // SCHEMA: v_eval_outcome (2 bảng lõi theo OS-01: RealExamResults & CohortOutcomeSummaries)
        // ==========================================
        modelBuilder.Entity<RealExamResult>(entity =>
        {
            entity.ToTable("RealExamResults", "v_eval_outcome");
            entity.HasKey(e => e.ExamResultId);

            entity.Property(e => e.ExamResultId).HasColumnName("exam_result_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.RegistrationId).HasColumnName("registration_id");
            entity.Property(e => e.CourseId).HasColumnName("course_id");
            entity.Property(e => e.CampusId).HasColumnName("campus_id");
            entity.Property(e => e.ExamYear).HasColumnName("exam_year").IsRequired();
            entity.Property(e => e.ExamPhase).HasColumnName("exam_phase").HasMaxLength(30).IsRequired();
            entity.Property(e => e.ExamDate).HasColumnName("exam_date").IsRequired();
            entity.Property(e => e.TargetScore).HasColumnName("target_score");
            entity.Property(e => e.BaselineScore).HasColumnName("baseline_score");
            entity.Property(e => e.CourseEndScore).HasColumnName("course_end_score");
            entity.Property(e => e.CourseEndScoreMin).HasColumnName("course_end_score_min");
            entity.Property(e => e.CourseEndScoreMax).HasColumnName("course_end_score_max");
            entity.Property(e => e.OfficialScore).HasColumnName("official_score").IsRequired();
            entity.Property(e => e.ScoreGain).HasColumnName("score_gain");
            entity.Property(e => e.IsGoalMet).HasColumnName("is_goal_met");
            entity.Property(e => e.IsEligibleForForecastEval).HasColumnName("is_eligible_for_forecast_eval").HasDefaultValue(true);
            entity.Property(e => e.IsWithinForecastRange).HasColumnName("is_within_forecast_range");
            entity.Property(e => e.IsSelfReported).HasColumnName("is_self_reported").HasDefaultValue(true);
            entity.Property(e => e.IsVerified).HasColumnName("is_verified").HasDefaultValue(false);
            entity.Property(e => e.ProofImageUrl).HasColumnName("proof_image_url");
            entity.Property(e => e.CourseRating).HasColumnName("course_rating");
            entity.Property(e => e.CourseFeedback).HasColumnName("course_feedback");
            entity.Property(e => e.RecordedAt).HasColumnName("recorded_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");

            entity.HasIndex(e => new { e.StudentId, e.ExamYear, e.ExamPhase })
                  .IsUnique()
                  .HasDatabaseName("uq_realexamresults_student_year_phase");
            entity.HasIndex(e => e.StudentId).HasDatabaseName("idx_realexamresults_student_id");
            entity.HasIndex(e => new { e.CampusId, e.CourseId }).HasDatabaseName("idx_realexamresults_campus_course");
        });

        modelBuilder.Entity<CohortOutcomeSummary>(entity =>
        {
            entity.ToTable("CohortOutcomeSummaries", "v_eval_outcome");
            entity.HasKey(e => e.SummaryId);

            entity.Property(e => e.SummaryId).HasColumnName("summary_id");
            entity.Property(e => e.CourseId).HasColumnName("course_id");
            entity.Property(e => e.CampusId).HasColumnName("campus_id").IsRequired();
            entity.Property(e => e.CohortYear).HasColumnName("cohort_year").IsRequired();
            entity.Property(e => e.SampleSize).HasColumnName("sample_size").IsRequired();
            entity.Property(e => e.ExcludedCount).HasColumnName("excluded_count").IsRequired();
            entity.Property(e => e.IsKAnonymous).HasColumnName("is_k_anonymous").IsRequired();
            entity.Property(e => e.AvgBaselineScore).HasColumnName("avg_baseline_score").HasColumnType("numeric(6,2)");
            entity.Property(e => e.AvgOfficialScore).HasColumnName("avg_official_score").HasColumnType("numeric(6,2)");
            entity.Property(e => e.AvgScoreGain).HasColumnName("avg_score_gain").HasColumnType("numeric(6,2)");
            entity.Property(e => e.GoalAchievementRate).HasColumnName("goal_achievement_rate").HasColumnType("numeric(5,2)");
            entity.Property(e => e.MeanForecastError).HasColumnName("mean_forecast_error").HasColumnType("numeric(6,2)");
            entity.Property(e => e.MeanAbsoluteError).HasColumnName("mean_absolute_error").HasColumnType("numeric(6,2)");
            entity.Property(e => e.SemAccuracyRate).HasColumnName("sem_accuracy_rate").HasColumnType("numeric(5,2)");
            entity.Property(e => e.CalculatedAt).HasColumnName("calculated_at");

            entity.HasIndex(e => new { e.CampusId, e.CourseId, e.CohortYear })
                  .HasDatabaseName("idx_cohortoutcomesummaries_campus_course");
        });

        modelBuilder.Entity<ClassPromotionRecommendation>(entity =>
        {
            entity.ToTable("ClassPromotionRecommendations", "v_eval_practice");
            entity.HasKey(e => e.RecommendationId);

            entity.Property(e => e.RecommendationId).HasColumnName("recommendation_id");
            entity.Property(e => e.StudentId).HasColumnName("student_id").IsRequired();
            entity.Property(e => e.CurrentClassId).HasColumnName("current_class_id").IsRequired();
            entity.Property(e => e.TargetClassId).HasColumnName("target_class_id");
            entity.Property(e => e.DomainCode).HasColumnName("domain_code").HasMaxLength(50);
            entity.Property(e => e.SourceSubmissionId).HasColumnName("source_submission_id");
            entity.Property(e => e.MasteryScore).HasColumnName("mastery_score").IsRequired();
            entity.Property(e => e.ThresholdScore).HasColumnName("threshold_score").HasDefaultValue(0.80);
            entity.Property(e => e.Reason).HasColumnName("reason").IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue("PENDING").IsRequired();
            entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewNotes).HasColumnName("review_notes");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");

            entity.HasOne(e => e.CurrentClass)
                  .WithMany()
                  .HasForeignKey(e => e.CurrentClassId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.TargetClass)
                  .WithMany()
                  .HasForeignKey(e => e.TargetClassId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.StudentId, e.Status })
                  .HasDatabaseName("idx_classpromotionrecommendations_student_status");
            entity.HasIndex(e => new { e.CurrentClassId, e.Status })
                  .HasDatabaseName("idx_classpromotionrecommendations_class_status");
        });
    }
}
