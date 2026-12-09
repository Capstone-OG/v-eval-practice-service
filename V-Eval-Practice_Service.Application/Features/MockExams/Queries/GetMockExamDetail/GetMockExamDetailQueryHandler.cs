using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.MockExams.DTOs;

namespace V_Eval_Practice_Service.Application.Features.MockExams.Queries.GetMockExamDetail;

public class GetMockExamDetailQueryHandler : IRequestHandler<GetMockExamDetailQuery, Result<GetMockExamDetailResponseDto>>
{
    private readonly IMockExamRepository _mockExamRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly ILogger<GetMockExamDetailQueryHandler> _logger;

    public GetMockExamDetailQueryHandler(
        IMockExamRepository mockExamRepository,
        IContentGrpcClient contentGrpcClient,
        IIdentityGrpcClient identityGrpcClient,
        ILogger<GetMockExamDetailQueryHandler> logger)
    {
        _mockExamRepository = mockExamRepository;
        _contentGrpcClient = contentGrpcClient;
        _identityGrpcClient = identityGrpcClient;
        _logger = logger;
    }

    public async Task<Result<GetMockExamDetailResponseDto>> Handle(
        GetMockExamDetailQuery request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Truy vấn thông tin chi tiết phiên thi thử và hồ sơ giám sát {SubmissionId}", request.SubmissionId);

        var submission = await _mockExamRepository.GetByIdWithDetailsAsync(request.SubmissionId, cancellationToken);
        if (submission == null)
        {
            return Result<GetMockExamDetailResponseDto>.Failure(
                Error.NotFound("Submission.NotFound", $"Không tìm thấy phiên làm bài thi thử với ID {request.SubmissionId}."));
        }

        var accessError = await MockExamAccessGuard.AuthorizeSubmissionAccessAsync(
            submission,
            request.RequestingUserId,
            request.IsStudentOnly,
            request.IsTeacherOnly,
            _mockExamRepository,
            cancellationToken);
        if (accessError != null)
        {
            return Result<GetMockExamDetailResponseDto>.Failure(accessError);
        }

        var snapshotDtos = MockExamAccessGuard.MapSnapshots(submission.ProctoringSnapshots);

        IReadOnlyDictionary<Guid, ExamQuestionKeyDto>? answerKeys = null;
        if (submission.ExamId != Guid.Empty)
        {
            try
            {
                answerKeys = await _contentGrpcClient.GetExamAnswerKeysAsync(submission.ExamId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể nạp chi tiết đáp án đề thi thử {ExamId} từ Content Service.", submission.ExamId);
            }
        }

        var deduplicatedAnswers = DeduplicateAnswers(submission.Answers);

        var savedAnswers = deduplicatedAnswers.ToDictionary(a => a.QuestionId);
        // Review the complete exam, including questions absent from legacy submissions.
        var questionIds = (answerKeys?.Keys ?? Enumerable.Empty<Guid>())
            .Union(savedAnswers.Keys)
            .ToList();
        var answerDtos = questionIds
            .Select((questionId, idx) =>
            {
                ExamQuestionKeyDto? keyInfo = null;
                answerKeys?.TryGetValue(questionId, out keyInfo);
                savedAnswers.TryGetValue(questionId, out var a);
                return new MockExamAnswerDetailDto(
                    QuestionId: questionId,
                    SelectedOption: a?.SelectedOption,
                    IsCorrect: a?.IsCorrect ?? false,
                    TimeSpentSeconds: a?.TimeSpentSeconds ?? 0,
                    CorrectOption: keyInfo?.CorrectOption,
                    QuestionOrder: keyInfo?.QuestionOrder > 0 ? keyInfo.QuestionOrder : idx + 1,
                    Content: keyInfo?.Content,
                    Options: keyInfo?.Options,
                    Explanation: keyInfo?.Explanation,
                    SkillName: keyInfo?.SkillName,
                    PassageTitle: keyInfo?.PassageTitle,
                    PassageContent: keyInfo?.PassageContent,
                    SkillId: keyInfo?.SkillId,
                    DomainId: keyInfo?.DomainId,
                    DomainName: keyInfo?.DomainName,
                    DomainCode: keyInfo?.DomainCode,
                    SubjectName: keyInfo?.SubjectName,
                    HasRecordedAnswer: a != null
                );
            })
            .OrderBy(a => a.QuestionOrder)
            .ToList();

        string studentName = await MockExamAccessGuard.ResolveStudentNameAsync(
            submission.StudentId,
            _identityGrpcClient,
            _logger,
            cancellationToken);

        var response = new GetMockExamDetailResponseDto(
            submission.SubmissionId,
            submission.ExamId,
            submission.StudentId,
            submission.ExamType,
            submission.TotalScore,
            submission.TotalCorrect,
            Math.Max(submission.TotalQuestions, answerDtos.Count),
            submission.TotalTimeSpentSeconds,
            submission.StartedAt,
            submission.CompletedAt,
            submission.Status,
            submission.TabDepartureCount,
            submission.IntegrityStatus,
            submission.MentorVerdict,
            submission.MentorNotes,
            snapshotDtos,
            answerDtos,
            studentName
        );

        return Result<GetMockExamDetailResponseDto>.Success(response);
    }

    public static System.Collections.Generic.List<Domain.Entities.SubmissionAnswer> DeduplicateAnswers(
        System.Collections.Generic.IEnumerable<Domain.Entities.SubmissionAnswer>? answers)
    {
        if (answers == null)
        {
            return new System.Collections.Generic.List<Domain.Entities.SubmissionAnswer>();
        }

        return answers
            .GroupBy(a => a.QuestionId)
            .Select(g => g
                .OrderByDescending(a => !string.IsNullOrWhiteSpace(a.SelectedOption))
                .ThenByDescending(a => a.IsCorrect)
                .ThenByDescending(a => a.TimeSpentSeconds)
                .First())
            .ToList();
    }
}
