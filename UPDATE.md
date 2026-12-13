# CẬP NHẬT TIẾN ĐỘ (UPDATE) - V-EVAL PRACTICE SERVICE

## [13/12/2026] - Phân Tách Quyền Giảng Viên / Academic Manager / Director & API Lịch Sử Chỉnh Sửa AI Cho Học Sinh
- **Phân Tách Vai Trò & Bảo Vệ Quyền Lớp Học ([ApiControllerBase.cs](./V-Eval-Practice_Service.API/Controllers/Base/ApiControllerBase.cs), [AiTutorController.cs](./V-Eval-Practice_Service.API/Controllers/AiTutorController.cs), [AiTutorWorkflowService.cs](./V-Eval-Practice_Service.Application/Features/AiTutor/AiTutorWorkflowService.cs))**:
  - Bổ sung `IsManagerOnly` và `IsDirectorOrAdmin` trên `CallerContext`: **Academic Manager** chỉ nhìn thấy các đề xuất do Giảng viên gửi lên (`PENDING_MANAGER_REVIEW`, `APPROVED_BY_MANAGER`, `REJECTED_RETURN_TO_TEACHER`) và bị chặn gọi trực tiếp `/override-exemplar`, `/add-trap`, `/resolve` (`403`), chỉ thực hiện xét duyệt qua `/manager-review` (bắt buộc nhập lý do khi `REJECTED`). **Academic Director** giữ nguyên toàn quyền giám sát và can thiệp trực tiếp.
  - Bổ sung `VerifyTeacherInteractionAccessAsync` chặn Giảng viên xử lý `teacher-handle` trên học sinh không thuộc lớp mình phụ trách (`403`), đồng thời nâng ngưỡng fetch trước khi lọc lớp (`Math.Max(limit, 250)`) tránh sót báo cáo.
- **API Xem Lại Bản Chỉnh Sửa Đã Duyệt Cho Học Sinh ([IAiTutorClient.cs](./V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs), [AiTutorClient.cs](./V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Bổ sung `GET /api/practice/ai-tutor/my-interactions` lấy dữ liệu theo đúng `X-User-Id` học sinh đang đăng nhập kèm bản chỉnh sửa đã được Academic Manager phê duyệt.
- **Kiểm Thử ([AiTutorWorkflowTests.cs](./V-Eval-Practice_Service.Tests/Features/AiTutor/AiTutorWorkflowTests.cs))**:
  - `dotnet test` đạt **111/111 Passed** (`0` Failed); isolated `dotnet build V-Eval-Practice_Service.API.csproj` thành công **0 Error(s)** và `AiTutorWorkflowTests` **9/9 Passed**.
