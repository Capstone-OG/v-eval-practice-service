using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.Analytics.Queries.GetParentDashboard;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ConfirmCounseling;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.EscalateAlert;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ResolveAlert;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ScheduleCounseling;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Queries.GetAlertsDashboard;
using V_Eval_Practice_Service.Domain.Entities;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Features.EarlyWarnings;

public class EarlyWarningCounselingTests
{
    [Fact]
    public async Task CounselingLifecycle_Escalate_Schedule_ConfirmParent_Resolve_ShouldPersistStateAccurately()
    {
        var alertId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var teacherId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var otherParentId = Guid.NewGuid();

        var alert = new SystemAlert
        {
            AlertId = alertId,
            StudentId = studentId,
            AlertType = "YELLOW",
            Message = "Học 2,5/10 giờ/tuần, tụt 85 điểm.",
            CreatedAt = DateTime.UtcNow.AddDays(-2)
        };

        var alertRepo = new Mock<ISystemAlertRepository>();
        alertRepo.Setup(r => r.GetByIdAsync(alertId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(alert);
        alertRepo.Setup(r => r.UpdateAsync(It.IsAny<SystemAlert>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var identityGrpc = new Mock<IIdentityGrpcClient>();
        identityGrpc.Setup(x => x.GetParentStudentsAsync(parentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, string, string, string, string, int)>
            {
                (studentId, "Huỳnh Tấn Đạt", "dat@example.com", "c1", "THPT ABC", 900)
            });
        identityGrpc.Setup(x => x.GetParentStudentsAsync(otherParentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, string, string, string, string, int)>
            {
                (Guid.NewGuid(), "Học sinh khác", "other@example.com", "c1", "THPT XYZ", 850)
            });

        // 1. Giảng viên bàn giao lên Quản lý cơ sở
        var escalateHandler = new EscalateAlertCommandHandler(alertRepo.Object);
        var escalateRes = await escalateHandler.Handle(
            new EscalateAlertCommand(alertId, teacherId, new EscalateAlertRequestDto
            {
                Notes = "Em vắng 2 buổi liên tiếp và bị gắn cờ thi thử."
            }),
            CancellationToken.None);

        escalateRes.IsSuccess.Should().BeTrue();
        alert.AlertType.Should().Be("RED");
        alert.EscalatedBy.Should().Be(teacherId);
        alert.EscalatedAt.Should().NotBeNull();
        alert.ResolvedAt.Should().BeNull();

        // 2. Quản lý cơ sở đặt lịch Họp 3 bên
        var scheduleHandler = new ScheduleCounselingCommandHandler(alertRepo.Object);
        var scheduleRes = await scheduleHandler.Handle(
            new ScheduleCounselingCommand(alertId, managerId, new ScheduleCounselingRequestDto
            {
                CounselingDate = DateTime.UtcNow.AddDays(2),
                CounselingFormat = "ONLINE",
                CounselingLocation = "Google Meet: meet.google.com/abc-xyz",
                ProposedTargetScore = 880,
                MentorNotes = "Họp 3 bên thống nhất lịch ôn."
            }),
            CancellationToken.None);

        scheduleRes.IsSuccess.Should().BeTrue();
        scheduleRes.Value.CounselingFormat.Should().Be("ONLINE");
        scheduleRes.Value.CounselingStatus.Should().Be("PENDING_PARENT_CONFIRM");
        alert.CounselingStatus.Should().Be("PENDING_PARENT_CONFIRM");
        alert.ResolvedAt.Should().BeNull();

        // 3a. Phụ huynh không liên kết bị từ chối xác nhận
        var confirmHandler = new ConfirmCounselingCommandHandler(alertRepo.Object, identityGrpc.Object);
        var forbiddenRes = await confirmHandler.Handle(
            new ConfirmCounselingCommand(alertId, otherParentId, true, new ConfirmCounselingRequestDto
            {
                ParentNotes = "Xác nhận nhầm"
            }),
            CancellationToken.None);
        forbiddenRes.IsSuccess.Should().BeFalse();

        // 3b. Phụ huynh đúng xác nhận tham gia
        var confirmRes = await confirmHandler.Handle(
            new ConfirmCounselingCommand(alertId, parentId, true, new ConfirmCounselingRequestDto
            {
                StudentId = studentId,
                ParentNotes = "Gia đình xác nhận tham dự đúng giờ."
            }),
            CancellationToken.None);

        confirmRes.IsSuccess.Should().BeTrue();
        alert.CounselingStatus.Should().Be("PARENT_CONFIRMED");
        alert.ParentConfirmedAt.Should().NotBeNull();
        alert.ParentNotes.Should().Be("Gia đình xác nhận tham dự đúng giờ.");

        // 4. Đóng hồ sơ sau buổi họp
        var resolveHandler = new ResolveAlertCommandHandler(alertRepo.Object);
        var resolveRes = await resolveHandler.Handle(
            new ResolveAlertCommand(alertId, managerId, new ResolveAlertRequestDto
            {
                ResolutionNotes = "Đã họp 3 bên xong, chốt lại mục tiêu 880 điểm."
            }),
            CancellationToken.None);

        resolveRes.IsSuccess.Should().BeTrue();
        alert.CounselingStatus.Should().Be("COMPLETED");
        alert.ResolvedAt.Should().NotBeNull();
    }

    [Fact]
    public void EarlyWarningTierEvaluator_ShouldClassifyAll3QuantitativeTiersCorrectly()
    {
        // Cấp 1 (Nhắc nhở nhẹ): 7.0/10h = 70%, điểm đạt mục tiêu
        var tier1 = EarlyWarningTierEvaluator.Evaluate(new EarlyWarningEvaluationInput(
            StudyHours7Days: 7.0,
            StudyHoursPrev7Days: 8.5,
            CommittedWeeklyHours: 10.0,
            PredictedScore: 905,
            TargetScore: 900,
            ReadinessIndex: 72.0,
            AttendanceRatePct: 90.0,
            FlaggedExamsCount: 0));
        tier1.Tier.Should().Be(1);
        tier1.AlertType.Should().Be("YELLOW");
        tier1.CommitmentPct.Should().Be(70.0);

        // Cấp 2 (Nguy cơ trung bình): 5.0/10h = 50% hoặc hụt 55 điểm
        var tier2 = EarlyWarningTierEvaluator.Evaluate(new EarlyWarningEvaluationInput(
            StudyHours7Days: 5.0,
            StudyHoursPrev7Days: 7.0,
            CommittedWeeklyHours: 10.0,
            PredictedScore: 865,
            TargetScore: 920,
            ReadinessIndex: 62.0,
            AttendanceRatePct: 80.0,
            FlaggedExamsCount: 0));
        tier2.Tier.Should().Be(2);
        tier2.AlertType.Should().Be("UNREALISTIC_GOAL");
        tier2.DeficitScore.Should().Be(55);

        // Cấp 3 (Nghiêm trọng): 2.5/10h = 25% 2 tuần liên tiếp + tụt 85đ + cờ thi thử
        var tier3 = EarlyWarningTierEvaluator.Evaluate(new EarlyWarningEvaluationInput(
            StudyHours7Days: 2.5,
            StudyHoursPrev7Days: 3.0,
            CommittedWeeklyHours: 10.0,
            PredictedScore: 815,
            TargetScore: 900,
            ReadinessIndex: 48.0,
            AttendanceRatePct: 25.0,
            FlaggedExamsCount: 1));
        tier3.Tier.Should().Be(3);
        tier3.AlertType.Should().Be("RED");
        tier3.ReasonMessage.Should().Contain("2 tuần liên tiếp");
        tier3.ReasonMessage.Should().Contain("cờ vi phạm");

        // An toàn (GREEN)
        var safe = EarlyWarningTierEvaluator.Evaluate(new EarlyWarningEvaluationInput(
            StudyHours7Days: 9.0,
            StudyHoursPrev7Days: 9.5,
            CommittedWeeklyHours: 10.0,
            PredictedScore: 930,
            TargetScore: 900,
            ReadinessIndex: 82.0,
            AttendanceRatePct: 95.0,
            FlaggedExamsCount: 0));
        safe.Tier.Should().Be(0);
        safe.AlertType.Should().Be("GREEN");
    }

    [Fact]
    public async Task GetAlertsDashboard_ShouldAttachRealQuantitativeMetricsPerStudent()
    {
        var studentId = Guid.NewGuid();
        var alertRepo = new Mock<ISystemAlertRepository>();
        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        var predictionRepo = new Mock<IScorePredictionRepository>();
        var identityGrpc = new Mock<IIdentityGrpcClient>();
        var activityRepo = new Mock<IStudentActivityRepository>();
        var examSubmissionRepo = new Mock<IExamSubmissionRepository>();

        alertRepo.Setup(r => r.GetAllAlertsAsync(null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SystemAlert>
            {
                new SystemAlert
                {
                    AlertId = Guid.NewGuid(),
                    StudentId = studentId,
                    AlertType = "RED",
                    Message = "Thiếu giờ học & bị gắn cờ thi thử",
                    CreatedAt = DateTime.UtcNow
                }
            });
        predictionRepo.Setup(r => r.GetLatestByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScorePrediction { StudentId = studentId, PredictedScore = 815, TargetScore = 900, DeficitScore = 85 });
        identityGrpc.Setup(x => x.GetStudentNamesAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { { studentId, "Huỳnh Tấn Đạt" } });
        identityGrpc.Setup(x => x.GetStudentWeeklyCommittedHoursAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10.0);
        activityRepo.Setup(r => r.GetStudyHoursBatchAsync(It.IsAny<IEnumerable<Guid>>(), 7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, double> { { studentId, 2.5 } });
        activityRepo.Setup(r => r.GetAttendanceRateBatchAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, double?> { { studentId, 25.0 } });
        examSubmissionRepo.Setup(r => r.GetFlaggedCountBatchAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, int> { { studentId, 1 } });

        var handler = new GetAlertsDashboardQueryHandler(
            alertRepo.Object,
            enrollmentRepo.Object,
            predictionRepo.Object,
            identityGrpc.Object,
            activityRepo.Object,
            examSubmissionRepo.Object);

        var res = await handler.Handle(new GetAlertsDashboardQuery(null, null, null, null), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Alerts.Should().ContainSingle();
        var item = res.Value.Alerts[0];
        item.WeeklyStudyHours.Should().Be(2.5);
        item.CommittedStudyHours.Should().Be(10.0);
        item.StudyCommitmentPct.Should().Be(25.0);
        item.AttendanceRate.Should().Be(25.0);
        item.FlaggedSubmissionsCount.Should().Be(1);
        item.AlertTier.Should().Be(3);
    }

    [Fact]
    public async Task StudentAccessResolver_WhenParentRequestsLinkedChild_ShouldReturnChildIdAndRejectUnlinkedChild()
    {
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();

        var identityGrpc = new Mock<IIdentityGrpcClient>();
        identityGrpc.Setup(x => x.GetParentStudentsAsync(parentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, string, string, string, string, int)>
            {
                (childId, "Trịnh Thảo Vy", "vytt@veval.edu.vn", "c1", "THPT Thủ Đức", 880)
            });

        // Parent xem dữ liệu của con ruột -> cho phép và trả về childId (không lấy parentId!)
        var (okAllowed, resolvedChild) = await StudentAccessResolver.ResolveTargetStudentIdAsync(
            callerUserId: parentId,
            isStudentOnly: false,
            isTeacherOnly: false,
            hasElevatedRole: false,
            isParent: true,
            explicitStudentId: childId,
            identityGrpc: identityGrpc.Object);

        okAllowed.Should().BeTrue();
        resolvedChild.Should().Be(childId);

        // Parent xem dữ liệu học sinh không liên kết -> bị từ chối (403 Forbidden)
        var (strangerAllowed, _) = await StudentAccessResolver.ResolveTargetStudentIdAsync(
            callerUserId: parentId,
            isStudentOnly: false,
            isTeacherOnly: false,
            hasElevatedRole: false,
            isParent: true,
            explicitStudentId: strangerId,
            identityGrpc: identityGrpc.Object);

        strangerAllowed.Should().BeFalse();

        // Student khác cố xem chéo -> bị từ chối
        var (studentSpyAllowed, _) = await StudentAccessResolver.ResolveTargetStudentIdAsync(
            callerUserId: strangerId,
            isStudentOnly: true,
            isTeacherOnly: false,
            hasElevatedRole: false,
            isParent: false,
            explicitStudentId: childId,
            identityGrpc: identityGrpc.Object);

        studentSpyAllowed.Should().BeFalse();
    }

    [Fact]
    public async Task GetParentDashboard_ShouldSurfaceTargetScoreCommittedHoursAndRealOpenSystemAlert()
    {
        var parentId = Guid.NewGuid();
        var studentId = Guid.NewGuid();

        var identityGrpc = new Mock<IIdentityGrpcClient>();
        identityGrpc.Setup(x => x.GetParentStudentsAsync(parentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, string, string, string, string, int)>
            {
                (studentId, "Trịnh Thảo Vy", "vytt@veval.edu.vn", "c1", "THPT Thủ Đức", 880)
            });
        identityGrpc.Setup(x => x.GetStudentWeeklyCommittedHoursAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(11.2);

        var activityRepo = new Mock<IStudentActivityRepository>();
        activityRepo.Setup(r => r.GetReadinessMetricAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StudentReadinessMetric { StudentId = studentId, ExamReadinessIndex = 71.15, ReadinessTier = "ACCELERATING" });
        activityRepo.Setup(r => r.CalculateStudyHoursInPastDaysAsync(studentId, 7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1.5);
        activityRepo.Setup(r => r.CalculateCurrentStreakAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var enrollmentRepo = new Mock<IClassEnrollmentRepository>();
        var roadmapRepo = new Mock<ILearningRoadmapRepository>();
        roadmapRepo.Setup(r => r.GetLatestByStudentIdAsync(studentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LearningRoadmap { RoadmapId = Guid.NewGuid(), StudentId = studentId, TargetScore = 880 });

        var alertRepo = new Mock<ISystemAlertRepository>();
        alertRepo.Setup(r => r.GetByStudentIdAsync(studentId, false, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SystemAlert>
            {
                new SystemAlert
                {
                    AlertId = Guid.NewGuid(),
                    StudentId = studentId,
                    AlertType = "RED",
                    Message = "Mức 3 - Học sinh chỉ đạt 1.5h/tuần.",
                    CounselingDate = DateTime.UtcNow.AddDays(2),
                    CounselingStatus = "PENDING_PARENT_CONFIRM"
                }
            });

        var handler = new GetParentDashboardQueryHandler(
            identityGrpc.Object,
            activityRepo.Object,
            new Mock<IClassHeatmapRepository>().Object,
            new Mock<Application.Common.Interfaces.Services.IClassHeatmapAggregatorService>().Object,
            enrollmentRepo.Object,
            roadmapRepo.Object,
            NullLogger<GetParentDashboardQueryHandler>.Instance,
            alertRepo.Object);

        var res = await handler.Handle(new GetParentDashboardQuery(parentId), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        var child = res.Value.Children.Should().ContainSingle().Subject;
        child.TargetScore.Should().Be(880);
        child.WeeklyDisciplines.RecommendedHours.Should().Be(11.2);
        child.AiParentAlerts.Should().ContainSingle(a => a.Type == "CRITICAL" && a.Title.Contains("Họp 3 Bên"));
    }
}

