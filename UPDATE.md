# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [02/12/2026] - Tách Cơ Sở Dữ Liệu Supabase Riêng Cho Practice Service (`Database-per-Service`)

- **Chuyển sang Project Supabase độc lập ([appsettings.json](./V-Eval-Practice_Service.API/appsettings.json))**:
  - Chuyển `ConnectionStrings:DefaultConnection` sang project Supabase riêng (`veval-practice-db`, Session Pooler cổng `5432`, giới hạn `Maximum Pool Size=15`) chứa 3 schema độc quyền `v_eval_practice`, `v_eval_enrollment`, `v_eval_outcome`.
  - Đã migrate và đối chiếu **32/32 bảng** (`100%` khớp số dòng dữ liệu, ràng buộc và `19` chỉ mục).
