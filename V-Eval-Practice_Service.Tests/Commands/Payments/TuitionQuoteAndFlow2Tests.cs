using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging;
using Moq;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Features.Payments;
using V_Eval_Practice_Service.Application.Features.Payments.Commands.CreatePaymentLink;
using V_Eval_Practice_Service.Application.Features.Payments.Commands.ProcessPayOsWebhook;
using V_Eval_Practice_Service.Application.Features.Payments.DTOs;
using V_Eval_Practice_Service.Application.Features.Payments.Queries.GetPaymentStatus;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Commands.GenerateRoadmap;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Commands.Payments;

public class TuitionQuoteAndFlow2Tests
{
    [Fact]
    public void Calculate_FreshCourseAt0Percent_ShouldChargeFullOriginalPriceWithoutExemptions()
    {
        var studentId = Guid.NewGuid();
        var course = new Course
        {
            CourseId = Guid.NewGuid(),
            Code = "KHOA2_2026",
            Name = "Khóa 2 Mới Luyện Thi ĐGNL",
            TotalSessions = 40,
            PricePerSession = 10000m,
            TuitionFee = 400000m,
            MaxEnrollmentProgressPct = 30.00m,
            ExemptMasteryThreshold = 0.85m,
            IsActive = true
        };

        var skills = Enumerable.Range(0, 40)
            .Select(i => new CourseSkillAssessmentItem(
                Guid.NewGuid(),
                $"Chuyên đề {i + 1}",
                StudentKMeansClusterer.CodeMath,
                i < 8 ? 0.90 : 0.45)) // Dù có kỹ năng >= 85%, khóa mới vẫn tính nguyên giá
            .ToList();

        var quote = TuitionQuoteCalculator.Calculate(
            studentId,
            course,
            new CourseProgressMetrics(0, 40, null, null, DateOnly.FromDateTime(DateTime.UtcNow)),
            skills,
            new[] { 0.72, 0.55, 0.68, 0.70 });

        quote.IsEnrollmentClosed.Should().BeFalse();
        quote.CourseProgressPct.Should().Be(0m);
        quote.TotalSessions.Should().Be(40);
        quote.PassedSessions.Should().Be(0);
        quote.RemainingSessions.Should().Be(40);
        quote.ExemptSessions.Should().Be(0);
        quote.MakeupSessions.Should().Be(0);
        quote.PayableSessions.Should().Be(40);
        quote.UnitPrice.Should().Be(10000m);
        quote.MakeupUnitPrice.Should().Be(0m);
        quote.OriginalAmount.Should().Be(400000m);
        quote.DiscountAmount.Should().Be(0m);
        quote.FinalAmount.Should().Be(400000m);
        quote.ExemptSkills.Should().BeEmpty();
        quote.MakeupSkills.Should().BeEmpty();
        quote.PlacementPreview.Should().NotBeNull();
        quote.PlacementPreview!.DominantWeakDomainCode.Should().Be(StudentKMeansClusterer.CodeMath);
        quote.PlacementPreview.RecommendedTier.Should().Be("ACCELERATED");
    }

    [Fact]
    public void Calculate_JulyCourseAt80PercentProgress_ShouldCloseEnrollmentGate()
    {
        var course = new Course
        {
            CourseId = Guid.NewGuid(),
            Code = "KHOA1_T7",
            Name = "Khóa 1 Mở Từ Tháng 7",
            TotalSessions = 40,
            PricePerSession = 10000m,
            TuitionFee = 400000m,
            MaxEnrollmentProgressPct = 30.00m,
            IsActive = true
        };

        var suggested = new SuggestedCourseDto(
            Guid.NewGuid(), "KHOA2_2026", "Khóa 2 Mới", 0m, 400000m, 40, 10000m);

        var quote = TuitionQuoteCalculator.Calculate(
            Guid.NewGuid(),
            course,
            new CourseProgressMetrics(32, 40, null, null, DateOnly.FromDateTime(DateTime.UtcNow)),
            Array.Empty<CourseSkillAssessmentItem>(),
            suggestedCourse: suggested);

        quote.CourseProgressPct.Should().Be(80m);
        quote.IsEnrollmentClosed.Should().BeTrue();
        quote.BlockReason.Should().Contain("80%").And.Contain("30%");
        quote.PassedSessions.Should().Be(32);
        quote.RemainingSessions.Should().Be(8);
        quote.DiscountAmount.Should().Be(320000m);
        quote.FinalAmount.Should().Be(80000m);
        quote.SuggestedCourse.Should().NotBeNull();
        quote.SuggestedCourse!.Code.Should().Be("KHOA2_2026");
    }

    [Fact]
    public void Calculate_MidCourseJoinAt20Percent_ShouldDeductPassedSessionsOnlyWithoutVideoOrExemptions()
    {
        // Lớp đã chạy 8/40 buổi (20% <= 30%): trừ thẳng 8 buổi đã qua (80.000đ),
        // không tính miễn giảm 85% và không thu thêm tiền video record => đóng đúng 32 * 10.000 = 320.000đ.
        var course = new Course
        {
            CourseId = Guid.NewGuid(),
            Code = "KHOA_20PCT",
            Name = "Khóa Đang Chạy 20%",
            TotalSessions = 40,
            PricePerSession = 10000m,
            TuitionFee = 400000m,
            MaxEnrollmentProgressPct = 30.00m,
            IsActive = true
        };

        var skills = new List<CourseSkillAssessmentItem>();
        for (int i = 0; i < 40; i++)
        {
            double mastery = i < 8 ? (i < 3 ? 0.40 : 0.90) : (i < 14 ? 0.90 : 0.60);
            skills.Add(new CourseSkillAssessmentItem(Guid.NewGuid(), $"Skill {i + 1}", StudentKMeansClusterer.CodeLang, mastery));
        }

        var quote = TuitionQuoteCalculator.Calculate(
            Guid.NewGuid(),
            course,
            new CourseProgressMetrics(8, 40, null, null, DateOnly.FromDateTime(DateTime.UtcNow)),
            skills);

        quote.IsEnrollmentClosed.Should().BeFalse();
        quote.CourseProgressPct.Should().Be(20m);
        quote.PassedSessions.Should().Be(8);
        quote.RemainingSessions.Should().Be(32);
        quote.ExemptSessions.Should().Be(0);
        quote.MakeupSessions.Should().Be(0);
        quote.PayableSessions.Should().Be(32);
        quote.MakeupUnitPrice.Should().Be(0m);
        quote.DiscountAmount.Should().Be(80000m);
        quote.FinalAmount.Should().Be(320000m);
    }

    [Fact]
    public void Calculate_MidCourseJoinAt30Percent_ShouldDeduct12ElapsedSessionsAndCharge280000()
    {
        // Khóa Đợt 1 đã qua 30% (12 buổi): trừ thẳng 120.000đ, chỉ thu 28 buổi còn lại = 280.000đ.
        // Khóa mới Đợt 2 (0%): nguyên giá 400.000đ.
        var course = new Course
        {
            CourseId = Guid.NewGuid(),
            Code = "KHOA_THUC_TE",
            Name = "Luyện thi ĐGNL",
            TotalSessions = 40,
            PricePerSession = 10000m,
            TuitionFee = 400000m,
            MaxEnrollmentProgressPct = 30.00m,
            ExemptMasteryThreshold = 0.85m,
            IsActive = true
        };

        var skills = new List<CourseSkillAssessmentItem>();
        for (int i = 0; i < 5; i++)
            skills.Add(new CourseSkillAssessmentItem(Guid.NewGuid(), $"Mastered {i + 1}", StudentKMeansClusterer.CodeLang, 0.98));
        for (int i = 0; i < 15; i++)
            skills.Add(new CourseSkillAssessmentItem(Guid.NewGuid(), $"Weak {i + 1}", StudentKMeansClusterer.CodeMath, 0.05));
        for (int i = 0; i < 60; i++)
            skills.Add(new CourseSkillAssessmentItem(Guid.NewGuid(), $"Unassessed {i + 1}", StudentKMeansClusterer.CodeNatSci, null));

        var freshQuote = TuitionQuoteCalculator.Calculate(
            Guid.NewGuid(),
            course,
            new CourseProgressMetrics(0, 40, null, null, DateOnly.FromDateTime(DateTime.UtcNow)),
            skills);

        freshQuote.ExemptSessions.Should().Be(0);
        freshQuote.MakeupSessions.Should().Be(0);
        freshQuote.PayableSessions.Should().Be(40);
        freshQuote.DiscountAmount.Should().Be(0m);
        freshQuote.FinalAmount.Should().Be(400000m);
        freshQuote.ExemptSkills.Should().BeEmpty();

        var midQuote = TuitionQuoteCalculator.Calculate(
            Guid.NewGuid(),
            course,
            new CourseProgressMetrics(12, 40, null, null, DateOnly.FromDateTime(DateTime.UtcNow)),
            skills);

        midQuote.PassedSessions.Should().Be(12);
        midQuote.RemainingSessions.Should().Be(28);
        midQuote.ExemptSessions.Should().Be(0);
        midQuote.MakeupSessions.Should().Be(0);
        midQuote.PayableSessions.Should().Be(28);
        midQuote.MakeupUnitPrice.Should().Be(0m);
        midQuote.FinalAmount.Should().Be(280000m);
        midQuote.DiscountAmount.Should().Be(120000m);
        midQuote.ExemptSkills.Should().BeEmpty();
        midQuote.MakeupSkills.Should().BeEmpty();
    }

    [Fact]
    public void ResolveEffectiveDiagnosticMastery_WhenDiagnosticHeatmapShrunk_ShouldUseDirectAccuracyWhilePreservingQuizUpdates()
    {
        TuitionQuoteCalculator.ResolveEffectiveDiagnosticMastery(0.2017, "DIAGNOSTIC", 0.98)
            .Should().Be(0.98);
        TuitionQuoteCalculator.ResolveEffectiveDiagnosticMastery(0.3084, "DIAGNOSTIC", 0.05)
            .Should().Be(0.05);
        TuitionQuoteCalculator.ResolveEffectiveDiagnosticMastery(0.91, "ADAPTIVE_QUIZ", 0.05)
            .Should().Be(0.91);
    }

    [Fact]
    public async Task CreatePaymentLink_WhenCourseOver30Percent_ShouldRejectEnrollmentClosed()
    {
        var paymentRepoMock = new Mock<IPaymentRepository>();
        var payOsMock = new Mock<IPayOsPaymentService>();
        var quoteServiceMock = new Mock<ITuitionQuoteService>();
        var loggerMock = new Mock<ILogger<CreatePaymentLinkCommandHandler>>();

        var courseId = Guid.NewGuid();
        var studentId = Guid.NewGuid();

        paymentRepoMock.Setup(r => r.GetCourseByIdAsync(courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Course { CourseId = courseId, Name = "Khóa Tháng 7", Code = "K7", IsActive = true, TuitionFee = 400000m });
        paymentRepoMock.Setup(r => r.GetActiveRegistrationAsync(studentId, courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CourseRegistration?)null);

        quoteServiceMock.Setup(q => q.CalculateQuoteAsync(studentId, courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TuitionQuoteResponseDto(
                studentId, courseId, "K7", "Khóa Tháng 7",
                IsEnrollmentClosed: true,
                BlockReason: "Khóa đã chạy 80% tiến độ (vượt ngưỡng 30%).",
                SuggestedCourse: null,
                CourseProgressPct: 80m, TotalSessions: 40, PassedSessions: 32, RemainingSessions: 8,
                ExemptSessions: 0, MakeupSessions: 0, PayableSessions: 0,
                UnitPrice: 10000m, OriginalAmount: 400000m, DiscountAmount: 0m, FinalAmount: 0m,
                MaxEnrollmentProgressPct: 30m, ExemptMasteryThreshold: 0.85m,
                HasDiagnosticBaseline: true, AssessedSkillCount: 10,
                ExemptSkills: Array.Empty<TuitionSkillItemDto>(),
                MakeupSkills: Array.Empty<TuitionSkillItemDto>(),
                PlacementPreview: null));

        var handler = new CreatePaymentLinkCommandHandler(
            paymentRepoMock.Object, payOsMock.Object, loggerMock.Object, quoteServiceMock.Object);

        var result = await handler.Handle(
            new CreatePaymentLinkCommand(studentId, Guid.NewGuid(), courseId, "https://ret", "https://can"),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Course.EnrollmentClosed");
        payOsMock.Verify(p => p.CreatePaymentLinkAsync(
            It.IsAny<long>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreatePaymentLink_WithDynamicQuote_ShouldLockQuoteSnapshotAndChargeFinalAmount()
    {
        var paymentRepoMock = new Mock<IPaymentRepository>();
        var payOsMock = new Mock<IPayOsPaymentService>();
        var quoteServiceMock = new Mock<ITuitionQuoteService>();
        var loggerMock = new Mock<ILogger<CreatePaymentLinkCommandHandler>>();

        var courseId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        Payment? capturedPayment = null;

        paymentRepoMock.Setup(r => r.GetCourseByIdAsync(courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Course { CourseId = courseId, Name = "Khóa 2 Mới", Code = "K2", IsActive = true, TuitionFee = 400000m, TotalSessions = 40, PricePerSession = 10000m });
        paymentRepoMock.Setup(r => r.AddPaymentAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .Callback<Payment, CancellationToken>((p, _) => capturedPayment = p)
            .Returns(Task.CompletedTask);

        quoteServiceMock.Setup(q => q.CalculateQuoteAsync(studentId, courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TuitionQuoteResponseDto(
                studentId, courseId, "K2", "Khóa Đang Chạy 30%",
                IsEnrollmentClosed: false, BlockReason: null, SuggestedCourse: null,
                CourseProgressPct: 30m, TotalSessions: 40, PassedSessions: 12, RemainingSessions: 28,
                ExemptSessions: 0, MakeupSessions: 0, PayableSessions: 28,
                UnitPrice: 10000m, OriginalAmount: 400000m, DiscountAmount: 120000m, FinalAmount: 280000m,
                MaxEnrollmentProgressPct: 30m, ExemptMasteryThreshold: 0m,
                HasDiagnosticBaseline: true, AssessedSkillCount: 40,
                ExemptSkills: Array.Empty<TuitionSkillItemDto>(),
                MakeupSkills: Array.Empty<TuitionSkillItemDto>(),
                PlacementPreview: null,
                MakeupUnitPrice: 0m));

        payOsMock.Setup(p => p.CreatePaymentLinkAsync(
                It.IsAny<long>(), 280000m, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((long code, decimal _, string _, string _, string _, CancellationToken _) =>
                new PaymentLinkResultDto(code, "https://pay.payos.vn/web/abc", "link-1", "PENDING", null));

        var handler = new CreatePaymentLinkCommandHandler(
            paymentRepoMock.Object, payOsMock.Object, loggerMock.Object, quoteServiceMock.Object);

        var result = await handler.Handle(
            new CreatePaymentLinkCommand(studentId, studentId, courseId, "https://ret", "https://can", TargetScore: 950),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Amount.Should().Be(280000m);
        result.Value.PayableSessions.Should().Be(28);
        result.Value.ExemptSessions.Should().Be(0);

        capturedPayment.Should().NotBeNull();
        capturedPayment!.Amount.Should().Be(280000m);
        capturedPayment.ExemptSessions.Should().Be(0);
        capturedPayment.PayableSessions.Should().Be(28);
        capturedPayment.TargetScore.Should().Be(950);
    }

    [Fact]
    public async Task ProcessPayOsWebhook_WhenAmountMismatchesLockedQuote_ShouldRollback()
    {
        var paymentRepoMock = new Mock<IPaymentRepository>();
        var roadmapRepoMock = new Mock<ILearningRoadmapRepository>();
        var submissionRepoMock = new Mock<IExamSubmissionRepository>();
        var payOsMock = new Mock<IPayOsPaymentService>();
        var mediatorMock = new Mock<ISender>();
        var loggerMock = new Mock<ILogger<ProcessPayOsWebhookCommandHandler>>();
        var txMock = new Mock<IExecutionTransaction>();

        long orderCode = 99887766L;
        paymentRepoMock.Setup(r => r.BeginTransactionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(txMock.Object);
        paymentRepoMock.Setup(r => r.GetByOrderCodeAsync(orderCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Payment { OrderCode = orderCode, Amount = 9600000m, Status = "PENDING" });

        payOsMock.Setup(s => s.VerifyWebhookDataAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerifyWebhookResultDto(true, new PayOsWebhookDataDto(
                orderCode, 100000, "VEVAL", "123", "REF", "2026-12-04", null, null, null), "{}", null));

        var handler = new ProcessPayOsWebhookCommandHandler(
            paymentRepoMock.Object, roadmapRepoMock.Object, submissionRepoMock.Object, payOsMock.Object, mediatorMock.Object, loggerMock.Object);

        var res = await handler.Handle(new ProcessPayOsWebhookCommand("{}", "127.0.0.1"), CancellationToken.None);

        res.IsFailure.Should().BeTrue();
        res.Error.Code.Should().Be("PayOS.AmountMismatch");
        txMock.Verify(t => t.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessPayOsWebhook_WhenSuccess_ShouldUseKMeansPlacementAndSyncTargetScore()
    {
        var paymentRepoMock = new Mock<IPaymentRepository>();
        var roadmapRepoMock = new Mock<ILearningRoadmapRepository>();
        var submissionRepoMock = new Mock<IExamSubmissionRepository>();
        var payOsMock = new Mock<IPayOsPaymentService>();
        var mediatorMock = new Mock<ISender>();
        var quoteServiceMock = new Mock<ITuitionQuoteService>();
        var loggerMock = new Mock<ILogger<ProcessPayOsWebhookCommandHandler>>();
        var txMock = new Mock<IExecutionTransaction>();

        long orderCode = 11223344L;
        var studentId = Guid.NewGuid();
        var courseId = Guid.NewGuid();
        var regId = Guid.NewGuid();
        var kmeansClassId = Guid.NewGuid();
        ClassEnrollment? savedEnrollment = null;

        paymentRepoMock.Setup(r => r.BeginTransactionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(txMock.Object);
        paymentRepoMock.Setup(r => r.GetByOrderCodeAsync(orderCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Payment { OrderCode = orderCode, RegistrationId = regId, Amount = 9600000m, TargetScore = 920, Status = "PENDING" });
        paymentRepoMock.Setup(r => r.GetRegistrationByIdAsync(regId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CourseRegistration { RegistrationId = regId, StudentId = studentId, CourseId = courseId, Status = "PENDING_PAYMENT" });
        paymentRepoMock.Setup(r => r.GetCourseByIdAsync(courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Course { CourseId = courseId, DurationWeeks = 14 });
        paymentRepoMock.Setup(r => r.AddClassEnrollmentAsync(It.IsAny<ClassEnrollment>(), It.IsAny<CancellationToken>()))
            .Callback<ClassEnrollment, CancellationToken>((e, _) => savedEnrollment = e)
            .Returns(Task.CompletedTask);

        quoteServiceMock.Setup(q => q.SelectBestClassByKMeansAsync(studentId, courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Class { ClassId = kmeansClassId, CourseId = courseId, Name = "Lớp Toán - Tăng tốc (K-Means C2)" });

        payOsMock.Setup(s => s.VerifyWebhookDataAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerifyWebhookResultDto(true, new PayOsWebhookDataDto(
                orderCode, 9600000, "VEVAL", "123", "REF", "2026-12-04", "TPBANK", "KHANH VY", "0001"), "{}", null));

        var handler = new ProcessPayOsWebhookCommandHandler(
            paymentRepoMock.Object, roadmapRepoMock.Object, submissionRepoMock.Object, payOsMock.Object, mediatorMock.Object, loggerMock.Object, quoteServiceMock.Object);

        var res = await handler.Handle(new ProcessPayOsWebhookCommand("{}", "127.0.0.1"), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        savedEnrollment.Should().NotBeNull();
        savedEnrollment!.ClassId.Should().Be(kmeansClassId);
        quoteServiceMock.Verify(q => q.SyncStudentTargetScoreAsync(studentId, 920, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GenerateRoadmap_WhenSkillsAbove85Percent_ShouldPruneAndMarkCompletedStatusSafely()
    {
        var submissionRepo = new Mock<IExamSubmissionRepository>();
        var profileRepo = new Mock<ILearningProfileRepository>();
        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        var heatmapRepo = new Mock<IClassHeatmapRepository>();
        var contentClient = new Mock<IContentGrpcClient>();
        var identityClient = new Mock<IIdentityGrpcClient>();
        var logger = new Mock<ILogger<GenerateRoadmapCommandHandler>>();

        var studentId = Guid.NewGuid();
        var subId = Guid.NewGuid();
        var examId = Guid.NewGuid();
        var strongSkill = Guid.NewGuid();
        var weakSkill = Guid.NewGuid();
        var qStrong = Guid.NewGuid();
        var qWeak = Guid.NewGuid();
        LearningRoadmap? savedRoadmap = null;

        submissionRepo.Setup(r => r.GetByIdAsync(subId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExamSubmission
            {
                SubmissionId = subId,
                ExamId = examId,
                StudentId = studentId,
                Status = "COMPLETED",
                Answers = new List<SubmissionAnswer>
                {
                    new() { QuestionId = qStrong, IsCorrect = true },
                    new() { QuestionId = qWeak, IsCorrect = false }
                }
            });
        profileRepo.Setup(r => r.GetByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LearningProfile>
            {
                new() { StudentId = studentId, SkillId = strongSkill, MasteryScore = 0.92 },
                new() { StudentId = studentId, SkillId = weakSkill, MasteryScore = 0.35 }
            });
        heatmapRepo.Setup(r => r.GetHeatmapsByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ClassSkillHeatmap>());
        identityClient.Setup(i => i.GetStudentProfileAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, null, null, 900));
        contentClient.Setup(c => c.GetSkillsTreeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SkillTreeNodeDto>
            {
                new(strongSkill, "Dạng vững >=85%", 0.5, Array.Empty<Guid>(), DomainCode: "DOM_MATH", Level: "PATTERN", ChapterName: "C1", LessonName: "B1", SubjectName: "Toán"),
                new(weakSkill, "Dạng yếu", 0.5, Array.Empty<Guid>(), DomainCode: "DOM_MATH", Level: "PATTERN", ChapterName: "C1", LessonName: "B2", SubjectName: "Toán")
            });
        contentClient.Setup(c => c.GetExamAnswerKeysAsync(examId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ExamQuestionKeyDto>
            {
                [qStrong] = new ExamQuestionKeyDto(qStrong, 1, "A", strongSkill.ToString(), 1, DomainCode: "DOM_MATH"),
                [qWeak] = new ExamQuestionKeyDto(qWeak, 2, "A", weakSkill.ToString(), 1, DomainCode: "DOM_MATH")
            });
        roadmapRepo.Setup(r => r.AddAsync(It.IsAny<LearningRoadmap>(), It.IsAny<CancellationToken>()))
            .Callback<LearningRoadmap, CancellationToken>((rm, _) => savedRoadmap = rm)
            .Returns(Task.CompletedTask);

        var handler = new GenerateRoadmapCommandHandler(
            submissionRepo.Object,
            profileRepo.Object,
            roadmapRepo.Object,
            heatmapRepo.Object,
            contentClient.Object,
            identityClient.Object,
            new TarjanCycleDetector(),
            new TopologicalSorter(),
            new MilestoneBinder(),
            logger.Object);

        var res = await handler.Handle(new GenerateRoadmapCommand(studentId, subId, DateTime.UtcNow.AddDays(90), 2), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        savedRoadmap.Should().NotBeNull();
        savedRoadmap!.IsPruned.Should().BeTrue();
        savedRoadmap.CompletedMilestones.Should().Be(1);
        var prunedNode = savedRoadmap.Nodes.Single(n => n.SkillId == strongSkill);
        prunedNode.IsPruned.Should().BeTrue();
        prunedNode.Status.Should().Be("COMPLETED");
        var weakNode = savedRoadmap.Nodes.Single(n => n.SkillId == weakSkill);
        weakNode.IsPruned.Should().BeFalse();
    }

    [Fact]
    public async Task GetPaymentStatus_WhenPayOsReturnsPascalCasePaid_ShouldActivateAndSyncTargetScore()
    {
        var paymentRepoMock = new Mock<IPaymentRepository>();
        var roadmapRepoMock = new Mock<ILearningRoadmapRepository>();
        var submissionRepoMock = new Mock<IExamSubmissionRepository>();
        var payOsMock = new Mock<IPayOsPaymentService>();
        var mediatorMock = new Mock<ISender>();
        var quoteServiceMock = new Mock<ITuitionQuoteService>();

        long orderCode = 900917191061279L;
        var studentId = Guid.NewGuid();
        var courseId = Guid.NewGuid();
        var regId = Guid.NewGuid();
        var classId = Guid.NewGuid();

        var payment = new Payment { OrderCode = orderCode, RegistrationId = regId, Amount = 292000m, TargetScore = 900, Status = "PENDING" };
        var registration = new CourseRegistration { RegistrationId = regId, StudentId = studentId, CourseId = courseId, Status = "PENDING_PAYMENT" };

        paymentRepoMock.Setup(r => r.GetByOrderCodeAsync(orderCode, It.IsAny<CancellationToken>())).ReturnsAsync(payment);
        paymentRepoMock.Setup(r => r.GetRegistrationByIdAsync(regId, It.IsAny<CancellationToken>())).ReturnsAsync(registration);
        paymentRepoMock.Setup(r => r.GetCourseByIdAsync(courseId, It.IsAny<CancellationToken>())).ReturnsAsync(new Course { CourseId = courseId, Name = "Đợt 1", DurationWeeks = 14 });
        paymentRepoMock.Setup(r => r.GetEnrollmentByStudentIdAsync(studentId, It.IsAny<CancellationToken>())).ReturnsAsync((ClassEnrollment?)null);
        quoteServiceMock.Setup(q => q.SelectBestClassByKMeansAsync(studentId, courseId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Class { ClassId = classId, CourseId = courseId, Name = "Toán & Tư duy Logic - Cơ bản 01" });
        payOsMock.Setup(p => p.GetPaymentLinkInformationAsync(orderCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PaymentLinkResultDto(orderCode, null, "link-1", "Paid", null));

        var handler = new GetPaymentStatusQueryHandler(
            paymentRepoMock.Object,
            roadmapRepoMock.Object,
            submissionRepoMock.Object,
            payOsMock.Object,
            mediatorMock.Object,
            quoteServiceMock.Object);

        var result = await handler.Handle(new GetPaymentStatusQuery(orderCode), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be("SUCCESS");
        registration.Status.Should().Be("ACTIVE");
        quoteServiceMock.Verify(q => q.SyncStudentTargetScoreAsync(studentId, 900, It.IsAny<CancellationToken>()), Times.Once);
        paymentRepoMock.Verify(r => r.AddClassEnrollmentAsync(It.Is<ClassEnrollment>(e => e.ClassId == classId && e.StudentId == studentId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void TuitionQuoteCalculator_WhenTuitionFeeUpdatedWhilePricePerSessionIsStale_ShouldDeriveConsistentUnitPriceAndQuote()
    {
        var course = new Course
        {
            CourseId = Guid.NewGuid(),
            Code = "TD-DOT-1",
            Name = "Học phí Luyện thi ĐGNL Đợt 1 (Thủ Đức)",
            TotalSessions = 40,
            PricePerSession = 10000m,
            TuitionFee = 800000m,
            ProgressOverridePct = 30m,
            MaxEnrollmentProgressPct = 30m
        };

        var quote = TuitionQuoteCalculator.Calculate(
            Guid.NewGuid(),
            course,
            progressMetrics: null,
            orderedSkills: Array.Empty<CourseSkillAssessmentItem>());

        quote.UnitPrice.Should().Be(20000m);
        quote.OriginalAmount.Should().Be(800000m);
        quote.PassedSessions.Should().Be(12);
        quote.RemainingSessions.Should().Be(28);
        quote.FinalAmount.Should().Be(560000m);
        quote.DiscountAmount.Should().Be(240000m);

        var nonDivisibleFreshCourse = new Course
        {
            CourseId = Guid.NewGuid(),
            Code = "TD-DOT-2",
            Name = "Học phí Luyện thi ĐGNL Đợt 2",
            TotalSessions = 30,
            PricePerSession = 10000m,
            TuitionFee = 500000m,
            ProgressOverridePct = 0m,
            MaxEnrollmentProgressPct = 30m
        };

        var freshQuote = TuitionQuoteCalculator.Calculate(
            Guid.NewGuid(),
            nonDivisibleFreshCourse,
            progressMetrics: null,
            orderedSkills: Array.Empty<CourseSkillAssessmentItem>());

        freshQuote.UnitPrice.Should().Be(16667m);
        freshQuote.OriginalAmount.Should().Be(500000m);
        freshQuote.FinalAmount.Should().Be(500000m);
        freshQuote.DiscountAmount.Should().Be(0m);
    }
}
