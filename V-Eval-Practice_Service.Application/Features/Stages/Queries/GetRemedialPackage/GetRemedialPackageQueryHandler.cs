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
using V_Eval_Practice_Service.Application.Features.Stages.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Stages.Queries.GetRemedialPackage;

/// <summary>
/// Query lấy gói cứu trợ phụ đạo (Remedial Node - BR-03) gồm tóm tắt công thức, video recap và 3 câu hỏi cơ bản
/// Tự động xoay vòng đề biến thể theo đợt nếu học sinh chưa đạt yêu cầu (tránh học vẹt nhớ đáp án cũ)
/// </summary>
public class GetRemedialPackageQueryHandler : IRequestHandler<GetRemedialPackageQuery, Result<RemedialPackageResponseDto>>
{
    private readonly IStageProgressRepository _stageProgressRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILogger<GetRemedialPackageQueryHandler> _logger;

    public GetRemedialPackageQueryHandler(
        IStageProgressRepository stageProgressRepository,
        IContentGrpcClient contentGrpcClient,
        ILogger<GetRemedialPackageQueryHandler> logger)
    {
        _stageProgressRepository = stageProgressRepository;
        _contentGrpcClient = contentGrpcClient;
        _logger = logger;
    }

    public async Task<Result<RemedialPackageResponseDto>> Handle(GetRemedialPackageQuery request, CancellationToken ct)
    {
        var progress = await _stageProgressRepository.GetByIdAsync(request.StageProgressId, ct);
        if (progress == null)
        {
            return Result<RemedialPackageResponseDto>.Failure(
                Error.NotFound("StageProgress.NotFound", $"Không tìm thấy tiến trình chặng học {request.StageProgressId}"));
        }

        var node = progress.RoadmapNode;
        Guid skillId = node?.SkillId ?? Guid.Empty;

        var remedialQuestions = new List<RemedialQuestionDto>();
        string skillName = "Chuyên đề trọng tâm";
        string skillDescription = string.Empty;
        string realVideoUrl = string.Empty;

        // 0. Xác định các câu hỏi cứu trợ đã từng làm và số lần học sinh đã thử sức gói cứu trợ
        var attemptedQuestionIds = progress.AdaptiveAttempts?
            .Select(a => a.QuestionId)
            .ToHashSet() ?? new HashSet<Guid>();

        int remedialAttemptCount = progress.AdaptiveAttempts?
            .Count(a => a.PatternId != null && a.PatternId.StartsWith("REMEDIAL")) / 3 ?? 0;

        // 1. Tra cứu thông tin chi tiết của Dạng bài / Kỹ năng từ Content Service qua gRPC
        if (skillId != Guid.Empty)
        {
            try
            {
                var skillTree = await _contentGrpcClient.GetSkillsTreeAsync(ct);
                var matchedSkill = skillTree.FirstOrDefault(s => s.SkillId == skillId);
                if (matchedSkill != null)
                {
                    skillName = matchedSkill.Name;
                    skillDescription = matchedSkill.Description;
                    realVideoUrl = matchedSkill.VideoUrl ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể tải SkillTree từ Content Service qua gRPC.");
            }

            // 2. Truy vấn câu hỏi cơ bản từ Ngân hàng đề thuộc đúng Dạng bài này (ReadOnly = true -> KHÔNG spam DB!)
            try
            {
                var quizResult = await _contentGrpcClient.GetMilestoneQuizReadOnlyAsync(skillId, node?.QuizExamId, questionCount: 20, ct);
                if (quizResult != null && quizResult.Questions.Count > 0)
                {
                    if (string.IsNullOrEmpty(skillDescription))
                    {
                        var firstQ = quizResult.Questions.FirstOrDefault(q => !string.IsNullOrEmpty(q.SkillName));
                        if (firstQ != null)
                        {
                            skillName = firstQ.SkillName;
                        }
                    }

                    // Ưu tiên chọn 3 câu hỏi cơ bản CHƯA TỪNG LÀM (DifficultyLevel thấp nhất: Nhận biết / Thông hiểu)
                    var candidateQuestions = quizResult.Questions
                        .Where(q => !attemptedQuestionIds.Contains(q.QuestionId))
                        .OrderBy(q => q.DifficultyLevel)
                        .Take(3)
                        .ToList();

                    // Nếu ngân hàng đề ít câu hơn và đã làm hết, lấy câu ít xuất hiện nhất
                    if (candidateQuestions.Count < 3)
                    {
                        var additional = quizResult.Questions
                            .Where(q => !candidateQuestions.Any(c => c.QuestionId == q.QuestionId))
                            .OrderBy(q => q.DifficultyLevel)
                            .Take(3 - candidateQuestions.Count)
                            .ToList();
                        candidateQuestions.AddRange(additional);
                    }

                    int order = 1;
                    foreach (var q in candidateQuestions)
                    {
                        double difficultyB = q.DifficultyLevel == 1 ? -1.2 : -0.6;
                        string cognitiveLevel = q.DifficultyLevel == 1 ? "Nhận biết cơ bản" : "Thông hiểu nền tảng";

                        remedialQuestions.Add(new RemedialQuestionDto(
                            q.QuestionId,
                            order++,
                            q.Content,
                            q.Options.Select(o => new RemedialOptionDto(o.OptionId, o.Content)).ToList(),
                            difficultyB,
                            cognitiveLevel,
                            q.PassageTitle,
                            q.PassageContent,
                            q.PassageImageUrl
                        ));
                    }

                    _logger.LogInformation("Đã lấy thành công {Count} câu hỏi cứu trợ biến thể từ Ngân hàng đề thuộc kỹ năng {SkillName} ({SkillId}), đợt thử {Attempt}",
                        remedialQuestions.Count, skillName, skillId, remedialAttemptCount + 1);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể kết nối Content Service qua gRPC để lấy câu hỏi cứu trợ.");
            }
        }

        if (remedialQuestions.Count == 0)
        {
            return Result<RemedialPackageResponseDto>.Failure(
                Error.NotFound(
                    "Remedial.QuestionsUnavailable",
                    $"Ngân hàng câu hỏi hiện chưa có câu hỏi củng cố cho chuyên đề '{skillName}'."));
        }

        // 4. Sinh tóm tắt lý thuyết & phương pháp động theo đúng Dạng bài/Kỹ năng
        string summaryFormula = !string.IsNullOrWhiteSpace(skillDescription)
            ? $"TỔNG HỢP KIẾN THỨC & PHƯƠNG PHÁP - [{skillName.ToUpperInvariant()}]:\n{skillDescription}\n\n* Hướng dẫn: Đọc kỹ câu hỏi, nhận diện đúng yêu cầu cốt lõi và kiểm tra lại phương án trước khi chọn."
            : $"TỔNG HỢP KIẾN THỨC & PHƯƠNG PHÁP - [{skillName.ToUpperInvariant()}]:\n1. Nắm chắc định nghĩa và tính chất cơ sở của {skillName}.\n2. Áp dụng quy tắc biến đổi tuần tự theo phương pháp chuẩn.\n3. Đọc kỹ đề bài và loại trừ các phương án gây nhiễu.";

        string remedialVideoUrl = realVideoUrl;

        var response = new RemedialPackageResponseDto(
            progress.Id,
            progress.RoadmapNodeId,
            skillId,
            progress.CurrentStep,
            progress.Status,
            progress.ConsecutiveIncorrect,
            Title: $"Gói Can Thiệp Cứu Trợ Phụ Đạo - {skillName} (Đợt {remedialAttemptCount + 1})",
            SummaryFormula: summaryFormula,
            RemedialVideoUrl: remedialVideoUrl,
            Instruction: $"Học sinh vui lòng đọc kỹ tóm tắt phương pháp của chuyên đề '{skillName}' và hoàn thành 3 câu hỏi cơ bản dưới đây để lấy lại phản xạ căn bản trước khi quay lại luyện tập thích ứng.",
            Questions: remedialQuestions
        );

        return Result<RemedialPackageResponseDto>.Success(response);
    }
}
