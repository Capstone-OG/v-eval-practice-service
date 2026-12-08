# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [08/12/2026] - Ràng Buộc Phạt Khoanh Vội `< 5s` Đồng Bộ Tại Backend Chẩn Đoán Đầu Vào

- **Quy Tắc & Telemetry `< 5s` ([DiagnosticRapidGuessRules.cs](./V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DiagnosticRapidGuessRules.cs), [DiagnosticSubmissionDtos.cs](./V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs))**:
  - Áp dụng ngưỡng `RapidGuessThresholdSeconds = 5` cho câu có chọn đáp án trong `< 5s` (`SelectedOption` khác rỗng), giữ nguyên không gắn cờ với câu bỏ trống/hết giờ (`0s`); bổ sung `IsRapidGuess` và `RapidGuessCount` vào response nộp bài & tra cứu lịch sử.
  - Hợp nhất `BuildSkillBreakdowns` dùng chung cho `SubmitDiagnosticCommandHandler`, `GetDiagnosticSubmissionById` và `GetDiagnosticSubmissionsByStudent`.
- **Đồng Bộ Giảm Trọng Số Kỹ Năng, Heatmap & Fallback ([SubmitDiagnosticCommandHandler.cs](./V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs))**:
  - Giảm trọng số câu đúng `< 5s` xuống `0.25` khi tính `LearningProfiles`, `ClassSkillHeatmaps`, `IsWeak`, `SkillPriors` và `fallbackTheta0` (không còn ghi đè `100%` lên `P(L0)` đã phạt từ AI Engine), kèm thông báo trong `AiCommentary` khi `RapidGuessCount > 0`.
- **Kiểm Thử ([DiagnosticRapidGuessTests.cs](./V-Eval-Practice_Service.Tests/Features/DiagnosticSubmissions/DiagnosticRapidGuessTests.cs))**:
  - `dotnet test --no-restore --nologo` đạt **105/105 Passed** (`0` Failed, `0` Skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` (xuất sang thư mục scratch vì process API PID `13188` đang chạy) đạt **0 Error(s)** (1 warning `CS8601` có sẵn tại `GetPrescriptionSessionQueryHandler.cs`).
