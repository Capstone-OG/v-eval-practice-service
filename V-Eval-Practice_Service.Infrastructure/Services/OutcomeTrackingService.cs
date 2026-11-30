using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Outcomes.DTOs;
using V_Eval_Practice_Service.Application.Features.Outcomes.Services;
using V_Eval_Practice_Service.Domain.Entities;
using V_Eval_Practice_Service.Infrastructure.Persistence;

namespace V_Eval_Practice_Service.Infrastructure.Services;

public class OutcomeTrackingService : IOutcomeTrackingService
{
    private readonly PracticeDbContext _db;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<OutcomeTrackingService> _logger;

    private static readonly TimeZoneInfo VietnamTz = ResolveVietnamTimeZone();

    public OutcomeTrackingService(
        PracticeDbContext db,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<OutcomeTrackingService> logger)
    {
        _db = db;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    private static TimeZoneInfo ResolveVietnamTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); }
        catch
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"); }
            catch { return TimeZoneInfo.Utc; }
        }
    }

    private static DateOnly GetVietnamToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, VietnamTz));

    public async Task<Result<RealExamOutcomeItemDto>> SubmitRealExamResultAsync(
        Guid studentId,
        SubmitRealExamResultRequestDto request,
        CancellationToken ct = default)
    {
        if (studentId == Guid.Empty)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Không xác định được định danh học sinh từ phiên đăng nhập."));
        }

        var validation = OutcomeAnalyticsCalculator.ValidateSubmissionRequest(request, GetVietnamToday());
        if (validation.IsFailure)
        {
            return Result.Failure<RealExamOutcomeItemDto>(validation.Error);
        }

        var (examDate, examYear, normalizedPhase) = validation.Value;

        var existing = await _db.RealExamResults
            .FirstOrDefaultAsync(
                r => r.StudentId == studentId && r.ExamYear == examYear && r.ExamPhase == normalizedPhase,
                ct);

        // Luồng ngoại lệ 3: Nhập trùng cùng đợt thi -> hệ thống từ chối nếu không bật sửa bản đã nộp
        if (existing != null)
        {
            if (!request.AllowUpdateExisting)
            {
                return Result.Failure<RealExamOutcomeItemDto>(
                    Error.Conflict(
                        "Outcome.DuplicateExamPhase",
                        $"Bạn đã nộp điểm thi thật cho {OutcomeAnalyticsCalculator.FormatExamPhaseLabel(normalizedPhase)} năm {examYear}. Vui lòng chọn chức năng 'Chỉnh sửa kết quả đã nộp' thay vì tạo trùng."));
            }

            return await ApplyUpdateAsync(existing, studentId, request, examDate, examYear, normalizedPhase, ct);
        }

        var snapshotCtx = await ResolveStudentSnapshotContextAsync(studentId, ct);

        var entity = new RealExamResult
        {
            ExamResultId = Guid.NewGuid(),
            StudentId = studentId,
            RegistrationId = snapshotCtx.RegistrationId,
            CourseId = snapshotCtx.CourseId,
            CampusId = snapshotCtx.CampusId,
            ExamYear = examYear,
            ExamPhase = normalizedPhase,
            ExamDate = examDate,
            TargetScore = snapshotCtx.TargetScore,
            BaselineScore = snapshotCtx.BaselineScore,
            CourseEndScore = snapshotCtx.CourseEndScore,
            CourseEndScoreMin = snapshotCtx.CourseEndMin,
            CourseEndScoreMax = snapshotCtx.CourseEndMax,
            OfficialScore = request.OfficialScore,
            ProofImageUrl = CleanOptionalText(request.ProofImageUrl),
            CourseRating = request.CourseRating,
            CourseFeedback = CleanOptionalText(request.CourseFeedback),
            IsSelfReported = true,
            IsVerified = false,
            RecordedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            RecordedBy = studentId
        };

        entity.RecalculateDerivedMetrics(snapshotCtx.CourseEndDate);

        _db.RealExamResults.Add(entity);
        await _db.SaveChangesAsync(ct);

        await RefreshCohortSummaryAsync(entity.CampusId, entity.CourseId, entity.ExamYear, ct);

        return Result.Success(MapToItemDto(entity, snapshotCtx.CourseName, snapshotCtx.CourseEndDate));
    }

    public async Task<Result<RealExamOutcomeItemDto>> UpdateRealExamResultAsync(
        Guid studentId,
        Guid examResultId,
        SubmitRealExamResultRequestDto request,
        CancellationToken ct = default)
    {
        if (studentId == Guid.Empty)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Không xác định được định danh học sinh từ phiên đăng nhập."));
        }

        var existing = await _db.RealExamResults
            .FirstOrDefaultAsync(r => r.ExamResultId == examResultId, ct);

        if (existing is null)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.NotFound("Outcome.NotFound", "Không tìm thấy bản ghi điểm thi thật cần cập nhật."));
        }

        // Học sinh chỉ gửi và sửa kết quả của chính mình
        if (existing.StudentId != studentId)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.Forbidden("Outcome.ForbiddenOwner", "Bạn chỉ được phép chỉnh sửa kết quả thi thật của chính mình."));
        }

        var validation = OutcomeAnalyticsCalculator.ValidateSubmissionRequest(request, GetVietnamToday());
        if (validation.IsFailure)
        {
            return Result.Failure<RealExamOutcomeItemDto>(validation.Error);
        }

        var (examDate, examYear, normalizedPhase) = validation.Value;

        // Chặn đổi sang đợt thi đã có bản ghi khác
        var conflicting = await _db.RealExamResults
            .AnyAsync(
                r => r.StudentId == studentId &&
                     r.ExamYear == examYear &&
                     r.ExamPhase == normalizedPhase &&
                     r.ExamResultId != examResultId,
                ct);

        if (conflicting)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.Conflict(
                    "Outcome.DuplicateExamPhase",
                    $"Đã tồn tại kết quả thi thật của {OutcomeAnalyticsCalculator.FormatExamPhaseLabel(normalizedPhase)} năm {examYear}."));
        }

        return await ApplyUpdateAsync(existing, studentId, request, examDate, examYear, normalizedPhase, ct);
    }

    private async Task<Result<RealExamOutcomeItemDto>> ApplyUpdateAsync(
        RealExamResult existing,
        Guid studentId,
        SubmitRealExamResultRequestDto request,
        DateOnly examDate,
        int examYear,
        string normalizedPhase,
        CancellationToken ct)
    {
        var snapshotCtx = await ResolveStudentSnapshotContextAsync(studentId, ct);

        // BR-B: Bản chụp điểm đầu vào (BaselineScore) và dự báo cuối đợt (CourseEndScore) là CỐ ĐỊNH,
        // giữ nguyên giá trị đã chụp lúc khởi tạo bản ghi (chỉ bổ sung nếu trước đó NULL).
        existing.BaselineScore ??= snapshotCtx.BaselineScore;
        if (!existing.CourseEndScore.HasValue && snapshotCtx.CourseEndScore.HasValue)
        {
            existing.CourseEndScore = snapshotCtx.CourseEndScore;
            existing.CourseEndScoreMin = snapshotCtx.CourseEndMin;
            existing.CourseEndScoreMax = snapshotCtx.CourseEndMax;
        }
        existing.TargetScore ??= snapshotCtx.TargetScore;
        existing.RegistrationId ??= snapshotCtx.RegistrationId;
        existing.CourseId ??= snapshotCtx.CourseId;
        existing.CampusId ??= snapshotCtx.CampusId;

        existing.ExamYear = examYear;
        existing.ExamPhase = normalizedPhase;
        existing.ExamDate = examDate;
        existing.OfficialScore = request.OfficialScore;
        existing.ProofImageUrl = CleanOptionalText(request.ProofImageUrl);
        existing.CourseRating = request.CourseRating;
        existing.CourseFeedback = CleanOptionalText(request.CourseFeedback);
        existing.UpdatedAt = DateTime.UtcNow;
        existing.RecordedBy = studentId;

        existing.RecalculateDerivedMetrics(snapshotCtx.CourseEndDate);

        await _db.SaveChangesAsync(ct);
        await RefreshCohortSummaryAsync(existing.CampusId, existing.CourseId, existing.ExamYear, ct);

        return Result.Success(MapToItemDto(existing, snapshotCtx.CourseName, snapshotCtx.CourseEndDate));
    }

    public async Task<Result<MyExamOutcomeResponseDto>> GetMyOutcomeAsync(
        Guid studentId,
        CancellationToken ct = default)
    {
        if (studentId == Guid.Empty)
        {
            return Result.Failure<MyExamOutcomeResponseDto>(
                Error.Unauthorized("Outcome.Unauthorized", "Không xác định được định danh học sinh."));
        }

        var snapshotCtx = await ResolveStudentSnapshotContextAsync(studentId, ct);

        var records = await _db.RealExamResults
            .AsNoTracking()
            .Where(r => r.StudentId == studentId)
            .OrderByDescending(r => r.ExamDate)
            .ThenByDescending(r => r.UpdatedAt)
            .ToListAsync(ct);

        var courseIds = records
            .Where(r => r.CourseId.HasValue)
            .Select(r => r.CourseId!.Value)
            .Distinct()
            .ToList();

        var courseNames = courseIds.Count > 0
            ? await _db.Courses
                .AsNoTracking()
                .Where(c => courseIds.Contains(c.CourseId))
                .ToDictionaryAsync(c => c.CourseId, c => c.Name, ct)
            : new Dictionary<Guid, string>();

        var itemDtos = records.Select(r =>
        {
            string? cName = r.CourseId.HasValue && courseNames.TryGetValue(r.CourseId.Value, out var n)
                ? n
                : snapshotCtx.CourseName;
            return MapToItemDto(r, cName, snapshotCtx.CourseEndDate);
        }).ToList();

        return Result.Success(new MyExamOutcomeResponseDto
        {
            StudentId = studentId,
            ActiveRegistrationId = snapshotCtx.RegistrationId,
            ActiveCourseId = snapshotCtx.CourseId,
            ActiveCourseName = snapshotCtx.CourseName != null ? FormatCourseDisplayName(snapshotCtx.CourseName) : null,
            ActiveCourseEndDate = snapshotCtx.CourseEndDate?.ToString("yyyy-MM-dd"),
            CurrentTargetScore = snapshotCtx.TargetScore,
            ImmutableBaselineScore = snapshotCtx.BaselineScore,
            ImmutableCourseEndScore = snapshotCtx.CourseEndScore,
            ImmutableCourseEndMin = snapshotCtx.CourseEndMin,
            ImmutableCourseEndMax = snapshotCtx.CourseEndMax,
            Results = itemDtos
        });
    }

    public async Task<Result<CampusOutcomeReportResponseDto>> GetCampusOutcomeReportAsync(
        Guid campusId,
        int? cohortYear = null,
        Guid? courseId = null,
        CancellationToken ct = default)
    {
        if (campusId == Guid.Empty)
        {
            return Result.Failure<CampusOutcomeReportResponseDto>(
                Error.Validation("Outcome.CampusRequired", "Cần chỉ định mã cơ sở đào tạo hợp lệ để xem báo cáo hiệu quả đào tạo."));
        }

        var query = _db.RealExamResults
            .AsNoTracking()
            .Where(r => r.CampusId == campusId);

        if (cohortYear.HasValue)
        {
            query = query.Where(r => r.ExamYear == cohortYear.Value);
        }

        if (courseId.HasValue && courseId.Value != Guid.Empty)
        {
            query = query.Where(r => r.CourseId == courseId.Value);
        }

        var records = await query.ToListAsync(ct);

        var campusCourses = await _db.Courses
            .AsNoTracking()
            .Where(c => c.CampusId == campusId)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

        var courseLookup = campusCourses.ToDictionary(c => c.CourseId);
        string campusName = ResolveCampusDisplayName(campusId);

        var overview = OutcomeAnalyticsCalculator.BuildCohortSummary(
            records,
            campusId: campusId,
            campusName: campusName,
            cohortYear: cohortYear);

        var byCourse = records
            .GroupBy(r => r.CourseId)
            .Select(g =>
            {
                Course? course = g.Key.HasValue && courseLookup.TryGetValue(g.Key.Value, out var c) ? c : null;
                return OutcomeAnalyticsCalculator.BuildCohortSummary(
                    g.ToList(),
                    campusId: campusId,
                    campusName: campusName,
                    courseId: g.Key,
                    courseCode: course?.Code,
                    courseName: FormatCourseDisplayName(course?.Name),
                    cohortYear: cohortYear);
            })
            .OrderByDescending(s => s.SampleSize)
            .ToList();

        var studentResults = await BuildEnrichedStudentItemsAsync(records, courseLookup, ct);

        return Result.Success(new CampusOutcomeReportResponseDto
        {
            CampusId = campusId,
            CampusName = campusName,
            CohortYear = cohortYear,
            Overview = overview,
            ByCourse = byCourse,
            StudentResults = studentResults,
            GeneratedAt = DateTime.UtcNow
        });
    }

    public async Task<Result<SystemOutcomeReportResponseDto>> GetSystemOutcomeReportAsync(
        int? cohortYear = null,
        Guid? campusId = null,
        CancellationToken ct = default)
    {
        var query = _db.RealExamResults.AsNoTracking().AsQueryable();

        if (cohortYear.HasValue)
        {
            query = query.Where(r => r.ExamYear == cohortYear.Value);
        }

        if (campusId.HasValue && campusId.Value != Guid.Empty)
        {
            query = query.Where(r => r.CampusId == campusId.Value);
        }

        var records = await query.ToListAsync(ct);
        var allCourses = await _db.Courses.AsNoTracking().ToListAsync(ct);
        var courseLookup = allCourses.ToDictionary(c => c.CourseId);

        var systemOverview = OutcomeAnalyticsCalculator.BuildCohortSummary(
            records,
            campusName: "Toàn hệ thống V-Eval",
            cohortYear: cohortYear);

        var distinctCampusIds = allCourses
            .Select(c => c.CampusId)
            .Concat(records.Where(r => r.CampusId.HasValue).Select(r => r.CampusId!.Value))
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (campusId.HasValue && campusId.Value != Guid.Empty && !distinctCampusIds.Contains(campusId.Value))
        {
            distinctCampusIds.Add(campusId.Value);
        }

        var byCampus = distinctCampusIds
            .Select(cid =>
            {
                var campusRecords = records.Where(r => r.CampusId == cid).ToList();
                return OutcomeAnalyticsCalculator.BuildCohortSummary(
                    campusRecords,
                    campusId: cid,
                    campusName: ResolveCampusDisplayName(cid),
                    cohortYear: cohortYear);
            })
            .OrderByDescending(c => c.SampleSize)
            .ToList();

        var byCourse = records
            .GroupBy(r => new { r.CampusId, r.CourseId })
            .Select(g =>
            {
                Course? course = g.Key.CourseId.HasValue && courseLookup.TryGetValue(g.Key.CourseId.Value, out var c) ? c : null;
                Guid? cid = g.Key.CampusId ?? course?.CampusId;
                return OutcomeAnalyticsCalculator.BuildCohortSummary(
                    g.ToList(),
                    campusId: cid,
                    campusName: cid.HasValue ? ResolveCampusDisplayName(cid.Value) : "Chưa phân cơ sở",
                    courseId: g.Key.CourseId,
                    courseCode: course?.Code,
                    courseName: FormatCourseDisplayName(course?.Name),
                    cohortYear: cohortYear);
            })
            .OrderByDescending(s => s.SampleSize)
            .ToList();

        var studentResults = await BuildEnrichedStudentItemsAsync(records, courseLookup, ct);

        return Result.Success(new SystemOutcomeReportResponseDto
        {
            CohortYear = cohortYear,
            SystemOverview = systemOverview,
            ByCampus = byCampus,
            ByCourse = byCourse,
            StudentResults = studentResults,
            GeneratedAt = DateTime.UtcNow
        });
    }

    public async Task<Result<RealExamOutcomeItemDto>> VerifyRealExamResultAsync(
        Guid examResultId,
        bool isVerified,
        Guid? managerCampusScopeId = null,
        CancellationToken ct = default)
    {
        var entity = await _db.RealExamResults
            .FirstOrDefaultAsync(r => r.ExamResultId == examResultId, ct);

        if (entity is null)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.NotFound("Outcome.NotFound", "Không tìm thấy bản ghi điểm thi thật."));
        }

        if (managerCampusScopeId.HasValue &&
            managerCampusScopeId.Value != Guid.Empty &&
            entity.CampusId.HasValue &&
            entity.CampusId.Value != managerCampusScopeId.Value)
        {
            return Result.Failure<RealExamOutcomeItemDto>(
                Error.Forbidden("Outcome.CrossCampusForbidden", "Quản lý cơ sở chỉ được phép xác thực kết quả của học viên thuộc cơ sở mình phụ trách."));
        }

        entity.IsVerified = isVerified;
        entity.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var courseLookup = entity.CourseId.HasValue
            ? await _db.Courses.AsNoTracking().Where(c => c.CourseId == entity.CourseId.Value).ToDictionaryAsync(c => c.CourseId, ct)
            : new Dictionary<Guid, Course>();

        var enriched = await BuildEnrichedStudentItemsAsync(new List<RealExamResult> { entity }, courseLookup, ct);
        return Result.Success(enriched[0]);
    }

    private sealed record StudentIdentityMeta(string FullName, string? Email, string? SchoolName);

    private async Task<List<RealExamOutcomeItemDto>> BuildEnrichedStudentItemsAsync(
        IReadOnlyList<RealExamResult> records,
        IReadOnlyDictionary<Guid, Course> courseLookup,
        CancellationToken ct)
    {
        if (records.Count == 0)
            return new List<RealExamOutcomeItemDto>();

        var studentIds = records.Select(r => r.StudentId).Distinct().ToList();
        var identityMap = new Dictionary<Guid, StudentIdentityMeta>();

        // 1. Direct query to v_eval_identity schema on shared PostgreSQL DB (fast & includes email + school)
        if (_db.Database.IsRelational())
        {
            try
            {
                var conn = _db.Database.GetDbConnection();
                bool shouldClose = conn.State != System.Data.ConnectionState.Open;
                if (shouldClose) await conn.OpenAsync(ct);
                try
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = """
                        SELECT u.user_id, u.full_name, u.email, s.school_name
                        FROM v_eval_identity."Users" u
                        LEFT JOIN v_eval_identity."Students" s ON s.student_id = u.user_id
                        WHERE u.user_id = ANY(@ids);
                        """;
                    var param = cmd.CreateParameter();
                    param.ParameterName = "ids";
                    param.Value = studentIds.ToArray();
                    cmd.Parameters.Add(param);

                    await using var reader = await cmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        var uid = reader.GetGuid(0);
                        var name = reader.IsDBNull(1) ? "Học viên V-Eval" : reader.GetString(1);
                        var email = reader.IsDBNull(2) ? null : reader.GetString(2);
                        var school = reader.IsDBNull(3) ? null : reader.GetString(3);
                        identityMap[uid] = new StudentIdentityMeta(name, email, school);
                    }
                }
                finally
                {
                    if (shouldClose) await conn.CloseAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Fallback to Identity gRPC for student outcome metadata.");
            }
        }

        // 2. Fallback to Identity gRPC for any unresolved student names
        var missingIds = studentIds.Where(id => !identityMap.ContainsKey(id)).ToList();
        if (missingIds.Count > 0)
        {
            try
            {
                var grpcNames = await _identityGrpcClient.GetStudentNamesAsync(missingIds, ct);
                foreach (var kv in grpcNames)
                {
                    identityMap[kv.Key] = new StudentIdentityMeta(kv.Value, null, null);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Identity gRPC unavailable while enriching student names.");
            }
        }

        return records
            .OrderByDescending(r => r.OfficialScore)
            .ThenByDescending(r => r.ScoreGain ?? int.MinValue)
            .ThenByDescending(r => r.ExamDate)
            .Select(r =>
            {
                Course? course = r.CourseId.HasValue && courseLookup.TryGetValue(r.CourseId.Value, out var c) ? c : null;
                Guid? cid = r.CampusId ?? course?.CampusId;
                var dto = MapToItemDto(r, course?.Name, null);
                dto.CourseCode = course?.Code;
                dto.CampusName = cid.HasValue ? ResolveCampusDisplayName(cid.Value) : null;

                if (identityMap.TryGetValue(r.StudentId, out var meta))
                {
                    dto.StudentName = meta.FullName;
                    dto.StudentEmail = meta.Email;
                    dto.SchoolName = meta.SchoolName;
                }
                else
                {
                    dto.StudentName = $"Học viên #{r.StudentId.ToString()[..6]}";
                }

                return dto;
            })
            .ToList();
    }

    private sealed class StudentSnapshotContext
    {
        public Guid? RegistrationId { get; set; }
        public Guid? CourseId { get; set; }
        public string? CourseName { get; set; }
        public Guid? CampusId { get; set; }
        public DateOnly? CourseEndDate { get; set; }
        public int? TargetScore { get; set; }
        public int? BaselineScore { get; set; }
        public int? CourseEndScore { get; set; }
        public int? CourseEndMin { get; set; }
        public int? CourseEndMax { get; set; }
    }

    private async Task<StudentSnapshotContext> ResolveStudentSnapshotContextAsync(Guid studentId, CancellationToken ct)
    {
        var ctx = new StudentSnapshotContext();

        // 1. Lấy hồ sơ học sinh từ Identity Service (nếu khả dụng)
        try
        {
            var profile = await _identityGrpcClient.GetStudentProfileAsync(studentId, ct);
            if (profile.Exists)
            {
                if (Guid.TryParse(profile.CampusId, out var parsedCampus) && parsedCampus != Guid.Empty)
                {
                    ctx.CampusId = parsedCampus;
                }
                if (profile.TargetScore >= 300 && profile.TargetScore <= 1200)
                {
                    ctx.TargetScore = profile.TargetScore;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Identity gRPC unavailable while resolving snapshot context for student {StudentId}.", studentId);
        }

        // 2. Lấy lượt ghi danh khóa học (Registration & Course)
        var registration = await _db.CourseRegistrations
            .AsNoTracking()
            .Include(r => r.Course)
            .Include(r => r.Term)
            .Where(r => r.StudentId == studentId && r.Status != "CANCELLED")
            .OrderByDescending(r => r.Status == "ACTIVE" || r.Status == "COMPLETED")
            .ThenByDescending(r => r.RegisteredAt)
            .FirstOrDefaultAsync(ct);

        if (registration != null)
        {
            ctx.RegistrationId = registration.RegistrationId;
            ctx.CourseId = registration.CourseId;
            ctx.CourseName = registration.Course?.Name;
            ctx.CampusId ??= registration.Course?.CampusId;
            ctx.CourseEndDate = registration.EndDate ?? registration.Term?.EndDate;
            if (!ctx.CourseEndDate.HasValue && registration.StartDate.HasValue && registration.Course != null)
            {
                ctx.CourseEndDate = registration.StartDate.Value.AddDays(registration.Course.DurationWeeks * 7);
            }
        }
        else
        {
            var classEnroll = await _db.ClassEnrollments
                .AsNoTracking()
                .Include(ce => ce.Class)
                .ThenInclude(c => c!.Course)
                .Where(ce => ce.StudentId == studentId)
                .OrderByDescending(ce => ce.EnrolledAt)
                .FirstOrDefaultAsync(ct);

            if (classEnroll?.Class != null)
            {
                ctx.RegistrationId = classEnroll.RegistrationId;
                ctx.CourseId = classEnroll.Class.CourseId;
                ctx.CourseName = classEnroll.Class.Course?.Name ?? classEnroll.Class.Name;
                ctx.CampusId ??= classEnroll.Class.CampusId;
                ctx.CourseEndDate = classEnroll.Class.EndDate;
            }
        }

        // 3. Điểm mục tiêu dự phòng từ Lộ trình học hoặc Bản dự báo
        if (!ctx.TargetScore.HasValue)
        {
            var roadmapTarget = await _db.LearningRoadmaps
                .AsNoTracking()
                .Where(rm => rm.StudentId == studentId && rm.TargetScore > 0)
                .OrderByDescending(rm => rm.UpdatedAt)
                .Select(rm => (int?)rm.TargetScore)
                .FirstOrDefaultAsync(ct);

            ctx.TargetScore = roadmapTarget;
        }

        // 4. Bản chụp BASELINE: Điểm chẩn đoán đầu vào sớm nhất của học sinh (quy đổi thang 1200)
        var baselineSub = await _db.ExamSubmissions
            .AsNoTracking()
            .Where(s => s.StudentId == studentId &&
                        s.ExamType == "DIAGNOSTIC" &&
                        s.Status == "COMPLETED" &&
                        s.TotalQuestions > 0)
            .OrderBy(s => s.CompletedAt)
            .FirstOrDefaultAsync(ct);

        if (baselineSub != null)
        {
            int scaled = baselineSub.TotalScore > 100
                ? baselineSub.TotalScore
                : (int)Math.Round(((double)baselineSub.TotalCorrect / baselineSub.TotalQuestions) * 1200.0);
            ctx.BaselineScore = Math.Clamp(scaled, 0, 1200);
        }

        // 5. Bản chụp COURSE_END: Dự báo điểm mới nhất tại/trước thời điểm kết thúc khóa
        var predictionQuery = _db.ScorePredictions
            .AsNoTracking()
            .Where(p => p.StudentId == studentId && p.PredictedScore.HasValue);

        ScorePrediction? endPrediction = null;
        if (ctx.CourseEndDate.HasValue)
        {
            var cutoffUtc = ctx.CourseEndDate.Value.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc);
            endPrediction = await predictionQuery
                .Where(p => p.CreatedAt <= cutoffUtc)
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefaultAsync(ct);
        }

        endPrediction ??= await predictionQuery
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (endPrediction != null)
        {
            ctx.CourseEndScore = endPrediction.PredictedScore;
            ctx.CourseEndMin = endPrediction.PredictedScoreMin;
            ctx.CourseEndMax = endPrediction.PredictedScoreMax;
            ctx.TargetScore ??= endPrediction.TargetScore;
        }

        return ctx;
    }

    private async Task RefreshCohortSummaryAsync(Guid? campusId, Guid? courseId, int cohortYear, CancellationToken ct)
    {
        if (!campusId.HasValue || campusId.Value == Guid.Empty)
            return;

        var cohortRecords = await _db.RealExamResults
            .AsNoTracking()
            .Where(r => r.CampusId == campusId.Value && r.CourseId == courseId && r.ExamYear == cohortYear)
            .ToListAsync(ct);

        var calc = OutcomeAnalyticsCalculator.BuildCohortSummary(
            cohortRecords,
            campusId: campusId,
            courseId: courseId,
            cohortYear: cohortYear);

        var summaryEntity = await _db.CohortOutcomeSummaries
            .FirstOrDefaultAsync(
                s => s.CampusId == campusId.Value && s.CourseId == courseId && s.CohortYear == cohortYear,
                ct);

        if (summaryEntity is null)
        {
            summaryEntity = new CohortOutcomeSummary
            {
                SummaryId = Guid.NewGuid(),
                CampusId = campusId.Value,
                CourseId = courseId,
                CohortYear = cohortYear
            };
            _db.CohortOutcomeSummaries.Add(summaryEntity);
        }

        summaryEntity.SampleSize = calc.SampleSize;
        summaryEntity.ExcludedCount = Math.Max(calc.ScoreGainExcludedCount, calc.ForecastExcludedCount);
        summaryEntity.IsKAnonymous = !calc.IsSuppressedByPrivacy;
        summaryEntity.AvgBaselineScore = calc.AvgBaselineScore.HasValue ? (decimal)calc.AvgBaselineScore.Value : null;
        summaryEntity.AvgOfficialScore = calc.AvgOfficialScore.HasValue ? (decimal)calc.AvgOfficialScore.Value : null;
        summaryEntity.AvgScoreGain = calc.AvgScoreGain.HasValue ? (decimal)calc.AvgScoreGain.Value : null;
        summaryEntity.GoalAchievementRate = calc.GoalAchievementRate.HasValue ? (decimal)calc.GoalAchievementRate.Value : null;
        summaryEntity.MeanForecastError = calc.MeanForecastError.HasValue ? (decimal)calc.MeanForecastError.Value : null;
        summaryEntity.MeanAbsoluteError = calc.MeanAbsoluteError.HasValue ? (decimal)calc.MeanAbsoluteError.Value : null;
        summaryEntity.SemAccuracyRate = calc.SemAccuracyRate.HasValue ? (decimal)calc.SemAccuracyRate.Value : null;
        summaryEntity.CalculatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
    }

    private static RealExamOutcomeItemDto MapToItemDto(RealExamResult entity, string? courseName, DateOnly? courseEndDate)
    {
        bool hasProof = !string.IsNullOrWhiteSpace(entity.ProofImageUrl);
        string sourceLabel = entity.IsVerified
            ? "Đã đối chiếu minh chứng"
            : hasProof
                ? "Dữ liệu tự khai (có đính kèm minh chứng)"
                : "Dữ liệu tự khai";

        string? forecastNote = null;
        if (!entity.IsEligibleForForecastEval)
        {
            forecastNote = "Thi trước ngày kết thúc khóa học nên không đưa vào chỉ số đối sánh dự báo cuối đợt.";
        }
        else if (!entity.CourseEndScore.HasValue)
        {
            forecastNote = "Chưa có bản chụp dự báo cuối đợt tại thời điểm thi.";
        }
        else if (entity.IsWithinForecastRange == true)
        {
            forecastNote = $"Nằm trong khoảng ước lượng cuối đợt [{entity.CourseEndScoreMin}–{entity.CourseEndScoreMax}] (±1,96 SEM).";
        }
        else if (entity.IsWithinForecastRange == false)
        {
            forecastNote = $"Nằm ngoài khoảng ước lượng cuối đợt [{entity.CourseEndScoreMin}–{entity.CourseEndScoreMax}] (±1,96 SEM).";
        }

        return new RealExamOutcomeItemDto
        {
            ExamResultId = entity.ExamResultId,
            StudentId = entity.StudentId,
            RegistrationId = entity.RegistrationId,
            CourseId = entity.CourseId,
            CourseName = courseName != null ? FormatCourseDisplayName(courseName) : null,
            CampusId = entity.CampusId,
            ExamYear = entity.ExamYear,
            ExamPhase = entity.ExamPhase,
            ExamPhaseLabel = OutcomeAnalyticsCalculator.FormatExamPhaseLabel(entity.ExamPhase),
            ExamDate = entity.ExamDate.ToString("yyyy-MM-dd"),
            TargetScore = entity.TargetScore,
            BaselineScore = entity.BaselineScore,
            CourseEndScore = entity.CourseEndScore,
            CourseEndScoreMin = entity.CourseEndScoreMin,
            CourseEndScoreMax = entity.CourseEndScoreMax,
            OfficialScore = entity.OfficialScore,
            ScoreGain = entity.ScoreGain,
            IsGoalMet = entity.IsGoalMet,
            IsEligibleForForecastEval = entity.IsEligibleForForecastEval,
            IsWithinForecastRange = entity.IsWithinForecastRange,
            IsSelfReported = entity.IsSelfReported,
            HasProofAttachment = hasProof,
            IsVerified = entity.IsVerified,
            DataSourceLabel = sourceLabel,
            ProofImageUrl = entity.ProofImageUrl,
            CourseRating = entity.CourseRating,
            CourseFeedback = entity.CourseFeedback,
            ForecastEvalNote = forecastNote,
            RecordedAt = entity.RecordedAt,
            UpdatedAt = entity.UpdatedAt
        };
    }

    private static string ResolveCampusDisplayName(Guid campusId)
    {
        string raw = campusId.ToString().ToLowerInvariant();
        if (raw.EndsWith("0001") || raw.EndsWith("afa6")) return "Cơ sở 1 - Khu đô thị ĐHQG-HCM, TP. Thủ Đức";
        if (raw.EndsWith("0002") || raw.EndsWith("afa7")) return "Cơ sở 2 - Quận 10, TP.HCM";
        return $"Cơ sở đào tạo ({raw[..8]})";
    }

    private static string FormatCourseDisplayName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return "Khóa ôn luyện ĐGNL tiêu chuẩn";

        string trimmed = rawName.Trim();
        if (trimmed.StartsWith("Học phí ", StringComparison.OrdinalIgnoreCase))
        {
            return "Khóa " + trimmed[8..].TrimStart();
        }
        return trimmed;
    }

    private static string? CleanOptionalText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Trim();
    }
}
