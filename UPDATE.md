# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [01/12/2026] - Gỡ Toàn Bộ Khối Startup Auto-DDL Dư Thừa Trong `Program.cs`

- **Làm sạch startup ([Program.cs](./V-Eval-Practice_Service.API/Program.cs))**:
  - Loại bỏ toàn bộ khối `ExecuteSqlRawAsync` (~480 dòng `CREATE TABLE / ALTER TABLE` legacy & dư thừa) chạy mỗi lần khởi động container; CSDL Supabase hiện đã đồng bộ 100% 58/58 bảng chuẩn theo [SQL.sql](../../docs/SQL/SQL.sql).
  - Ngăn triệt để 7 bảng legacy (`practice.exam_submissions`, `practice.submission_answers`, `public.*`) tự sinh lại sau khi restart container.
