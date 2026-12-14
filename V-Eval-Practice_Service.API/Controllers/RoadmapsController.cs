using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using V_Eval_Practice_Service.API.Controllers.Base;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Approval;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Commands.GenerateRoadmap;
using V_Eval_Practice_Service.Application.Features.Roadmaps.DTOs;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetMyRoadmap;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetMyRoadmapDag;
using V_Eval_Practice_Service.Application.Features.Roadmaps.Queries.GetRoadmapNodeDetail;

namespace V_Eval_Practice_Service.API.Controllers;

/// <summary>
/// Quản lý quy hoạch lộ trình học tập thích ứng cá nhân hóa (Core Flow 2)
/// </summary>
[Route("api/practice/roadmaps")]
public class RoadmapsController : ApiControllerBase
{
    /// <summary>
    /// Khởi tạo lộ trình học tập cá nhân hóa từ bài thi chẩn đoán
    /// </summary>
    /// <remarks>
    /// Thuật toán tích hợp:
    /// 1. Trích xuất năng lực đầu vào từ bài thi chẩn đoán (theta_0, P(L0), WeakSkills).
    /// 2. Nạp cây khung kỹ năng chuẩn và cung tiên quyết qua gRPC.
    /// 3. Chạy thuật toán Tarjan Cycle Detector phát hiện và khử chu trình lặp kín.
    /// 4. Chạy thuật toán Path Pruning cắt tỉa thông minh theo quỹ thời gian học tập.
    /// 5. Chạy thuật toán Topological Sort Kahn xếp lịch tuần tự theo độ ưu tiên sư phạm.
    /// 6. Đóng gói chặng học và gán lịch lớp chuyên đề K-Means tương ứng.
    /// </remarks>
    [HttpPost("generate")]
    [ProducesResponseType(typeof(GenerateRoadmapResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateRoadmap([FromBody] GenerateRoadmapRequestDto request)
    {
        Guid studentId = Guid.Empty;

        // Ưu tiên trích xuất StudentId từ Gateway Header (X-User-Id)
        if (Request.Headers.TryGetValue("X-User-Id", out var userIdHeader) && Guid.TryParse(userIdHeader, out var parsedId))
        {
            studentId = parsedId;
        }
        else if (request.StudentId.HasValue && request.StudentId.Value != Guid.Empty)
        {
            studentId = request.StudentId.Value;
        }

        if (studentId == Guid.Empty)
        {
            return HandleResult(Result<GenerateRoadmapResponseDto>.Failure(
                Error.Unauthorized("Auth.StudentIdRequired", "Không tìm thấy định danh học sinh (X-User-Id header hoặc studentId payload).")));
        }

        var command = new GenerateRoadmapCommand(
            StudentId: studentId,
            DiagnosticSubmissionId: request.DiagnosticSubmissionId,
            ExamDate: request.ExamDate,
            StudyHoursPerDay: request.StudyHoursPerDay
        );

        var result = await Mediator.Send(command);
        return HandleResult(result);
    }

    /// <summary>
    /// Tra cứu dòng thời gian lộ trình học tập cá nhân (Timeline)
    /// </summary>
    /// <remarks>
    /// - Trả về dòng thời gian toàn bộ các chặng học của học sinh kèm tiến độ phần trăm hoàn thành.
    /// - Gom nhóm chặng học theo từng Miền năng lực / Môn học (stages) và danh sách tuần tự toàn lộ trình (nodes).
    /// </remarks>
    [HttpGet("my-roadmap")]
    [ProducesResponseType(typeof(RoadmapTimelineDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyRoadmap([FromQuery] Guid? studentId)
    {
        var (isAuthorized, targetStudentId) = await ResolveTargetStudentIdAsync(studentId, HttpContext.RequestAborted);
        if (!isAuthorized)
        {
            return HandleResult(Result<RoadmapTimelineDto>.Failure(
                Error.Forbidden("Auth.StudentAccessDenied", "Bạn không có quyền xem lộ trình của học sinh này.")));
        }

        if (targetStudentId == Guid.Empty)
        {
            return HandleResult(Result<RoadmapTimelineDto>.Failure(
                Error.Unauthorized("Auth.StudentIdRequired", "Không tìm thấy định danh học sinh (X-User-Id header hoặc query parameter studentId).")));
        }

        var result = await Mediator.Send(new GetMyRoadmapQuery(targetStudentId));
        return HandleResult(result);
    }

    /// <summary>
    /// Tra cứu đồ thị tiên quyết DAG phân cấp 2 tầng (Tổng quan Chương -> Chi tiết Kỹ năng) từ toàn bộ khung DB2 + tiến độ DB3
    /// </summary>
    [HttpGet("my-roadmap/dag")]
    [ProducesResponseType(typeof(RoadmapDagResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyRoadmapDag(
        [FromQuery] Guid? studentId,
        [FromQuery] string? domain = null,
        [FromQuery] string? chapterKey = null,
        [FromQuery] string? mode = "curriculum")
    {
        var (isAuthorized, targetStudentId) = await ResolveTargetStudentIdAsync(studentId, HttpContext.RequestAborted);
        if (!isAuthorized)
        {
            return HandleResult(Result<RoadmapDagResponseDto>.Failure(
                Error.Forbidden("Auth.StudentAccessDenied", "Bạn không có quyền xem đồ thị DAG của học sinh này.")));
        }

        if (targetStudentId == Guid.Empty)
        {
            return HandleResult(Result<RoadmapDagResponseDto>.Failure(
                Error.Unauthorized("Auth.StudentIdRequired", "Không tìm thấy định danh học sinh (X-User-Id header hoặc query parameter studentId).")));
        }

        var result = await Mediator.Send(new GetMyRoadmapDagQuery(targetStudentId, domain, chapterKey, mode));
        return HandleResult(result);
    }

    /// <summary>
    /// Xem thông tin chi tiết một chặng học trên lộ trình
    /// </summary>
    /// <remarks>
    /// - Trả về thông tin chi tiết chặng: Kỹ năng mục tiêu, học liệu video, bài quiz củng cố và lịch Live Q&amp;A chuyên đề.
    /// - Cung cấp trạng thái mở khóa của chặng (LOCKED, IN_PROGRESS, COMPLETED, SKIPPED_PRUNED).
    /// </remarks>
    [HttpGet("nodes/{nodeId:guid}")]
    [ProducesResponseType(typeof(RoadmapNodeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetNodeDetail(Guid nodeId)
    {
        Guid? studentId = null;

        if (Request.Headers.TryGetValue("X-User-Id", out var userIdHeader) && Guid.TryParse(userIdHeader, out var parsedId))
        {
            studentId = parsedId;
        }

        var result = await Mediator.Send(new GetRoadmapNodeDetailQuery(nodeId, studentId));
        return HandleResult(result);
    }

    /// <summary>
    /// Lấy hàng đợi lộ trình học sinh theo trạng thái duyệt (Teacher chỉ xem học sinh thuộc lớp phụ trách, Academic Manager theo CampusId, Academic Director liên cơ sở)
    /// </summary>
    [HttpGet("review-queue")]
    [ProducesResponseType(typeof(IReadOnlyList<RoadmapReviewQueueItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetReviewQueue(
        [FromQuery] string? status = null,
        [FromQuery] Guid? campusId = null,
        [FromQuery] Guid? teacherId = null)
    {
        var caller = ResolveCallerContext(teacherId);
        if (caller.IsTeacherOnly)
        {
            if (caller.UserId == Guid.Empty)
            {
                return HandleResult(Result<IReadOnlyList<RoadmapReviewQueueItemDto>>.Failure(
                    Error.Forbidden("Auth.TeacherIdRequired", "Không xác định được tài khoản giảng viên để lọc lộ trình lớp phụ trách.")));
            }

            var teacherScopedResult = await Mediator.Send(new GetRoadmapReviewQueueQuery(status, CampusId: null, TeacherId: caller.UserId));
            return HandleResult(teacherScopedResult);
        }

        var result = await Mediator.Send(new GetRoadmapReviewQueueQuery(status, campusId, teacherId));
        return HandleResult(result);
    }

    /// <summary>
    /// Xem chi tiết một lộ trình cụ thể theo RoadmapId (phục vụ Giảng viên lớp phụ trách, Quản lý cơ sở &amp; Giám đốc rà soát)
    /// </summary>
    [HttpGet("{roadmapId:guid}")]
    [ProducesResponseType(typeof(RoadmapTimelineDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoadmapById(Guid roadmapId)
    {
        var caller = ResolveCallerContext();
        if (caller.IsTeacherOnly && caller.UserId == Guid.Empty)
        {
            return HandleResult(Result<RoadmapTimelineDto>.Failure(
                Error.Forbidden("Auth.TeacherIdRequired", "Không xác định được tài khoản giảng viên để truy cập lộ trình.")));
        }

        var restrictTeacherId = caller.IsTeacherOnly ? caller.UserId : (Guid?)null;
        var result = await Mediator.Send(new GetRoadmapByIdQuery(roadmapId, restrictTeacherId));
        return HandleResult(result);
    }

    /// <summary>
    /// Giảng viên tinh chỉnh bản nháp lộ trình (thêm/ẩn chặng, đổi thứ tự, ghi chú) và gửi lên Quản lý cơ sở duyệt
    /// </summary>
    [HttpPut("{roadmapId:guid}/teacher-review")]
    [ProducesResponseType(typeof(RoadmapActionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> TeacherReviewRoadmap(Guid roadmapId, [FromBody] TeacherReviewRoadmapRequestDto request)
    {
        var caller = ResolveCallerContext();
        if (caller.IsTeacherOnly && caller.UserId == Guid.Empty)
        {
            return HandleResult(Result<RoadmapActionResponseDto>.Failure(
                Error.Forbidden("Auth.TeacherIdRequired", "Không xác định được tài khoản giảng viên để chỉnh sửa lộ trình.")));
        }

        var restrictTeacherId = caller.IsTeacherOnly ? caller.UserId : (Guid?)null;
        var result = await Mediator.Send(new TeacherReviewRoadmapCommand(roadmapId, caller.UserId, request, restrictTeacherId));
        return HandleResult(result);
    }

    /// <summary>
    /// Giám đốc / Quản lý học thuật phê duyệt cuối cùng (kích hoạt ACTIVE) hoặc trả lại Giảng viên chỉnh sửa
    /// </summary>
    [HttpPost("{roadmapId:guid}/director-decision")]
    [ProducesResponseType(typeof(RoadmapActionResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> DirectorDecision(Guid roadmapId, [FromBody] DirectorDecisionRequestDto request)
    {
        var caller = ResolveCallerContext();
        var result = await Mediator.Send(new DirectorDecisionCommand(roadmapId, caller.UserId, request));
        return HandleResult(result);
    }

    /// <summary>
    /// Giảng viên phê duyệt &amp; cập nhật mô tả định hướng lộ trình học tập (Non-Blocking Approval)
    /// </summary>
    [HttpPut("{roadmapId:guid}/approve")]
    [HttpPut("/api/v1/roadmaps/{roadmapId:guid}/approve")]
    [ProducesResponseType(typeof(RoadmapApprovalResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ApproveRoadmap(Guid roadmapId, [FromBody] ApproveRoadmapRequestDto request)
    {
        var caller = ResolveCallerContext(request.TeacherId);
        if (caller.IsTeacherOnly && caller.UserId == Guid.Empty)
        {
            return HandleResult(Result<RoadmapApprovalResultDto>.Failure(
                Error.Forbidden("Auth.TeacherIdRequired", "Không xác định được tài khoản giảng viên để phê duyệt lộ trình.")));
        }

        var restrictTeacherId = caller.IsTeacherOnly ? caller.UserId : (Guid?)null;
        var result = await Mediator.Send(new ApproveRoadmapCommand(roadmapId, caller.UserId, request, restrictTeacherId));
        return HandleResult(result);
    }
}
