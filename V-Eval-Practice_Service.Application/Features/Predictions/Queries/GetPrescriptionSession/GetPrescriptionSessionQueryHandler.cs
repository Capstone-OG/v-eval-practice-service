using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Predictions.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Predictions.Queries.GetPrescriptionSession;

public class GetPrescriptionSessionQueryHandler
    : IRequestHandler<GetPrescriptionSessionQuery, Result<PrescriptionSessionResponseDto>>
{
    private readonly IScorePredictionRepository _predictionRepo;
    private readonly IContentGrpcClient _contentGrpc;
    private readonly ILogger<GetPrescriptionSessionQueryHandler> _logger;

    public GetPrescriptionSessionQueryHandler(
        IScorePredictionRepository predictionRepo,
        IContentGrpcClient contentGrpc,
        ILogger<GetPrescriptionSessionQueryHandler> logger)
    {
        _predictionRepo = predictionRepo;
        _contentGrpc = contentGrpc;
        _logger = logger;
    }

    public async Task<Result<PrescriptionSessionResponseDto>> Handle(
        GetPrescriptionSessionQuery request,
        CancellationToken cancellationToken)
    {
        var prediction = await _predictionRepo.GetLatestByStudentIdAsync(request.StudentId, cancellationToken);
        if (prediction == null || string.IsNullOrWhiteSpace(prediction.PrescriptionItems))
        {
            return Result<PrescriptionSessionResponseDto>.Failure(
                Error.NotFound("Prescription.NotFound", "Chưa tìm thấy toa thuốc bù điểm cho học sinh."));
        }

        List<PrescriptionItemDto>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<PrescriptionItemDto>>(prediction.PrescriptionItems);
        }
        catch
        {
            return Result<PrescriptionSessionResponseDto>.Failure(
                Error.Validation("Prescription.InvalidData", "Dữ liệu toa thuốc không hợp lệ."));
        }

        var targetItem = items?.FirstOrDefault(p =>
            string.Equals(p.PatternId, request.PatternId, StringComparison.OrdinalIgnoreCase) ||
            p.SkillId.ToString().Equals(request.PatternId, StringComparison.OrdinalIgnoreCase));

        if (targetItem == null)
        {
            return Result<PrescriptionSessionResponseDto>.Failure(
                Error.NotFound("Prescription.ItemNotFound", $"Không tìm thấy chuyên đề {request.PatternId} trong toa thuốc."));
        }

        MilestoneQuizResultDto? quiz = null;
        if (targetItem.SkillId != Guid.Empty)
        {
            quiz = await _contentGrpc.GetMilestoneQuizAsync(targetItem.SkillId, null, 5, cancellationToken);
        }

        if (quiz == null || quiz.Questions.Count == 0)
        {
            var tree = await _contentGrpc.GetSkillsTreeAsync(cancellationToken);
            var primaryNode = tree.FirstOrDefault(s => s.SkillId == targetItem.SkillId);
            var candidateNodes = tree
                .Where(s => s.SkillId != targetItem.SkillId &&
                            (primaryNode != null && !string.IsNullOrWhiteSpace(primaryNode.DomainCode)
                                ? string.Equals(s.DomainCode, primaryNode.DomainCode, StringComparison.OrdinalIgnoreCase)
                                : s.QuestionCount > 0))
                .OrderByDescending(s => s.QuestionCount)
                .Take(3);

            foreach (var sibling in candidateNodes)
            {
                quiz = await _contentGrpc.GetMilestoneQuizAsync(sibling.SkillId, null, 5, cancellationToken);
                if (quiz != null && quiz.Questions.Count > 0)
                {
                    _logger.LogInformation(
                        "[Flow 6] Lấy câu hỏi thực từ kỹ năng cùng domain {SiblingSkillId} cho chuyên đề {PatternId}",
                        sibling.SkillId, targetItem.PatternId);
                    break;
                }
            }
        }

        if (quiz == null || quiz.Questions.Count == 0)
        {
            return Result<PrescriptionSessionResponseDto>.Failure(
                Error.NotFound("Prescription.QuestionsUnavailable",
                    $"Ngân hàng đề Content Service hiện chưa có câu hỏi thực cho chuyên đề \"{targetItem.PatternName}\"."));
        }

        var questions = quiz.Questions
            .OrderBy(q => q.QuestionOrder)
            .Take(5)
            .Select((q, index) => new PrescriptionQuestionDto
            {
                QuestionId = q.QuestionId,
                QuestionOrder = index + 1,
                Content = q.Content,
                DifficultyB = q.DifficultyLevel,
                Options = q.Options.Select(o => new PrescriptionOptionDto
                {
                    OptionId = o.OptionId,
                    Content = o.Content
                }).ToList()
            })
            .ToList();

        return Result<PrescriptionSessionResponseDto>.Success(new PrescriptionSessionResponseDto
        {
            SessionId = quiz.ExamId != Guid.Empty ? quiz.ExamId : Guid.NewGuid(),
            PatternId = targetItem.PatternId,
            PatternName = targetItem.PatternName,
            TargetDeltaScore = targetItem.DeltaScore,
            SuggestedDurationMinutes = Math.Clamp(quiz.DurationMinutes > 0 ? quiz.DurationMinutes : questions.Count * 3, 10, 45),
            TotalQuestions = questions.Count,
            Questions = questions
        });
    }
}
