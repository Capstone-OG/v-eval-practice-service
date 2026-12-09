using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace V_Eval_Practice_Service.Application.Common.Interfaces;

public record ExamQuestionKeyDto(
    Guid QuestionId,
    int QuestionOrder,
    string CorrectOption,
    string SkillId,
    int DifficultyLevel,
    string SkillName = "",
    string DomainId = "",
    string DomainName = "",
    string Content = "",
    IReadOnlyList<string>? Options = null,
    string Explanation = "",
    string PassageContent = "",
    string PassageTitle = "",
    string DomainCode = "",
    string SubjectName = "",
    string ChapterName = "",
    string LessonName = "",
    double ItemDiscriminationA = 1.20
);

public record SkillTreeNodeDto(
    Guid SkillId,
    string Name,
    double Weight,
    IReadOnlyList<Guid> PrerequisiteIds,
    string Description = "",
    Guid DomainId = default,
    string DomainName = "",
    string DomainCode = "",
    Guid? ParentId = null,
    string Level = "",
    string ChapterName = "",
    string LessonName = "",
    string SubjectName = "",
    Guid? MaterialId = null,
    string VideoUrl = "",
    int QuestionCount = 0
);

public record MilestoneQuizQuestionOptionDto(
    string OptionId,
    string Content
);

public record MilestoneQuizQuestionDto(
    Guid QuestionId,
    int QuestionOrder,
    string Content,
    IReadOnlyList<MilestoneQuizQuestionOptionDto> Options,
    int DifficultyLevel,
    Guid SkillId,
    string SkillName,
    string PassageTitle = "",
    string PassageContent = "",
    string PassageImageUrl = "",
    double ItemDiscriminationA = 1.20
);

public record MilestoneQuizResultDto(
    Guid ExamId,
    string Title,
    int DurationMinutes,
    int TotalQuestions,
    IReadOnlyList<MilestoneQuizQuestionDto> Questions
);

public record QuestionDetailOptionDto(string OptionId, string Content, bool IsCorrect);

public record QuestionDetailDto(
    Guid QuestionId,
    Guid SkillId,
    string Difficulty,
    string Title,
    string Content,
    IReadOnlyList<QuestionDetailOptionDto> Options,
    string Explanation,
    string DomainId = "",
    string DomainName = "",
    string DomainCode = "",
    string SubjectName = "",
    double ItemDiscriminationA = 1.20
);

public interface IContentGrpcClient
{
    Task<IReadOnlyDictionary<Guid, ExamQuestionKeyDto>> GetExamAnswerKeysAsync(Guid examId, CancellationToken ct = default);
    Task<IReadOnlyList<SkillTreeNodeDto>> GetSkillsTreeAsync(CancellationToken ct = default);
    Task<MilestoneQuizResultDto?> GetMilestoneQuizAsync(Guid skillId, Guid? examId, int questionCount = 5, CancellationToken ct = default);
    Task<MilestoneQuizResultDto?> GetMilestoneQuizReadOnlyAsync(Guid skillId, Guid? examId, int questionCount = 5, CancellationToken ct = default);
    Task<QuestionDetailDto?> GetQuestionDetailAsync(Guid questionId, CancellationToken ct = default);
}
