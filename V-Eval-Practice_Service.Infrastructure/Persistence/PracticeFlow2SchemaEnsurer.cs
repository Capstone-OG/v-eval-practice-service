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
                ALTER TABLE v_eval_enrollment."Courses"
                    ADD COLUMN IF NOT EXISTS "total_sessions" integer NOT NULL DEFAULT 40,
                    ADD COLUMN IF NOT EXISTS "price_per_session" numeric(12,2) NOT NULL DEFAULT 300000,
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

