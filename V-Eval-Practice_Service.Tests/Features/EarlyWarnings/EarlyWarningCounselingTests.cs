using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ConfirmCounseling;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.EscalateAlert;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ResolveAlert;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.Commands.ScheduleCounseling;
using V_Eval_Practice_Service.Application.Features.EarlyWarnings.DTOs;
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
}

