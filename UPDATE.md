# [01/12/2026]

## [01/12/2026] - Đồng Bộ Điểm Ước Tính & Mục Tiêu Thực Từ DB Trên Tổng Quan Học Sinh

- **Tổng Quan Học Tập Backend ([GetStudentDashboardQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs), [GetStudentDashboardQueryHandlerTests.cs](./V-Eval-Practice_Service.Tests/Features/Analytics/GetStudentDashboardQueryHandlerTests.cs))**:
  - Đồng bộ nguồn dữ liệu thật với `OutcomeTrackingService` và Core Flow 6: ưu tiên `TargetScore` từ Identity Profile trước `LearningRoadmap` (khắc phục lệch mục tiêu `950` vs `940`); ưu tiên `ScorePredictions` khi còn mới hơn bài nộp (`PredictedScore`, `PredictedScoreMin..Max`) và chọn bài `COMPLETED` có `ScaleSubmissionScore(s) > 0` trước bài `0` điểm.
  - Bỏ giá trị giả hardcode `600` (trả `0` / `"Chưa có dữ liệu"` nếu chưa có dữ liệu đo lường thật).
- **Kiểm thử mới nhất**: `dotnet test V-Eval-Practice_Service.sln --no-restore` đạt **53/53 Passed** (`0` lỗi, `0` bỏ qua).
