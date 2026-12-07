# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [07/12/2026] - Bảo Vệ Dữ Liệu Chat Riêng Tư & RBAC Proxy Cho Knowledge Graph Gia Sư AI (`LOG-03`)

- **Ép Quyền & Lọc Riêng Tư Ở Backend ([AiTutorController.cs](./V-Eval-Practice_Service.API/Controllers/AiTutorController.cs), [AiTutorWorkflowService.cs](./V-Eval-Practice_Service.Application/Features/AiTutor/AiTutorWorkflowService.cs))**:
  - Chặn `Student` / `Parent` (`403 Forbidden`) truy cập `GET /api/practice/ai-tutor/interactions`.
  - Với vai trò `Teacher` (`IsTeacherOnly`), tự động ép `effectiveReportedOnly = true` (bất kể query client) và lọc server-side chỉ trả về tương tác đã báo cáo/xử lý của học sinh thuộc đúng lớp giáo viên đó phụ trách.
- **RBAC Proxy Cho `override-exemplar` & `add-trap` ([IAiTutorClient.cs](./V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs), [AiTutorClient.cs](./V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Mở 2 endpoint `POST /api/practice/ai-tutor/interactions/{interactionId:guid}/override-exemplar` và `.../add-trap` bắt buộc `HasElevatedRole` (`403` cho giáo viên/học sinh/phụ huynh) và validate payload trước khi ghi sang AI Engine.
- **Kiểm Thử ([AiTutorWorkflowTests.cs](./V-Eval-Practice_Service.Tests/Features/AiTutor/AiTutorWorkflowTests.cs))**:
  - `dotnet test --nologo` đạt **97/97 Passed** (`0` Failed, `0` Skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Error(s)** (1 warning `CS8601` có sẵn tại `GetPrescriptionSessionQueryHandler.cs`).
