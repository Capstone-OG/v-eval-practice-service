# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [05/12/2026] - Đồng Bộ Chỉ Số Chính Xác Thật (`AccuracyPercentage`, `CorrectCount/TotalQuestions`) & Việt Hóa Nhận Xét Chẩn Đoán

- **Bổ Sung Chỉ Số Thật Trên `DiagnosticSkillPriorDto` ([DiagnosticSubmissionDtos.cs](./V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs), [SubmitDiagnosticCommandHandler.cs](./V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [GetDiagnosticSubmissionById.cs](./V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs))**:
  - Bổ sung `AccuracyPercentage`, `TotalQuestions`, `CorrectCount`, `SubjectName` lên `DiagnosticSkillPriorDto` và ánh xạ trực tiếp từ `SkillDiagnosticDto` khi nộp bài lẫn xem lại lịch sử (giữ nguyên `PL0 ∈ [0.05, 0.98]` nội bộ cho IRT/BKT để UI không bị hiện nhầm `0% → 5%` hay `100% → 98%`).
- **Việt Hóa Lớp Gợi Ý Ở Fallback AI ([AiDiagnosticClient.cs](./V-Eval-Practice_Service.Infrastructure/HttpClients/AiDiagnosticClient.cs))**:
  - Chuyển nhãn hiển thị lớp sang `Lớp Cơ bản (Nền tảng)`, `Lớp Tăng tốc`, `Lớp Bứt phá` (bỏ nhãn tiếng Anh `(Foundation)`/`(Acceleration)`/`(Breakthrough)`).
- **Kiểm Thử**: Mở rộng [ScheduleDomainAndContractTests.cs](./V-Eval-Practice_Service.Tests/Features/Schedules/ScheduleDomainAndContractTests.cs); `dotnet test` đạt **73/73 Passed** (`0` Failed); `V-Eval-Practice_Service.API` compile **0 Warning(s), 0 Error(s)**.
