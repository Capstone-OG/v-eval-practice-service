# CẬP NHẬT TIẾN ĐỘ (UPDATE) - V-EVAL PRACTICE SERVICE

## [06/12/2026] - Tái Thiết Kế Công Thức Học Phí: Bỏ Miễn Giảm 85% & Video Record, Trừ Thẳng Buổi Đã Qua

- **Đơn Giản Hóa Báo Giá Học Phí ([TuitionQuoteCalculator.cs](./V-Eval-Practice_Service.Application/Features/Payments/TuitionQuoteCalculator.cs), [CreatePaymentLinkCommandHandler.cs](./V-Eval-Practice_Service.Application/Features/Payments/Commands/CreatePaymentLink/CreatePaymentLinkCommandHandler.cs))**:
  - Bỏ hoàn toàn logic tính buổi miễn `>= 85%` (`ExemptSessions = 0`, `ExemptSkills = []`) và bỏ hoàn toàn phụ thu `video record` cho buổi đã qua (`MakeupSessions = 0`, `MakeupUnitPrice = 0`, `MakeupSkills = []`).
  - Chuẩn hóa công thức:
    - Khóa mới (`0%` tiến độ, `PassedSessions = 0`): tính **nguyên giá** `` `UnitPrice * TotalSessions` `` (`DiscountAmount = 0`).
    - Khóa đang học (`<= 30%` tiến độ, `PassedSessions > 0`): trừ thẳng tiền các buổi đã trôi qua `` `DiscountAmount = UnitPrice * PassedSessions` ``, thu đúng số buổi còn lại `` `FinalAmount = UnitPrice * RemainingSessions` ``.
    - Khóa đã vượt `> 30%`: vẫn tính `FinalAmount = UnitPrice * RemainingSessions` và `DiscountAmount = UnitPrice * PassedSessions` để hiển thị minh bạch phần đã trừ trên UI, đồng thời giữ `IsEnrollmentClosed = true` chặn đóng tiền ghép ngang và gợi ý khóa mới.
  - Cập nhật thông báo `Payment.ZeroAmount` trong `CreatePaymentLinkCommandHandler.cs` khớp quy tắc mới; bổ sung `StartDate`/`EndDate` tùy chọn trên [PaymentDtos.cs](./V-Eval-Practice_Service.Application/Features/Payments/DTOs/PaymentDtos.cs) (`TuitionQuoteResponseDto`) và `TuitionQuoteCalculator.cs` để hiển thị thời gian của cả khóa đã đóng cổng.
- **Kiểm Thử ([TuitionQuoteAndFlow2Tests.cs](./V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs))**:
  - Cập nhật các ca kiểm thử khóa mới `0%` nguyên giá (`400.000 ₫`), khóa đang học `20%` (`320.000 ₫`) & `30%` (`280.000 ₫` trừ `12` buổi đã qua) và snapshot `CreatePaymentLink`.
  - `dotnet test` đạt **87/87 Passed** (`0` Failed, `0` Skipped); `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Warning(s), 0 Error(s)**.
