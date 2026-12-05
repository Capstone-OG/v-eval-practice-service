## [06/12/2026]

- Cập nhật Practice API appsettings.json: PostgreSQL, gRPC Identity/Content, RAG, JWT, PayOS và Logging theo cấu hình cung cấp.
- Kiểm tra JSON và đối chiếu toàn bộ cấu hình đạt; Development chỉ ghi đè Logging.
- Chưa build, restart hoặc kiểm tra kết nối runtime/thanh toán.

- Xóa đúng 3 giao dịch PENDING theo ảnh người dùng, đã sao lưu và xác minh trong transaction; giữ nguyên đơn SUCCESS, không có giao dịch con bị xóa.
