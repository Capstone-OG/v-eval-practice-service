# [29/11/2026]

## [29/11/2026] - Sửa Đề Thi Thử V-ACT 120 Câu Bị Fallback 10 Câu, Chuẩn Hóa Heatmap/Nhóm Vi Mô & Post-Exam Outcome Tracking

- **Nạp Đề Thi Thử V-ACT Thật 120 Câu ([StartMockExamCommandHandler.cs](./V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs), [StartMockExamDtos.cs](./V-Eval-Practice_Service.Application/Features/MockExams/DTOs/StartMockExamDtos.cs))**:
  - Chuyển sang `GetMilestoneQuizReadOnlyAsync` và bổ sung `PassageTitle`/`PassageContent` vào `MockExamQuestionDto` cho các cụm đọc hiểu V-ACT.
  - Xóa bỏ `GenerateFallbackMockQuestions` (10 câu mẫu giả), trả lỗi rõ khi thiếu câu hỏi/mất gRPC, và tự đồng bộ `existingActive.TotalQuestions` khi phiên cũ bị lưu nhầm `10` câu.
- **Tự đồng bộ tiêu đề nhóm cũ, chuẩn hóa ánh xạ miền & Heatmap ([MicroGroupDomainHelper.cs](./V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs), [ClassHeatmapAggregatorService.cs](./V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs), [GetClassHeatmapQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs), [ClassHeatmapRepository.cs](./V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs))**:
  - Bỏ từ khóa con `"hóa"`, bỏ nhồi điểm giả `0.1000`, đối chiếu miền chuẩn `SkillsTree` và tự dựng lại `GroupName`/`FocusArea` cho nhóm cũ bị lệch môn.
- **Post-Exam Outcome Tracking (`v_eval_outcome`)**:
  - Hoàn thiện `RealExamResult`, `CohortOutcomeSummary`, `OutcomeAnalyticsCalculator`, `OutcomeTrackingService` và `OutcomesController` (`/api/v1/outcome`).
- **Kiểm thử mới nhất**: Bổ sung [StartMockExamCommandHandlerTests.cs](./V-Eval-Practice_Service.Tests/Features/MockExams/StartMockExamCommandHandlerTests.cs); `dotnet test --no-restore` đạt **49/49 Passed**; `V-Eval-Practice_Service.API` build **0 cảnh báo, 0 lỗi**.
