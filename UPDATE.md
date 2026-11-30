# [29/11/2026]

## [29/11/2026] - Sửa Đề Thi Thử V-ACT 120 Câu, Khử Trùng Lặp Lịch Sử Thi Thử, Heatmap & Outcome Tracking

- **Phòng Thi & Lịch Sử Thi Thử V-ACT ([StartMockExamCommandHandler.cs](./V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs), [GetMockExamDetailQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetMockExamDetail/GetMockExamDetailQueryHandler.cs), [GetMockExamDetailDtos.cs](./V-Eval-Practice_Service.Application/Features/MockExams/DTOs/GetMockExamDetailDtos.cs))**:
  - Nạp đề thật 120 câu qua `GetMilestoneQuizReadOnlyAsync`, bỏ fallback 10 câu giả, tự đồng bộ phiên cũ lưu nhầm 10 câu và trả `PassageTitle`/`PassageContent` cho cả phòng thi lẫn chi tiết lịch sử.
  - Thêm `DeduplicateAnswers` theo `QuestionId` trong `GetMockExamDetailQueryHandler` để chống nhân đôi số câu đáp án trong lịch sử làm bài.
- **Nhóm Vi Mô & Heatmap ([MicroGroupDomainHelper.cs](./V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs), [ClassHeatmapAggregatorService.cs](./V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs), [GetClassHeatmapQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs), [ClassHeatmapRepository.cs](./V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs))**:
  - Sửa phân loại miền theo `SubjectName`, bỏ nhồi điểm giả `0.1000` và tự dựng lại tiêu đề nhóm cũ bị lệch môn.
- **Post-Exam Outcome Tracking**: Hoàn thiện `v_eval_outcome` và `OutcomesController`.
- **Kiểm thử mới nhất**: `dotnet test --no-restore` đạt **50/50 Passed** (`0` lỗi); `V-Eval-Practice_Service.API` build **0 cảnh báo, 0 lỗi**.
