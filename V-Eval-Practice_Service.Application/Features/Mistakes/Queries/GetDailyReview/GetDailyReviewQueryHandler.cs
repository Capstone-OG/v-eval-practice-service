using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Mistakes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Mistakes.Queries.GetDailyReview;

public class GetDailyReviewQueryHandler : IRequestHandler<GetDailyReviewQuery, Result<DailyReviewListResponseDto>>
{
    private readonly IMistakeNotebookRepository _mistakeNotebookRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILogger<GetDailyReviewQueryHandler> _logger;

    public GetDailyReviewQueryHandler(
        IMistakeNotebookRepository mistakeNotebookRepository,
        IContentGrpcClient contentGrpcClient,
        ILogger<GetDailyReviewQueryHandler> logger)
    {
        _mistakeNotebookRepository = mistakeNotebookRepository;
        _contentGrpcClient = contentGrpcClient;
        _logger = logger;
    }

    public async Task<Result<DailyReviewListResponseDto>> Handle(GetDailyReviewQuery request, CancellationToken ct)
    {
        var targetDate = DateTime.SpecifyKind((request.TargetDate ?? DateTime.UtcNow).Date, DateTimeKind.Utc);

        var dueItems = await _mistakeNotebookRepository.GetDailyReviewItemsAsync(
            request.StudentId, targetDate, ct);

        // Fetch unique skills in parallel (deduplicated) to eliminate N+1 sequential gRPC latency
        var distinctSkillIds = dueItems
            .Select(i => i.SkillId)
            .Where(sid => sid != Guid.Empty)
            .Distinct()
            .ToList();

        var quizBySkill = new Dictionary<Guid, MilestoneQuizResultDto?>();
        if (distinctSkillIds.Count > 0)
        {
            using var semaphore = new SemaphoreSlim(6);
            var fetchTasks = distinctSkillIds.Select(async sid =>
            {
                await semaphore.WaitAsync(ct);
                try
                {
                    var quiz = await _contentGrpcClient.GetMilestoneQuizReadOnlyAsync(sid, null, questionCount: 10, ct);
                    return (SkillId: sid, Quiz: quiz);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Không thể lấy câu hỏi biến thể từ Content Service cho SkillId {SkillId}", sid);
                    return (SkillId: sid, Quiz: (MilestoneQuizResultDto?)null);
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var results = await Task.WhenAll(fetchTasks);
            foreach (var r in results)
            {
                quizBySkill[r.SkillId] = r.Quiz;
            }
        }

        var usedVariantIdsBySkill = new Dictionary<Guid, HashSet<Guid>>();
        var questions = new List<DailyReviewQuestionDto>();

        foreach (var item in dueItems)
        {
            DailyReviewQuestionDto? reviewQ = null;

            // 1. Chọn câu hỏi biến thể (Isomorphic Variant) cùng SkillId từ pool đã tải song song
            if (item.SkillId != Guid.Empty &&
                quizBySkill.TryGetValue(item.SkillId, out var quizResult) &&
                quizResult != null &&
                quizResult.Questions.Count > 0)
            {
                if (!usedVariantIdsBySkill.TryGetValue(item.SkillId, out var usedSet))
                {
                    usedSet = new HashSet<Guid>();
                    usedVariantIdsBySkill[item.SkillId] = usedSet;
                }

                // Ưu tiên câu biến thể chưa dùng trong phiên & khác câu gốc
                var variant = quizResult.Questions.FirstOrDefault(q => q.QuestionId != item.QuestionId && !usedSet.Contains(q.QuestionId))
                              ?? quizResult.Questions.FirstOrDefault(q => q.QuestionId != item.QuestionId)
                              ?? quizResult.Questions.First();

                usedSet.Add(variant.QuestionId);

                reviewQ = new DailyReviewQuestionDto(
                    MistakeNotebookId: item.Id,
                    OriginalQuestionId: item.QuestionId,
                    ReviewQuestionId: variant.QuestionId,
                    SkillId: item.SkillId,
                    SkillName: variant.SkillName ?? "Chuyên đề trọng tâm",
                    PatternId: item.PatternId,
                    Content: variant.Content,
                    Options: variant.Options.Select(o => new DailyReviewOptionDto(o.OptionId, o.Content)).ToList(),
                    DifficultyLevel: variant.DifficultyLevel,
                    ReviewCount: item.ReviewCount,
                    ConsecutiveCorrect: item.ConsecutiveCorrectReviews,
                    CognitiveErrorTag: item.CognitiveErrorTag,
                    StudentNotes: item.StudentNotes,
                    IsIsomorphicVariant: variant.QuestionId != item.QuestionId,
                    PassageTitle: variant.PassageTitle,
                    PassageContent: variant.PassageContent,
                    PassageImageUrl: variant.PassageImageUrl
                );
            }

            if (reviewQ == null)
            {
                _logger.LogWarning("[SM-2 Daily Review] Bỏ qua mục lỗi sai {MistakeId} (SkillId={SkillId}) do Content Service không có câu hỏi thực.", item.Id, item.SkillId);
                continue;
            }

            questions.Add(reviewQ);
        }

        var response = new DailyReviewListResponseDto(
            StudentId: request.StudentId,
            ReviewDate: targetDate,
            TotalDueQuestions: questions.Count,
            Questions: questions
        );

        return Result<DailyReviewListResponseDto>.Success(response);
    }
}
