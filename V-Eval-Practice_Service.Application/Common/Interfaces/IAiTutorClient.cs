using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace V_Eval_Practice_Service.Application.Common.Interfaces;

public record ConversationTurnDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("option")] string? Option = null
);

public record SocraticAskRequestPayload(
    [property: JsonPropertyName("student_id")] Guid StudentId,
    [property: JsonPropertyName("question_id")] Guid QuestionId,
    [property: JsonPropertyName("question_latex")] string QuestionLatex,
    [property: JsonPropertyName("options")] Dictionary<string, string> Options,
    [property: JsonPropertyName("student_selected_option")] string StudentSelectedOption,
    [property: JsonPropertyName("correct_option")] string CorrectOption,
    [property: JsonPropertyName("skill_id")] Guid? SkillId,
    [property: JsonPropertyName("student_query")] string? StudentQuery = null,
    [property: JsonPropertyName("conversation_history")] IReadOnlyList<ConversationTurnDto>? ConversationHistory = null
);

public record SocraticAskResponseDto(
    [property: JsonPropertyName("interaction_id")] string? InteractionId,
    [property: JsonPropertyName("guidance_text")] string GuidanceText,
    [property: JsonPropertyName("is_fallback")] bool IsFallback,
    [property: JsonPropertyName("validation_status")] string ValidationStatus,
    [property: JsonPropertyName("rejection_reason")] string RejectionReason,
    [property: JsonPropertyName("archetype_code")] string? ArchetypeCode,
    [property: JsonPropertyName("matched_trap_code")] string? MatchedTrapCode,
    [property: JsonPropertyName("subgraph_status")] string SubgraphStatus
);

public record ReportInteractionRequestPayload(
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("student_id")] Guid? StudentId
);

public record ReportInteractionResponseDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("student_reported")] bool StudentReported,
    [property: JsonPropertyName("mentor_resolution")] string? MentorResolution,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("report_reason")] string? ReportReason = null,
    [property: JsonPropertyName("workflow_status")] string? WorkflowStatus = null
);

public record TeacherHandleInteractionRequestPayload(
    [property: JsonPropertyName("teacher_id")] Guid? TeacherId,
    [property: JsonPropertyName("teacher_name")] string? TeacherName,
    [property: JsonPropertyName("action_type")] string ActionType,
    [property: JsonPropertyName("teacher_notes")] string? TeacherNotes,
    [property: JsonPropertyName("golden_solution")] string? GoldenSolution = null,
    [property: JsonPropertyName("socratic_steps")] List<string>? SocraticSteps = null,
    [property: JsonPropertyName("correct_option")] string? CorrectOption = null,
    [property: JsonPropertyName("trap_code")] string? TrapCode = null,
    [property: JsonPropertyName("trap_name")] string? TrapName = null,
    [property: JsonPropertyName("trap_option")] string? TrapOption = null,
    [property: JsonPropertyName("trap_explanation")] string? TrapExplanation = null,
    [property: JsonPropertyName("trap_socratic_hint")] string? TrapSocraticHint = null,
    [property: JsonPropertyName("submit_to_manager")] bool SubmitToManager = true
);

public record ManagerReviewInteractionRequestPayload(
    [property: JsonPropertyName("decision")] string Decision,
    [property: JsonPropertyName("manager_id")] Guid? ManagerId,
    [property: JsonPropertyName("manager_name")] string? ManagerName,
    [property: JsonPropertyName("manager_notes")] string? ManagerNotes = null
);

public record ResolveInteractionRequestPayload(
    [property: JsonPropertyName("resolution")] string Resolution,
    [property: JsonPropertyName("notes")] string? Notes = null,
    [property: JsonPropertyName("reviewer_id")] Guid? ReviewerId = null,
    [property: JsonPropertyName("reviewer_name")] string? ReviewerName = null
);

public record OverrideExemplarRequestPayload(
    [property: JsonPropertyName("golden_solution")] string GoldenSolution,
    [property: JsonPropertyName("question_latex")] string? QuestionLatex = null,
    [property: JsonPropertyName("correct_option")] string? CorrectOption = null,
    [property: JsonPropertyName("explanation_steps")] List<string>? ExplanationSteps = null,
    [property: JsonPropertyName("archetype_pattern_id")] Guid? ArchetypePatternId = null
);

public record OverrideExemplarResponseDto(
    [property: JsonPropertyName("exemplar_id")] string ExemplarId,
    [property: JsonPropertyName("archetype_pattern_id")] string ArchetypePatternId,
    [property: JsonPropertyName("message")] string Message
);

public record AddNewTrapRequestPayload(
    [property: JsonPropertyName("trap_name")] string TrapName,
    [property: JsonPropertyName("misconception_explanation")] string MisconceptionExplanation,
    [property: JsonPropertyName("socratic_hint")] string SocraticHint,
    [property: JsonPropertyName("wrong_option")] string? WrongOption = null,
    [property: JsonPropertyName("trap_code")] string? TrapCode = null,
    [property: JsonPropertyName("archetype_pattern_id")] Guid? ArchetypePatternId = null
);

public record AddNewTrapResponseDto(
    [property: JsonPropertyName("trap_id")] string TrapId,
    [property: JsonPropertyName("trap_code")] string TrapCode,
    [property: JsonPropertyName("archetype_pattern_id")] string ArchetypePatternId,
    [property: JsonPropertyName("message")] string Message
);

public record InteractionWorkflowResponseDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("workflow_status")] string WorkflowStatus,
    [property: JsonPropertyName("mentor_resolution")] string? MentorResolution,
    [property: JsonPropertyName("teacher_action_type")] string? TeacherActionType,
    [property: JsonPropertyName("teacher_name")] string? TeacherName,
    [property: JsonPropertyName("teacher_notes")] string? TeacherNotes,
    [property: JsonPropertyName("manager_decision")] string? ManagerDecision,
    [property: JsonPropertyName("manager_name")] string? ManagerName,
    [property: JsonPropertyName("manager_notes")] string? ManagerNotes,
    [property: JsonPropertyName("message")] string Message
);

public record TutorInteractionTranscriptItemDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("option")] string? Option,
    [property: JsonPropertyName("option_text")] string? OptionText,
    [property: JsonPropertyName("is_fallback")] bool? IsFallback
);

public record TutorInteractionItemDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("student_id")] string StudentId,
    [property: JsonPropertyName("question_id")] string QuestionId,
    [property: JsonPropertyName("archetype_pattern_id")] string? ArchetypePatternId,
    [property: JsonPropertyName("student_selected_option")] string StudentSelectedOption,
    [property: JsonPropertyName("correct_option")] string CorrectOption,
    [property: JsonPropertyName("matched_trap_id")] string? MatchedTrapId,
    [property: JsonPropertyName("ai_guidance_transcript")] List<TutorInteractionTranscriptItemDto> AiGuidanceTranscript,
    [property: JsonPropertyName("validation_status")] string ValidationStatus,
    [property: JsonPropertyName("student_reported")] bool StudentReported,
    [property: JsonPropertyName("mentor_resolution")] string? MentorResolution,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("pattern_code")] string? PatternCode,
    [property: JsonPropertyName("pattern_name")] string? PatternName,
    [property: JsonPropertyName("core_theory_latex")] string? CoreTheoryLatex,
    [property: JsonPropertyName("trap_code")] string? TrapCode,
    [property: JsonPropertyName("trap_name")] string? TrapName,
    [property: JsonPropertyName("misconception_explanation")] string? MisconceptionExplanation,
    [property: JsonPropertyName("question_latex")] string? QuestionLatex = null,
    [property: JsonPropertyName("options")] Dictionary<string, string>? Options = null,
    [property: JsonPropertyName("report_reason")] string? ReportReason = null,
    [property: JsonPropertyName("reported_by_student_id")] string? ReportedByStudentId = null,
    [property: JsonPropertyName("reported_at")] string? ReportedAt = null,
    [property: JsonPropertyName("workflow_status")] string? WorkflowStatus = null,
    [property: JsonPropertyName("teacher_id")] string? TeacherId = null,
    [property: JsonPropertyName("teacher_name")] string? TeacherName = null,
    [property: JsonPropertyName("teacher_action_type")] string? TeacherActionType = null,
    [property: JsonPropertyName("teacher_notes")] string? TeacherNotes = null,
    [property: JsonPropertyName("teacher_proposal")] System.Text.Json.JsonElement? TeacherProposal = null,
    [property: JsonPropertyName("teacher_handled_at")] string? TeacherHandledAt = null,
    [property: JsonPropertyName("manager_id")] string? ManagerId = null,
    [property: JsonPropertyName("manager_name")] string? ManagerName = null,
    [property: JsonPropertyName("manager_decision")] string? ManagerDecision = null,
    [property: JsonPropertyName("manager_notes")] string? ManagerNotes = null,
    [property: JsonPropertyName("manager_reviewed_at")] string? ManagerReviewedAt = null,
    [property: JsonPropertyName("student_name")] string? StudentName = null,
    [property: JsonPropertyName("class_id")] string? ClassId = null,
    [property: JsonPropertyName("class_name")] string? ClassName = null,
    [property: JsonPropertyName("campus_id")] string? CampusId = null
);

public interface IAiTutorClient
{
    IAsyncEnumerable<string> StreamSocraticGuidanceAsync(
        SocraticAskRequestPayload payload,
        CancellationToken cancellationToken = default);

    Task<SocraticAskResponseDto?> AskSocraticGuidanceAsync(
        SocraticAskRequestPayload payload,
        CancellationToken cancellationToken = default);

    Task<ReportInteractionResponseDto?> ReportInteractionAsync(
        Guid interactionId,
        string? reason = null,
        Guid? studentId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TutorInteractionItemDto>> GetInteractionsAsync(
        bool reportedOnly = false,
        int limit = 50,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TutorInteractionItemDto>> GetStudentInteractionsAsync(
        Guid studentId,
        int limit = 50,
        int offset = 0,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TutorInteractionItemDto>>(Array.Empty<TutorInteractionItemDto>());

    Task<InteractionWorkflowResponseDto?> TeacherHandleInteractionAsync(
        Guid interactionId,
        TeacherHandleInteractionRequestPayload payload,
        CancellationToken cancellationToken = default)
        => Task.FromResult<InteractionWorkflowResponseDto?>(null);

    Task<InteractionWorkflowResponseDto?> ManagerReviewInteractionAsync(
        Guid interactionId,
        ManagerReviewInteractionRequestPayload payload,
        CancellationToken cancellationToken = default)
        => Task.FromResult<InteractionWorkflowResponseDto?>(null);

    Task<InteractionWorkflowResponseDto?> ResolveInteractionAsync(
        Guid interactionId,
        ResolveInteractionRequestPayload payload,
        CancellationToken cancellationToken = default)
        => Task.FromResult<InteractionWorkflowResponseDto?>(null);

    Task<OverrideExemplarResponseDto?> OverrideExemplarAsync(
        Guid interactionId,
        OverrideExemplarRequestPayload payload,
        CancellationToken cancellationToken = default)
        => Task.FromResult<OverrideExemplarResponseDto?>(null);

    Task<AddNewTrapResponseDto?> AddNewTrapAsync(
        Guid interactionId,
        AddNewTrapRequestPayload payload,
        CancellationToken cancellationToken = default)
        => Task.FromResult<AddNewTrapResponseDto?>(null);
}
