using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace V_Eval_Practice_Service.Infrastructure.Persistence;

/// <summary>
/// Đảm bảo các cột/bảng nâng cấp của Luồng 2 (Quote học phí động, ngưỡng 30%, bảng ClassPromotionRecommendations)
/// được đồng bộ an toàn một lần đầu tiên trên môi trường Relational PostgreSQL (tương thích hoàn toàn với InMemory test).
/// </summary>
public static class PracticeFlow2SchemaEnsurer
{
    private static readonly SemaphoreSlim _initLock = new(1, 1);
    private static volatile bool _initialized;

    public static async Task EnsureInitializedAsync(PracticeDbContext context, CancellationToken ct = default)
    {
        if (_initialized || !context.Database.IsRelational())
        {
            return;
        }

        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized) return;

            const string ddl = """
                ALTER TABLE v_eval_practice."ClassGroups"
                    ADD COLUMN IF NOT EXISTS "remedial_schedule_json" text;

                ALTER TABLE v_eval_practice."RoadmapNodes"
                    ADD COLUMN IF NOT EXISTS "source_type" varchar(30) NOT NULL DEFAULT 'DIAGNOSTIC',
                    ADD COLUMN IF NOT EXISTS "is_prescription_boost" boolean NOT NULL DEFAULT false,
                    ADD COLUMN IF NOT EXISTS "reopened_count" integer NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS "last_reopened_at" timestamptz;

                ALTER TABLE v_eval_practice."StageProgress"
                    ADD COLUMN IF NOT EXISTS "attempt_no" integer NOT NULL DEFAULT 1;

                CREATE TABLE IF NOT EXISTS v_eval_practice."ScorePrescriptions" (
                    "prescription_item_id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                    "prediction_id" uuid NOT NULL,
                    "student_id" uuid NOT NULL,
                    "skill_id" uuid NOT NULL,
                    "roadmap_node_id" uuid,
                    "estimated_hours" numeric(4,1) NOT NULL DEFAULT 1.0,
                    "expected_score_gain" numeric(5,2) NOT NULL DEFAULT 0.00,
                    "priority_rank" integer NOT NULL DEFAULT 1,
                    "status" varchar(30) NOT NULL DEFAULT 'RECOMMENDED',
                    "added_to_roadmap_at" timestamptz,
                    "resolved_at" timestamptz,
                    "created_at" timestamptz NOT NULL DEFAULT now(),
                    CONSTRAINT "fk_scoreprescriptions_prediction_id"
                        FOREIGN KEY ("prediction_id") REFERENCES v_eval_practice."ScorePredictions"("prediction_id") ON DELETE CASCADE,
                    CONSTRAINT "fk_scoreprescriptions_roadmap_node_id"
                        FOREIGN KEY ("roadmap_node_id") REFERENCES v_eval_practice."RoadmapNodes"("node_id") ON DELETE SET NULL
                );

                CREATE UNIQUE INDEX IF NOT EXISTS "uq_scoreprescriptions_prediction_skill"
                    ON v_eval_practice."ScorePrescriptions"("prediction_id", "skill_id");

                ALTER TABLE v_eval_practice."SystemAlerts"
                    ADD COLUMN IF NOT EXISTS "escalated_at" timestamptz,
                    ADD COLUMN IF NOT EXISTS "escalated_by" uuid,
                    ADD COLUMN IF NOT EXISTS "escalation_notes" text,
                    ADD COLUMN IF NOT EXISTS "counseling_date" timestamptz,
                    ADD COLUMN IF NOT EXISTS "counseling_format" varchar(30),
                    ADD COLUMN IF NOT EXISTS "counseling_location" text,
                    ADD COLUMN IF NOT EXISTS "proposed_target_score" integer,
                    ADD COLUMN IF NOT EXISTS "counseling_status" varchar(30),
                    ADD COLUMN IF NOT EXISTS "parent_confirmed_at" timestamptz,
                    ADD COLUMN IF NOT EXISTS "parent_notes" text;

                ALTER TABLE v_eval_enrollment."Courses"
                    ADD COLUMN IF NOT EXISTS "total_sessions" integer NOT NULL DEFAULT 40,
                    ADD COLUMN IF NOT EXISTS "price_per_session" numeric(12,2) NOT NULL DEFAULT 10000,
                    ADD COLUMN IF NOT EXISTS "max_enrollment_progress_pct" numeric(5,2) NOT NULL DEFAULT 30.00,
                    ADD COLUMN IF NOT EXISTS "exempt_mastery_threshold" numeric(5,2) NOT NULL DEFAULT 0.85,
                    ADD COLUMN IF NOT EXISTS "progress_override_pct" numeric(5,2);

                ALTER TABLE v_eval_enrollment."CourseRegistrations"
                    ADD COLUMN IF NOT EXISTS "target_score" integer;

                ALTER TABLE v_eval_enrollment."Payments"
                    ADD COLUMN IF NOT EXISTS "unit_price" numeric(12,2),
                    ADD COLUMN IF NOT EXISTS "total_sessions" integer,
                    ADD COLUMN IF NOT EXISTS "course_progress_pct" numeric(5,2),
                    ADD COLUMN IF NOT EXISTS "remaining_sessions" integer,
                    ADD COLUMN IF NOT EXISTS "exempt_sessions" integer,
                    ADD COLUMN IF NOT EXISTS "makeup_sessions" integer,
                    ADD COLUMN IF NOT EXISTS "payable_sessions" integer,
                    ADD COLUMN IF NOT EXISTS "target_score" integer,
                    ADD COLUMN IF NOT EXISTS "quote_breakdown_json" text;

                CREATE TABLE IF NOT EXISTS v_eval_practice."ClassPromotionRecommendations" (
                    "recommendation_id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                    "student_id" uuid NOT NULL,
                    "current_class_id" uuid NOT NULL,
                    "target_class_id" uuid,
                    "domain_code" varchar(50),
                    "source_submission_id" uuid,
                    "mastery_score" double precision NOT NULL,
                    "threshold_score" double precision NOT NULL DEFAULT 0.80,
                    "reason" text NOT NULL,
                    "status" varchar(30) NOT NULL DEFAULT 'PENDING',
                    "reviewed_by" uuid,
                    "reviewed_at" timestamptz,
                    "review_notes" text,
                    "created_at" timestamptz NOT NULL DEFAULT now(),
                    CONSTRAINT "fk_classpromotionrecommendations_current_class_id"
                        FOREIGN KEY ("current_class_id") REFERENCES v_eval_practice."Classes"("class_id") ON DELETE CASCADE,
                    CONSTRAINT "fk_classpromotionrecommendations_target_class_id"
                        FOREIGN KEY ("target_class_id") REFERENCES v_eval_practice."Classes"("class_id") ON DELETE SET NULL,
                    CHECK (status IN ('PENDING','APPROVED','DISMISSED'))
                );

                CREATE INDEX IF NOT EXISTS "idx_classpromotionrecommendations_student_status"
                    ON v_eval_practice."ClassPromotionRecommendations"("student_id", "status");
                CREATE INDEX IF NOT EXISTS "idx_classpromotionrecommendations_class_status"
                    ON v_eval_practice."ClassPromotionRecommendations"("current_class_id", "status");

                INSERT INTO v_eval_enrollment."Courses"
                    ("campus_id", "code", "name", "plan_type", "duration_weeks", "tuition_fee", "total_sessions", "price_per_session", "max_enrollment_progress_pct", "exempt_mastery_threshold", "progress_override_pct", "max_class_size", "is_active")
                SELECT '3fa85f64-5717-4562-b3fc-2c963f66afa6'::uuid, 'DGNL-THANG7-TD', 'Khóa Luyện thi ĐGNL Tháng 7 (Thủ Đức)', 'STANDARD', 14, 400000.00, 40, 10000.00, 30.00, 0.85, 80.00, 15, true
                WHERE EXISTS (SELECT 1 FROM v_eval_enrollment."Courses" WHERE "campus_id" = '3fa85f64-5717-4562-b3fc-2c963f66afa6'::uuid)
                ON CONFLICT ("code") DO NOTHING;

                INSERT INTO v_eval_enrollment."Courses"
                    ("campus_id", "code", "name", "plan_type", "duration_weeks", "tuition_fee", "total_sessions", "price_per_session", "max_enrollment_progress_pct", "exempt_mastery_threshold", "progress_override_pct", "max_class_size", "is_active")
                SELECT '4ba85f64-5717-4562-b3fc-2c963f66afa7'::uuid, 'DGNL-THANG7-Q10', 'Khóa Luyện thi ĐGNL Tháng 7 (Quận 10)', 'STANDARD', 14, 400000.00, 40, 10000.00, 30.00, 0.85, 80.00, 15, true
                WHERE EXISTS (SELECT 1 FROM v_eval_enrollment."Courses" WHERE "campus_id" = '4ba85f64-5717-4562-b3fc-2c963f66afa7'::uuid)
                ON CONFLICT ("code") DO NOTHING;
                """;

            await context.Database.ExecuteSqlRawAsync(ddl, ct);
            _initialized = true;
        }
        catch (Exception)
        {
            // Bỏ qua an toàn nếu user DB không có quyền DDL (đã chạy SQL.sql sẵn từ DBA)
            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }
}

