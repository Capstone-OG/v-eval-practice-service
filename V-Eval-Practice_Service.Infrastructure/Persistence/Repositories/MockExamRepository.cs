using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Infrastructure.Persistence.Repositories;

public class MockExamRepository : IMockExamRepository
{
    private readonly PracticeDbContext _context;

    public MockExamRepository(PracticeDbContext context)
    {
        _context = context;
    }

    public async Task<ExamSubmission?> GetByIdAsync(Guid submissionId, CancellationToken ct = default)
    {
        return await _context.ExamSubmissions
            .FirstOrDefaultAsync(s => s.SubmissionId == submissionId, ct);
    }

    public async Task<ExamSubmission?> GetByIdWithDetailsAsync(Guid submissionId, CancellationToken ct = default)
    {
        return await _context.ExamSubmissions
            .Include(s => s.Answers)
            .Include(s => s.ProctoringSnapshots)
            .FirstOrDefaultAsync(s => s.SubmissionId == submissionId, ct);
    }

    public async Task<ExamSubmission?> GetActiveSubmissionAsync(Guid studentId, Guid examId, CancellationToken ct = default)
    {
        return await _context.ExamSubmissions
            .Where(s => s.StudentId == studentId && s.ExamId == examId && s.ExamType == "MOCK_EXAM" && s.Status == "IN_PROGRESS")
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task AddAsync(ExamSubmission submission, CancellationToken ct = default)
    {
        await _context.ExamSubmissions.AddAsync(submission, ct);
    }

    public Task UpdateAsync(ExamSubmission submission, CancellationToken ct = default)
    {
        _context.Entry(submission).State = EntityState.Modified;
        return Task.CompletedTask;
    }

    public async Task AddSnapshotAsync(ProctoringSnapshot snapshot, CancellationToken ct = default)
    {
        await _context.ProctoringSnapshots.AddAsync(snapshot, ct);
    }

    public async Task AddAnswersAsync(IEnumerable<SubmissionAnswer> answers, CancellationToken ct = default)
    {
        await _context.SubmissionAnswers.AddRangeAsync(answers, ct);
    }

    public async Task<IReadOnlyList<ProctoringSnapshot>> GetSnapshotsBySubmissionIdAsync(Guid submissionId, CancellationToken ct = default)
    {
        return await _context.ProctoringSnapshots
            .Where(p => p.SubmissionId == submissionId)
            .OrderBy(p => p.CapturedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ExamSubmission>> GetFlaggedSubmissionsAsync(
        Guid? classId = null,
        Guid? requestingTeacherId = null,
        bool isTeacherOnly = false,
        CancellationToken ct = default)
    {
        return await QueryMockSubmissionsAsync(classId, requestingTeacherId, isTeacherOnly, flaggedOnly: true, ct);
    }

    public async Task<IReadOnlyList<ExamSubmission>> GetTeacherClassSubmissionsAsync(
        Guid? classId = null,
        Guid? requestingTeacherId = null,
        bool isTeacherOnly = false,
        bool flaggedOnly = false,
        CancellationToken ct = default)
    {
        return await QueryMockSubmissionsAsync(classId, requestingTeacherId, isTeacherOnly, flaggedOnly, ct);
    }

    public async Task<bool> IsClassManagedByTeacherAsync(Guid classId, Guid teacherId, CancellationToken ct = default)
    {
        if (classId == Guid.Empty || teacherId == Guid.Empty) return false;

        var directlyManaged = await _context.Classes
            .AsNoTracking()
            .AnyAsync(c => c.ClassId == classId && c.TeacherId == teacherId, ct);
        if (directlyManaged) return true;

        return await _context.ClassSessions
            .AsNoTracking()
            .AnyAsync(s => s.ClassId == classId && s.TeacherId == teacherId, ct);
    }

    public async Task<bool> CanTeacherAccessStudentAsync(
        Guid teacherId,
        Guid studentId,
        Guid? submissionEnrolledClassId = null,
        CancellationToken ct = default)
    {
        if (teacherId == Guid.Empty || studentId == Guid.Empty) return false;

        var teacherClassIds = await GetTeacherAccessibleClassIdsAsync(teacherId, ct);
        if (teacherClassIds.Count == 0) return false;

        if (submissionEnrolledClassId.HasValue && teacherClassIds.Contains(submissionEnrolledClassId.Value))
        {
            return true;
        }

        // Fallback cho các bài thi cũ chưa gắn EnrolledClassId: khớp theo danh sách học sinh đang ghi danh lớp của GV
        return await _context.ClassEnrollments
            .AsNoTracking()
            .AnyAsync(e => e.StudentId == studentId
                           && e.Status == "ENROLLED"
                           && teacherClassIds.Contains(e.ClassId), ct);
    }

    private async Task<List<Guid>> GetTeacherAccessibleClassIdsAsync(Guid teacherId, CancellationToken ct)
    {
        var ownedClassIds = await _context.Classes
            .AsNoTracking()
            .Where(c => c.TeacherId == teacherId)
            .Select(c => c.ClassId)
            .ToListAsync(ct);

        var sessionClassIds = await _context.ClassSessions
            .AsNoTracking()
            .Where(s => s.TeacherId == teacherId)
            .Select(s => s.ClassId)
            .Distinct()
            .ToListAsync(ct);

        return ownedClassIds.Concat(sessionClassIds).Distinct().ToList();
    }

    private async Task<IReadOnlyList<ExamSubmission>> QueryMockSubmissionsAsync(
        Guid? classId,
        Guid? requestingTeacherId,
        bool isTeacherOnly,
        bool flaggedOnly,
        CancellationToken ct)
    {
        List<Guid>? targetClassIds = null;

        if (isTeacherOnly && requestingTeacherId.HasValue && requestingTeacherId.Value != Guid.Empty)
        {
            var teacherClassIds = await GetTeacherAccessibleClassIdsAsync(requestingTeacherId.Value, ct);
            if (teacherClassIds.Count == 0)
            {
                return Array.Empty<ExamSubmission>();
            }

            if (classId.HasValue)
            {
                if (!teacherClassIds.Contains(classId.Value))
                {
                    return Array.Empty<ExamSubmission>();
                }
                targetClassIds = new List<Guid> { classId.Value };
            }
            else
            {
                targetClassIds = teacherClassIds;
            }
        }
        else if (classId.HasValue)
        {
            targetClassIds = new List<Guid> { classId.Value };
        }

        var query = _context.ExamSubmissions
            .AsNoTracking()
            .Include(s => s.ProctoringSnapshots)
            .Where(s => s.ExamType == "MOCK_EXAM");

        if (targetClassIds != null)
        {
            var enrolledStudentIds = await _context.ClassEnrollments
                .AsNoTracking()
                .Where(e => targetClassIds.Contains(e.ClassId) && e.Status == "ENROLLED")
                .Select(e => e.StudentId)
                .Distinct()
                .ToListAsync(ct);

            query = query.Where(s =>
                (s.EnrolledClassId.HasValue && targetClassIds.Contains(s.EnrolledClassId.Value)) ||
                (!s.EnrolledClassId.HasValue && enrolledStudentIds.Contains(s.StudentId)));
        }

        if (flaggedOnly)
        {
            query = query.Where(s =>
                s.IntegrityStatus == "FLAGGED_FOR_REVIEW" ||
                s.TabDepartureCount >= 3 ||
                s.Status == "UNDER_REVIEW" ||
                s.ProctoringSnapshots.Any(p => !p.FaceDetected));
        }

        return await query
            .OrderByDescending(s => s.CompletedAt)
            .ThenByDescending(s => s.StartedAt)
            .ToListAsync(ct);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        return await _context.SaveChangesAsync(ct);
    }
}
