using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;

namespace V_Eval_Practice_Service.Application.Features.AiTutor;

/// <summary>
/// Dịch vụ tầng Application điều phối enrichment dữ liệu tương tác Gia sư AI và quy trình 3 cấp (Học sinh -> Giáo viên -> Quản lý).
/// </summary>
public static class AiTutorWorkflowService
{
    public static async Task<IReadOnlyList<TutorInteractionItemDto>> GetEnrichedInteractionsAsync(
        IAiTutorClient aiTutorClient,
        IIdentityGrpcClient? identityGrpcClient,
        IClassEnrollmentRepository? classEnrollmentRepository,
        bool reportedOnly,
        int limit,
        int offset,
        bool isTeacherOnly,
        Guid callerUserId,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        var rawItems = await aiTutorClient.GetInteractionsAsync(reportedOnly, limit, offset, cancellationToken);
        if (rawItems.Count == 0)
        {
            return rawItems;
        }

        var studentIds = rawItems
            .Select(i => Guid.TryParse(i.StudentId, out var sid) ? sid : Guid.Empty)
            .Where(sid => sid != Guid.Empty)
            .Distinct()
            .ToList();

        var studentNames = new Dictionary<Guid, string>();
        IReadOnlyList<(Guid StudentId, Guid ClassId, string ClassName, Guid? CampusId, Guid? TeacherId)> classContexts =
            Array.Empty<(Guid, Guid, string, Guid?, Guid?)>();

        if (studentIds.Count > 0)
        {
            if (identityGrpcClient != null)
            {
                try
                {
                    studentNames = await identityGrpcClient.GetStudentNamesAsync(studentIds, cancellationToken);
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Không thể lấy tên học sinh từ Identity gRPC khi nạp interactions.");
                }
            }

            if (classEnrollmentRepository != null)
            {
                try
                {
                    classContexts = await classEnrollmentRepository.GetStudentClassContextsAsync(studentIds, cancellationToken);
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Không thể lấy thông tin lớp học từ DB khi nạp interactions.");
                }
            }
        }

        var classByStudent = classContexts
            .GroupBy(c => c.StudentId)
            .ToDictionary(
                g => g.Key,
                g => (isTeacherOnly && callerUserId != Guid.Empty
                        ? g.FirstOrDefault(x => x.TeacherId == callerUserId)
                        : default) is { ClassId: var matchedId } && matchedId != Guid.Empty
                    ? g.First(x => x.TeacherId == callerUserId)
                    : g.First()
            );

        return rawItems.Select(item =>
        {
            Guid.TryParse(item.StudentId, out var sid);
            var resolvedName = sid != Guid.Empty && studentNames.TryGetValue(sid, out var n) && !string.IsNullOrWhiteSpace(n)
                ? n
                : item.StudentName;

            var resolvedClassId = item.ClassId;
            var resolvedClassName = item.ClassName;
            var resolvedCampusId = item.CampusId;

            if (sid != Guid.Empty && classByStudent.TryGetValue(sid, out var ctx))
            {
                resolvedClassId = ctx.ClassId.ToString();
                resolvedClassName = ctx.ClassName;
                resolvedCampusId = ctx.CampusId?.ToString();
            }

            return item with
            {
                StudentName = resolvedName,
                ClassId = resolvedClassId,
                ClassName = resolvedClassName,
                CampusId = resolvedCampusId
            };
        }).ToList();
    }

    public static Task<InteractionWorkflowResponseDto?> SubmitTeacherHandlingAsync(
        IAiTutorClient aiTutorClient,
        Guid interactionId,
        Guid? teacherId,
        string? teacherName,
        string? actionType,
        string? teacherNotes,
        string? goldenSolution,
        List<string>? socraticSteps,
        string? correctOption,
        string? trapCode,
        string? trapName,
        string? trapOption,
        string? trapExplanation,
        string? trapSocraticHint,
        bool submitToManager,
        CancellationToken cancellationToken)
    {
        var payload = new TeacherHandleInteractionRequestPayload(
            TeacherId: teacherId,
            TeacherName: teacherName,
            ActionType: string.IsNullOrWhiteSpace(actionType) ? "PEDAGOGICAL_FIX" : actionType.Trim(),
            TeacherNotes: teacherNotes,
            GoldenSolution: goldenSolution,
            SocraticSteps: socraticSteps,
            CorrectOption: correctOption,
            TrapCode: trapCode,
            TrapName: trapName,
            TrapOption: trapOption,
            TrapExplanation: trapExplanation,
            TrapSocraticHint: trapSocraticHint,
            SubmitToManager: submitToManager
        );

        return aiTutorClient.TeacherHandleInteractionAsync(interactionId, payload, cancellationToken);
    }

    public static async Task<(bool IsValidDecision, InteractionWorkflowResponseDto? Result)> SubmitManagerReviewAsync(
        IAiTutorClient aiTutorClient,
        Guid interactionId,
        string? decision,
        Guid? managerId,
        string? managerName,
        string? managerNotes,
        CancellationToken cancellationToken)
    {
        var normalizedDecision = (decision ?? string.Empty).Trim().ToUpperInvariant();
        if (normalizedDecision != "APPROVED" && normalizedDecision != "REJECTED")
        {
            return (false, null);
        }

        var payload = new ManagerReviewInteractionRequestPayload(
            Decision: normalizedDecision,
            ManagerId: managerId,
            ManagerName: managerName,
            ManagerNotes: managerNotes
        );

        var result = await aiTutorClient.ManagerReviewInteractionAsync(interactionId, payload, cancellationToken);
        return (true, result);
    }

    public static Task<InteractionWorkflowResponseDto?> ResolveInteractionAsync(
        IAiTutorClient aiTutorClient,
        Guid interactionId,
        string? resolution,
        string? notes,
        Guid? reviewerId,
        string? reviewerName,
        CancellationToken cancellationToken)
    {
        var payload = new ResolveInteractionRequestPayload(
            Resolution: string.IsNullOrWhiteSpace(resolution) ? "VERIFIED_ACCURATE" : resolution.Trim(),
            Notes: notes,
            ReviewerId: reviewerId,
            ReviewerName: reviewerName
        );

        return aiTutorClient.ResolveInteractionAsync(interactionId, payload, cancellationToken);
    }
}

