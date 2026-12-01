# [01/12/2026]

## [01/12/2026] - Đồng Bộ Điểm Ước Tính & Mục Tiêu Thực Từ DB Trên Tổng Quan Học Sinh

- **Tổng Quan Học Tập Backend ([GetStudentDashboardQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs), [GetStudentDashboardQueryHandlerTests.cs](./V-Eval-Practice_Service.Tests/Features/Analytics/GetStudentDashboardQueryHandlerTests.cs))**:
  - Đồng bộ nguồn dữ liệu thật với `OutcomeTrackingService` và Core Flow 6: ưu tiên `TargetScore` từ Identity Profile trước `LearningRoadmap` (khắc phục lệch mục tiêu `950` vs `940`); ưu tiên `ScorePredictions` khi còn mới hơn bài nộp (`PredictedScore`, `PredictedScoreMin..Max`) và chọn bài `COMPLETED` có `ScaleSubmissionScore(s) > 0` trước bài `0` điểm.
  - Bỏ giá trị giả hardcode `600` (trả `0` / `"Chưa có dữ liệu"` nếu chưa có dữ liệu đo lường thật).
- **Lộ Trình Học Tập & P-L-A-R Backend ([GetMyRoadmapQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmap/GetMyRoadmapQueryHandler.cs), [GetMyRoadmapQueryHandlerTests.cs](./V-Eval-Practice_Service.Tests/Features/Roadmaps/GetMyRoadmapQueryHandlerTests.cs))**:
  - Bổ sung `IIdentityGrpcClient?` vào `GetMyRoadmapQueryHandler` để đọc `profile.TargetScore` mới nhất từ Identity Service thay vì trả cứng giá trị `roadmap.TargetScore` lưu lúc khởi tạo (`850`), fallback về `roadmap.TargetScore` nếu Identity chưa khả dụng.
- **Kiểm thử mới nhất**: `dotnet test V-Eval-Practice_Service.sln --no-restore` đạt **55/55 Passed** (`0` lỗi, `0` bỏ qua).
