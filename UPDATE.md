# CẬP NHẬT TIẾN ĐỘ (UPDATE) - V-EVAL PRACTICE SERVICE

## [05/12/2026] - Trả Về Phương Án Học Sinh Đã Chọn Sai (`WrongOption`) Trong Sổ Tay Lỗi Sai (SM-2)

- **Bổ Sung Truy Vấn Đáp Án Đã Chọn Sai ([`IMistakeNotebookRepository.cs`](./V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IMistakeNotebookRepository.cs), [`MistakeNotebookRepository.cs`](./V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MistakeNotebookRepository.cs), [`MistakeDtos.cs`](./V-Eval-Practice_Service.Application/Features/Mistakes/DTOs/MistakeDtos.cs), [`GetMistakeNotebookQueryHandler.cs`](./V-Eval-Practice_Service.Application/Features/Mistakes/Queries/GetMistakeNotebook/GetMistakeNotebookQueryHandler.cs))**:
  - Thêm `GetLatestWrongOptionsByQuestionIdsAsync(studentId, questionIds)` truy vấn batch từ `SubmissionAnswers` kết hợp `ExamSubmissions` (lọc `!ans.IsCorrect`, sắp xếp theo thời gian nộp mới nhất) để lấy phương án đã chọn (`A/B/C/D` hoặc `null` nếu bỏ trống).
  - Bổ sung trường tùy chọn `string? WrongOption = null` vào `MistakeNotebookItemDto` và ánh xạ tự động trong `GetMistakeNotebookQueryHandler`.
