# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [09/12/2026] - Mở Rộng Lân Cận ±1 Trên DAG (`Tiên quyết → Lỗ hổng → Kế tiếp`), Endpoint DAG 2 Tầng & Đồng Bộ `origin/develop`

- **Mở rộng lân cận ±1 khi sinh lộ trình ([`GenerateRoadmapCommandHandler.cs`](./V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs))**:
  - Với mỗi kỹ năng hổng từ bài thi đầu vào 30 câu theo từng miền kiến thức, tự động lọc & kéo kèm **1 kỹ năng liền kề trước (Tiên quyết)** và **1 kỹ năng liền kề sau (Kế tiếp)** chưa đạt vững (`< 85%`), bảo vệ bằng **DFS Reachability Guard** chặn tuyệt đối mọi chu trình độ dài `2..N`, sắp xếp Topological Sort đúng thứ tự `Tiên quyết → Lỗ hổng → Kế tiếp`, rồi nối liền sang phần lộ trình chuẩn (`UNASSESSED`).
- **Đồ thị DAG 2 tầng & Overlay nhánh ưu tiên ([`GetMyRoadmapDagQuery.cs`](./V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmapDag/GetMyRoadmapDagQuery.cs), [`GetMyRoadmapDagQueryHandler.cs`](./V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmapDag/GetMyRoadmapDagQueryHandler.cs), [`RoadmapsController.cs`](./V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs))**:
  - Mở endpoint `GET /api/practice/roadmaps/my-roadmap/dag` nạp toàn bộ khung kỹ năng & cạnh `SkillPrerequisites` từ DB2 (có `IMemoryCache`), xác minh vô chu trình bằng `TarjanCycleDetector`, chia nhánh Chương song song theo `(SubjectName, GradeLevel)`, mặc định miền `MATH`, chỉ gắn `PriorityRole` (`CORE` / `PREREQ` / `NEXT`) cho kỹ năng `< 85%` chưa hoàn thành và chặn vòng bằng `CanReach(tgt, src)`.
- **Đồng bộ `origin/develop` (`8b3fb51`)**: giữ nguyên toàn bộ truyền `item_discrimination_a` IRT/ZPD/BKT và bộ kiểm thử.
- **Kiểm thử**: `dotnet build` (.NET 9) sạch **0 Warning(s), 0 Error(s)**.
