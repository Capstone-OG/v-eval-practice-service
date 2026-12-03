using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.MockExams.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.MockExams;

/// <summary>
/// Shared helper kiểm tra phạm vi phân quyền của Giáo viên/Học sinh đối với bài thi thử và map danh sách submission kèm tên thí sinh.
/// </summary>
internal static class MockExamAccessGuard
{
    public static async Task<Error?> AuthorizeSubmissionAccessAsync(
        ExamSubmission submission,
        Guid? requestingUserId,
        bool isStudentOnly,
        bool isTeacherOnly,
        IMockExamRepository mockExamRepository,
        CancellationToken ct)
    {
        if (!requestingUserId.HasValue || requestingUserId.Value == Guid.Empty)
        {
            return null;
        }

        if (isStudentOnly && submission.StudentId != requestingUserId.Value)
        {
            return Error.Forbidden(
                "MockExam.Forbidden",
                "Bạn chỉ có quyền xem bài thi và dữ liệu giám sát của chính mình.");
        }

        if (isTeacherOnly)
        {
            var canAccess = await mockExamRepository.CanTeacherAccessStudentAsync(
                requestingUserId.Value,
                submission.StudentId,
                submission.EnrolledClassId,
                ct);

            if (!canAccess)
            {
                return Error.Forbidden(
                    "MockExam.Forbidden",
                    "Bạn chỉ có quyền xem bài thi và ảnh giám sát của học sinh thuộc lớp mình phụ trách.");
            }
        }

        return null;
    }

    public static async Task<Error?> EnsureClassAccessAsync(
        Guid? classId,
        Guid? requestingTeacherId,
        bool isTeacherOnly,
        IMockExamRepository mockExamRepository,
        CancellationToken ct)
    {
        if (!isTeacherOnly || !requestingTeacherId.HasValue || requestingTeacherId.Value == Guid.Empty || !classId.HasValue)
        {
            return null;
        }

        var managesClass = await mockExamRepository.IsClassManagedByTeacherAsync(
            classId.Value,
            requestingTeacherId.Value,
            ct);

        return managesClass
            ? null
            : Error.Forbidden(
                "MockExam.ClassForbidden",
                "Bạn chỉ có quyền truy xuất bài thi và ảnh giám sát của lớp học được phân công phụ trách.");
    }

    public static async Task<IReadOnlyList<FlaggedMockExamDto>> MapSubmissionsToDtosAsync(
        IReadOnlyList<ExamSubmission> submissions,
        IIdentityGrpcClient identityGrpcClient,
        ILogger logger,
        CancellationToken ct)
    {
        var studentIds = submissions
            .Select(s => s.StudentId)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        var studentNames = new Dictionary<Guid, string>();
        if (studentIds.Count > 0)
        {
            try
            {
                studentNames = await identityGrpcClient.GetStudentNamesAsync(studentIds, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Không thể tra cứu họ tên thí sinh từ Identity gRPC cho {Count} bài thi.", studentIds.Count);
            }
        }

        return submissions.Select(s =>
        {
            var resolvedName = studentNames.TryGetValue(s.StudentId, out var name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : string.Empty;
            DateTime? submittedAt = string.Equals(s.Status, "IN_PROGRESS", StringComparison.OrdinalIgnoreCase)
                ? null
                : s.CompletedAt;

            return new FlaggedMockExamDto(
                s.SubmissionId,
                s.ExamId,
                s.StudentId,
                s.EnrolledClassId,
                s.TotalScore,
                s.TotalCorrect,
                s.TotalQuestions,
                s.TabDepartureCount,
                s.IntegrityStatus,
                s.MentorVerdict,
                s.MentorNotes,
                s.StartedAt,
                s.CompletedAt,
                s.ProctoringSnapshots?.Count ?? 0,
                s.Status,
                resolvedName,
                submittedAt
            );
        }).ToList();
    }

    public static List<MockExamSnapshotDto> MapSnapshots(IEnumerable<ProctoringSnapshot>? snapshots)
    {
        return (snapshots ?? Enumerable.Empty<ProctoringSnapshot>())
            .OrderBy(p => p.CapturedAt)
            .Select(p => new MockExamSnapshotDto(
                p.Id,
                p.SnapshotUrl,
                p.CapturedAt,
                p.FaceDetected))
            .ToList();
    }

    public static async Task<string> ResolveStudentNameAsync(
        Guid studentId,
        IIdentityGrpcClient identityGrpcClient,
        ILogger logger,
        CancellationToken ct)
    {
        if (studentId == Guid.Empty) return string.Empty;

        try
        {
            var names = await identityGrpcClient.GetStudentNamesAsync(new[] { studentId }, ct);
            if (names.TryGetValue(studentId, out var resolved) && !string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không thể tra cứu họ tên thí sinh {StudentId} từ Identity Service.", studentId);
        }

        return string.Empty;
    }
}
