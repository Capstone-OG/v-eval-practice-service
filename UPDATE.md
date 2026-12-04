# CẬP NHẬT TIẾN ĐỘ (UPDATE) - V-EVAL PRACTICE SERVICE

## [05/12/2026] - Đồng Bộ `PassageImageUrl` Cho Phòng Thi Thử V-ACT

- **Truyền trọn vẹn ảnh ngữ liệu cắt từ đề sang phòng thi thử ([`StartMockExamDtos.cs`](./V-Eval-Practice_Service.Application/Features/MockExams/DTOs/StartMockExamDtos.cs), [`StartMockExamCommandHandler.cs`](./V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs))**:
  - Bổ sung trường `PassageImageUrl = ""` vào `MockExamQuestionDto` và ánh xạ trực tiếp từ `q.PassageImageUrl` của gRPC Content Service khi khởi tạo/khôi phục phiên thi thử `POST /api/practice/mock-exams/{examId}/start`.
