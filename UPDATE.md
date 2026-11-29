# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [29/11/2026] - Chuẩn Hóa Tiêu Đề Nhóm Vi Mô Cũ, Lọc Miền Theo Dữ Liệu Thực & Bỏ Nhồi Điểm Giả Heatmap (`0.10`)

- **Tự đồng bộ tiêu đề nhóm cũ & chuẩn hóa ánh xạ miền ([MicroGroupDomainHelper.cs](./V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs))**:
  - Sửa từ khóa `"hóa"` tránh nhận nhầm `"tối ưu hóa"` sang Hóa học, bỏ qua `"GENERAL"`, ưu tiên phân loại miền theo `SubjectName` trước `DomainCode`.
  - Bổ sung cơ chế tự dựng lại `FocusArea`, `GroupName` và `RecommendedWorksheetTitle` trong `BuildGroupDtos` khi nhóm lưu cũ còn sót kỹ năng/tiêu đề khác miền.
- **Chuẩn hóa Heatmap trên dữ liệu thật ([ClassHeatmapAggregatorService.cs](./V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs), [GetClassHeatmapQueryHandler.cs](./V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs), [ClassHeatmapRepository.cs](./V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs))**:
  - Bỏ nhồi điểm giả `0.1000` cho học sinh chưa học chuyên đề; tính `AveragePlt` và `StrugglingRate` trên các học sinh thực sự có điểm (kết hợp `LearningProfiles`), lọc cột/ô theo miền chuẩn `SkillsTree` và tách key cache `heatmap:v2:...`.
- **Kiểm thử**: Bổ sung test trong [MicroGroupDomainScopingTests.cs](./V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs); `dotnet test --no-restore` đạt **35/35 Passed (100%)**.
