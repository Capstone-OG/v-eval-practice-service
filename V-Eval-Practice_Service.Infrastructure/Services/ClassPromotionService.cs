using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Payments;
using V_Eval_Practice_Service.Domain.Entities;
using V_Eval_Practice_Service.Infrastructure.Persistence;

namespace V_Eval_Practice_Service.Infrastructure.Services;

/// <summary>
/// Đánh giá ngưỡng làm chủ > 80% sau các bài kiểm tra định kỳ / thích ứng và quản lý phê duyệt chuyển lên nhóm/lớp Nâng cao.
/// </summary>
public class ClassPromotionService : IClassPromotionService
{
    private readonly PracticeDbContext _context;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<ClassPromotionService> _logger;

    public ClassPromotionService(
        PracticeDbContext context,
        ILearningProfileRepository learningProfileRepository,
        IClassEnrollmentRepository classEnrollmentRepository,
        IContentGrpcClient contentGrpcClient,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<ClassPromotionService> logger)
    {
        _context = context;
        _learningProfileRepository = learningProfileRepository;
        _classEnrollmentRepository = classEnrollmentRepository;
        _contentGrpcClient = contentGrpcClient;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<ClassPromotionRecommendationDto?> EvaluateAndCreatePromotionAsync(
        Guid studentId,
        Guid? sourceSubmissionId,
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        var activeEnrollment = await _context.ClassEnrollments
            .Include(e => e.Class)
            .Where(e => e.StudentId == studentId && (e.Status == "ENROLLED" || e.Status == "ACTIVE"))
            .OrderByDescending(e => e.EnrolledAt)
            .FirstOrDefaultAsync(ct);

        var currentClass = activeEnrollment?.Class;
        if (currentClass == null) return null;

        // Nếu học sinh đã ở lớp Nâng cao rồi thì không đề xuất thêm
        if (IsAdvancedClass(currentClass))
        {
            return null;
        }

        // Tránh tạo trùng đề xuất đang chờ duyệt cho cùng lớp
        bool hasPending = await _context.ClassPromotionRecommendations
            .AsNoTracking()
            .AnyAsync(r => r.StudentId == studentId && r.CurrentClassId == currentClass.ClassId && r.Status == "PENDING", ct);
        if (hasPending) return null;

        var profiles = await _learningProfileRepository.GetByStudentIdAsync(studentId, ct);
        if (profiles.Count == 0) return null;

        double evaluatedMastery;
        if (!string.IsNullOrWhiteSpace(currentClass.DomainCode))
        {
            Dictionary<Guid, string> skillDomains;
            try
            {
                var tree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
                skillDomains = tree.ToDictionary(s => s.SkillId, s => s.DomainCode);
            }
            catch
            {
                skillDomains = new Dictionary<Guid, string>();
            }

            var domainProfiles = profiles
                .Where(p => skillDomains.TryGetValue(p.SkillId, out var code) && string.Equals(code, currentClass.DomainCode, StringComparison.OrdinalIgnoreCase))
                .ToList();

            evaluatedMastery = domainProfiles.Count > 0
                ? domainProfiles.Average(p => p.MasteryScore)
                : profiles.Average(p => p.MasteryScore);
        }
        else
        {
            evaluatedMastery = profiles.Average(p => p.MasteryScore);
        }

        evaluatedMastery = Math.Round(evaluatedMastery, 4);

        // Nếu vừa nộp bài định kỳ có accuracy cao > 80% trên submission cụ thể
        if (sourceSubmissionId.HasValue && sourceSubmissionId.Value != Guid.Empty)
        {
            var sub = await _context.ExamSubmissions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.SubmissionId == sourceSubmissionId.Value, ct);
            if (sub != null && sub.TotalQuestions > 0)
            {
                double subAcc = Math.Round((double)sub.TotalCorrect / sub.TotalQuestions, 4);
                evaluatedMastery = Math.Max(evaluatedMastery, subAcc);
            }
        }

        // Quy tắc nghiệp vụ: Đạt mức làm chủ TRÊN 80% mới sinh đề xuất nâng lên nhóm Nâng cao
        if (evaluatedMastery <= TuitionQuoteCalculator.PromotionAdvancedThreshold)
        {
            return null;
        }

        var advancedCandidates = await _context.Classes
            .Where(cl => cl.CampusId == currentClass.CampusId
                         && cl.Status == "ACTIVE"
                         && cl.ClassId != currentClass.ClassId)
            .Include(cl => cl.Enrollments)
            .ToListAsync(ct);

        var targetClass = advancedCandidates
            .Where(cl => IsAdvancedClass(cl) && cl.Enrollments.Count(e => e.Status == "ENROLLED" || e.Status == "ACTIVE") < (cl.MaxCapacity > 0 ? cl.MaxCapacity : 20))
            .OrderByDescending(cl => string.Equals(cl.DomainCode, currentClass.DomainCode, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(cl => cl.CourseId == currentClass.CourseId)
            .FirstOrDefault();

        var rec = new ClassPromotionRecommendation
        {
            RecommendationId = Guid.NewGuid(),
            StudentId = studentId,
            CurrentClassId = currentClass.ClassId,
            TargetClassId = targetClass?.ClassId,
            DomainCode = currentClass.DomainCode,
            SourceSubmissionId = sourceSubmissionId,
            MasteryScore = evaluatedMastery,
            ThresholdScore = TuitionQuoteCalculator.PromotionAdvancedThreshold,
            Reason = $"Kết quả kiểm tra định kỳ đạt mức làm chủ {evaluatedMastery * 100:0.#}% (vượt ngưỡng 80%). Hệ thống đề xuất chuyển học sinh từ lớp '{currentClass.Name}' lên nhóm/lớp Nâng cao.",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        };

        await _context.ClassPromotionRecommendations.AddAsync(rec, ct);
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation("Đã tạo đề xuất chuyển lên nhóm Nâng cao {RecId} cho học sinh {StudentId} (Mastery={Mastery:P1})",
            rec.RecommendationId, studentId, evaluatedMastery);

        return MapToDto(rec, null, currentClass.Name, targetClass?.Name);
    }

    public async Task<Result<IReadOnlyList<ClassPromotionRecommendationDto>>> GetRecommendationsAsync(
        Guid? campusId = null,
        Guid? teacherId = null,
        Guid? studentId = null,
        string? status = "PENDING",
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        var query = _context.ClassPromotionRecommendations
            .AsNoTracking()
            .Include(r => r.CurrentClass)
            .Include(r => r.TargetClass)
            .AsQueryable();

        if (campusId.HasValue && campusId.Value != Guid.Empty)
        {
            query = query.Where(r => r.CurrentClass != null && r.CurrentClass.CampusId == campusId.Value);
        }

        if (teacherId.HasValue && teacherId.Value != Guid.Empty)
        {
            query = query.Where(r => r.CurrentClass != null && r.CurrentClass.TeacherId == teacherId.Value);
        }

        if (studentId.HasValue && studentId.Value != Guid.Empty)
        {
            query = query.Where(r => r.StudentId == studentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var upper = status.Trim().ToUpperInvariant();
            query = query.Where(r => r.Status == upper);
        }

        var items = await query.OrderByDescending(r => r.CreatedAt).ToListAsync(ct);

        Dictionary<Guid, string> studentNames;
        try
        {
            var ids = items.Select(i => i.StudentId).Distinct().ToList();
            studentNames = ids.Count > 0
                ? await _identityGrpcClient.GetStudentNamesAsync(ids, ct)
                : new Dictionary<Guid, string>();
        }
        catch
        {
            studentNames = new Dictionary<Guid, string>();
        }

        var dtos = items.Select(r => MapToDto(
            r,
            studentNames.GetValueOrDefault(r.StudentId),
            r.CurrentClass?.Name ?? string.Empty,
            r.TargetClass?.Name)).ToList();

        return Result.Success<IReadOnlyList<ClassPromotionRecommendationDto>>(dtos);
    }

    public async Task<Result<ClassPromotionRecommendationDto>> ReviewRecommendationAsync(
        Guid recommendationId,
        Guid reviewerId,
        ReviewPromotionRequestDto request,
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        var rec = await _context.ClassPromotionRecommendations
            .Include(r => r.CurrentClass)
            .Include(r => r.TargetClass)
            .FirstOrDefaultAsync(r => r.RecommendationId == recommendationId, ct);

        if (rec == null)
        {
            return Result.Failure<ClassPromotionRecommendationDto>(
                Error.NotFound("Promotion.NotFound", $"Không tìm thấy đề xuất chuyển lớp {recommendationId}."));
        }

        if (rec.Status != "PENDING")
        {
            return Result.Failure<ClassPromotionRecommendationDto>(
                Error.Conflict("Promotion.AlreadyReviewed", $"Đề xuất này đã được xử lý với trạng thái {rec.Status}."));
        }

        string decision = (request.Decision ?? string.Empty).Trim().ToUpperInvariant();
        if (decision != "APPROVED" && decision != "DISMISSED")
        {
            return Result.Failure<ClassPromotionRecommendationDto>(
                Error.Validation("Promotion.InvalidDecision", "Decision chỉ chấp nhận 'APPROVED' hoặc 'DISMISSED'."));
        }

        if (decision == "APPROVED")
        {
            Guid? destinationClassId = request.TargetClassId ?? rec.TargetClassId;
            if (!destinationClassId.HasValue || destinationClassId == Guid.Empty)
            {
                return Result.Failure<ClassPromotionRecommendationDto>(
                    Error.Validation("Promotion.TargetClassRequired", "Chưa có lớp Nâng cao đích khả dụng để điều chuyển. Vui lòng chọn targetClassId."));
            }

            var transferResult = await _classEnrollmentRepository.EnrollOrTransferStudentToClassAsync(
                destinationClassId.Value,
                rec.StudentId,
                ct);
            if (transferResult == null)
            {
                return Result.Failure<ClassPromotionRecommendationDto>(
                    Error.NotFound("Class.NotFound", $"Không tìm thấy lớp đích {destinationClassId} hoặc lớp không khả dụng."));
            }

            rec.TargetClassId = destinationClassId;
            rec.Status = "APPROVED";
        }
        else
        {
            rec.Status = "DISMISSED";
        }

        rec.ReviewedBy = reviewerId != Guid.Empty ? reviewerId : null;
        rec.ReviewedAt = DateTime.UtcNow;
        rec.ReviewNotes = string.IsNullOrWhiteSpace(request.ReviewNotes) ? null : request.ReviewNotes.Trim();

        await _context.SaveChangesAsync(ct);

        var targetName = rec.TargetClassId.HasValue
            ? (await _context.Classes.AsNoTracking().FirstOrDefaultAsync(c => c.ClassId == rec.TargetClassId.Value, ct))?.Name
            : null;

        return Result.Success(MapToDto(rec, null, rec.CurrentClass?.Name ?? string.Empty, targetName));
    }

    private static bool IsAdvancedClass(Class cl)
    {
        if (string.IsNullOrWhiteSpace(cl.Name)) return false;
        var upper = cl.Name.ToUpperInvariant();
        return upper.Contains("NÂNG CAO") || upper.Contains("ADVANCED");
    }

    private static ClassPromotionRecommendationDto MapToDto(
        ClassPromotionRecommendation rec,
        string? studentName,
        string currentClassName,
        string? targetClassName)
    {
        return new ClassPromotionRecommendationDto(
            rec.RecommendationId,
            rec.StudentId,
            string.IsNullOrWhiteSpace(studentName) ? $"Học viên {rec.StudentId.ToString()[..8]}" : studentName,
            rec.CurrentClassId,
            currentClassName,
            rec.TargetClassId,
            targetClassName,
            rec.DomainCode,
            rec.SourceSubmissionId,
            rec.MasteryScore,
            rec.ThresholdScore,
            rec.Reason,
            rec.Status,
            rec.ReviewedBy,
            rec.ReviewedAt,
            rec.ReviewNotes,
            rec.CreatedAt);
    }
}

