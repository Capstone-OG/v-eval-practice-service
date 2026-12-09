# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [09/12/2026] - Truyền & Áp Dụng `item_discrimination_a` Thật Từ Content gRPC Vào Diagnostic IRT, ZPD & BKT

- **gRPC Contract & DTO Chain ([`content.proto`](./V-Eval-Practice_Service.Infrastructure/Protos/content.proto), [`IContentGrpcClient.cs`](./V-Eval-Practice_Service.Application/Common/Interfaces/IContentGrpcClient.cs), [`ContentGrpcClient.cs`](./V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs), [`IAiDiagnosticClient.cs`](./V-Eval-Practice_Service.Application/Common/Interfaces/IAiDiagnosticClient.cs))**:
  - Đồng bộ `double item_discrimination_a` trên `QuestionSummary`, `GetQuestionDetailResponse`, `QuestionAnswerKey`, `QuizQuestionItem` (nâng cache key `exam-keys` sang `:v2`).
  - Forward `ItemDiscriminationA` từ Content gRPC qua `SubmitDiagnosticCommandHandler` (kèm `GetDiagnosticSubmissionById` & `QuestionResultDto`) sang AI Engine `/api/v1/diagnostic/analyze`.
- **Thống Nhất Thang Logistic Baker Cho ZPD & BKT ([`ZpdQuestionSelector.cs`](./V-Eval-Practice_Service.Application/Common/Adaptive/ZpdQuestionSelector.cs), [`GetNextQuestionQueryHandler.cs`](./V-Eval-Practice_Service.Application/Features/Stages/Queries/GetNextQuestion/GetNextQuestionQueryHandler.cs), [`SubmitAnswerCommandHandler.cs`](./V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitAnswer/SubmitAnswerCommandHandler.cs))**:
  - Thay `1.20` / `bloomLevel >= 3 ? 1.35 : 1.20` cứng bằng `ItemDiscriminationA` thật (kẹp `[0.35, 2.50]`) trong `GetNextQuestionQueryHandler` và `SubmitAnswerCommandHandler`.
  - Đồng bộ `CalculateIrt2PlProbability` sang thang Logistic Baker `` `P = 1 / (1 + e^(-a * (theta - b)))` `` khớp 1:1 với `diagnostic_engine.py` của AI Engine và 4 mốc UI (`0.65 / 1.20 / 1.55 / 1.85`).
- **Hợp Nhất `origin/develop` (`1074999` — [`MockExamRepository.cs`](./V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MockExamRepository.cs))**:
  - Giữ toàn bộ phần hiển thị `MOCK_EXAM` 120 câu cho giảng viên 4 miền (`enrolledStudentIds.Contains(s.StudentId)`) kèm các module Flow 2/6 trước đó.
- **Kiểm Thử ([`ZpdQuestionSelectorTests.cs`](./V-Eval-Practice_Service.Tests/Adaptive/ZpdQuestionSelectorTests.cs), [`DiagnosticRapidGuessTests.cs`](./V-Eval-Practice_Service.Tests/Features/DiagnosticSubmissions/DiagnosticRapidGuessTests.cs))**:
  - `dotnet test --no-restore --nologo` đạt **108/108 Passed** (`0` Failed, `0` Skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Error(s)** (`1` warning `CS8601` có sẵn tại `GetPrescriptionSessionQueryHandler.cs`).
