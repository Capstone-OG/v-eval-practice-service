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
using V_Eval_Practice_Service.Application.Features.MockExams.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.MockExams.Commands.StartMockExam;

public class StartMockExamCommandHandler : IRequestHandler<StartMockExamCommand, Result<StartMockExamResponseDto>>
{
    private readonly IMockExamRepository _mockExamRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly ILogger<StartMockExamCommandHandler> _logger;

    public StartMockExamCommandHandler(
        IMockExamRepository mockExamRepository,
        IContentGrpcClient contentGrpcClient,
        IClassEnrollmentRepository classEnrollmentRepository,
        ILogger<StartMockExamCommandHandler> logger)
    {
        _mockExamRepository = mockExamRepository;
        _contentGrpcClient = contentGrpcClient;
        _classEnrollmentRepository = classEnrollmentRepository;
        _logger = logger;
    }

    public async Task<Result<StartMockExamResponseDto>> Handle(
        StartMockExamCommand request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Khởi tạo phiên thi thử Mock Exam cho Học sinh {StudentId}, Đề thi {ExamId}",
            request.StudentId, request.ExamId);

        // 1. Kiểm tra phiên thi đang tiến hành (IN_PROGRESS)
        var existingActive = await _mockExamRepository.GetActiveSubmissionAsync(
            request.StudentId, request.ExamId, cancellationToken);

        // 2. Nạp đề thi thật từ Content Service qua gRPC (ReadOnly để không tự tạo đề topical phụ)
        var questions = new List<MockExamQuestionDto>();
        string examTitle = "Đề Thi Thử Đánh Giá Năng Lực Chuẩn Hóa";
        int durationMinutes = 150;
        bool grpcFailed = false;

        try
        {
            var quizResult = await _contentGrpcClient.GetMilestoneQuizReadOnlyAsync(
                skillId: Guid.Empty,
                examId: request.ExamId,
                questionCount: 120,
                ct: cancellationToken);

            if (quizResult != null && quizResult.Questions != null && quizResult.Questions.Count > 0)
            {
                examTitle = quizResult.Title;
                durationMinutes = quizResult.DurationMinutes > 0 ? quizResult.DurationMinutes : 150;

                questions = quizResult.Questions.Select(q => new MockExamQuestionDto(
                    QuestionId: q.QuestionId,
                    QuestionOrder: q.QuestionOrder,
                    Content: q.Content,
                    Options: q.Options.Select(o => new MockExamQuestionOptionDto(o.OptionId, o.Content)).ToList(),
                    DifficultyLevel: q.DifficultyLevel,
                    SkillId: q.SkillId,
                    SkillName: q.SkillName,
                    PassageTitle: q.PassageTitle ?? string.Empty,
                    PassageContent: q.PassageContent ?? string.Empty,
                    PassageImageUrl: q.PassageImageUrl ?? string.Empty
                )).ToList();
            }
        }
        catch (Exception ex)
        {
            grpcFailed = true;
            _logger.LogError(ex, "Không thể kết nối gRPC Content Service để nạp đề thi {ExamId}.", request.ExamId);
        }

        if (questions.Count == 0)
        {
            return Result<StartMockExamResponseDto>.Failure(
                grpcFailed
                    ? Error.Failure("MockExam.ContentServiceUnavailable",
                        "Không thể kết nối dịch vụ ngân hàng đề thi để tải câu hỏi thật. Vui lòng thử lại sau.")
                    : Error.NotFound("MockExam.QuestionsNotFound",
                        $"Đề thi {request.ExamId} chưa có câu hỏi hợp lệ trong ngân hàng đề."));
        }

        var activeEnrollment = await _classEnrollmentRepository.GetEnrollmentByStudentIdAsync(request.StudentId, cancellationToken);

        // Nếu đã có bài thi đang làm dở và chưa hết thời gian -> Cho phép tiếp tục làm tiếp
        if (existingActive != null)
        {
            var elapsedMinutes = (DateTime.UtcNow - existingActive.StartedAt).TotalMinutes;
            if (elapsedMinutes < durationMinutes)
            {
                bool needsUpdate = false;

                // Tự động đồng bộ nếu phiên cũ trước đó từng bị lưu lệch số câu
                if (existingActive.TotalQuestions != questions.Count)
                {
                    existingActive.TotalQuestions = questions.Count;
                    needsUpdate = true;
                }

                // Bổ sung lớp phụ trách nếu phiên cũ chưa gắn EnrolledClassId
                if (!existingActive.EnrolledClassId.HasValue && activeEnrollment != null)
                {
                    existingActive.EnrolledClassId = activeEnrollment.ClassId;
                    needsUpdate = true;
                }

                if (needsUpdate)
                {
                    await _mockExamRepository.UpdateAsync(existingActive, cancellationToken);
                    await _mockExamRepository.SaveChangesAsync(cancellationToken);
                }

                _logger.LogInformation("Khôi phục phiên thi đang làm dở (SubmissionId: {SubmissionId}) cho học sinh {StudentId}",
                    existingActive.SubmissionId, request.StudentId);

                return Result<StartMockExamResponseDto>.Success(new StartMockExamResponseDto(
                    SubmissionId: existingActive.SubmissionId,
                    ExamId: existingActive.ExamId,
                    StudentId: existingActive.StudentId,
                    ExamTitle: examTitle,
                    DurationMinutes: (int)Math.Max(1, durationMinutes - elapsedMinutes),
                    TotalQuestions: questions.Count,
                    StartedAt: existingActive.StartedAt,
                    Status: existingActive.Status,
                    Questions: questions
                ));
            }
        }

        // 3. Khởi tạo bản ghi ExamSubmission mới cho phòng thi thử
        var submission = new ExamSubmission
        {
            SubmissionId = Guid.NewGuid(),
            StudentId = request.StudentId,
            ExamId = request.ExamId,
            ExamType = "MOCK_EXAM",
            TotalScore = 0,
            TotalCorrect = 0,
            TotalQuestions = questions.Count,
            TotalTimeSpentSeconds = 0,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow.AddMinutes(durationMinutes),
            Status = "IN_PROGRESS",
            EnrolledClassId = activeEnrollment?.ClassId,
            TabDepartureCount = 0,
            IntegrityStatus = "NORMAL",
            MentorVerdict = "PENDING"
        };

        await _mockExamRepository.AddAsync(submission, cancellationToken);
        await _mockExamRepository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Đã khởi tạo thành công phiên thi thử {SubmissionId} với {Count} câu hỏi",
            submission.SubmissionId, questions.Count);

        var response = new StartMockExamResponseDto(
            SubmissionId: submission.SubmissionId,
            ExamId: submission.ExamId,
            StudentId: submission.StudentId,
            ExamTitle: examTitle,
            DurationMinutes: durationMinutes,
            TotalQuestions: questions.Count,
            StartedAt: submission.StartedAt,
            Status: submission.Status,
            Questions: questions
        );

        return Result<StartMockExamResponseDto>.Success(response);
    }
}
