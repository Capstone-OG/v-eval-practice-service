using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Features.Payments;
using V_Eval_Practice_Service.Application.Features.Payments.DTOs;
using V_Eval_Practice_Service.Domain.Entities;
using V_Eval_Practice_Service.Infrastructure.Persistence;

namespace V_Eval_Practice_Service.Infrastructure.Services;

/// <summary>
/// Dịch vụ tính báo giá học phí cá nhân hóa, kiểm tra ngưỡng đóng cổng tuyển sinh 30%
/// và tự động xếp lớp theo khoảng cách Centroid K-Means dựa trên 4 miền năng lực.
/// </summary>
public class TuitionQuoteService : ITuitionQuoteService
{
    private readonly PracticeDbContext _context;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly IClassHeatmapRepository _heatmapRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILogger<TuitionQuoteService> _logger;

    public TuitionQuoteService(
        PracticeDbContext context,
        ILearningProfileRepository learningProfileRepository,
        IClassHeatmapRepository heatmapRepository,
        IContentGrpcClient contentGrpcClient,
        ILogger<TuitionQuoteService> logger)
    {
        _context = context;
        _learningProfileRepository = learningProfileRepository;
        _heatmapRepository = heatmapRepository;
        _contentGrpcClient = contentGrpcClient;
        _logger = logger;
    }

    public async Task<TuitionQuoteResponseDto?> CalculateQuoteAsync(
        Guid studentId,
        Guid courseId,
        CancellationToken ct = default)
    {

        var course = await _context.Courses.AsNoTracking()
            .FirstOrDefaultAsync(c => c.CourseId == courseId && c.IsActive, ct);
        if (course == null) return null;

        var campusCourses = await _context.Courses.AsNoTracking()
            .Where(c => c.CampusId == course.CampusId && c.IsActive)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);

        var (orderedSkills, domainVector) = await LoadStudentSkillSnapshotAsync(studentId, ct);
        var metricsMap = await LoadCourseMetricsAsync(campusCourses, ct);

        metricsMap.TryGetValue(course.CourseId, out var metrics);
        var candidateClass = await PreviewCandidateClassAsync(course.CourseId, studentId, domainVector, ct);

        var quote = TuitionQuoteCalculator.Calculate(
            studentId,
            course,
            metrics,
            orderedSkills,
            domainVector,
            candidateClass,
            suggestedCourse: null);

        if (!quote.IsEnrollmentClosed)
        {
            return quote;
        }

        // Tìm khóa học còn mở cổng (ưu tiên khóa mới tiến độ thấp nhất cùng cơ sở <= ngưỡng 30%) để gợi ý
        SuggestedCourseDto? suggested = null;
        var openCandidates = new List<(Course Course, decimal Pct, decimal MaxPct)>();
        foreach (var alt in campusCourses.Where(c => c.CourseId != course.CourseId))
        {
            metricsMap.TryGetValue(alt.CourseId, out var altMetrics);
            decimal altPct = TuitionQuoteCalculator.ComputeCourseProgressPercent(alt, altMetrics);
            decimal altMax = alt.MaxEnrollmentProgressPct > 0 ? alt.MaxEnrollmentProgressPct : TuitionQuoteCalculator.DefaultMaxEnrollmentProgressPct;
            if (altPct <= altMax)
            {
                openCandidates.Add((alt, altPct, altMax));
            }
        }
        var bestAlt = openCandidates.OrderBy(x => x.Pct).ThenBy(x => x.Course.Code).FirstOrDefault();
        if (bestAlt.Course != null)
        {
            var alt = bestAlt.Course;
            int altSessions = alt.TotalSessions > 0 ? alt.TotalSessions : 40;
            decimal altUnit = TuitionQuoteCalculator.ResolveUnitPrice(alt, altSessions);
            suggested = new SuggestedCourseDto(alt.CourseId, alt.Code, alt.Name, bestAlt.Pct, alt.TuitionFee, altSessions, altUnit);
        }

        return quote with { SuggestedCourse = suggested };
    }

    public async Task<IReadOnlyList<TuitionQuoteResponseDto>> CalculateQuotesForStudentAsync(
        Guid studentId,
        Guid? campusId = null,
        CancellationToken ct = default)
    {

        var query = _context.Courses.AsNoTracking().Where(c => c.IsActive);
        if (campusId.HasValue && campusId.Value != Guid.Empty)
        {
            query = query.Where(c => c.CampusId == campusId.Value);
        }

        var courses = await query.OrderBy(c => c.Code).ToListAsync(ct);
        if (courses.Count == 0) return Array.Empty<TuitionQuoteResponseDto>();

        var (orderedSkills, domainVector) = await LoadStudentSkillSnapshotAsync(studentId, ct);
        var metricsMap = await LoadCourseMetricsAsync(courses, ct);

        // Tính sẵn khóa gợi ý cho các khóa đã đóng cổng (> 30%)
        var progressByCourse = new Dictionary<Guid, decimal>();
        foreach (var c in courses)
        {
            metricsMap.TryGetValue(c.CourseId, out var m);
            progressByCourse[c.CourseId] = TuitionQuoteCalculator.ComputeCourseProgressPercent(c, m);
        }

        var results = new List<TuitionQuoteResponseDto>(courses.Count);
        foreach (var c in courses)
        {
            metricsMap.TryGetValue(c.CourseId, out var m);
            var candidate = await PreviewCandidateClassAsync(c.CourseId, studentId, domainVector, ct);

            decimal maxPct = c.MaxEnrollmentProgressPct > 0 ? c.MaxEnrollmentProgressPct : TuitionQuoteCalculator.DefaultMaxEnrollmentProgressPct;
            SuggestedCourseDto? suggested = null;
            if (progressByCourse[c.CourseId] > maxPct)
            {
                var alt = courses
                    .Where(other =>
                        other.CourseId != c.CourseId
                        && other.CampusId == c.CampusId
                        && progressByCourse[other.CourseId] <= (other.MaxEnrollmentProgressPct > 0 ? other.MaxEnrollmentProgressPct : TuitionQuoteCalculator.DefaultMaxEnrollmentProgressPct))
                    .OrderBy(other => progressByCourse[other.CourseId])
                    .ThenBy(other => other.Code)
                    .FirstOrDefault();
                if (alt != null)
                {
                    int altSessions = alt.TotalSessions > 0 ? alt.TotalSessions : 40;
                    decimal altUnit = TuitionQuoteCalculator.ResolveUnitPrice(alt, altSessions);
                    suggested = new SuggestedCourseDto(alt.CourseId, alt.Code, alt.Name, progressByCourse[alt.CourseId], alt.TuitionFee, altSessions, altUnit);
                }
            }

            results.Add(TuitionQuoteCalculator.Calculate(
                studentId,
                c,
                m,
                orderedSkills,
                domainVector,
                candidate,
                suggested));
        }

        return results;
    }

    public async Task<Class?> SelectBestClassByKMeansAsync(
        Guid studentId,
        Guid courseId,
        CancellationToken ct = default)
    {

        var course = await _context.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.CourseId == courseId, ct);
        decimal maxProgressPct = course?.MaxEnrollmentProgressPct > 0
            ? course.MaxEnrollmentProgressPct
            : TuitionQuoteCalculator.DefaultMaxEnrollmentProgressPct;
        int defaultSessions = course?.TotalSessions > 0 ? course.TotalSessions : 40;

        var candidateClasses = await _context.Classes
            .Where(cl => cl.CourseId == courseId && cl.Status == "ACTIVE")
            .Include(cl => cl.Enrollments)
            .ToListAsync(ct);

        if (candidateClasses.Count == 0) return null;

        var classIds = candidateClasses.Select(cl => cl.ClassId).ToList();
        var sessionStats = await _context.ClassSessions.AsNoTracking()
            .Where(s => classIds.Contains(s.ClassId) && s.Status != "CANCELLED")
            .GroupBy(s => s.ClassId)
            .Select(g => new
            {
                ClassId = g.Key,
                Completed = g.Count(x => x.Status == "COMPLETED"),
                Total = g.Count()
            })
            .ToDictionaryAsync(x => x.ClassId, ct);

        // Lọc các lớp còn chỗ (< MaxCapacity) và chưa vượt trần tiến độ 30%
        var eligible = new List<Class>();
        foreach (var cl in candidateClasses)
        {
            int cap = cl.MaxCapacity > 0 ? cl.MaxCapacity : 20;
            int enrolledCount = cl.Enrollments.Count(e => e.Status == "ENROLLED" || e.Status == "ACTIVE");
            if (enrolledCount >= cap) continue;

            decimal classProgress = 0m;
            if (sessionStats.TryGetValue(cl.ClassId, out var stat) && (stat.Total > 0 || defaultSessions > 0))
            {
                int denom = Math.Max(stat.Total, defaultSessions);
                classProgress = denom > 0 ? (decimal)stat.Completed / denom * 100m : 0m;
            }
            if (classProgress <= maxProgressPct)
            {
                eligible.Add(cl);
            }
        }

        if (eligible.Count == 0) return null;

        var (_, studentVec) = await LoadStudentSkillSnapshotAsync(studentId, ct);
        string weakestDomainCode = ResolveWeakestDomainCode(studentVec);
        string recommendedTier = ResolveTierForVector(studentVec, weakestDomainCode);

        // Tính Centroid 4 chiều của học viên đang học trong từng lớp ứng viên để tìm lớp cùng lỗ hổng gần nhất
        var peerIds = eligible.SelectMany(c => c.Enrollments.Select(e => e.StudentId)).Distinct().ToList();
        var peerVectors = await BuildStudentVectorsMapAsync(peerIds, ct);

        Class? bestClass = null;
        double bestScore = double.MaxValue;

        foreach (var cl in eligible)
        {
            double dist = 1.0;
            var enrolledStudents = cl.Enrollments.Select(e => e.StudentId).Where(id => peerVectors.ContainsKey(id)).ToList();
            if (enrolledStudents.Count > 0)
            {
                var centroid = new double[4];
                foreach (var sid in enrolledStudents)
                {
                    var v = peerVectors[sid];
                    for (int d = 0; d < 4; d++) centroid[d] += v[d];
                }
                for (int d = 0; d < 4; d++) centroid[d] /= enrolledStudents.Count;
                dist = TuitionQuoteCalculator.EuclideanDistance(studentVec, centroid);
            }

            // Thưởng điểm ưu tiên nếu lớp trùng đúng miền yếu nhất hoặc đúng phân tầng (Cơ bản/Tăng tốc/Nâng cao)
            if (string.Equals(cl.DomainCode, weakestDomainCode, StringComparison.OrdinalIgnoreCase))
            {
                dist -= 0.35;
            }
            if (!string.IsNullOrWhiteSpace(cl.Name) && MatchesTierInName(cl.Name, recommendedTier))
            {
                dist -= 0.25;
            }

            if (dist < bestScore)
            {
                bestScore = dist;
                bestClass = cl;
            }
        }

        return bestClass ?? eligible[0];
    }

    public async Task SyncStudentTargetScoreAsync(Guid studentId, int targetScore, CancellationToken ct = default)
    {
        if (targetScore < 400 || targetScore > 1200) return;

        var roadmaps = await _context.LearningRoadmaps
            .Where(r => r.StudentId == studentId && (r.Status == "ACTIVE" || r.Status == "DRAFT_PENDING_TEACHER"))
            .ToListAsync(ct);

        foreach (var rm in roadmaps)
        {
            rm.TargetScore = targetScore;
            rm.UpdatedAt = DateTime.UtcNow;
        }

        if (roadmaps.Count > 0)
        {
            await _context.SaveChangesAsync(ct);
        }
    }

    private async Task<(IReadOnlyList<CourseSkillAssessmentItem> Skills, double[] Vector)> LoadStudentSkillSnapshotAsync(
        Guid studentId,
        CancellationToken ct)
    {
        // Ưu tiên dữ liệu kỹ năng đo trực tiếp từ bài thi (Diagnostic / Mock / Quiz) trong ClassSkillHeatmaps
        // và đối chiếu lại độ chính xác trực tiếp cho các ô có nguồn "DIAGNOSTIC" để đồng bộ kết quả bài làm thực tế.
        var heatmapCells = await _heatmapRepository.GetHeatmapsByStudentIdAsync(studentId, ct);
        var directBySkill = heatmapCells
            .GroupBy(c => c.SkillId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

        var directDiagBySkill = await LoadLatestDirectDiagnosticMasteryAsync(studentId, ct);

        var masteryBySkill = new Dictionary<Guid, double>();
        if (directBySkill.Count > 0)
        {
            foreach (var kv in directBySkill)
            {
                double? diagScore = directDiagBySkill.TryGetValue(kv.Key, out var dScore) ? dScore : null;
                masteryBySkill[kv.Key] = TuitionQuoteCalculator.ResolveEffectiveDiagnosticMastery(
                    kv.Value.PltValue,
                    kv.Value.LastAssessmentType,
                    diagScore);
            }
        }
        else if (directDiagBySkill.Count > 0)
        {
            foreach (var kv in directDiagBySkill)
            {
                masteryBySkill[kv.Key] = kv.Value;
            }
        }
        else
        {
            var profiles = await _learningProfileRepository.GetByStudentIdAsync(studentId, ct);
            foreach (var p in profiles)
            {
                masteryBySkill[p.SkillId] = p.MasteryScore;
            }
        }

        IReadOnlyList<SkillTreeNodeDto> skillsTree;
        try
        {
            skillsTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể gọi gRPC GetSkillsTree khi tính Quote học phí cho học sinh {StudentId}", studentId);
            skillsTree = Array.Empty<SkillTreeNodeDto>();
        }

        // Lọc node lá PATTERN (nếu cây có phân tầng) và sắp xếp chuẩn theo chương trình thay vì UUID ngẫu nhiên
        var curriculumNodes = skillsTree.Any(s => string.Equals(s.Level, "PATTERN", StringComparison.OrdinalIgnoreCase))
            ? skillsTree.Where(s => string.Equals(s.Level, "PATTERN", StringComparison.OrdinalIgnoreCase))
            : skillsTree;

        var orderedNodes = curriculumNodes
            .OrderBy(s => s.DomainCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.ChapterName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.LessonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var orderedSkills = new List<CourseSkillAssessmentItem>();
        var seenSkillIds = new HashSet<Guid>();

        foreach (var node in orderedNodes)
        {
            if (masteryBySkill.TryGetValue(node.SkillId, out var mastery))
            {
                seenSkillIds.Add(node.SkillId);
                orderedSkills.Add(new CourseSkillAssessmentItem(
                    node.SkillId,
                    node.Name,
                    node.DomainCode,
                    mastery));
            }
        }

        // Bảo toàn các kỹ năng đã đo nếu SkillId chưa có mặt trong cây PATTERN hiện hành
        if (directBySkill.Count > 0 || directDiagBySkill.Count > 0)
        {
            foreach (var kv in masteryBySkill.Where(kv => !seenSkillIds.Contains(kv.Key)).OrderBy(kv => kv.Key))
            {
                directBySkill.TryGetValue(kv.Key, out var cell);
                orderedSkills.Add(new CourseSkillAssessmentItem(
                    kv.Key,
                    cell != null && !string.IsNullOrWhiteSpace(cell.SkillName) ? cell.SkillName : "Kỹ năng chuyên đề",
                    cell != null && !string.IsNullOrWhiteSpace(cell.DomainCode) ? cell.DomainCode : StudentKMeansClusterer.CodeMath,
                    kv.Value));
            }
        }
        else if (orderedSkills.Count == 0 && masteryBySkill.Count > 0)
        {
            orderedSkills = masteryBySkill
                .OrderBy(kv => kv.Key)
                .Select(kv => new CourseSkillAssessmentItem(kv.Key, "Kỹ năng chuyên đề", StudentKMeansClusterer.CodeMath, kv.Value))
                .ToList();
        }

        var vector = ComputeVectorFromSkills(orderedSkills);
        return (orderedSkills, vector);
    }

    private async Task<Dictionary<Guid, double>> LoadLatestDirectDiagnosticMasteryAsync(
        Guid studentId,
        CancellationToken ct)
    {
        var result = new Dictionary<Guid, double>();
        var latestDiag = await _context.ExamSubmissions.AsNoTracking()
            .Include(s => s.Answers)
            .Where(s => s.StudentId == studentId && s.ExamType == "DIAGNOSTIC" && s.Status == "COMPLETED")
            .OrderByDescending(s => s.CompletedAt)
            .FirstOrDefaultAsync(ct);

        if (latestDiag == null || latestDiag.Answers.Count == 0)
        {
            return result;
        }

        IReadOnlyDictionary<Guid, ExamQuestionKeyDto> answerKeys;
        try
        {
            answerKeys = await _contentGrpcClient.GetExamAnswerKeysAsync(latestDiag.ExamId, ct);
        }
        catch
        {
            return result;
        }

        if (answerKeys.Count == 0)
        {
            return result;
        }

        var orderedKeys = answerKeys.Values.OrderBy(k => k.QuestionOrder).ToList();
        var stats = new Dictionary<Guid, (int Total, int Correct)>();
        int idx = 0;

        foreach (var ans in latestDiag.Answers)
        {
            if (!answerKeys.TryGetValue(ans.QuestionId, out var key))
            {
                key = idx < orderedKeys.Count ? orderedKeys[idx] : null;
            }
            idx++;
            if (key == null || string.IsNullOrWhiteSpace(key.SkillId)) continue;

            var skGuid = ToSkillGuid(key.SkillId);
            stats.TryGetValue(skGuid, out var cur);
            stats[skGuid] = (cur.Total + 1, cur.Correct + (ans.IsCorrect ? 1 : 0));
        }

        foreach (var kv in stats)
        {
            if (kv.Value.Total <= 0) continue;
            double acc = kv.Value.Correct / (double)kv.Value.Total;
            result[kv.Key] = Math.Round(Math.Clamp(acc, 0.05, 0.98), 4);
        }

        return result;
    }

    private static Guid ToSkillGuid(string rawSkillId)
    {
        if (Guid.TryParse(rawSkillId.Trim(), out var parsed)) return parsed;
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes($"skill:{rawSkillId.Trim()}"));
        return new Guid(bytes);
    }

    private sealed record ClassSessionStat(Guid ClassId, int Completed, int Total);

    private async Task<Dictionary<Guid, CourseProgressMetrics>> LoadCourseMetricsAsync(
        IReadOnlyList<Course> courses,
        CancellationToken ct)
    {
        var courseIds = courses.Select(c => c.CourseId).ToList();
        var campusIds = courses.Select(c => c.CampusId).Distinct().ToList();

        var classes = await _context.Classes.AsNoTracking()
            .Where(cl => cl.CourseId.HasValue && courseIds.Contains(cl.CourseId.Value) && cl.Status == "ACTIVE")
            .Select(cl => new { cl.ClassId, CourseId = cl.CourseId!.Value, cl.TermId, cl.StartDate, cl.EndDate })
            .ToListAsync(ct);

        var classIds = classes.Select(c => c.ClassId).ToList();
        var sessionsByClass = classIds.Count > 0
            ? await _context.ClassSessions.AsNoTracking()
                .Where(s => classIds.Contains(s.ClassId) && s.Status != "CANCELLED")
                .GroupBy(s => s.ClassId)
                .Select(g => new ClassSessionStat(
                    g.Key,
                    g.Count(s => s.Status == "COMPLETED"),
                    g.Count()))
                .ToDictionaryAsync(x => x.ClassId, ct)
            : new Dictionary<Guid, ClassSessionStat>();

        var activeTerms = await _context.AcademicTerms.AsNoTracking()
            .Where(t => campusIds.Contains(t.CampusId) && t.IsActive)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = new Dictionary<Guid, CourseProgressMetrics>(courses.Count);

        foreach (var course in courses)
        {
            var courseClasses = classes.Where(cl => cl.CourseId == course.CourseId).ToList();
            int completed = 0;
            int planned = 0;

            if (courseClasses.Count > 0)
            {
                // Dùng tiến độ thực tế cao nhất trong các lớp đang chạy của khóa để chống ghép ngang muộn
                foreach (var cl in courseClasses)
                {
                    if (sessionsByClass.TryGetValue(cl.ClassId, out var stat))
                    {
                        int p = Math.Max(stat.Total, course.TotalSessions > 0 ? course.TotalSessions : 40);
                        if (p > 0 && (planned == 0 || (double)stat.Completed / p > (double)completed / planned))
                        {
                            completed = stat.Completed;
                            planned = p;
                        }
                    }
                }
            }

            var linkedTerm = courseClasses
                .Select(cl => cl.TermId.HasValue ? activeTerms.FirstOrDefault(t => t.TermId == cl.TermId.Value) : null)
                .FirstOrDefault(t => t != null);

            if (linkedTerm == null)
            {
                var campusTerms = activeTerms.Where(t => t.CampusId == course.CampusId).ToList();
                string cCode = (course.Code ?? string.Empty).ToUpperInvariant();
                if (cCode.Contains("DOT2"))
                {
                    linkedTerm = campusTerms.FirstOrDefault(t => (t.Code ?? string.Empty).ToUpperInvariant().Contains("DOT2"));
                }
                else if (cCode.Contains("DOT1"))
                {
                    linkedTerm = campusTerms.FirstOrDefault(t => (t.Code ?? string.Empty).ToUpperInvariant().Contains("DOT1"));
                }
                linkedTerm ??= campusTerms.FirstOrDefault();
            }

            DateOnly? startDate = linkedTerm?.StartDate ?? courseClasses.FirstOrDefault(c => c.StartDate.HasValue)?.StartDate;
            DateOnly? endDate = linkedTerm?.EndDate ?? courseClasses.FirstOrDefault(c => c.EndDate.HasValue)?.EndDate;

            result[course.CourseId] = new CourseProgressMetrics(completed, planned, startDate, endDate, today);
        }

        return result;
    }

    private async Task<(Guid? ClassId, string? ClassName)?> PreviewCandidateClassAsync(
        Guid courseId,
        Guid studentId,
        double[] studentVec,
        CancellationToken ct)
    {
        var best = await SelectBestClassByKMeansInternalPreviewAsync(courseId, studentVec, ct);
        return best == null ? null : (best.ClassId, best.Name);
    }

    private async Task<Class?> SelectBestClassByKMeansInternalPreviewAsync(Guid courseId, double[] studentVec, CancellationToken ct)
    {
        var classes = await _context.Classes.AsNoTracking()
            .Where(cl => cl.CourseId == courseId && cl.Status == "ACTIVE")
            .Include(cl => cl.Enrollments)
            .ToListAsync(ct);

        if (classes.Count == 0) return null;
        string weakest = ResolveWeakestDomainCode(studentVec);
        string tier = ResolveTierForVector(studentVec, weakest);

        var open = classes.Where(c => c.Enrollments.Count(e => e.Status == "ENROLLED" || e.Status == "ACTIVE") < (c.MaxCapacity > 0 ? c.MaxCapacity : 20)).ToList();
        if (open.Count == 0) return null;

        return open.FirstOrDefault(c => string.Equals(c.DomainCode, weakest, StringComparison.OrdinalIgnoreCase) && MatchesTierInName(c.Name, tier))
            ?? open.FirstOrDefault(c => string.Equals(c.DomainCode, weakest, StringComparison.OrdinalIgnoreCase))
            ?? open[0];
    }

    private async Task<Dictionary<Guid, double[]>> BuildStudentVectorsMapAsync(IReadOnlyList<Guid> studentIds, CancellationToken ct)
    {
        var map = new Dictionary<Guid, double[]>();
        if (studentIds.Count == 0) return map;

        var profiles = await _learningProfileRepository.GetByStudentIdsAsync(studentIds, ct);
        IReadOnlyList<SkillTreeNodeDto> tree;
        try { tree = await _contentGrpcClient.GetSkillsTreeAsync(ct); }
        catch { tree = Array.Empty<SkillTreeNodeDto>(); }

        var skillDomainMap = tree.ToDictionary(s => s.SkillId, s => s.DomainCode);
        foreach (var grp in profiles.GroupBy(p => p.StudentId))
        {
            var items = grp.Select(p => new CourseSkillAssessmentItem(
                p.SkillId,
                string.Empty,
                skillDomainMap.GetValueOrDefault(p.SkillId, StudentKMeansClusterer.CodeMath),
                p.MasteryScore)).ToList();
            map[grp.Key] = ComputeVectorFromSkills(items);
        }
        return map;
    }

    private static double[] ComputeVectorFromSkills(IReadOnlyList<CourseSkillAssessmentItem> skills)
    {
        double Avg(string code)
        {
            var list = skills.Where(s => s.MasteryScore.HasValue && string.Equals(s.DomainCode, code, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.MasteryScore!.Value)
                .ToList();
            return list.Count > 0 ? Math.Round(list.Average(), 4) : 0.50;
        }

        return new[]
        {
            Avg(StudentKMeansClusterer.CodeLang),
            Avg(StudentKMeansClusterer.CodeMath),
            Avg(StudentKMeansClusterer.CodeNatSci),
            Avg(StudentKMeansClusterer.CodeSocSci)
        };
    }

    private static string ResolveWeakestDomainCode(double[] vec)
    {
        var codes = new[]
        {
            StudentKMeansClusterer.CodeLang,
            StudentKMeansClusterer.CodeMath,
            StudentKMeansClusterer.CodeNatSci,
            StudentKMeansClusterer.CodeSocSci
        };
        int minIdx = 0;
        for (int i = 1; i < Math.Min(vec.Length, 4); i++)
        {
            if (vec[i] < vec[minIdx]) minIdx = i;
        }
        return codes[minIdx];
    }

    private static string ResolveTierForVector(double[] vec, string weakestDomainCode)
    {
        int idx = weakestDomainCode switch
        {
            StudentKMeansClusterer.CodeLang => 0,
            StudentKMeansClusterer.CodeMath => 1,
            StudentKMeansClusterer.CodeNatSci => 2,
            StudentKMeansClusterer.CodeSocSci => 3,
            _ => 1
        };
        double score = idx < vec.Length ? vec[idx] : 0.50;
        return score < 0.50 ? "FOUNDATION" : (score < TuitionQuoteCalculator.PromotionAdvancedThreshold ? "ACCELERATED" : "ADVANCED");
    }

    private static bool MatchesTierInName(string className, string tier)
    {
        var upper = className.ToUpperInvariant();
        return tier switch
        {
            "FOUNDATION" => upper.Contains("CƠ BẢN") || upper.Contains("FOUNDATION"),
            "ACCELERATED" => upper.Contains("TĂNG TỐC") || upper.Contains("ACCELERATED"),
            "ADVANCED" => upper.Contains("NÂNG CAO") || upper.Contains("ADVANCED"),
            _ => false
        };
    }
}
