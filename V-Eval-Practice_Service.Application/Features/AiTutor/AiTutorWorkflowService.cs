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
        CancellationToken cancellationToken,
        bool isManagerOnly = false)
    {
        // Giáo viên chỉ được phép truy vấn các tương tác đã báo cáo/xử lý (ẩn hoàn toàn chat thường)
        var effectiveReportedOnly = isTeacherOnly || isManagerOnly || reportedOnly;
        var rawItems = await aiTutorClient.GetInteractionsAsync(effectiveReportedOnly, limit, offset, cancellationToken);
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

        var teacherStudentIds = isTeacherOnly && callerUserId != Guid.Empty && classEnrollmentRepository != null
            ? classContexts
                .Where(c => c.TeacherId == callerUserId)
                .Select(c => c.StudentId)
                .ToHashSet()
            : null;

        var enriched = rawItems.Select(item =>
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
        });

        if (isTeacherOnly)
        {
            enriched = enriched.Where(item =>
            {
                var hasReportOrWorkflow = item.StudentReported
                    || !string.IsNullOrWhiteSpace(item.WorkflowStatus)
                    || !string.IsNullOrWhiteSpace(item.MentorResolution);
                if (!hasReportOrWorkflow)
                {
                    return false;
                }

                if (teacherStudentIds != null)
                {
                    return Guid.TryParse(item.StudentId, out var sid) && teacherStudentIds.Contains(sid);
                }

                return true;
            });
        }
        else if (isManagerOnly)
        {
            enriched = enriched.Where(item =>
            {
                var wf = (item.WorkflowStatus ?? string.Empty).Trim().ToUpperInvariant();
                return wf == "PENDING_MANAGER_REVIEW"
                    || wf == "APPROVED_BY_MANAGER"
                    || wf == "REJECTED_RETURN_TO_TEACHER";
            });
        }

        return enriched.ToList();
    }

    public static Task<IReadOnlyList<TutorInteractionItemDto>> GetStudentInteractionsAsync(
        IAiTutorClient aiTutorClient,
        Guid studentId,
        int limit = 50,
        int offset = 0,
        CancellationToken cancellationToken = default)
        => studentId == Guid.Empty
            ? Task.FromResult<IReadOnlyList<TutorInteractionItemDto>>(Array.Empty<TutorInteractionItemDto>())
            : aiTutorClient.GetStudentInteractionsAsync(studentId, limit, offset, cancellationToken);

    public static async Task<bool> VerifyTeacherInteractionAccessAsync(
        IAiTutorClient aiTutorClient,
        IClassEnrollmentRepository? classEnrollmentRepository,
        Guid teacherId,
        Guid interactionId,
        CancellationToken cancellationToken = default)
    {
        if (teacherId == Guid.Empty || classEnrollmentRepository == null)
        {
            return true;
        }

        var rawItems = await aiTutorClient.GetInteractionsAsync(true, 250, 0, cancellationToken);
        var target = rawItems.FirstOrDefault(i => Guid.TryParse(i.Id, out var id) && id == interactionId);
        if (target == null)
        {
            var allItems = await aiTutorClient.GetInteractionsAsync(false, 250, 0, cancellationToken);
            target = allItems.FirstOrDefault(i => Guid.TryParse(i.Id, out var id) && id == interactionId);
        }

        if (target == null || !Guid.TryParse(target.StudentId, out var studentId) || studentId == Guid.Empty)
        {
            return false;
        }

        var contexts = await classEnrollmentRepository.GetStudentClassContextsAsync(new[] { studentId }, cancellationToken);
        return contexts.Any(c => c.StudentId == studentId && c.TeacherId == teacherId);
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

        var trimmedNotes = (managerNotes ?? string.Empty).Trim();
        if (normalizedDecision == "REJECTED" && trimmedNotes.Length < 3)
        {
            return (false, null);
        }

        var payload = new ManagerReviewInteractionRequestPayload(
            Decision: normalizedDecision,
            ManagerId: managerId,
            ManagerName: managerName,
            ManagerNotes: trimmedNotes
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

    public static async Task<(bool IsValid, OverrideExemplarResponseDto? Result)> SubmitOverrideExemplarAsync(
        IAiTutorClient aiTutorClient,
        Guid interactionId,
        string? goldenSolution,
        string? questionLatex,
        string? correctOption,
        List<string>? explanationSteps,
        Guid? archetypePatternId,
        CancellationToken cancellationToken)
    {
        var cleanSolution = (goldenSolution ?? string.Empty).Trim();
        if (cleanSolution.Length < 5)
        {
            return (false, null);
        }

        var payload = new OverrideExemplarRequestPayload(
            GoldenSolution: cleanSolution,
            QuestionLatex: string.IsNullOrWhiteSpace(questionLatex) ? null : questionLatex.Trim(),
            CorrectOption: string.IsNullOrWhiteSpace(correctOption) ? null : correctOption.Trim().ToUpperInvariant(),
            ExplanationSteps: explanationSteps ?? new List<string>(),
            ArchetypePatternId: archetypePatternId.HasValue && archetypePatternId.Value != Guid.Empty ? archetypePatternId : null
        );

        var result = await aiTutorClient.OverrideExemplarAsync(interactionId, payload, cancellationToken);
        return (true, result);
    }

    public static async Task<(bool IsValid, AddNewTrapResponseDto? Result)> SubmitAddNewTrapAsync(
        IAiTutorClient aiTutorClient,
        Guid interactionId,
        string? trapName,
        string? misconceptionExplanation,
        string? socraticHint,
        string? wrongOption,
        string? trapCode,
        Guid? archetypePatternId,
        CancellationToken cancellationToken)
    {
        var cleanName = (trapName ?? string.Empty).Trim();
        var cleanMisconception = (misconceptionExplanation ?? string.Empty).Trim();
        var cleanHint = (socraticHint ?? string.Empty).Trim();
        if (cleanName.Length < 2 || cleanMisconception.Length < 5 || cleanHint.Length < 5)
        {
            return (false, null);
        }

        var payload = new AddNewTrapRequestPayload(
            TrapName: cleanName,
            MisconceptionExplanation: cleanMisconception,
            SocraticHint: cleanHint,
            WrongOption: string.IsNullOrWhiteSpace(wrongOption) ? null : wrongOption.Trim().ToUpperInvariant(),
            TrapCode: string.IsNullOrWhiteSpace(trapCode) ? null : trapCode.Trim(),
            ArchetypePatternId: archetypePatternId.HasValue && archetypePatternId.Value != Guid.Empty ? archetypePatternId : null
        );

        var result = await aiTutorClient.AddNewTrapAsync(interactionId, payload, cancellationToken);
        return (true, result);
    }
}

