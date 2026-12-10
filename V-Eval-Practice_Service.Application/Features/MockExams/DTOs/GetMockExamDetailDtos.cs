using System;
using System.Collections.Generic;

namespace V_Eval_Practice_Service.Application.Features.MockExams.DTOs;

public record MockExamSnapshotDto(
    Guid Id,
    string SnapshotUrl,
    DateTime CapturedAt,
    bool FaceDetected
);

public record MockExamAnswerDetailDto(
    Guid QuestionId,
    string? SelectedOption,
    bool IsCorrect,
    int TimeSpentSeconds,
    string? CorrectOption = null,
    int QuestionOrder = 0,
    string? Content = null,
    IReadOnlyList<string>? Options = null,
    string? Explanation = null,
    string? SkillName = null,
    string? PassageTitle = null,
    string? PassageContent = null,
    string? SkillId = null,
    string? DomainId = null,
    string? DomainName = null,
    string? DomainCode = null,
    string? SubjectName = null,
    bool HasRecordedAnswer = true
);

public record GetMockExamDetailResponseDto(
    Guid SubmissionId,
    Guid ExamId,
    Guid StudentId,
    string ExamType,
    int TotalScore,
    int TotalCorrect,
    int TotalQuestions,
    int TotalTimeSpentSeconds,
    DateTime StartedAt,
    DateTime CompletedAt,
    string Status,
    int TabDepartureCount,
    string IntegrityStatus,
    string MentorVerdict,
    string? MentorNotes,
    IReadOnlyList<MockExamSnapshotDto> Snapshots,
    IReadOnlyList<MockExamAnswerDetailDto> Answers,
    string StudentName = ""
);
