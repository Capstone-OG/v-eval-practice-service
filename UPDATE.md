# CẬP NHẬT TIẾN ĐỘ (UPDATE) - V-EVAL PRACTICE SERVICE

## [05/12/2026] - Tối Ưu Tốc Độ Tải Lịch Ôn Tập SM-2 (`GetDailyReviewQueryHandler`) Bằng Deduplicate & Parallel gRPC

- **Khử N+1 gRPC Tuần Tự Khi Tải Câu Biến Thể Ôn Tập ([`GetDailyReviewQueryHandler.cs`](./V-Eval-Practice_Service.Application/Features/Mistakes/Queries/GetDailyReview/GetDailyReviewQueryHandler.cs))**:
  - Gom nhóm theo `SkillId` duy nhất và gọi `GetMilestoneQuizReadOnlyAsync` song song (`SemaphoreSlim(6)` + `Task.WhenAll`) thay vì gọi lặp tuần tự cho từng câu sai, giúp giảm mạnh thời gian tải `GET /api/practice/mistakes/daily-review` để nút `Ôn dạng này` sẵn sàng ngay lập tức.
  - Chọn câu biến thể không trùng lặp giữa các câu cùng dạng trong cùng phiên ôn tập.
