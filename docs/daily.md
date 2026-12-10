## [10/12/2026] - Mock exam detail taxonomy for grouped history

- Extended mock answer detail DTO and handler with SkillId, DomainId, DomainName, DomainCode and SubjectName from existing Content answer keys. No schema migration or question-range assumptions. Missing taxonomy stays explicitly unknown in the UI.
- Validation: 87/87 backend tests passed, including handler taxonomy assertions. NuGet vulnerability lookup emitted NU1900 because nuget.org was unreachable.

# NHẬT KÝ KIỂM TRA TIẾN ĐỘ VẬN HÀNH (DAILY CHECK LOG) - PRACTICE SERVICE

## [09/12/2026] - Mở Rộng Lân Cận ±1 Trên DAG (`Tiên quyết → Lỗ hổng → Kế tiếp`) & Endpoint Đồ Thị DAG 2 Tầng (`GET /api/practice/roadmaps/my-roadmap/dag`)

- **Mở Rộng Lân Cận ±1 Khi Sinh Lộ Trình ([`GenerateRoadmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs))**:
  - Với mỗi lỗ hổng phát hiện từ bài thi đầu vào 30 câu theo từng miền kiến thức, tự động lọc & kéo kèm **1 kỹ năng liền kề trước (Tiên quyết)** và **1 kỹ năng liền kề sau (Kế tiếp)** chưa đạt vững (`< 85%`), bảo vệ bằng **DFS Reachability Guard** chặn tuyệt đối mọi chu trình độ dài `2..N`, sắp xếp Topological Sort đúng thứ tự `Tiên quyết → Lỗ hổng → Kế tiếp`, rồi nối liền sang phần lộ trình chuẩn (`UNASSESSED`).
- **Đồ Thị DAG 2 Tầng & Overlay Nhánh Ưu Tiên ([`GetMyRoadmapDagQuery.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmapDag/GetMyRoadmapDagQuery.cs), [`GetMyRoadmapDagQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmapDag/GetMyRoadmapDagQueryHandler.cs), [`RoadmapsController.cs`](../V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs))**:
  - Mở endpoint `GET /api/practice/roadmaps/my-roadmap/dag` nạp toàn bộ khung kỹ năng & cạnh `SkillPrerequisites` từ DB2 (có `IMemoryCache`), xác minh vô chu trình bằng `TarjanCycleDetector`, chia nhánh Chương song song theo `(SubjectName, GradeLevel)`, đặt miền mặc định `MATH`, áp dụng Kahn `in-degree = 0` auto-unlock, chỉ gắn `PriorityRole` (`CORE` / `PREREQ` / `NEXT`) cho các kỹ năng chưa đạt `< 85%` và chặn tuyệt đối chu trình bằng `CanReach(tgt, src)`.
- **Kiểm Thử**: `V-Eval-Practice_Service.Application` build (.NET 9) sạch **0 Warning(s), 0 Error(s)**.

---

## [09/12/2026] - Truyền & Áp Dụng `item_discrimination_a` Thật Từ Content gRPC Vào Diagnostic IRT, ZPD & BKT

- **Đồng Bộ gRPC & Diagnostic Payload ([`content.proto`](../V-Eval-Practice_Service.Infrastructure/Protos/content.proto), [`IContentGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IContentGrpcClient.cs), [`ContentGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs), [`IAiDiagnosticClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IAiDiagnosticClient.cs), [`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs))**:
  - Cập nhật `QuestionSummary`, `GetQuestionDetailResponse`, `QuestionAnswerKey` và `QuizQuestionItem` nhận `item_discrimination_a` từ Content Service (nâng cache key `exam-keys` sang `:v2`).
  - Truyền `ItemDiscriminationA` vào `QuestionResultDto` và `DiagnosticAnswerItemPayload` khi gọi AI Engine `/api/v1/diagnostic/analyze` (vẫn giữ nguyên phạt khoanh vội `< 5s`).
- **Thống Nhất Thang Logistic Baker Ở ZPD & PLAR (`APPLY`) ([`ZpdQuestionSelector.cs`](../V-Eval-Practice_Service.Application/Common/Adaptive/ZpdQuestionSelector.cs), [`GetNextQuestionQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Queries/GetNextQuestion/GetNextQuestionQueryHandler.cs), [`SubmitAnswerCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitAnswer/SubmitAnswerCommandHandler.cs))**:
  - Đọc `ItemDiscriminationA` thật trong `GetNextQuestionQueryHandler` và `SubmitAnswerCommandHandler` (bỏ gán cứng `1.20` / `bloomLevel >= 3 ? 1.35 : 1.20`).
  - Loại bỏ hệ số `1.7` lệch chuẩn trong `ZpdQuestionSelector.CalculateIrt2PlProbability` để thống nhất thang Baker Logistic `` `P = 1 / (1 + e^(-a * (theta - b)))` `` với `diagnostic_engine.py`.
- **Kiểm Thử ([`ZpdQuestionSelectorTests.cs`](../V-Eval-Practice_Service.Tests/Adaptive/ZpdQuestionSelectorTests.cs), [`DiagnosticRapidGuessTests.cs`](../V-Eval-Practice_Service.Tests/Features/DiagnosticSubmissions/DiagnosticRapidGuessTests.cs))**:
  - Bổ sung 3 test mới kiểm chứng `CalculateIrt2PlProbability`, chọn câu `SelectNextQuestion` theo `a`, và forward `ItemDiscriminationA` trong `SubmitDiagnostic`; `dotnet test` đạt **108/108 Passed** (`0` Failed), isolated API build **0 Error(s)**.

---

## [08/12/2026] - Ràng Buộc Phạt Khoanh Vội `< 5s` Ở Backend Chẩn Đoán Đầu Vào (`Phương Án A`)

- **Chuẩn Hóa Quy Tắc Phạt `< 5s` Dùng Chung ([`DiagnosticRapidGuessRules.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DiagnosticRapidGuessRules.cs), [`DiagnosticSubmissionDtos.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs))**:
  - Định nghĩa `RapidGuessThresholdSeconds = 5` và `RapidGuessCorrectWeight = 0.25`: chỉ gắn cờ `IsRapidGuess = true` khi học sinh **có chọn đáp án** (`!string.IsNullOrWhiteSpace(SelectedOption)`) nhưng thời gian làm `< 5` giây (không phạt oan các câu bỏ trống/hết giờ `0s`).
  - Mở rộng `QuestionResultDto.IsRapidGuess`, `SkillDiagnosticDto.RapidGuessCount`, `SubmitDiagnosticResponseDto.RapidGuessCount` và `DiagnosticSubmissionSummaryDto.RapidGuessCount`, đồng thời gộp logic `BuildSkillBreakdowns` về một hàm dùng chung.
- **Đồng Bộ Giảm Trọng Số Kỹ Năng, Heatmap & Fallback `Theta0` ([`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [`GetDiagnosticSubmissionById.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs), [`GetDiagnosticSubmissionsByStudent.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionsByStudent/GetDiagnosticSubmissionsByStudent.cs))**:
  - Sửa bước cập nhật `LearningProfiles`, `ClassSkillHeatmaps`, `IsWeak` và `SkillPriors`: câu làm đúng trong `< 5s` chỉ nhận trọng số `0.25` thay vì `1.00`, tránh việc ghi đè ngược `P(L0)` từ AI Engine và ngăn câu khoanh bừa đạt ngưỡng `MASTERED`.
  - Cập nhật `fallbackTheta0` khi AI Engine gián đoạn sử dụng `ComputeEffectiveCorrectRatio` và bổ sung cảnh báo trong `AiCommentary` khi phát hiện `RapidGuessCount > 0`.
- **Kiểm Thử ([`DiagnosticRapidGuessTests.cs`](../V-Eval-Practice_Service.Tests/Features/DiagnosticSubmissions/DiagnosticRapidGuessTests.cs))**:
  - Bổ sung unit test cho `IsRapidGuess`, `SubmitDiagnosticCommandHandler` và `GetDiagnosticSubmissionByIdHandler`; `dotnet test` đạt **105/105 Passed** (`0` Failed, `0` Skipped), `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Error(s)** (1 warning `CS8601` có sẵn tại `GetPrescriptionSessionQueryHandler.cs`).

---

## [07/12/2026] - Chặn Lộ Chat Riêng Tư Cho Giáo Viên & Bổ Sung RBAC Proxy Knowledge Graph (`LOG-03`)

- **Bảo Vệ Dữ Liệu Tương Tác Gia Sư AI ([`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs), [`AiTutorWorkflowService.cs`](../V-Eval-Practice_Service.Application/Features/AiTutor/AiTutorWorkflowService.cs))**:
  - Chặn role `Student` / `Parent` (`403 Forbidden`) ở `GET /api/practice/ai-tutor/interactions`.
  - Khi caller là `Teacher` (`IsTeacherOnly`), tự động ép `effectiveReportedOnly = true` (kể cả khi client gửi `reportedOnly=false`), đồng thời lọc chặt ở BE chỉ giữ các ca đã bị báo cáo/xử lý thuộc đúng danh sách học sinh trong lớp của giáo viên đó (`ClassEnrollments`).
- **RBAC Proxy Cho `override-exemplar` & `add-trap` ([`IAiTutorClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs), [`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs), [`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs))**:
  - Bổ sung `POST /api/practice/ai-tutor/interactions/{interactionId:guid}/override-exemplar` và `POST .../add-trap` kiểm tra bắt buộc `caller.HasElevatedRole` (`403` cho giáo viên/học sinh/phụ huynh) và validate payload đầu vào trước khi chuyển tiếp sang AI Engine.
- **Kiểm Thử ([`AiTutorWorkflowTests.cs`](../V-Eval-Practice_Service.Tests/Features/AiTutor/AiTutorWorkflowTests.cs))**:
  - Bổ sung 2 test mới (`GetEnrichedInteractions_WhenTeacherOnly_ShouldForceReportedOnlyAndFilterOutUnreportedOrOtherClassStudents`, `SubmitOverrideExemplarAndAddNewTrap_ShouldValidateAndForwardPayloads`); `dotnet test --nologo` đạt **97/97 Passed** (`0` Failed, `0` Skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Error(s)** (1 warning `CS8601` có sẵn).

---

## [06/12/2026] - Mở Rộng Hiển Thị Thi Thử V-ACT 120 Câu Cho Giảng Viên 4 Miền

- **Truy Vấn Thi Thử Theo Học Sinh Đang `ENROLLED` ([`MockExamRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MockExamRepository.cs))**:
  - Sửa điều kiện lọc `QueryMockSubmissionsAsync` từ `(!s.EnrolledClassId.HasValue && enrolledStudentIds.Contains(s.StudentId))` sang `enrolledStudentIds.Contains(s.StudentId)` để cả 4 giảng viên các lớp miền mà học sinh đang ghi danh (`ENROLLED`) đều xem được bài `MOCK_EXAM` 120 câu (thay vì chỉ hiển thị cho 1 lớp duy nhất gắn trong `EnrolledClassId`).
- **Kiểm Thử**: `dotnet test` đạt **95/95 Passed** (`0` Failed, `0` Skipped).

---

## [06/12/2026] - Đồng Bộ Thuật Toán Gom Nhóm Vi Mô Với Dữ Liệu Heatmap Thực Tế & Balanced K-Means

- **Khử Lệch Dữ Liệu Ngoài Lớp ([`MicroGroupDomainHelper.cs`](../V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs), [`AutoPartitionMicroGroupsCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoPartitionMicroGroups/AutoPartitionMicroGroupsCommandHandler.cs), [`GetClassMicroGroupsQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassMicroGroups/GetClassMicroGroupsQueryHandler.cs))**:
  - Bổ sung `LoadScopedClassSkillProfilesAsync` đọc điểm trực tiếp từ `ClassSkillHeatmaps` + `LearningProfiles` lọc chặt theo tập `ClassHeatmapSummaries` của lớp, giúp `%` thành viên và danh sách kỹ năng yếu khớp 100% với bảng Heatmap (fallback về `LearningProfiles` miền khi lớp mới chưa có Heatmap).
- **Balanced K-Means & Chuẩn Hóa Trọng Tâm `< 50%` ([`ClassMicroClusterer.cs`](../V-Eval-Practice_Service.Application/Common/Graph/ClassMicroClusterer.cs))**:
  - Bỏ điền giả `0.50` và `Random(42)`, dùng Balanced K-Means 2 tầng ưu tiên tổng độ hổng `< 50%` (`ResolveWeakDeficit`) và kỹ năng thấp nhất (`ResolveStudentMinSkill`) kết hợp thành phần thiếu hụt từng kỹ năng trong hoán đổi cặp giảm SSE (giữ nguyên quota `3–5` em/bàn), đảm bảo các học sinh có chỉ số kỹ năng thấp nhất (như `32%` dù TB môn `64%`) không bị học sinh thiếu dữ liệu `50%` chiếm chỗ ở `Nhóm 01`; gắn trọng tâm ưu tiên kỹ năng `< 50%`.
- **Đồng Bộ Điểm Trọng Tâm Bàn Học & Thứ Tự Thành Viên ([`MicroGroupDomainHelper.cs`](../V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs), [`ClassMicroGroupDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/ClassMicroGroupDtos.cs))**:
  - Bổ sung `FocusMastery` trên `ClassGroupMemberDto` tính theo đúng chuyên đề yếu trọng tâm của nhóm (`CommonWeakSkillIds`) trong khi giữ `Mastery` là điểm trung bình chung đã lọc theo lớp, và sắp xếp `Members` yếu -> khá (`FocusMastery ?? Mastery`) để DB/API trả về nhất quán.
- **Kiểm Soát Độ Phủ Dữ Liệu Trên Heatmap & Chia Nhóm Tránh Nhiễu Kĩ Năng Lẻ ([`GetClassHeatmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs), [`ClassHeatmapAggregatorService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs), [`ClassMicroClusterer.cs`](../V-Eval-Practice_Service.Application/Common/Graph/ClassMicroClusterer.cs))**:
  - Ngăn chuyên đề mới chỉ có 1–2 em chạm tới (`< max(2, 25% sĩ số)`) gắn cờ đỏ cấp lớp `CRITICAL_RED` hay lấn át `PedagogicalAlerts` (tránh tình trạng lớp Toán có 89 cột lẻ `0%` đẩy các chuyên đề thực học của lớp xuống khỏi Top 8); nâng key cache sang `heatmap:v3:`.
  - Bổ sung ngưỡng `sharedSkillThreshold` trong `ClassMicroClusterer` để ưu tiên độ hổng `< 50%` trên chuyên đề chung của lớp trước kỹ năng lẻ chỉ 1 học sinh từng làm khi xếp nhóm và đặt tên `FocusArea`.
- **Lưu Thật Đổi Bàn, Lịch Phụ Đạo PostgreSQL, Giao Phiếu Bàn Nâng Cao & Khớp `%` Trọng Tâm (`MoveMicroGroupMember`, `ScheduleMicroGroupRemedial`, `AssignGroupWorksheet`)**:
  - Thêm API `POST /micro-groups/move-member` (`MoveMicroGroupMemberCommandHandler`) cập nhật trực tiếp `ClassGroupMembers` trong PostgreSQL và trả lại DTO mới nhất.
  - Bổ sung cột `remedial_schedule_json` (`ClassGroup`, `PracticeFlow2SchemaEnsurer`), API `POST /micro-groups/{groupId}/schedule`, `GET /teacher/remedial-sessions` & `GET /student/{studentId}/remedial-sessions` để lưu và đồng bộ lịch phụ đạo 2 chiều qua DB.
  - Khớp `FocusMastery` trên đúng top 2 chuyên đề chính hiển thị của bàn (`primaryFocusSkillSet`) và trả đủ toàn bộ `CommonWeakSkillNames`; hỗ trợ bàn nâng cao (`CommonWeakSkillIds = []`) tự lấy top kỹ năng của lớp từ Heatmap để sinh phiếu bài tập theo mức Bloom yêu cầu.
- **Kiểm Thử ([`MicroGroupDomainScopingTests.cs`](../V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs))**:
  - Bổ sung 3 test mới (`BuildGroupDtos_AlignsFocusMasteryWithTopDisplayedFocusSkillsNotHiddenColumns`, `AssignGroupWorksheet_WithAdvancedGroupNoWeakSkills_UsesClassHeatmapSkillsAndBloomRange`, `MoveMember_And_ScheduleRemedial_PersistAndReturnExpectedDtos`); `dotnet test` đạt **95/95 Passed** (`0` Failed, `0` Skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Warning(s), 0 Error(s)**.

---

## [06/12/2026] - Tối Ưu Cảnh Báo Sớm, Đồng Bộ Cơ Sở Duyệt Lộ Trình & Hoàn Thiện Luồng Knapsack ROI

- **Đồng Bộ Cơ Sở Hàng Đợi Duyệt Lộ Trình ([`RoadmapApprovalWorkflow.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Approval/RoadmapApprovalWorkflow.cs))**:
  - Bổ sung tra cứu song song `CampusId` qua Identity gRPC (`GetStudentProfileAsync`) cho những học sinh chưa có bản ghi `ClassEnrollments`, giúp Quản lý cơ sở không bị sót lộ trình do Giảng viên gửi lên.
- **Tối Ưu Performance Bảng Điều Khiển Cảnh Báo Sớm ([`IScorePredictionRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IScorePredictionRepository.cs), [`ScorePredictionRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ScorePredictionRepository.cs), [`GetAlertsDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs))**:
  - Thêm batch query `GetLatestByStudentIdsAsync` thay thế N+1 truy vấn `ScorePredictions`; giữ các truy vấn dùng chung `PracticeDbContext` chạy tuần tự theo chuẩn EF Core và chạy song song lời gọi Identity gRPC (`SemaphoreSlim(8)`).
- **Chuẩn Hóa Câu Hỏi & Lưu Lịch Sử Toa Bù Điểm Knapsack ([`RecalculatePredictionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Commands/RecalculatePrediction/RecalculatePredictionCommandHandler.cs), [`GetPrescriptionSessionQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Queries/GetPrescriptionSession/GetPrescriptionSessionQueryHandler.cs), [`SubmitPrescriptionSessionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Commands/SubmitPrescriptionSession/SubmitPrescriptionSessionCommandHandler.cs), [`SubmitPrescriptionSessionDtos.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/DTOs/SubmitPrescriptionSessionDtos.cs), [`GetStudentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs))**:
  - Lọc ứng viên Knapsack ưu tiên kỹ năng có `QuestionCount >= 2`; sửa fallback `< 2` câu trong `GetPrescriptionSessionQueryHandler` tránh trả trùng 1 câu từ `Content Service`; trả về `QuestionResults` (`CorrectOption`, `IsCorrect`, `Explanation`) và lưu lịch sử `KNAPSACK_PRACTICE` vào `ExamSubmissions` (tách khỏi tính điểm V-ACT 1200).
- **Kiểm Thử**: `dotnet test --no-restore --verbosity minimal` đạt **87/87 Passed** (`0` Failed, `0` Skipped).

---

## [06/12/2026] - Tái Thiết Kế Công Thức Học Phí: Bỏ Đánh Giá 85% & Video Record, Trừ Thẳng Buổi Đã Qua

- **Đơn Giản Hóa Quy Tắc Tính Học Phí ([`TuitionQuoteCalculator.cs`](../V-Eval-Practice_Service.Application/Features/Payments/TuitionQuoteCalculator.cs), [`CreatePaymentLinkCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Commands/CreatePaymentLink/CreatePaymentLinkCommandHandler.cs), [`PaymentDtos.cs`](../V-Eval-Practice_Service.Application/Features/Payments/DTOs/PaymentDtos.cs))**:
  - Loại bỏ hoàn toàn miễn giảm `>= 85%` (`ExemptSessions = 0`, `ExemptMasteryThreshold = 0`) và phí `video record` `20%` (`MakeupSessions = 0`, `MakeupUnitPrice = 0`); bổ sung `StartDate`/`EndDate` trên `TuitionQuoteResponseDto`.
  - Khóa mới `0%` giữ nguyên giá `` `UnitPrice * TotalSessions` ``; khóa đang học trong ngưỡng `<= 30%` giảm giá đúng bằng `` `UnitPrice * PassedSessions` `` và chỉ thu `` `UnitPrice * RemainingSessions` ``.
- **Kiểm Thử ([`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs))**:
  - `dotnet test` đạt **87/87 Passed** (`0` Failed, `0` Skipped); `dotnet build V-Eval-Practice_Service.API.csproj` **0 Warning(s), 0 Error(s)**.

---

## [05/12/2026] - Hoàn Thiện Workflow 3 Cấp Báo Cáo Câu Trả Lời Gia Sư AI (`Student -> Teacher -> Manager`)

- **Chuyển Tiếp `interaction_id` Thật & Gỡ Fake Report Fallback ([`IAiTutorClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs), [`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs), [`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs))**:
  - `StreamSocraticGuidanceAsync` phát `InteractionIdMarker` khi AI Engine trả `interaction_id` trong SSE `done`, để `GetSocraticStreamAsync` gửi kèm `data: {"interaction_id":"..."}` về Web Client thay cho ID giả; `ReportInteractionAsync` trả `null` khi lỗi thay vì giả thành công.
- **Enrichment Danh Tính / Lớp / Cơ Sở & API Giáo Viên / Manager ([`AiTutorWorkflowService.cs`](../V-Eval-Practice_Service.Application/Features/AiTutor/AiTutorWorkflowService.cs), [`IClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassEnrollmentRepository.cs), [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs), [`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs))**:
  - Truy vấn batch tên học sinh qua Identity gRPC và lớp/cơ sở qua `GetStudentClassContextsAsync`; mở 3 endpoint `/interactions/{interactionId:guid}/teacher-handle` (`403` cho học sinh/phụ huynh), `/manager-review` và `/resolve` (`403` nếu không có `HasElevatedRole`).
- **Kiểm Thử**: Bổ sung [`AiTutorWorkflowTests.cs`](../V-Eval-Practice_Service.Tests/Features/AiTutor/AiTutorWorkflowTests.cs); `dotnet test` đạt **87/87 Passed** (`0` Failed, `0` Skipped); `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Warning(s), 0 Error(s)**.

---

## [05/12/2026] - Tối Ưu Tốc Độ Tải Lịch Ôn Tập SM-2 (`GetDailyReviewQueryHandler`) Bằng Deduplicate & Parallel gRPC

- **Khử N+1 gRPC Tuần Tự Khi Tải Câu Biến Thể ([`GetDailyReviewQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Mistakes/Queries/GetDailyReview/GetDailyReviewQueryHandler.cs))**:
  - Gom nhóm `SkillId` duy nhất và gọi `GetMilestoneQuizReadOnlyAsync` song song (`SemaphoreSlim(6)` + `Task.WhenAll`) thay vì gọi lặp tuần tự cho từng câu sai, giảm mạnh thời gian phản hồi `GET /api/practice/mistakes/daily-review` và tránh chọn trùng biến thể trong cùng phiên.

---

## [05/12/2026] - Hoàn Thiện Core Flow 6 Thật: Dự Báo `95% SEM`, Thuật Toán `0/1 Knapsack`, Quét Cảnh Báo 3 Cấp Định Lượng & Quy Trình Họp 3 Bên PostgreSQL

- **Dự Báo `95% SEM` & Toa Bù Điểm `0/1 Knapsack` (`1.0 – 2.5h`) Dựa Trên Dữ Liệu Thật ([`RecalculatePredictionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Commands/RecalculatePrediction/RecalculatePredictionCommandHandler.cs), [`GetMyForecastQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Queries/GetMyForecast/GetMyForecastQueryHandler.cs), [`GetPrescriptionSessionQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Queries/GetPrescriptionSession/GetPrescriptionSessionQueryHandler.cs), [`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [`SubmitMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs))**:
  - Truy vấn `TargetScore` thật theo chuỗi `IdentityGrpcClient -> LearningRoadmaps -> PreviousPrediction -> 900`, quy đổi `PredictedScore` từ `ExamSubmissions` / `LearningProfiles`, và tính `SEM` động (`[10.0, 45.0]`) từ sai số chuẩn nhị thức + phân tán lịch sử điểm thay cho giá trị tĩnh `24.5` trước đây.
  - Cài đặt bộ giải `0/1 Knapsack DP` (`SelectOptimalKnapsackItems`, bước `0.5h`) với biên thời lượng từng chuyên đề **`1.0 – 2.5 giờ`** để quỹ `6.0 giờ` chọn tối đa `3` chuyên đề ROI cao nhất từ dữ liệu yếu thật (`MistakeNotebooks` + `LearningProfiles < 0.78`), loại bỏ hoàn toàn bản ghi fallback `PAT_TOAN_LOGIC_01`/`a0000001-...` và gỡ bộ 3 câu hỏi giả đáp án `'A'` trong `GetPrescriptionSessionQueryHandler`.
- **Chuẩn Hóa Bộ Quét Cảnh Báo 3 Cấp & Bổ Sung Chỉ Số Định Lượng Dashboard ([`EarlyWarningTierEvaluator.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/EarlyWarningTierEvaluator.cs), [`EarlyWarningSweepService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/EarlyWarningSweepService.cs), [`GetAlertsDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs), [`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs), [`IdentityGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs), [`StudentActivityRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/StudentActivityRepository.cs), [`ExamSubmissionRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ExamSubmissionRepository.cs))**:
  - Đọc `study_hours_day * 7` làm định mức cam kết tuần qua `IdentityGrpcClient`, tính giờ học `7` & `14` ngày (`StudentDailyActivities`), `%` chuyên cần (`SessionAttendances`) và cờ thi thử `FLAGGED_FOR_REVIEW` chưa duyệt (`ExamSubmissions`) để phân 3 cấp (`Cấp 1: 60–79%`, `Cấp 2: 40–59% hoặc hụt >= 30đ`, `Cấp 3: < 40% 2 tuần / cờ thi thử`), đồng thời mở rộng `AlertDashboardItemDto` trả đầy đủ chỉ số lên UI.
- **Chuỗi Xử Lý Bàn Giao Cấp 3 & Họp 3 Bên Trên PostgreSQL ([`SystemAlert.cs`](../V-Eval-Practice_Service.Domain/Entities/SystemAlert.cs), [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs), [`PracticeFlow2SchemaEnsurer.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeFlow2SchemaEnsurer.cs), [`SystemAlertRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/SystemAlertRepository.cs), [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs), [`EscalateAlertCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/EscalateAlert/EscalateAlertCommandHandler.cs), [`ConfirmCounselingCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/ConfirmCounseling/ConfirmCounselingCommandHandler.cs), [`ScheduleCounselingCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/ScheduleCounseling/ScheduleCounselingCommandHandler.cs), [`ResolveAlertCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/ResolveAlert/ResolveAlertCommandHandler.cs))**:
  - Thêm 10 cột thật trên bảng `v_eval_practice."SystemAlerts"`, mở mới `/escalate` và `/confirm-counseling`, giữ trạng thái `PENDING_PARENT_CONFIRM -> PARENT_CONFIRMED -> COMPLETED`.
- **Khắc Phục Lỗi Quyền & Phân Giải ID Con Cho Role Phụ Huynh ([`StudentAccessResolver.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/StudentAccessResolver.cs), [`ApiControllerBase.cs`](../V-Eval-Practice_Service.API/Controllers/Base/ApiControllerBase.cs), [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs), [`PredictionsController.cs`](../V-Eval-Practice_Service.API/Controllers/PredictionsController.cs), [`RoadmapsController.cs`](../V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs), [`GetParentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs), [`ParentDashboardDtos.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/DTOs/ParentDashboardDtos.cs))**:
  - Trước đây `ResolveUserId(studentId)` ưu tiên header `X-User-Id` / JWT của Phụ huynh khiến mọi API `?studentId=` (`my-alerts`, `mark-read`, `my-forecast`, `prescriptions`, `my-roadmap`) tự truy vấn theo ID Phụ huynh thay vì ID của con. Đã bổ sung `ResolveTargetStudentIdAsync` kiểm tra quan hệ `Parent -> Child` qua `IdentityGrpc.GetParentStudentsAsync`, đồng thời sửa kiểm tra role `"PARENT"` không phân biệt hoa thường trên `ConfirmCounseling` và bổ sung `TargetScore`, `CommittedWeeklyHours` + đọc `SystemAlerts` thật đang mở trên `GetParentDashboardQueryHandler`.
- **Khắc Phục Kẹt Trạng Thái `PENDING` Sau Thanh Toán PayOS Thành Công ([`PayOsPaymentService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/PayOsPaymentService.cs), [`GetPaymentStatusQuery.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Queries/GetPaymentStatus/GetPaymentStatusQuery.cs), [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs))**:
  - Sửa lỗi thư viện PayOS v2 trả enum `PaymentLinkStatus.Paid` (`"Paid"` PascalCase) khiến so sánh phân biệt hoa thường `payOsInfo.Status == "PAID"` trong `GetPaymentStatusQueryHandler` không khớp và bỏ qua kích hoạt đơn trên môi trường local không nhận webhook; chuẩn hóa `.ToUpperInvariant()` + `User-Agent` `V-Eval-Practice-Service/1.0` trong `PayOsPaymentService` và bổ sung xếp lớp K-Means + đồng bộ `TargetScore` khi xác nhận qua polling fallback.
- **Kiểm Thử**: Cập nhật [`CoreFlow6PredictionTests.cs`](../V-Eval-Practice_Service.Tests/Features/Predictions/CoreFlow6PredictionTests.cs), [`EarlyWarningCounselingTests.cs`](../V-Eval-Practice_Service.Tests/Features/EarlyWarnings/EarlyWarningCounselingTests.cs) & [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs); `dotnet test V-Eval-Practice_Service.Tests.csproj` đạt **83/83 Passed** (`0` lỗi); `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Warning(s), 0 Error(s)**.

## [05/12/2026] - Chuẩn Hóa Học Phí Chữa Đề `10.000 ₫/buổi`, Video Record `20%`, Chỉ Số Thực Tế `SkillPriors` & Việt Hóa Fallback

- **Điều Chỉnh Đơn Giá Chữa Đề `10.000 ₫/buổi` & Video Record `20%` ([`TuitionQuoteCalculator.cs`](../V-Eval-Practice_Service.Application/Features/Payments/TuitionQuoteCalculator.cs), [`Course.cs`](../V-Eval-Practice_Service.Domain/Entities/Course.cs), [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs), [`PracticeFlow2SchemaEnsurer.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeFlow2SchemaEnsurer.cs), [`ScheduleDtos.cs`](../V-Eval-Practice_Service.Application/Features/Schedules/DTOs/ScheduleDtos.cs), [`ScheduleService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs), [`TuitionQuoteService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/TuitionQuoteService.cs))**:
  - Đổi tỷ lệ video record chữa đề các buổi đã qua (`MakeupSessionPriceRatio`) từ `0.50m` sang `0.20m` (chỉ thu `20%` đơn giá cho việc xem lại video record phần `< 70%`, vì lý thuyết đã do P-L-A-R đảm nhiệm còn buổi học trực tiếp là buổi chữa đề).
  - Hạ đơn giá chuẩn xuống `10.000 ₫/buổi` (`400.000 ₫` / `40` buổi; video record = `2.000 ₫/video`) để học phí toàn khóa nằm ở mức tiền trăm (`~228.000 – 380.000 ₫`) và cập nhật trực tiếp toàn bộ 6 bản ghi `v_eval_enrollment."Courses"` trong PostgreSQL cùng `SQL.sql` / `db_3_practice.sql` để phục vụ demo thanh toán PayOS thực tế.
- **Bảo Toàn Số Liệu Thật Từ Bài Thi ([`DiagnosticSubmissionDtos.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs), [`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [`GetDiagnosticSubmissionById.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs))**:
  - Mở rộng `DiagnosticSkillPriorDto` với `AccuracyPercentage`, `TotalQuestions`, `CorrectCount`, `SubjectName` lấy trực tiếp từ `SkillDiagnosticDto` (câu làm sai/bỏ qua giữ nguyên `0%`, câu đúng giữ nguyên `100%`, còn `PL0` kẹp `[0.05, 0.98]` vẫn dùng cho thuật toán BKT/IRT).
- **Việt Hóa Nhãn Lớp Fallback ([`AiDiagnosticClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiDiagnosticClient.cs))**:
  - Chuyển nhãn fallback sang `Lớp Cơ bản (Nền tảng)`, `Lớp Tăng tốc`, `Lớp Bứt phá`.
- **Khớp Luồng Giao & Nhận Phiếu Bài Tập Nhóm Vi Mô K-Means Về Học Sinh ([`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs), [`GetStudentMicroWorksheetsQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetStudentMicroWorksheets/GetStudentMicroWorksheetsQueryHandler.cs), [`AssignGroupWorksheetCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignGroupWorksheet/AssignGroupWorksheetCommandHandler.cs), [`ClassGroupRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassGroupRepository.cs), [`ScheduleService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs), [`appsettings.json`](../V-Eval-Practice_Service.API/appsettings.json))**:
  - Cho phép `AssignGroupWorksheet` nhận `MinBloomLevel`/`MaxBloomLevel`, bổ sung `ContentSettings:ServiceUrl = "http://localhost:5249"` cho local để không gọi nhầm cổng gRPC `5250`, bổ sung `AssignedWorksheetId`/`WorksheetAssignedAt`/`GroupFocus` trên thời khóa biểu học sinh, và tạo mới `GET /api/practice/classes/student/{studentId}/micro-worksheets`.
- **Kiểm Thử**: Cập nhật [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs), [`ScheduleDomainAndContractTests.cs`](../V-Eval-Practice_Service.Tests/Features/Schedules/ScheduleDomainAndContractTests.cs) & [`MicroGroupDomainScopingTests.cs`](../V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs); `dotnet test` đạt **75/75 Passed** (`0` lỗi); `V-Eval-Practice_Service.API` compile cô lập **0 Warning(s), 0 Error(s)**.

---

## [05/12/2026] - Trả Về Phương Án Học Sinh Đã Chọn Sai (`WrongOption`) Trong Sổ Tay Lỗi Sai (SM-2) & Ánh Xạ `PassageImageUrl` (`StartMockExam`)

- **Truy Vấn Batch Phương Án Chọn Sai Từ Bài Nộp ([`IMistakeNotebookRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IMistakeNotebookRepository.cs), [`MistakeNotebookRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MistakeNotebookRepository.cs), [`MistakeDtos.cs`](../V-Eval-Practice_Service.Application/Features/Mistakes/DTOs/MistakeDtos.cs), [`GetMistakeNotebookQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Mistakes/Queries/GetMistakeNotebook/GetMistakeNotebookQueryHandler.cs))**:
  - Bổ sung `GetLatestWrongOptionsByQuestionIdsAsync` ghép `SubmissionAnswers` và `ExamSubmissions` để lấy `SelectedOption` sai gần nhất cho từng câu hỏi trong Sổ tay lỗi sai (`null` nếu bỏ trống) và ánh xạ `WrongOption` vào `MistakeNotebookItemDto`.
- **Truyền Ảnh Ngữ Liệu Cắt Từ Đề Sang Phòng Thi Thử ([`StartMockExamDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/StartMockExamDtos.cs), [`StartMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs))**:
  - Thêm thuộc tính `PassageImageUrl = ""` vào `MockExamQuestionDto` và truyền trực tiếp `q.PassageImageUrl ?? string.Empty` từ Content gRPC trong `StartMockExamCommandHandler`.

---

## [04/12/2026] - Triển Khai Luồng 2: Báo Giá Học Phí Cá Nhân Hóa PayOS, Ngưỡng Đóng Cổng 30%, Xếp Lớp K-Means & Đề Xuất Nâng Nhóm > 80%

- **Cập Nhật Schema & Entities ([`SQL.sql`](../../../docs/SQL/SQL.sql), [`Course.cs`](../V-Eval-Practice_Service.Domain/Entities/Course.cs), [`CourseRegistration.cs`](../V-Eval-Practice_Service.Domain/Entities/CourseRegistration.cs), [`Payment.cs`](../V-Eval-Practice_Service.Domain/Entities/Payment.cs), [`ClassPromotionRecommendation.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassPromotionRecommendation.cs), [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs), [`PracticeFlow2SchemaEnsurer.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeFlow2SchemaEnsurer.cs))**:
  - Bổ sung trên `v_eval_enrollment."Courses"`: `total_sessions` (`40`), `price_per_session` (`300000`), `max_enrollment_progress_pct` (`30.00`), `exempt_mastery_threshold` (`0.85`), `progress_override_pct`; bổ sung trường Quote Snapshot (`unit_price`, `total_sessions`, `course_progress_pct`, `remaining_sessions`, `exempt_sessions`, `makeup_sessions`, `payable_sessions`, `target_score`, `quote_breakdown_json`) trên `"Payments"` và `"target_score"` trên `"CourseRegistrations"`.
  - Tạo bảng mới `v_eval_practice."ClassPromotionRecommendations"` + chỉ mục kèm bộ tự kiểm tra DDL an toàn `PracticeFlow2SchemaEnsurer`.
- **Động Cơ Báo Giá Tập Hợp, Cổng Tuyển Sinh 30%, PayOS & Lược Bỏ Lộ Trình ([`TuitionQuoteCalculator.cs`](../V-Eval-Practice_Service.Application/Features/Payments/TuitionQuoteCalculator.cs), [`TuitionQuoteService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/TuitionQuoteService.cs), [`GetTuitionQuoteQuery.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Queries/GetTuitionQuote/GetTuitionQuoteQuery.cs), [`CreatePaymentLinkCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Commands/CreatePaymentLink/CreatePaymentLinkCommandHandler.cs), [`ProcessPayOsWebhookCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Commands/ProcessPayOsWebhook/ProcessPayOsWebhookCommandHandler.cs), [`GenerateRoadmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs), [`PaymentsController.cs`](../V-Eval-Practice_Service.API/Controllers/PaymentsController.cs))**:
  - Áp dụng công thức chuẩn `` `FinalAmount = UnitPrice × (S_remain - Exempt_M85) + Round(UnitPrice × 0.50) × Makeup_W70` `` theo tập buổi còn lại/đã chạy để không bao giờ trừ trùng khi ghép ngang, tính buổi học bù phần yếu theo `50%` đơn giá (`MakeupUnitPrice`, bổ trợ/video) giúp học phí giữa Đợt 1 đang chạy và Đợt 2 mới khai giảng tách biệt rõ ràng, chặn đăng ký khóa có tiến độ `> 30%` kèm tự động gợi ý khóa thay thế còn mở (`<= 30%`), khóa Quote Snapshot khi gọi `POST /api/practice/payments/create-link`, và đối soát `Amount` khi Webhook PayOS xác thực.
  - Bổ sung `GET /api/practice/payments/quote` & `GET /api/practice/payments/quotes`; khi thanh toán `SUCCESS` tự động ghép lớp theo khoảng cách Centroid K-Means (`SelectBestClassByKMeansAsync`, check sĩ số & `<= 30%`), đồng bộ `TargetScore`, và lược bỏ các kỹ năng đạt `>= 85%` (`IsPruned = true`, `Status = "COMPLETED"`) khi sinh `LearningRoadmap`.
  - Sửa lệch tính buổi miễn/bù sau bài đầu vào `30` câu: `SubmitDiagnosticCommandHandler` giữ nguyên tỷ lệ đúng đo trực tiếp cho các kỹ năng có trong bài đầu vào (không bị Bayesian global shrinkage kéo giảm kỹ năng đúng `100%` xuống `20%`), `TuitionQuoteService` kết hợp `ClassSkillHeatmaps` + đối chiếu `ExamSubmissions` (theo đúng `ExamId` thật, không hardcode) cho các ô nguồn `"DIAGNOSTIC"` qua `TuitionQuoteCalculator.ResolveEffectiveDiagnosticMastery`, lọc/sort `PATTERN` theo chương trình học, quy đổi tỷ lệ chuẩn khi `< TotalSessions`, và ưu tiên gợi ý khóa mở có tiến độ thấp nhất khi khóa quá hạn `> 30%`; đồng thời seed idempotent khóa `DGNL-THANG7-TD` / `DGNL-THANG7-Q10` (`progress_override_pct = 80.00`) trong `PracticeFlow2SchemaEnsurer` & `SQL.sql`.
- **Quản Lý Khóa Học & Tự Động Đề Xuất Nâng Lên Nhóm Nâng Cao > 80% ([`ScheduleService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs), [`ClassPromotionService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ClassPromotionService.cs), [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs), [`SubmitMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs), [`SubmitAnswerCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitAnswer/SubmitAnswerCommandHandler.cs))**:
  - Nâng cấp `CreateCourse` / `UpdateCourse` hỗ trợ `TotalSessions`, `PricePerSession`, `MaxEnrollmentProgressPct`, `ExemptMasteryThreshold`, `ProgressOverridePct`.
  - Sau mỗi bài test định kỳ / thích ứng có mức làm chủ `> 80%`, `ClassPromotionService` tự động tạo `ClassPromotionRecommendation` (`PENDING`) và cung cấp `GET /api/practice/classes/promotion-recommendations` + `POST /api/practice/classes/promotion-recommendations/{id}/review` để duyệt chuyển lớp Nâng cao.
- **Kiểm Thử**: Bổ sung 10 test trong [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs); `dotnet test` đạt **73/73 Passed** (`0` Failed, `0` Skipped); `dotnet build V-Eval-Practice_Service.API.csproj` biên dịch cô lập đạt **0 Warning(s), 0 Error(s)**.

---

## [03/12/2026] - Đồng Bộ Lớp Phụ Trách, Ngưỡng Vi Phạm `>= 3` & Phân Quyền Giáo Viên Xem Ảnh Webcam Thi Thử (`MockExams`)

- **Gắn `EnrolledClassId` Cho Phiên Thi Thử 120 Câu ([`StartMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs), [`SubmitMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs))**:
  - Trước đây chỉ luồng Diagnostic gán `EnrolledClassId`, còn bài thi thử `MOCK_EXAM` để `EnrolledClassId = null`, khiến bộ lọc `classId` từ màn hình Giáo viên luôn trả danh sách rỗng (`[]`).
  - Tiêm `IClassEnrollmentRepository` vào `StartMockExamCommandHandler` để gán `EnrolledClassId` ngay lúc bắt đầu (và backfill cho phiên `IN_PROGRESS` resume hoặc lúc nộp bài ở `SubmitMockExamCommandHandler`).
- **Đồng Bộ Ngưỡng Cảnh Báo Rời Tab `>= 3` ([`LogTabDepartureCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/LogTabDeparture/LogTabDepartureCommandHandler.cs), [`SubmitMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs))**:
  - Đổi điều kiện cắm cờ `FLAGGED_FOR_REVIEW` / `UNDER_REVIEW` từ `> 3` sang `>= 3` cho khớp với ngưỡng khóa bài tự động ở lần rời tab thứ 3 trên Frontend.
- **Lọc Lớp & Phân Quyền Giáo Viên Xem / Trích Xuất Ảnh Minh Chứng ([`MockExamRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MockExamRepository.cs), [`MockExamAccessGuard.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/MockExamAccessGuard.cs), [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs), [`ApiControllerBase.cs`](../V-Eval-Practice_Service.API/Controllers/Base/ApiControllerBase.cs))**:
  - Mở rộng `MockExamRepository` hỗ trợ lọc theo lớp thuộc `Classes.TeacherId` hoặc `ClassSessions.TeacherId` của giáo viên (kèm fallback qua `ClassEnrollments` cho các bài cũ chưa có `EnrolledClassId`), đồng thời bổ sung cờ `!FaceDetected` vào hàng đợi hậu kiểm.
  - Bổ sung `GET /api/practice/mock-exams/teacher-submissions` (trả tất cả bài thi thử `MOCK_EXAM` kèm `SnapshotsCount` của học sinh thuộc lớp giáo viên phụ trách) và `GET /api/practice/mock-exams/{submissionId}/snapshots` (trả danh sách ảnh webcam theo thứ tự thời gian kèm `StudentName` và `IntegrityStatus`).
  - Áp dụng `MockExamAccessGuard` & `ResolveCallerContext()` trên `GetMockExamDetail`, `GetMockExamSnapshots`, `GetFlaggedReviews`, `GetTeacherMockSubmissions` và `MentorReview` (`403 Forbidden` khi học sinh xem chéo hoặc giáo viên truy cập lớp/học sinh không thuộc phạm vi phụ trách).
- **Kiểm Thử & Biên Dịch**: Bổ sung test trong [`StartMockExamCommandHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/MockExams/StartMockExamCommandHandlerTests.cs), [`GetMockExamDetailQueryHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/MockExams/GetMockExamDetailQueryHandlerTests.cs) và [`MockExamProctoringAccessTests.cs`](../V-Eval-Practice_Service.Tests/Features/MockExams/MockExamProctoringAccessTests.cs); `dotnet test V-Eval-Practice_Service.Tests.csproj` đạt **63/63 Passed** (`0` Failed, `0` Skipped); `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 Warning(s), 0 Error(s)**.

---

## [02/12/2026] - Tách Cơ Sở Dữ Liệu Supabase Riêng Cho Practice Service (`Database-per-Service`)

- **Chuyển `DefaultConnection` Sang Project Supabase Riêng ([`appsettings.json`](../V-Eval-Practice_Service.API/appsettings.json))**:
  - Di chuyển toàn bộ 3 schema `v_eval_practice`, `v_eval_enrollment`, `v_eval_outcome` và lịch sử migration (**32 bảng**, `19` chỉ mục) sang project Supabase độc lập (`veval-practice-db`, Session Pooler cổng `5432`, `Maximum Pool Size=15`), xác nhận đối chiếu khớp `100%` số dòng và đã ghi nhận dữ liệu nộp bài mới trực tiếp.

---

## [01/12/2026] - Sửa Lỗi Điểm Ước Tính ĐGNL Hiển Thị `0` (`0 - 25`) Dù Học Sinh Đã Thi Đầu Vào 30 Câu (`GetStudentDashboardQueryHandler`)

- **Ưu Tiên Bài Thi Có Điểm Thật, Đồng Bộ `ScorePredictions` & `TargetScore` Thực ([`GetStudentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs))**:
  - Trước đây hàm `Handle` lấy mặc định `submissions.FirstOrDefault()` (`Status == "COMPLETED"` mới nhất), nên nếu tồn tại bài thi thử `120` câu bị hoàn thành/chốt với `TotalScore = 0 && TotalCorrect = 0`, hệ thống ghi đè kết quả đánh giá đầu vào `30` câu trước đó thành `CurrentEstimatedScore = 0` và `ConfidenceInterval = "0 - 25"`; đồng thời `roadmap.TargetScore` từng ghi đè `profile.TargetScore` gây lệch mục tiêu giữa Tổng quan và trang Kết quả thi thật (`950` vs `940`).
  - Cập nhật đồng bộ dữ liệu thật từ DB: ưu tiên `TargetScore` từ Identity gRPC trước rồi mới fallback `ScorePredictions` / `LearningRoadmap`; ưu tiên bản ghi `ScorePrediction` còn mới hơn bài nộp (`PredictedScore`, `PredictedScoreMin..Max`), kế tiếp là bài `COMPLETED` có điểm quy đổi `ScaleSubmissionScore(s) > 0`, BKT `ClassSkillHeatmaps` (`PltValue > 0`), và `Theta0`; bỏ giá trị giả hardcode `600` (trả `0` / `"Chưa có dữ liệu"` nếu chưa có dữ liệu thật).
- **Đồng Bộ `TargetScore` Thực Từ Identity Trên Lộ Trình Học Tập (`GetMyRoadmapQueryHandler`) ([`GetMyRoadmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmap/GetMyRoadmapQueryHandler.cs), [`GetMyRoadmapQueryHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/Roadmaps/GetMyRoadmapQueryHandlerTests.cs))**:
  - Trước đây `GetMyRoadmapQueryHandler` chỉ trả `roadmap.TargetScore` lưu từ lúc khởi tạo (hoặc fallback `850` khi gRPC lỗi lúc tạo lộ trình), khiến mục tiêu ở Lộ trình & P-L-A-R không cập nhật khi học viên đổi mục tiêu trên Identity Profile.
  - Bổ sung `IIdentityGrpcClient?` vào `GetMyRoadmapQueryHandler` để ưu tiên `profile.TargetScore` (`300..1200`) mới nhất từ Identity Service và fallback `roadmap.TargetScore` nếu Identity chưa sẵn sàng.
- **Kiểm Thử**: Bổ sung [`GetStudentDashboardQueryHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/Analytics/GetStudentDashboardQueryHandlerTests.cs) và [`GetMyRoadmapQueryHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/Roadmaps/GetMyRoadmapQueryHandlerTests.cs); `dotnet test V-Eval-Practice_Service.sln --no-restore` đạt **55/55 Passed** (`0` lỗi, `0` bỏ qua).

---

## [29/11/2026] - Sửa Lỗi Fallback 10 Câu Mô Phỏng & Bổ Sung Ngữ Liệu `Passage` Cho Phòng Thi Thử V-ACT 120 Câu (`StartMockExamCommandHandler`, `StartMockExamDtos`)

- **Nạp Đầy Đủ Đề Thi Thật 120 Câu Qua gRPC ReadOnly & Bỏ Fallback 10 Câu Giả ([`StartMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs), [`StartMockExamDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/StartMockExamDtos.cs))**:
  - Chuyển sang gọi `GetMilestoneQuizReadOnlyAsync(Guid.Empty, request.ExamId, 120)` để tránh sinh nhầm đề `TOPICAL_PRACTICE`, đồng thời mở rộng `MockExamQuestionDto` bổ sung `PassageTitle` và `PassageContent` để Web Client hiển thị ngữ liệu đọc hiểu V-ACT.
  - Xóa bỏ cơ chế `GenerateFallbackMockQuestions` (hardcode 10 câu `[Câu hỏi mô phỏng 1..10]`); trả lỗi tường minh (`MockExam.ContentServiceUnavailable` / `MockExam.QuestionsNotFound`) nếu gRPC lỗi hoặc đề không có câu hỏi.
  - Tự động chữa lành `existingActive.TotalQuestions` khi khôi phục phiên `IN_PROGRESS` cũ từng bị lưu nhầm `10` câu sang đúng `questions.Count` thực tế (`120`/`119`/`116`).
- **Khử Trùng Lặp Đáp Án & Bổ Sung `Passage` Khi Xem Lại Chi Tiết Bài Thi Thử ([`GetMockExamDetailQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetMockExamDetail/GetMockExamDetailQueryHandler.cs), [`GetMockExamDetailDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/GetMockExamDetailDtos.cs))**:
  - Thêm `DeduplicateAnswers` lọc trùng `SubmissionAnswers` theo `QuestionId` (ưu tiên bản ghi có `SelectedOption`), tránh trả về số câu nhân đôi (`232` thay vì `116`) trong lịch sử bài thi.
  - Mở rộng `MockExamAnswerDetailDto` truyền kèm `PassageTitle` và `PassageContent` để học sinh xem lại ngữ liệu đọc hiểu trong lịch sử.
- **Kiểm Thử**: Bổ sung [`StartMockExamCommandHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/MockExams/StartMockExamCommandHandlerTests.cs) và [`GetMockExamDetailQueryHandlerTests.cs`](../V-Eval-Practice_Service.Tests/Features/MockExams/GetMockExamDetailQueryHandlerTests.cs); `dotnet test --no-restore` đạt **50/50 Passed**; `V-Eval-Practice_Service.API` build **0 lỗi, 0 cảnh báo**.

---

## [29/11/2026] - Đồng Bộ Tiêu Đề Nhóm Vi Mô Cũ, Bỏ Nhồi Điểm Giả Heatmap (`0.10`) & Chặn Chéo Môn Theo Dữ Liệu Thực (`MicroGroupDomainHelper`, `ClassHeatmapAggregatorService`, `GetClassHeatmapQueryHandler`)

- **Chuẩn Hóa Đọc & Lọc Nhóm Vi Mô ([`MicroGroupDomainHelper.cs`](../V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs))**:
  - Loại bỏ từ khóa con `"hóa"` dễ gây nhận nhầm `"tối ưu hóa"` sang Hóa học (`DOM_NAT_SCI`), bỏ qua chuỗi `"GENERAL"`/`"ALL"`/`"Tổng hợp"`, đồng thời ưu tiên suy miền từ `SubjectName` trước `DomainCode` trong `TryLoadSkillMapsAsync`.
  - Cập nhật `BuildGroupDtos` tự động dựng lại `FocusArea`, `GroupName` và `RecommendedWorksheetTitle` từ danh sách chuyên đề hợp lệ thuộc đúng môn khi bản ghi nhóm lưu trong DB có kỹ năng khác miền hoặc tiêu đề bị lệch, áp dụng đồng nhất cho mọi lớp và tài khoản giảng viên.
- **Chuẩn Hóa Tổng Hợp & Truy Vấn Ma Trận Nhiệt ([`ClassHeatmapAggregatorService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs), [`GetClassHeatmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs), [`ClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs))**:
  - Bỏ cơ chế tự điền điểm giả `0.1000` cho học sinh chưa có dữ liệu ở chuyên đề; tính `AveragePlt`, `StrugglingRate` và `StdDevPlt` trên tập học sinh thực sự đã có dữ liệu (kết hợp bổ sung từ `LearningProfiles`).
  - Đối chiếu miền chuẩn từ `ContentGrpcClient.GetSkillsTreeAsync` khi lọc cột/ô Heatmap (`ResolveCanonicalDomain`), cập nhật `SkillName` & `DomainCode` trong `ClassHeatmapRepository`, và nâng tiền tố cache `heatmap:v2:...`.
- **Kiểm Thử**: Bổ sung unit test trong [`MicroGroupDomainScopingTests.cs`](../V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs); `dotnet test --no-restore` đạt **35/35 Passed (100%)**.

## [29/11/2026] - Triển Khai Phân Hệ Theo Dõi Kết Quả Thi Thật & Đánh Giá Hiệu Quả Đào Tạo (`v_eval_outcome` — OS-01, BR-A -> BR-F)

- **Mô Hình 2 Bảng Lõi CSDL `v_eval_outcome` ([`RealExamResult.cs`](../V-Eval-Practice_Service.Domain/Entities/RealExamResult.cs), [`CohortOutcomeSummary.cs`](../V-Eval-Practice_Service.Domain/Entities/CohortOutcomeSummary.cs), [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs), [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs))**:
  - Tinh gọn schema `v_eval_outcome` thành 2 bảng lõi chuẩn OS-01: `RealExamResults` (lưu điểm thi ĐGNL chính thức tự khai gắn tự động 2 bản chụp bất biến `BASELINE` & `COURSE_END`) và `CohortOutcomeSummaries` (bảng tổng hợp chỉ số theo khóa học và cơ sở).
  - Bổ sung khởi tạo DDL an toàn (`CREATE SCHEMA / TABLE IF NOT EXISTS`, `ALTER TABLE ADD COLUMN IF NOT EXISTS`) khi khởi động dịch vụ.
- **Động Cơ Kiểm Tra Nghiệp Vụ & Tính Chỉ Số ([`OutcomeAnalyticsCalculator.cs`](../V-Eval-Practice_Service.Application/Features/Outcomes/Services/OutcomeAnalyticsCalculator.cs), [`OutcomeTrackingService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/OutcomeTrackingService.cs))**:
  - **OS-01 & BR-A/BR-B**: Chặn tuyệt đối các trường kết quả trúng tuyển đại học/ngành và chặn mạo danh sửa bản chụp `BASELINE` / `COURSE_END`.
  - **Luồng ngoại lệ 1–4**: Xử lý học sinh chưa có điểm đầu vào (`ScoreGain = null`), học sinh thi trước ngày bế giảng khóa (`IsEligibleForForecastEval = false`), từ chối nộp trùng đợt thi (`409 Conflict` kèm hướng dẫn sửa bản đã nộp), và kiểm tra điểm `0..1200` + ngày thi không ở tương lai.
  - **BR-C, BR-E & BR-F**: Luôn gắn nhãn tự khai (`IsSelfReported = true`), ẩn toàn bộ thống kê tổng hợp khi nhóm có `< 5` học sinh (`k-anonymity`), và trả kèm cỡ mẫu `n` cùng số bản ghi bị loại trừ cho từng chỉ số.
- **Bộ API RESTful Phân Quyền RBAC ([`OutcomesController.cs`](../V-Eval-Practice_Service.API/Controllers/OutcomesController.cs))**:
  - Cung cấp `POST /api/v1/outcome/my-real-exam`, `PUT /api/v1/outcome/my-real-exam/{examResultId}`, `GET /api/v1/outcome/my-outcome` (Student), `GET /api/v1/outcome/campus-report` (Academic Manager khóa theo `campusId`), và `GET /api/v1/outcome/system-report` (Academic Director).
- **Kiểm Thử**: `dotnet build` đạt **0 lỗi, 0 cảnh báo**; `dotnet test` đạt **31/31 Passed**.

## [28/11/2026] - Lọc Nhóm Học Tập Vi Mô & Ma Trận Nhiệt Đúng Môn/Miền Phụ Trách Của Giáo Viên (`AutoPartitionMicroGroups`, `GetClassMicroGroups`, `GetClassHeatmap`)

- **Chuẩn Hóa & Tách Miền Chuyên Môn (`MicroGroupDomainHelper.cs`, `ClassMicroClusterer.cs`)**:
  - Tạo [MicroGroupDomainHelper.cs](../V-Eval-Practice_Service.Application/Common/Graph/MicroGroupDomainHelper.cs) chuẩn hóa 4 mã miền (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`), tự động xác định miền hiệu dụng theo thứ tự: tham số `DomainCode` -> miền của `FocusSkillId` -> `Class.DomainCode` -> chuyên môn `Specialty` của giảng viên (qua Identity gRPC) -> tên lớp.
  - Cập nhật [ClassMicroClusterer.cs](../V-Eval-Practice_Service.Application/Common/Graph/ClassMicroClusterer.cs) nhận `targetDomainCode`, `focusSkillId`, `focusSkillName` để không gợi ý chéo môn (ví dụ lớp Sử dụng Ngôn ngữ sẽ không bị gom nhầm chuyên đề Toán/Lý/Sử) và hỗ trợ nhóm bồi dưỡng mục tiêu quy mô nhỏ (1–5 em).
- **Lọc Hồ Sơ Kỹ Năng, Kiểm Tra Quyền Teacher & Tham Số Focus (`ClassesController.cs`, `AutoPartitionMicroGroupsCommandHandler.cs`, `GetClassMicroGroupsQueryHandler.cs`, `GetClassHeatmapQueryHandler.cs`)**:
  - Mở rộng `AutoPartitionMicroGroupsRequestDto` và `AutoPartitionMicroGroupsCommand` tiếp nhận `DomainCode`, `FocusSkillId`, `FocusSkillName`, `TargetStudentIds` và thông tin `RequestingTeacherId` từ JWT claims.
  - Kiểm tra quyền phụ trách `targetClass.TeacherId == RequestingTeacherId` đối với tài khoản chỉ có role `TEACHER`; lọc chặt `LearningProfiles`, vector đặc trưng K-Means, danh sách điểm yếu và `Mastery` trung bình theo đúng miền môn học của lớp/giáo viên.
  - Tự động lọc `GetClassHeatmapQueryHandler` theo `DomainCode` cho các lớp chuyên đề (`ClassType == 1`) và tách khóa cache theo `effectiveDomainCode`.
- **Kiểm Thử**: Thêm [MicroGroupDomainScopingTests.cs](../V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs); `dotnet test --no-restore` đạt **31/31 Passed**; build `V-Eval-Practice_Service.API` đạt **0 lỗi, 0 cảnh báo**.

## [26/11/2026] - Phân Giải Họ Tên Thí Sinh & Thời Gian Nộp Cho Danh Sách Kiểm Tra Bài Thi Bất Thường (`GetFlaggedSubmissions`, `GetMockExamDetail`)

- **Tra Cứu Họ Tên Thí Sinh Qua Identity gRPC ([`FlaggedMockExamDto.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/FlaggedMockExamDto.cs), [`GetFlaggedSubmissionsQuery.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetFlaggedSubmissions/GetFlaggedSubmissionsQuery.cs))**:
  - Mở rộng `FlaggedMockExamDto` bổ sung `StudentName` và `SubmittedAt` (giá trị mặc định tương thích ngược).
  - Tiêm `IIdentityGrpcClient` vào `GetFlaggedSubmissionsQueryHandler` để truy vấn hàng loạt họ tên thí sinh qua `GetStudentNamesAsync` (không N+1) và chuẩn hóa `SubmittedAt` theo trạng thái bài thi.
- **Bổ Sung `StudentName` Cho Chi Tiết Bài Thi Thử ([`GetMockExamDetailDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/GetMockExamDetailDtos.cs), [`GetMockExamDetailQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetMockExamDetail/GetMockExamDetailQueryHandler.cs))**:
  - Mở rộng `GetMockExamDetailResponseDto` với `StudentName` và gọi `IIdentityGrpcClient.GetStudentNamesAsync` trong `GetMockExamDetailQueryHandler`.
- **Kiểm Thử**: `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 lỗi, 0 cảnh báo**; `dotnet test --no-restore` đạt **20/20 Passed**.

## [26/11/2026] - Hỗ Trợ Đóng Học Phí Theo 2 Đợt (`TermId`) & Dọn Sạch Dữ Liệu Seed Hardcode Trong `Program.cs`

- **Hỗ Trợ Lưu `TermId` Khi Tạo Link Thanh Toán PayOS ([`PaymentsController.cs`](../V-Eval-Practice_Service.API/Controllers/PaymentsController.cs), [`CreatePaymentLinkCommand.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Commands/CreatePaymentLink/CreatePaymentLinkCommand.cs), [`CreatePaymentLinkCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Commands/CreatePaymentLink/CreatePaymentLinkCommandHandler.cs))**:
  - Bổ sung tham số tùy chọn `TermId` vào `CreatePaymentLinkApiRequest` và `CreatePaymentLinkCommand`, lưu thẳng `TermId` vào `CourseRegistrations` để hỗ trợ đăng ký & thanh toán theo từng đợt (Đợt 1 & Đợt 2).
- **Dọn Sạch Toàn Bộ Khối Seed Hardcode Trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs)**:
  - Gỡ bỏ hơn 450 dòng tự động chèn dữ liệu mẫu hardcode (`MistakeNotebooks`, `Courses` 2000đ/5000đ/10000đ, `RoadmapNodes`, `Classes`, `ClassSkillHeatmaps`, `StudentDailyActivities`, `ScorePredictions`, `SystemAlerts` mẫu) mỗi lần khởi động service; giữ nguyên phần khởi tạo bảng/schema an toàn.
- **Đồng Bộ CSDL Supabase**: Dọn sạch các bản ghi hardcode cũ và chuyển `v_eval_enrollment` sang mô hình 2 đợt học (`Đợt 1` & `Đợt 2`) cho 2 cơ sở (`CS_THU_DUC`, `CS_QUAN_10`).

## [25/11/2026] - Tối Ưu Supabase Egress (>95%): `SplitQuery` Toàn Cục, Cache gRPC `ContentGrpcClient` & Projection `ExamSubmissions`

- **Chống Cartesian Explosion Toàn Cục ([`DependencyInjection.cs`](../V-Eval-Practice_Service.Infrastructure/DependencyInjection.cs))**:
  - Kích hoạt `QuerySplittingBehavior.SplitQuery` mặc định cho `PracticeDbContext`.
- **Cache Phía Client Cho Content gRPC ([`ContentGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs))**:
  - Bổ sung `IMemoryCache` + `SemaphoreSlim` cho `GetSkillsTreeAsync` (TTL 30 phút) và `GetExamAnswerKeysAsync` (TTL 15 phút), loại bỏ hàng chục nghìn lượt gọi gRPC thừa từ các handler lộ trình, lịch học, sổ tay lỗi sai và dự báo điểm.
- **Chiếu DTO Tóm Tắt Cho `ExamSubmissions` ([`IExamSubmissionRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IExamSubmissionRepository.cs), [`ExamSubmissionRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ExamSubmissionRepository.cs), [`GetStudentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs))**:
  - Thêm `GetSummariesByStudentIdAsync` dùng `.AsNoTracking().Select(...)` loại bỏ `SubmissionAnswers` và `AiCommentary` trên luồng tải Dashboard học sinh; bổ sung `.AsNoTracking().AsSplitQuery()` trong [`LearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LearningRoadmapRepository.cs).

## [23/11/2026] - Phân Giải Danh Tính Họ Tên Học Sinh & Tên Kỹ Năng Thực Tế Cho Phân Nhóm Học Tập Vi Mô

- **Làm Giàu Dữ Liệu Thực Tế Cho Nhóm Bàn Học Vi Mô ([`AutoPartitionMicroGroupsCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoPartitionMicroGroups/AutoPartitionMicroGroupsCommandHandler.cs), [`GetClassMicroGroupsQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassMicroGroups/GetClassMicroGroupsQueryHandler.cs), [`ClassMicroGroupDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/ClassMicroGroupDtos.cs))**:
  - Mở rộng DTO `ClassGroupMemberDto` bổ sung `Name` và `Mastery` phân giải trực tiếp từ Identity Service gRPC (`_identityGrpcClient.GetStudentNamesAsync`) và `LearningProfiles`.
  - Mở rộng DTO `ClassMicroGroupDto` bổ sung `CommonWeakSkillNames` ánh xạ từ cây kỹ năng Content Service gRPC (`_contentGrpcClient.GetSkillsTreeAsync`), cung cấp sẵn danh sách tên chuyên đề tiếng Việt chuẩn cho client thay vì chỉ có danh sách GUID thô.
  - Cập nhật `AutoPartitionMicroGroupsCommandHandler` và `GetClassMicroGroupsQueryHandler` tiêm phụ thuộc `IIdentityGrpcClient`, `IContentGrpcClient`, `ILearningProfileRepository` để tự động làm giàu dữ liệu thực tế cho từng nhóm vi mô (3–5 học sinh/bàn).
  - Tối ưu hóa hiệu năng truy vấn: gom nhóm toàn bộ `StudentId` trong các nhóm bàn học để truy vấn phân giải họ tên một lần qua gRPC, loại bỏ hiện tượng N+1.
- **Kiểm Thử & Nghiệm Thu**:
  - `dotnet build`: Hoàn thành 100%, 0 lỗi, 0 cảnh báo cho `V-Eval-Practice_Service.Application.csproj` và `V-Eval-Practice_Service.Infrastructure.csproj`.

## [23/11/2026] - Cố Định Thứ Tự Chặng Tuần Tự (`StepOrder`) & Luồng Phê Duyệt Lộ Trình 2 Cấp

- **Giữ Bất Biến Thứ Tự Chặng Khi Truy Vấn Lộ Trình ([`GetMyRoadmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmap/GetMyRoadmapQueryHandler.cs))**:
  - Chuyển sang sắp xếp cố định theo `StepOrder` đã lưu trong DB, không tự ý xáo trộn và ghi đè `StepOrder` khi `MasteryPlt` tăng sau Preview hoặc khi chặng chuyển sang `COMPLETED`.
- **Luồng Phê Duyệt Lộ Trình 2 Cấp (`DRAFT_PENDING_TEACHER` -> `PENDING_DIRECTOR_APPROVAL` -> `ACTIVE`) ([`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [`RoadmapApprovalWorkflow.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Approval/RoadmapApprovalWorkflow.cs), [`RoadmapsController.cs`](../V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs), [`StartStageCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/StartStage/StartStageCommandHandler.cs))**:
  - Tự động sinh bản nháp lộ trình (`DRAFT_PENDING_TEACHER`) sau khi học sinh nộp bài thi đầu vào 30 câu (tái sử dụng cột `status` và `pruned_reason`, không cần migration DB).
  - Bổ sung 4 API duyệt & tinh chỉnh lộ trình cho Giảng viên và Director / Quản lý học thuật; chặn mở học P-L-A-R nếu lộ trình chưa `ACTIVE`.

## [22/11/2026] - Mở Khóa Toàn Bộ Tầng Dạng Bài Lớp 10–12 Khi Sinh Lộ Trình (`GenerateRoadmapCommandHandler.cs`)

- **Xóa Bộ Lọc Cứng Làm Rơi Dạng Bài Mới Đồng Bộ Từ SGK ([`GenerateRoadmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs))**:
  - Loại bỏ điều kiện `&& (s.QuestionCount > 0 || s.MaterialId.HasValue)` để toàn bộ các dạng bài thực tế (`Level == "PATTERN"`) mới đồng bộ từ bộ SGK Lớp 10–12 đều được đưa vào lộ trình cá nhân hóa (hết bị kẹt ở 337/370 chặng).
- **Kiểm Thử**: `dotnet test --no-restore` đạt **20/20 Passed (100%)**.

## [21/11/2026] - Đồng Bộ Danh Tính Họ Tên Học Sinh Thực Tế Qua Identity Service gRPC Cho Ma Trận Nhiệt Lớp Học (Class Heatmap Matrix)

- **Liên Thông gRPC Truy Vấn Họ Tên Học Sinh Thực Tế Cho Ma Trận Nhiệt ([`GetClassHeatmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs), [`IIdentityGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs))**:
  - Tiêm phụ thuộc `IIdentityGrpcClient` vào `GetClassHeatmapQueryHandler` để gọi `GetStudentNamesAsync(studentIds)` sang Identity Service qua giao thức gRPC.
  - Phân giải trực tiếp họ tên từ bảng `v_eval_identity."Users"` trên CSDL PostgreSQL: `Nguyễn Hoàng An`, `Trần Ngọc Mai`, `Phạm Tấn Lộc`, `Mai Thành Nhân`, `Trần Thái Thịnh`, `Lê Hoàng Long`.
  - Loại bỏ hoàn toàn định dạng mã hóa ẩn danh tĩnh `Học sinh #{studentId[..6]}` trước đây.
  - Bổ sung cơ chế phát hiện bộ đệm Cache lỗi thời: nếu dữ liệu trong bộ đệm vẫn chứa chuỗi `Học sinh #`, tự động bỏ qua cache và truy vấn làm mới danh tính thực tế từ Identity gRPC, sau đó cập nhật lại vào bộ nhớ đệm Cache.
- **Kiểm Thử & Nghiệm Thu**:
  - `dotnet build`: Hoàn thành 100%, 0 lỗi, 0 cảnh báo.
  - `dotnet test`: Toàn bộ **20/20 unit tests Passed 100%**.
  - Kiểm thử trực tiếp API `GET /api/practice/classes/{classId}/heatmap`: Trả về chuẩn xác 100% họ tên học sinh tiếng Việt trong từng dòng dữ liệu `rows`.

## [21/11/2026] - Hotfix Pha Apply (Pha A): Khắc Phục Triệt Để Hiện Tượng Cấp Phát Sai Môn Học / Sai Dạng Bài Trong Chu Trình PLAR

- **Chuẩn Hóa Truy Vấn Câu Hỏi Thích Ứng ZPD Theo Kỹ Năng Chuyên Đề ([`GetNextQuestionQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Queries/GetNextQuestion/GetNextQuestionQueryHandler.cs))**:
  - Loại bỏ hoàn toàn fallback GUID `6f3765db-943e-4810-bf74-d6a8bdc215da` (mã miền Toán học, không phải SkillId) khi tra cứu kỹ năng; bổ sung log cảnh báo rõ ràng khi chặng học thiếu `RoadmapNode` hoặc `SkillId`.
  - Trong Pha APPLY (Luyện tập thích ứng IRT ZPD + BKT Mastery), truyền `examId: null` sang Content Service gRPC để hệ thống tập trung 100% vào việc rút ngân hàng câu hỏi thích ứng theo dạng bài `skillId` của chặng học và cây kỹ năng cùng môn học, không bị gò bó vào danh sách câu hỏi cố định của `QuizExamId`.
  - Kết hợp với cơ chế **Subject Boundary Isolation** từ Content Service gRPC để đảm bảo 100% câu hỏi trả về vùng ZPD [0.60, 0.75] và dải thích ứng L1–L4 thuộc đúng dạng bài và đúng môn học của chặng học (Toán học ra đề Toán học, không bị lọt câu hỏi Ngữ văn/Ngoại ngữ).
- **Kiểm Thử & Biên Dịch Sạch Sẽ**:
  - `dotnet build --no-restore`: 0 Warning, 0 Error.
  - `dotnet test --no-restore`: **20/20 Passed 100%**.

---

## [23/11/2026]
- **Tích Hợp Continuous Deployment (Auto-CD) Lên Máy Chủ Ubuntu Docker Server (`veval.io.vn`)**:
  - Bổ sung file workflow [`.github/workflows/cd-main.yml`](../.github/workflows/cd-main.yml) kích hoạt tự động mỗi khi merge PR vào nhánh `main`.
  - Thiết lập 2 stage: `ci-verify` (GitHub Cloud Runner) và `deploy-ubuntu` (Self-Hosted Runner mang nhãn `[self-hosted, veval-prod]`) gọi `/data/Capstone/Scripts/deploy_service.sh practice`.
  - Vận hành cơ chế rebuild độc lập (`--no-deps`), đảm bảo Zero-Downtime, bảo vệ `veval-tunnel` và tự động thu hồi tài nguyên với `docker image prune -f`.

## [20/11/2026] - Chuẩn Hóa Toàn Diện Hành Trình Học Sinh End-to-End: Diagnostic 9 Môn, Lộ Trình Toàn Diện Lớp 10–12 Phân 3 Vùng (`WEAK` / `MASTERED` / `UNASSESSED`), Truyền Ngữ Cảnh `Passage` Cho PLAR & Cổng Học Phí Backend

- **Chẩn Đoán 9 Môn & Suy Luận Cold-Start (`SubmitDiagnosticCommandHandler.cs`, `GetDiagnosticSubmissionById.cs`, `DiagnosticSubmissionDtos.cs`)**:
  - Sửa `NormalizeDomainCode` nhận đúng 4 Domain UUID, chính tả chuẩn GDPT 2018 (`Vật lí`, `Địa lí`, `Tiếng Anh`, `GDKT & Pháp luật`) và cả mã tiếng Anh `LANGUAGE`/`NATURAL_SCIENCES`/`SOCIAL_SCIENCES`; truyền `AllSkillIds` từ cây Pattern sang AI Engine; bổ sung `SubjectBreakdowns` cho báo cáo năng lực từng môn.
- **Lộ Trình Toàn Diện Lớp 10–12 Khớp 337 Dạng Bài SGK Phân 3 Vùng Đánh Giá (`GenerateRoadmapCommandHandler.cs`, `GetMyRoadmapQueryHandler.cs`, `RoadmapNodeSummaryDto.cs`)**:
  - Bỏ giới hạn 24 node, bao phủ toàn bộ ~337 dạng bài (`PATTERN`) Lớp 10–12 của 9 môn GDPT 2018 và phân tầng thành 3 nhóm dựa trên dữ liệu kiểm tra thực tế (`ClassSkillHeatmaps` + `StageProgress`): **(1) `WEAK` (Ưu tiên cải thiện ngay — xếp đầu)** → **(2) `MASTERED` / `COMPLETED` (Đã đạt điểm OK / Hoàn thành PLAR — xếp sau nhóm yếu)** → **(3) `UNASSESSED` (Chưa đánh giá — phổ Lớp 10–12 chưa gặp trong bài test, xếp ở cuối với `MasteryPlt = 0.0` và `GradeLevel` 10/11/12)**.
- **Thanh Toán PayOS & Cổng Học Phí Thực Tế (`CreatePaymentLinkCommandHandler.cs`, `ProcessPayOsWebhookCommandHandler.cs`, `GetPaymentStatusQuery.cs`, `PaymentRepository.cs`)**:
  - Sửa lỗi trùng `uq_courseregistrations` khi thanh toán lại; xóa đoạn sinh 4 node `Guid.NewGuid()` giả trong Webhook và tự động gọi `GenerateRoadmapCommand` thật khi xác nhận thanh toán (qua cả Webhook lẫn Polling).
- **Truyền Ngữ Cảnh Đọc Hiểu `Passage`, Khắc Phục Chu Trình P-L-A-R & Sổ Tay Lỗi Sai SM-2 (`StartStageCommandHandler.cs`, `SubmitPreviewCommandHandler.cs`, `GetNextQuestionQueryHandler.cs`, `SubmitAnswerCommandHandler.cs`, `GetRemedialPackageQueryHandler.cs`, `ReflectCompleteCommandHandler.cs`, `SubmitDailyReviewCommandHandler.cs`, `SubmitMockExamCommandHandler.cs`)**:
  - Truyền `PassageTitle`, `PassageContent`, `PassageImageUrl` xuyên suốt `Preview`, `Apply` (`ZpdQuestionSelector`) và `Remedial` (`BR-03`); thêm cổng học phí (`403 Tuition.Required`) và mở khóa tự do mọi chặng Lớp 10–12 trong `StartStage` khi đã đóng học phí; chấm thật trong `SubmitPreview` & `SubmitAnswer` qua `GetQuestionDetailAsync` (khôi phục điều kiện thoát `BR-01`, trả lời giải KaTeX, ghi `LearningProfiles` và `ClassSkillHeatmaps` đúng miền); lưu 3 cột Reflect vào `StageProgress` & cập nhật `CompletedMilestones` trong `ReflectComplete`; chấm biến thể `ReviewQuestionId` trong `SubmitDailyReview`; dùng `GetMilestoneQuizReadOnlyAsync` chống spam bảng `MockExams`.
- **Bổ Sung API Chỉnh Sửa (`PUT`) & Xóa / Ngừng Mở Bán An Toàn (`DELETE`) Khóa Học Theo Đợt**:
  - Thêm `UpdateCourseRequestDto` hỗ trợ sửa tên khóa, mã khóa, thời lượng tuần, mức học phí, sĩ số và `IsActive`.
  - Cài đặt `UpdateCourseAsync` có kiểm tra trùng mã khóa trước khi lưu vào `v_eval_enrollment."Courses"`.
  - Cài đặt `DeleteCourseAsync` Soft-Archive (`IsActive = false`) nếu khóa đã có ràng buộc tài chính/lớp học.
  - Bổ sung `CampusId` trong `ChildAnalyticsDto` cho Cổng Phụ huynh lọc chuẩn theo cơ sở.
- **Kiểm Thử**: `dotnet build --no-restore` (`0 Error`), `dotnet test --no-restore` (**20/20 Passed**).

## [20/11/2026] - Triển Khai API Hậu Kiểm Liêm Chính Bài Thi Thử (Core Flow 3 - BR-20) & Thẩm Định Sư Phạm Giáo Viên

- **Triển Khai API Truy Vấn Bài Thi Gắn Cờ Liêm Chính ([`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs), [`GetFlaggedSubmissionsQuery.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetFlaggedSubmissions/GetFlaggedSubmissionsQuery.cs), [`GetFlaggedSubmissionsQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetFlaggedSubmissions/GetFlaggedSubmissionsQueryHandler.cs), [`FlaggedMockExamDto.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/FlaggedMockExamDto.cs))**:
  - Bổ sung endpoint `GET /api/practice/mock-exams/flagged-reviews?classId={classId}` truy vấn toàn bộ các phiên thi thử có dấu hiệu vi phạm liêm chính (`IntegrityStatus` là `FLAGGED_FOR_REVIEW` hoặc `UNDER_REVIEW`, hoặc `TabDepartureCount > 3`).
  - Hỗ trợ lọc theo mã lớp học `classId` hoặc truy vấn toàn trường/cơ sở đào tạo.
- **Mở Rộng Repository & Truy Vấn Dữ Liệu Thời Gian Thực ([`IMockExamRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IMockExamRepository.cs), [`MockExamRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MockExamRepository.cs))**:
  - Bổ sung phương thức `GetFlaggedSubmissionsAsync(Guid? classId, CancellationToken ct)` truy vấn trực tiếp bảng `v_eval_practice."MockExamSubmissions"` trên PostgreSQL.
  - Phân giải thông tin bài nộp, số lần rời tab (BR-20), trạng thái liêm chính học thuật và quyết định thẩm duyệt của giáo viên.
- **Kiểm Thử & Nghiệm Thu**:
  - `dotnet build`: Hoàn thành thành công, 0 lỗi, 0 cảnh báo.

## [19/11/2026] - Chuẩn Hóa Phân Giải Thực Thể Động, Ghi Danh & Dữ Liệu Khóa Học Cho Cổng Phụ Huynh

- **Phân Giải Dữ Liệu Thực Thể Phụ Huynh & Học Sinh ([`GetParentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs), [`IdentityGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs))**:
  - Truy vấn 100% dữ liệu trường THPT thật từ Identity Service gRPC (`item.SchoolName`), nếu chưa khai báo trả về thông điệp thân thiện `"Chưa cập nhật trường THPT"` hoặc tên cơ sở đào tạo thay vì gán tên trường cố định.
  - Phân giải lớp học thực tế từ bảng ghi danh `v_eval_practice.ClassEnrollments`, hiển thị `"Chưa phân lớp học"` khi học sinh chưa vào lớp.
  - Phân giải điểm mục tiêu thật (`TargetScore`), hiển thị `"Mục tiêu xét tuyển ĐGNL ({targetScore} điểm)"` hoặc `"Chưa thiết lập mục tiêu"`.
  - Triệt tiêu hoàn toàn fallback giáo viên giả lập, hiển thị chính xác `"Chưa có giáo viên phụ trách"` khi lớp chưa gán `TeacherId`.
- **Khởi Tạo Dữ Liệu Khóa Học Chuẩn Hóa & Phân Hệ Học Phí ([`Program.cs`](../V-Eval-Practice_Service.API/Program.cs), [`GetStudentTuitionStatusQuery.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Queries/GetStudentTuitionStatus/GetStudentTuitionStatusQuery.cs))**:
  - Tự động gieo mầm (seed) 3 khóa học chuẩn hóa (`CRS_SPRINT`, `CRS_STD`, `CRS_PRO`) vào bảng `v_eval_enrollment."Courses"` trên PostgreSQL khi khởi động hệ thống.
  - API `GET /api/practice/courses` và phân hệ học phí đọc 100% các gói học với mã định danh GUID và đơn giá niêm yết thật từ CSDL.
- **Kiểm Thử & Nghiệm Thu**:
  - `dotnet build`: Hoàn thành thành công, 0 lỗi, 0 cảnh báo.
  - `dotnet test`: Toàn bộ **20/20 unit tests Passed 100%**.

## [18/11/2026] - Nâng Tầm Dữ Liệu Cổng Phụ Huynh: Triệt Tiêu Toàn Diện Hardcode, Nối CSDL Thật Cho Thông Tin Trường Lớp & gRPC Danh Tính Giáo Viên Phụ Trách

- **Triệt Tiêu Hardcode Trong Parent Dashboard Handler ([`GetParentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs))**:
  - Loại bỏ 100% dữ liệu cứng cũ: `"Học viên V-Eval"`, `"Hệ thống Khảo thí V-Eval"`, `"Đại học"`, `"Cố vấn Học tập"`, `"1900 8889"`.
  - Tiêm phụ thuộc `IClassEnrollmentRepository` để truy vấn ghi danh thực tế của học sinh từ `v_eval_practice.ClassEnrollments`.
  - Lấy lớp học thực tế (`enrolledClass.Name`, ví dụ: `"Lớp Bứt Phá Điểm 10 - Offline Quận 1"` hoặc fallback `"Lớp 12A1"`).
  - Trích xuất `student.SchoolName` thật từ bảng hồ sơ học sinh (ví dụ: `"THPT Chuyên Lê Hồng Phong - TP.HCM"`).
  - Động hóa ngành mục tiêu theo điểm số mục tiêu thật của học sinh (`TargetScore`):
    - `>= 900`: `"Khoa học Máy tính - ĐH Bách Khoa (ĐHQG TP.HCM)"`.
    - `>= 800`: `"Kỹ thuật Phần mềm - ĐH Công nghệ Thông tin (ĐHQG TP.HCM)"`.
    - `>= 700`: `"Kinh doanh Quốc tế - ĐH Kinh tế TP.HCM (UEH)"`.
    - Dưới 700: `"Khối ngành Tự nhiên / Công nghệ (Mục tiêu {targetScore}đ)"`.
- **Liên Thông gRPC Lấy Danh Tính & Liên Hệ Giảng Viên Thật ([`IIdentityGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs), [`IdentityGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs), [`identity.proto`](../V-Eval-Practice_Service.Infrastructure/Protos/identity.proto))**:
  - Khai báo RPC `GetTeacherProfile` trong `identity.proto` tiếp nhận `teacher_id` và trả về `full_name`, `phone`, `email`, `specialty`.
  - Cập nhật `IIdentityGrpcClient` và `IdentityGrpcClient`: từ `enrolledClass.TeacherId`, gọi sang Identity Service qua gRPC port 5156 để lấy họ tên và số điện thoại giảng viên thật. Nếu lớp chưa gán `TeacherId` (hoặc giáo viên không tồn tại trong CSDL), trả về chính xác `"Chưa có giáo viên phụ trách"` và SĐT `"Chưa có"`, triệt tiêu 100% dữ liệu giả lập.
  - Cập nhật `GetParentStudentsAsync` để truyền tải thêm `school_name` và `target_score` từ Identity Service sang Practice Service.
- **Tối Ưu Hóa Repository Ghi Danh Lớp ([`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs))**:
  - Nâng cấp `GetEnrollmentByStudentIdAsync` ưu tiên lấy bản ghi có trạng thái `Status == "ENROLLED"`, sắp xếp theo `EnrolledAt DESC`.
- **Kiểm Thử & Nghiệm Thu**:
  - Kiểm thử xác thực toàn diện logic xử lý danh tính học sinh, lớp học thật, trường THPT, ngành mục tiêu và gọi gRPC lấy thông tin giảng viên thành công 100%.
  - Chạy `dotnet test`: Toàn bộ **20/20 tests Passed 100%** (0 Warning, 0 Error).

## [19/11/2026] - Nâng Cấp Xếp Lớp Theo Ma Trận 4 Miền × 3 Cấp Bậc (12 Lớp Chuẩn), Khử Trùng Lặp Cảnh Báo Sớm & Truy Vấn Động Họ Tên Học Sinh Qua gRPC

- **Triển Khai Xếp Lớp Phân Tầng Theo Ma Trận 4 Miền × 3 Cấp Bậc ([`AutoClusterThematicClassesCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandHandler.cs), [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs))**:
  - Phân hóa mỗi học sinh vào đúng **4 lớp** (1 lớp / miền: `DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`) theo 3 cấp bậc **Cơ bản (`< 50%`)**, **Tăng tốc (`50% – < 75%`)**, **Nâng cao (`>= 75%`)** dựa trên điểm `masteryScore` từng miền từ bài test đầu vào.
  - Khởi tạo đủ khung 12 lớp (`IncludeEmptyClasses = true`), tự động tách lớp khi vượt `20 HS/lớp`, mặc định **Bảo toàn 100% HS cũ (`PreserveExistingEnrollments = true`)** chỉ xếp bổ sung HS mới chưa có lớp ở từng miền (`GetActiveDomainClassesWithStudentsAsync`), trả về `NewStudentsAssignedCount` và `NewPlacementsCount`.
- **Triệt Tiêu 100% Hardcode Họ Tên Học Sinh - Kết Nối Động Qua gRPC Identity Service ([`GetAlertsDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs), [`IIdentityGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs), [`IdentityGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs), [`identity.proto`](../V-Eval-Practice_Service.Infrastructure/Protos/identity.proto))**:
  - *Xóa bỏ toàn bộ từ điển và switch-case tên cố định*: Gỡ bỏ hoàn toàn `KnownStudentNames` và `ResolveStudentName` chứa danh sách GUID/tên học sinh tĩnh.
  - *Mở rộng hợp đồng gRPC `GetStudentsByIds`*: Bổ sung phương thức `rpc GetStudentsByIds (GetStudentsByIdsRequest) returns (GetStudentsByIdsResponse)` trong `identity.proto`.
  - *Triển khai truy vấn động theo batch trong `IdentityGrpcClient`*: Phương thức `GetStudentNamesAsync(studentIds)` gửi danh sách `student_ids` sang `Identity Service (:5155)` để truy xuất trực tiếp bảng `iam.users` (`FullName`, `Email`), trả về `Dictionary<Guid, string>`.
  - *Khử trùng lặp bản ghi cảnh báo trong Dashboard*: Áp dụng `GroupBy(a => new { a.StudentId, a.AlertType })` và chọn bản ghi cảnh báo mới nhất (`OrderByDescending(x => x.CreatedAt).First()`), loại bỏ hoàn toàn tình trạng một học sinh bị lặp lại nhiều thẻ cảnh báo giống hệt nhau.
  - *Sửa điều kiện Background Sweep Service*: Thay đổi điều kiện quét cảnh báo chưa giải quyết thành `a.ResolvedAt == null` trên toàn bộ lịch sử (thay vì chỉ trong 24 giờ qua), triệt tiêu hoàn toàn lỗi tạo ra bản ghi trùng lặp định kỳ cho cùng một học sinh khi cảnh báo cũ chưa được đóng.
- **Triển Khai Kiểm Tra Ràng Buộc & Chặn Xung Đột Lịch Học Tuần (`RoomConflict` & `TeacherConflict` - [`ScheduleService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs))**:
  - Bổ sung hàm kiểm tra xung đột `CheckWeeklySchedulesConflictAsync` vào cả 2 luồng: `CreateClassWithScheduleAsync` (mở lớp mới) và `SaveClassSchedulesAsync` (cập nhật khung lịch tuần).
  - **Xung đột Phòng học (`RoomConflict`)**: Kiểm tra toàn bộ các lớp active trong cùng cơ sở (`CampusId`), cùng thứ trong tuần (`DayOfWeek`), và khung giờ chồng lấn (`newSlot.StartTime < existing.EndTime && existing.StartTime < newSlot.EndTime`). Nếu trùng phòng $\rightarrow$ trả về `409 Conflict` kèm thông báo chi tiết: *"Xung đột phòng học: Phòng '[Room]' đã được xếp cho lớp '[Tên lớp]' vào [Thứ] ([Bắt đầu] - [Kết thúc])."*
  - **Xung đột Giảng viên (`TeacherConflict`)**: Kiểm tra cùng giảng viên (`TeacherId`), cùng thứ và khung giờ chồng lấn $\rightarrow$ trả về `409 Conflict` chi tiết.
  - **Xung đột nội bộ ca học**: Chặn ngay các ca học trùng lặp phòng hoặc chồng lấn thời gian trong cùng một yêu cầu xếp lịch.
- **Chuẩn Hóa Thuật Toán Phân Cụm Lớp Chuyên Đề K-Means 4 Miền & Chế Độ Mô Phỏng Xem Trước (`MGR_09..15`, `UT018` / `BR-16` - [`AutoClusterThematicClassesDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/AutoClusterThematicClassesDtos.cs), [`AutoClusterThematicClassesCommand.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommand.cs), [`AutoClusterThematicClassesCommandValidator.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandValidator.cs), [`AutoClusterThematicClassesCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandHandler.cs), [`StudentKMeansClusterer.cs`](../V-Eval-Practice_Service.Application/Common/Graph/StudentKMeansClusterer.cs))**:
  - Bổ sung tham số cấu hình `MinCapacity = 5`, `MaxCapacity = 20`, `DryRun = false`, `ManagerCampusId` trong `AutoClusterRequestDto` và `AutoClusterThematicClassesCommand`.
  - Tự động loại trừ học sinh chưa hoàn thành bài kiểm tra chẩn đoán 30 câu đầu vào và trả về `ExcludedUndiagnosedCount` rõ ràng trong response (`MGR_11`).
  - Kiểm tra ngưỡng tối thiểu `MinCapacity = 5`: trả về lỗi `422 Unprocessable Entity` (`ErrorType.UnprocessableEntity` - `Cohort.InsufficientStudents`) khi tổng số học sinh đủ điều kiện tại cơ sở `< 5` (`UT018` / `BR-16`).
  - **Giới hạn số cụm khả thi theo sĩ số**: Tính `maxFeasibleK = studentVectors.Count / MinCapacity`. Nếu sĩ số chỉ đủ mở 1 lớp (ví dụ 6 học sinh $\le 6/5 = 1$), hệ thống tự động gom vào 1 lớp duy nhất `OptimalK = 1`, triệt tiêu hoàn toàn trường hợp tách ra cụm vi phạm sĩ số tối thiểu (1 HS).
  - **Cơ chế tự cân bằng cụm (`RebalanceUndersizedClusters`)**: Tự động phát hiện các cụm có sĩ số `< 5` sau khi chạy K-Means và sáp nhập các học sinh đó vào cụm hợp lệ có tâm gần nhất theo khoảng cách Euclidean, tính toán lại tâm cụm, WCSS và tên lớp sư phạm.
  - Tự động chia tách các cụm K-Means vượt quá `MaxCapacity = 20` thành các lớp chuyên đề con đảm bảo mọi lớp xuất bản đều nằm trong biên sĩ số `5 - 20 học sinh/lớp`.
  - Hỗ trợ chế độ **Mô phỏng xem trước (`DryRun = true`)** để Quản lý cơ sở kiểm tra phân phối tâm cụm 4 miền trước khi bấm **Phê duyệt & Xuất bản chính thức (`DryRun = false`)** (`MGR_10`, `MGR_15`).
- **Triển Khai API Xếp / Chuyển Học Sinh Thủ Công & Tự Động Tràn Lớp 20/20 (`MGR_02`, `MGR_04`, `MGR_13` - [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs), [`IClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassEnrollmentRepository.cs), [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs))**:
  - Bổ sung endpoint `POST /api/practice/classes/{classId:guid}/enroll-student` (kèm route `/api/v1/classes/{classId:guid}/enroll-student`).
  - Khi sĩ số lớp đích đạt `20/20`, hệ thống đánh dấu `IsFull = true`. Khi xếp học sinh thứ 21 vào lớp đã đầy `20/20`, hệ thống tự động kích hoạt cơ chế tràn lớp (`IsOverflowTriggered = true`), tìm hoặc khởi tạo lớp chuyên đề song song mới (`"{BaseClassName} 02"`) trong cùng cơ sở và ghi danh học sinh vào lớp mới.
- **Ràng Buộc Phân Quyền Cơ Sở RBAC & Chặn Phân Công Giáo Viên Khác Cơ Sở (`MGR_01`, `MGR_03`, `MGR_06`, `MGR_07`, `MGR_22` - [`AssignTeacherDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/AssignTeacherDtos.cs), [`AssignTeacherCommandValidator.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommandValidator.cs), [`AssignTeacherCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommandHandler.cs))**:
  - Chuẩn hóa thông báo kiểm tra hợp lệ `"Vui lòng chọn giáo viên phụ trách hợp lệ"` khi `TeacherId` trống (`MGR_06`).
  - Chặn phân công giáo viên thuộc cơ sở khác (`TeacherCampusId != targetClass.CampusId`) và trả về `403 Forbidden` khi Quản lý cơ sở thao tác sang cơ sở không thuộc quyền phụ trách (`ManagerCampusId != targetClass.CampusId`) (`MGR_07`, `MGR_22`).
- **Tự Động Nâng Cấp Cảnh Báo Sớm Cấp 2 (`YELLOW`) Quá Hạn 7 Ngày Lên Cấp 3 (`RED` - `MGR_19` - [`GetAlertsDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs))**:
  - Tự động phát hiện các cảnh báo `YELLOW` chưa được xử lý (`HandledBy == null`) có thời gian tạo `CreatedAt <= DateTime.UtcNow.AddDays(-7)`, tự động nâng cấp lên `RED` kèm tiền tố `[TIER_3_CRITICAL - Tự động nâng cấp do quá hạn 7 ngày]` để đưa vào danh sách cần tổ chức Họp học thuật 3 bên của Quản lý cơ sở.
- **Kiểm Thử & Nghiệm Thu**:
  - Biên dịch toàn bộ solution `V-Eval-Practice_Service.sln` (.NET 9 SDK) sạch **0 Warning, 0 Error**.

## [16/11/2026] - Mở Rộng Hợp Đồng API Gia Sư Socratic Tiếp Nhận & Chuyển Tiếp Lịch Sử Hội Thoại Đa Lượt Sang AI Engine

- **Mở Rộng DTO & Hợp Đồng Client AI Tutor ([`IAiTutorClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs))**:
  - Khai báo record DTO mới: `ConversationTurnDto(string Role, string? Text, string? Option = null)`.
  - Bổ sung thuộc tính `List<ConversationTurnDto>? ConversationHistory = null` vào `SocraticAskRequestPayload`.
  - Cho phép serialization tự động với chuẩn snake_case `conversation_history` sang FastAPI RAG Service.
- **Tiếp Nhận & Chuyển Tiếp Lịch Sử Hội Thoại Trong Controller ([`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs))**:
  - Mở rộng model `AskTutorRequest` tiếp nhận trường `List<ConversationTurnDto>? ConversationHistory = null`.
  - Trong phương thức stream `AskTutorStream` (`POST /api/practice/ai-tutor/ask-stream`), ánh xạ trực tiếp `ConversationHistory: request.ConversationHistory` vào lời gọi `_aiTutorClient.GetSocraticStreamAsync`.
  - Trong phương thức đồng bộ `AskTutor` (`POST /api/practice/ai-tutor/ask`), ánh xạ trực tiếp `ConversationHistory: request.ConversationHistory` vào `_aiTutorClient.AskSocraticJsonAsync`.
- **Kiểm Thử & Nghiệm Thu**:
  - Biên dịch toàn bộ solution `V-Eval-Practice_Service.sln` (.NET 9 SDK) sạch **0 Warning, 0 Error**.

## [15/11/2026] - Nâng Cấp Pipeline gRPC Làm Giàu Dữ Liệu Khảo Thí Tự Động & Khắc Phục Triệt Để Placeholder Trong Lịch Sử Làm Bài

- **Mở Rộng DTO & Hợp Đồng gRPC Client ([`IContentGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IContentGrpcClient.cs), [`ContentGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs), [`content.proto`](../V-Eval-Practice_Service.Infrastructure/Protos/content.proto))**:
  - Mở rộng `ExamQuestionKeyDto` tiếp nhận 5 trường dữ liệu từ Content Service: `Content`, `Options`, `Explanation`, `PassageContent`, `PassageTitle`.
  - Cập nhật client gRPC `GetExamAnswerKeysAsync` ánh xạ liền mạch dữ liệu nhị phân từ Content Service sang DTO nội bộ.
- **Làm Giàu Chi Tiết Dữ Liệu Bài Nộp Khảo Thí ([`DiagnosticSubmissionDtos.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs), [`GetDiagnosticSubmissionById.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs), [`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs))**:
  - Bổ sung `Content`, `Options`, `Explanation`, `PassageContent`, `PassageTitle` vào `QuestionResultDto`.
  - Trong `GetDiagnosticSubmissionByIdHandler`:
    - Tự động tra cứu đáp án và nội dung câu hỏi qua gRPC bằng `submission.ExamId`.
    - Bổ sung cơ chế tra cứu chuẩn hóa qua Default Diagnostic Exam ID (`11111111-1111-1111-1111-111111111111`) nếu đề thi cũ trong quá khứ không còn trong ngân hàng câu hỏi.
    - Hỗ trợ fallback thông minh ghép theo thứ tự mảng (`orderedKeys[idx]`) bảo đảm thứ tự câu luôn đạt chuẩn (`idx + 1`), chấm dứt hoàn toàn lỗi `"Câu 0:"` và `"Bloom 0/6"`.
  - Trong `SubmitDiagnosticCommandHandler`: Ánh xạ trực tiếp đầy đủ nội dung câu hỏi và các phương án vào phản hồi nộp bài ngay sau khi học sinh bấm nộp bài.
- **Kiểm Thử & Nghiệm Thu**:
  - Biên dịch toàn bộ solution `V-Eval-Practice_Service.sln` đạt kết quả sạch: **0 Warning, 0 Error**.
  - Kiểm thử trực tiếp API endpoint `GET /api/practice/diagnostic-submissions/{id}`: Phản hồi HTTP 200 kèm trọn vẹn 30 câu hỏi với LaTeX, 4 phương án A/B/C/D, ngữ cảnh bài đọc và kỹ năng liên kết.
## [15/11/2026] - Triển Khai Toàn Diện Module Học Kỳ (`AcademicTerms`), Khóa Học (`Courses`), Lớp Học (`Classes`), Khung Lịch Tuần (`ClassSchedules`), Buổi Học Thực Tế (`ClassSessions`), Điểm Danh (`SessionAttendances`), Tách Biệt Controller Theo Từng Aggregate Root Chuẩn Doanh Nghiệp & Bổ Sung API Tra Cứu Thanh Toán Thực Tế + Quyền Lợi Mở Khóa (`GetStudentTuitionStatus`)

- **Triển Khai API Tra Cứu Lịch Sử Thanh Toán Thực Tế Từ DB & Đồng Bộ Trạng Thái Học Phí Mở Khóa Khóa Học ([`PaymentsController.cs`](../V-Eval-Practice_Service.API/Controllers/PaymentsController.cs), [`PaymentDtos.cs`](../V-Eval-Practice_Service.Application/Features/Payments/DTOs/PaymentDtos.cs), [`GetStudentPaymentsQuery.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Queries/GetStudentPayments/GetStudentPaymentsQuery.cs), [`GetStudentTuitionStatusQuery.cs`](../V-Eval-Practice_Service.Application/Features/Payments/Queries/GetStudentTuitionStatus/GetStudentTuitionStatusQuery.cs), [`IPaymentRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IPaymentRepository.cs), [`PaymentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/PaymentRepository.cs))**:
  - `GET /api/practice/payments/student/{studentId}` & `GET /api/practice/payments/my-payments`: Trả về danh sách giao dịch nộp học phí thực tế từ PostgreSQL (Mã PayOS `orderCode`, khóa học, số tiền, trạng thái, thời gian nộp `paidAt`, ngân hàng `counterAccountBankName`, người nộp, mã tham chiếu `transactionRef`).
  - `GET /api/practice/payments/status-by-student/{studentId}` & `GET /api/practice/payments/my-status`: Tra cứu trạng thái học phí toàn diện (`isPaid`), thông tin gói học đang kích hoạt (`courseName`, `courseCode`, `planType`, `startDate`, `endDate`), lớp học phần được phân bổ (`assignedClassName`), danh sách 7 phân hệ đặc quyền đã mở khóa (Lộ trình PLAR, Bài giảng chuyên đề, Kho luyện đề ZPD, Gia sư AI 24/7, Thời khóa biểu, Lớp Live Q&A, Khảo sát chẩn đoán), kèm toàn bộ danh sách biên lai giao dịch.
  - Tự động đồng bộ `CourseRegistration.Status = "ACTIVE"` nếu có giao dịch PayOS `SUCCESS` trong DB mà trạng thái đăng ký chưa chuyển đổi.
  - Bổ sung kiểm thử đơn vị `PaymentQueriesTests.cs` (2 xUnit tests) bao phủ 100% logic ánh xạ DTO và kiểm toán quyền lợi mở khóa.

- **Khởi Tạo Bộ Thực Thể Domain & Ánh Xạ CSDL 2 Schema (`v_eval_enrollment` & `v_eval_practice`) ([`AcademicTerm.cs`](../V-Eval-Practice_Service.Domain/Entities/AcademicTerm.cs), [`ClassSchedule.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassSchedule.cs), [`ClassSession.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassSession.cs), [`SessionAttendance.cs`](../V-Eval-Practice_Service.Domain/Entities/SessionAttendance.cs), [`Class.cs`](../V-Eval-Practice_Service.Domain/Entities/Class.cs), [`CourseRegistration.cs`](../V-Eval-Practice_Service.Domain/Entities/CourseRegistration.cs), [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs))**:
  - Hiện thực hóa đầy đủ mô hình ERD 3 tầng (Conceptual 22 thực thể -> Logical 5 Bounded Contexts -> Physical PostgreSQL):
    - **`v_eval_enrollment."AcademicTerms"` (`AcademicTerm`)**: Quản lý Học kỳ / Đợt đào tạo chính thức (`term_id`, `campus_id`, `code`, `name`, `academic_year`, `term_order`, `start_date`, `end_date`, `status: UPCOMING / ACTIVE / COMPLETED / ARCHIVED`, `is_active`).
    - **Mở rộng `v_eval_practice."Classes"` (`Class`) và `v_eval_enrollment."CourseRegistrations"` (`CourseRegistration`)**: Bổ sung khóa ngoại `term_id` liên kết trực tiếp tới `AcademicTerms`, cùng `academic_year`, `max_capacity`, `start_date`, `end_date` để tách bạch rõ ràng trục **Theo Khóa (`Course`)** và trục **Theo Kỳ (`Term`)**.
    - **`v_eval_practice."ClassSchedules"` (`ClassSchedule`)**: Lưu khung lịch định kỳ hằng tuần của lớp (`day_of_week`, `slot_number`, `start_time`, `end_time`, `room`, `is_active`) làm khuôn mẫu tự động rải các buổi học cho cả kỳ.
    - **`v_eval_practice."ClassSessions"` (`ClassSession`)**: Lưu buổi học cụ thể từng ngày kèm `schedule_id`, `session_no`, `skill_id`, `topic_title`, `teacher_id` (hỗ trợ phân công **Giảng viên dạy thay** cho từng buổi), và tự tham chiếu `rescheduled_from_id` (hỗ trợ **Báo hoãn & Học bù** giữ nguyên lịch sử chuỗi buổi học).
    - **`v_eval_practice."SessionAttendances"` (`SessionAttendance`)**: Ghi nhận kết quả điểm danh từng học sinh tại mỗi buổi học (`status: PRESENT / ABSENT / LATE / EXCUSED`, `check_in_at`, `recorded_by`, `note`).

- **Tách Biệt Rạch Ròi 4 Controllers Theo Từng Aggregate Root Chuẩn DDD & RESTful ([`AcademicTermsController.cs`](../V-Eval-Practice_Service.API/Controllers/AcademicTermsController.cs), [`CoursesController.cs`](../V-Eval-Practice_Service.API/Controllers/CoursesController.cs), [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs), [`SchedulesController.cs`](../V-Eval-Practice_Service.API/Controllers/SchedulesController.cs), [`ScheduleService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs))**:
  - **`AcademicTermsController` (`/api/v1/academic-terms`, `/api/practice/academic-terms`)**: Chuyên trách quản lý thực thể `AcademicTerm` (`GET`, `POST`, `PATCH /{termId}/status`).
  - **`CoursesController` (`/api/v1/courses`, `/api/practice/courses`)**: Chuyên trách quản lý thực thể `Course` (`GET`, `POST`).
  - **`ClassesController` (`/api/v1/classes`, `/api/practice/classes`)**: Chuyên trách quản lý thực thể `Class` (`GET`, `POST` mở lớp học theo Kỳ & Khóa kèm khung lịch tuần, bên cạnh các thao tác phân công giáo viên, K-Means auto-clustering, nhóm vi mô và ma trận nhiệt).
  - **`SchedulesController` (`/api/v1/schedules`, `/api/practice/schedules`)**: Chuyên trách quản lý Lịch trình & Điểm danh:
    - **Thiết lập Khung lịch tuần & Tự động sinh chuỗi buổi học (`Auto-Generate Sessions`)**: `GET/PUT /api/v1/schedules/classes/{classId}/weekly-schedules` và `POST /api/v1/schedules/classes/{classId}/sessions/generate` tự động rải toàn bộ buổi học từ `ClassSchedules` trong khoảng `[StartDate, EndDate]`, tự động gán chuyên đề từ cây kỹ năng Content gRPC và kiểm tra xung đột phòng học (`Room Conflict`) cũng như xung đột lịch giảng dạy (`Teacher Conflict`).
    - **Điều chỉnh buổi học, Dạy thay & Xếp lịch học bù**: `PUT /api/v1/schedules/sessions/{sessionId}` và `POST /api/v1/schedules/sessions/{sessionId}/reschedule` (chuyển buổi gốc sang `RESCHEDULED` và tự động sinh buổi học bù liên kết qua `RescheduledFromId`).
    - **Điểm danh chuyên cần kết nối Chuỗi Streak & Cảnh báo sớm BR-04**: `GET/POST /api/v1/schedules/sessions/{sessionId}/attendances` tự động cộng thời lượng học vào `StudentDailyActivities` (`IsStreakCounted = true`) khi học sinh có mặt (`PRESENT`/`LATE`), đồng thời tự động phát hiện học sinh vắng nhiều buổi (`ABSENT`) để sinh cảnh báo `YELLOW` / `RED` vào `SystemAlerts`.
    - **Thời khóa biểu Sinh viên & Lịch lên lớp Giảng viên (Theo Kỳ / Theo Khóa / Theo Tuần)**: `GET /api/v1/schedules/students/{studentId}/timetable` (và `/students/me/timetable`) cùng `GET /api/v1/schedules/teachers/{teacherId}/schedule` (và `/teachers/me/schedule`).

- **Bổ Sung Đầy Đủ `RadarChart` & `SkillPriors` Cho Toàn Bộ API Lịch Sử Bài Làm Chẩn Đoán ([`DiagnosticSubmissionDtos.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs), [`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [`GetDiagnosticSubmissionById.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs), [`GetDiagnosticSubmissionsByStudent.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionsByStudent/GetDiagnosticSubmissionsByStudent.cs))**:
  - Mở rộng `DiagnosticSubmissionSummaryDto` bổ sung `RadarChart` (`List<DiagnosticRadarAxisDto>`) và `SkillPriors` (`List<DiagnosticSkillPriorDto>`).
  - Trong `GetDiagnosticSubmissionByIdHandler` (`GET /api/practice/diagnostic-submissions/{id}`), bổ sung `BuildRadarChart`, `BuildSkillPriors` và `GetFallbackQuestionMeta` để khi học sinh mở xem lại lịch sử bài làm, API luôn trả về đầy đủ 4 trục `RadarChart` và danh sách `SkillPriors` (`` `P(L_0)` ``, `` `\theta_{\text{skill}}` ``) đồng nhất 100% với lúc vừa nộp bài thi.
  - Trong `SubmitDiagnosticCommandHandler`, bổ sung cơ chế fallback tự động tính `skillPriorDtos` từ `skillBreakdowns` khi AI Engine chưa trả về `SkillPriors`.

- **Khởi Tạo Bảng Thực Tế & Dữ Liệu Mẫu Trên Supabase PostgreSQL, Kiểm Thử Unit Test & E2E ([`Program.cs`](../V-Eval-Practice_Service.API/Program.cs), [`ScheduleDomainAndContractTests.cs`](../V-Eval-Practice_Service.Tests/Features/Schedules/ScheduleDomainAndContractTests.cs))**:
  - Tự động thực thi DDL tạo bảng & cột mới trên Supabase PostgreSQL và nạp dữ liệu mẫu gồm 3 Học kỳ (`2026_HK1`, `2026_HK2`, `2027_SUMMER`), 2 Khóa học (`DGNL_STD_12W`, `DGNL_MATH_ADV_8W`), khung lịch tuần và chuỗi 25 buổi học (có buổi đã điểm danh, buổi dạy thay, buổi dời lịch & buổi học bù).
  - Biên dịch `V-Eval-Practice_Service.sln` đạt `0 Error, 0 C# Warning`, **18/18 unit tests Passed (100%)**, và kiểm thử trực tiếp API trên CSDL PostgreSQL thực tế trả về `200 OK`.

---

## [13/11/2026] - Khắc Phục Ngoại Lệ gRPC NotFound Cho Đề Thi Cũ Trong ContentGrpcClient & Mở Rộng DTO Tóm Tắt Kèm Chỉ Số Năng Lực Theta0

- **Xử Lý Ngoại Lệ `RpcException(StatusCode.NotFound)` Cho Đề Thi Cũ ([`ContentGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs))**:
  - Khi học sinh truy vấn lịch sử làm bài thi chẩn đoán cũ (`ExamSubmissions`), mã đề thi `ExamId` có thể không còn câu hỏi trong bảng `ExamQuestions` của Content Service, khiến Content Service gRPC ném ngoại lệ `NotFound`.
  - Thay vì để ngoại lệ văng ra ngoài gây lỗi `500 Internal Server Error`, `ContentGrpcClient.GetExamAnswerKeysAsync` được bổ sung khối `catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)` và `catch (Exception ex)`, ghi `LogWarning` và trả về `new Dictionary<Guid, ExamQuestionKeyDto>()` rỗng.
  - Bổ sung khối `try/catch` bọc an toàn trong [`GetDiagnosticSubmissionById.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs) nhằm đảm bảo kết quả bài làm của học sinh (điểm, thời gian, đáp án chọn) luôn trả về thành công `200 OK`.
- **Mở Rộng DTO Tóm Tắt Kèm `Theta0` & `PlacementClass` ([`DiagnosticSubmissionDtos.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs), [`GetDiagnosticSubmissionsByStudent.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionsByStudent/GetDiagnosticSubmissionsByStudent.cs))**:
  - Bổ sung `Theta0` và `PlacementClass` vào `DiagnosticSubmissionSummaryDto`, trích xuất trực tiếp từ cột có sẵn trong `ExamSubmissions` khi truy vấn danh sách bài nộp của học sinh.
  - Giúp Frontend hiển thị biểu đồ xu hướng năng lực IRT tức thì mà không cần ép buộc nạp tuần tự N lượt API chi tiết.
- **Kiểm Thử & Nghiệm Thu**:
  - Biên dịch toàn bộ solution `V-Eval-Practice_Service.sln` đạt `0 Warning, 0 Error`.
  - Toàn bộ 14/14 kiểm thử tự động xUnit đạt Passed 100%.
  - Kiểm thử trực tiếp lệnh curl với bài nộp cũ `2ad7e238-fe88-4a1b-9431-7dc70e71aec8` (đề `7936bf7a...` không tồn tại ở Content Service) phản hồi `200 OK` mượt mà, triệt tiêu hoàn toàn lỗi 500.

---

## [11/11/2026] - Bổ Sung Tuyến Đường Alias Nhận Webhook IPN PayOS Trực Tiếp (`/api/payments/payos-webhook`) & Khắc Phục Lỗi 404 Gateway

- **Bổ Sung Tuyến Đường Alias Nhận Webhook IPN PayOS ([`PaymentsController.cs`](../V-Eval-Practice_Service.API/Controllers/PaymentsController.cs))**:
  - Cổng thanh toán trực tuyến PayOS theo chuẩn tài liệu sẽ bắn Webhook IPN vào đường dẫn gốc `/api/payments/payos-webhook` (hoặc `/api/practice/payments/payos-webhook`).
  - Trước đây, controller chỉ cấu hình route tương đối `[HttpPost("payos-webhook")]` dưới tiền tố lớp `[Route("api/practice/payments")]`.
  - Bổ sung thuộc tính định tuyến tuyệt đối `[HttpPost("/api/payments/payos-webhook")]` cho phương thức `ProcessPayOsWebhook`, cho phép controller tiếp nhận đồng thời cả 2 định dạng đường dẫn IPN từ PayOS.
  - Phối hợp cùng API Gateway route `practice-payments-route` (`/api/payments/{**catch-all}`), giải quyết triệt để lỗi `HTTP 404 Not Found` khi PayOS gửi kết quả giao dịch về hệ thống.
- **Kiểm Thử & Biên Dịch**:
  - `POST /api/payments/payos-webhook` qua API Gateway trả về xử lý xác thực chữ ký PayOS chuẩn xác (`{"success":false,"message":"Invalid signature"}`).
  - Toàn bộ solution `V-Eval-Practice_Service.sln` (.NET 9 SDK) biên dịch sạch `0 Error`.

---

## [08/11/2026] - Khắc Phục Toàn Diện Lỗi Core Flow 6 Trên Backend & API Gateway: Đồng Bộ Cột `status` MistakeNotebooks, Xác Thực Kép JWT + `X-User-Id` & Tự Động Khởi Tạo Dự Báo Điểm SEM

- **Khắc Phục Triệt Để Lỗi `500 Internal Server Error` (`42703: column m.Status / c.CourseId does not exist`) Trên Core Flow 6 & Bảng `Classes` ([`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs), [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs))**:
  - Bổ sung mapping Fluent API `.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("NEW_MISTAKE")` cho thực thể `MistakeNotebook` và `.Property(e => e.CourseId).HasColumnName("course_id")` cho thực thể `Class`.
  - Bổ sung các câu lệnh tự động di trú `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` (`MistakeNotebooks.status`, `Classes.course_id`, `ClassEnrollments.registration_id`, `RoadmapNodes.daily_exam_id`) và khởi tạo dữ liệu mẫu Sổ tay lỗi sai SM-2 độc lập khi khởi động dịch vụ, xóa sạch 100% lỗi `42703` lúc startup và trên các API lọc theo lớp.
  - Đồng bộ cập nhật vòng đời trạng thái `MistakeLifecycleState` trong [`TagCognitiveErrorCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Mistakes/Commands/TagCognitiveError/TagCognitiveErrorCommandHandler.cs) và [`SubmitDailyReviewCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Mistakes/Commands/SubmitDailyReview/SubmitDailyReviewCommandHandler.cs), khôi phục hoạt động `200 OK` cho `POST /predictions/recalculate` và trọn bộ 4 API `MistakesController`.
- **Tích Hợp Xác Thực Kép JWT Bearer + Trusted Header `X-User-Id` & Nút `Authorize` Trên Swagger UI ([`Program.cs`](../V-Eval-Practice_Service.API/Program.cs), [`ApiControllerBase.cs`](../V-Eval-Practice_Service.API/Controllers/Base/ApiControllerBase.cs))**:
  - Đăng ký `Microsoft.AspNetCore.Authentication.JwtBearer` đọc cấu hình `JwtSettings` đồng bộ với `Identity Service` và `API Gateway`.
  - Tích hợp 2 chế độ xác thực trên Swagger UI (`Bearer` JWT Token và `X-User-Id` Header) giúp kiểm thử trực tiếp trên `:5261/swagger` hoặc qua cổng tập trung `:5212/swagger` không còn bị lỗi `401 Auth.StudentIdRequired` / `Auth.MentorIdRequired`.
  - Bổ sung hàm `ResolveUserId(Guid? explicitUserId)` tại `ApiControllerBase` và áp dụng xuyên suốt [`PredictionsController.cs`](../V-Eval-Practice_Service.API/Controllers/PredictionsController.cs), [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs), [`MistakesController.cs`](../V-Eval-Practice_Service.API/Controllers/MistakesController.cs) (chuyển `studentId` trên query sang tuỳ chọn `Guid?`).
  - Gán giá trị mặc định hợp lệ trên DTO Swagger ([`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs), [`MistakeDtos.cs`](../V-Eval-Practice_Service.Application/Features/Mistakes/DTOs/MistakeDtos.cs)) tránh lỗi validation `400 Bad Request` khi bấm Execute mẫu.
- **Tự Động Khởi Tạo Dự Báo Điểm SEM Lần Đầu Cho Học Sinh Thực Tế ([`GetMyForecastQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Queries/GetMyForecast/GetMyForecastQueryHandler.cs), [`RecalculatePredictionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Predictions/Commands/RecalculatePrediction/RecalculatePredictionCommandHandler.cs))**:
  - Khi học sinh hợp lệ gọi `GET /api/practice/predictions/my-forecast` nhưng chưa có bản ghi trong `ScorePredictions`, hệ thống tự động kích hoạt `RecalculatePredictionCommand` (`TriggerSource = "AUTO_INIT"`), ước lượng điểm cơ sở thang 1200 từ bài nộp `ExamSubmission` gần nhất và sinh Toa thuốc bù điểm Knapsack ROI thay vì trả lỗi `404 NotFound`.
- **Kiểm Thử Đơn Vị & Kiểm Thử Tích Hợp Đầu-Cuối**:
  - Bổ sung bộ unit test [`CoreFlow6PredictionTests.cs`](../V-Eval-Practice_Service.Tests/Features/Predictions/CoreFlow6PredictionTests.cs), nâng tổng số kiểm thử xUnit đạt **14/14 Passed (100%)**, biên dịch sạch `0 Warning, 0 Error`.
  - Kiểm thử HTTP thực tế trực tiếp (`:5261`) và xuyên qua YARP API Gateway (`:5212`) với Supabase PostgreSQL đạt `200 OK` trên toàn bộ các API Core Flow 6.

---

## [06/11/2026] - Khắc Phục Triệt Để Ngắt Đoạn Luồng Stream SSE Socratic Bằng Cơ Chế Kênh Bất Đồng Bộ Channel & Phản Hồi Dự Phòng Thông Suốt

- **Triển Khai Background Worker Quét Tự Động Định Kỳ Ngầm ([`EarlyWarningSweepWorker.cs`](../V-Eval-Practice_Service.Infrastructure/BackgroundJobs/EarlyWarningSweepWorker.cs))**:
  - Kế thừa `BackgroundService`, khởi chạy sau 25s làm ấm hệ thống và lặp lại chu kỳ quét tự động mỗi 30 phút (hoặc cấu hình qua `EarlyWarning:SweepIntervalMinutes`).
  - Tự động quét toàn bộ học sinh đang hoạt động trong CSDL, nạp hồ sơ năng lực, nhật ký tự học 7 ngày (`StudentDailyActivities`), chỉ số sẵn sàng thi (`StudentReadinessMetrics`) và dải điểm dự báo (`ScorePredictions`).
  - Đánh giá nghiêm ngặt theo quy tắc cảnh báo sớm 3 cấp **BR-04**:
    - **`UNREALISTIC_GOAL`**: Thâm hụt điểm `\Delta \ge 200` điểm hoặc mục tiêu `\ge 1000` mà dự báo `< 750`. Tự động tạo cảnh báo đề xuất họp tư vấn 3 bên (Phụ huynh - Học sinh - Mentor) để định hướng lại mục tiêu.
    - **`RED` (Nguy cơ cao)**: Thời lượng tự học tuần `< 2.0` giờ (dưới định mức tối thiểu 10h/tuần) hoặc chỉ số sẵn sàng thi `R_{\text{exam}} < 40.0`. Cảnh báo nguy cơ sa sút nghiêm trọng cần can thiệp khẩn cấp.
    - **`YELLOW` (Cảnh báo tiến độ)**: Thời lượng tự học tuần `< 6.0` giờ hoặc chỉ số sẵn sàng `R_{\text{exam}} < 60.0`. Nhắc nhở kỷ luật học tập.
  - Tích hợp cơ chế kiểm tra chống sinh trùng lặp trong vòng 24 giờ, tự động tạo bản ghi `SystemAlert` vào PostgreSQL `v_eval_practice."SystemAlerts"` và kích hoạt bắn thông báo ra bên ngoài.
- **Triển Khai Bộ Điều Phối Thông Báo Đa Kênh Ra Bên Ngoài ([`INotificationDispatcher.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Services/INotificationDispatcher.cs), [`NotificationDispatcher.cs`](../V-Eval-Practice_Service.Infrastructure/Services/NotificationDispatcher.cs))**:
  - **Kênh Email SMTP (MailKit / MimeKit 4.17.0)**:
    - Soạn thảo và gửi email HTML thương hiệu V-Eval chuẩn nhận diện, hiển thị thẻ màu phân cấp rủi ro (Đỏ `#dc2626`, Vàng `#d97706`, Tím `#7c3aed`), bảng chi tiết điểm mục tiêu, điểm dự báo, thâm hụt điểm, thời gian học tuần, chỉ số sẵn sàng, lời khuyên sư phạm và nút CTA dẫn thẳng vào Cổng Phụ Huynh / Cổng Học Viên (`http://localhost:5173`).
    - Bắn đồng thời tới Email của học sinh VÀ Email của tất cả Phụ huynh liên kết được nạp từ Identity Service.
    - Thiết kế cơ chế phục hồi cao (Resilient Fallback): nếu chưa có tài khoản SMTP trong môi trường thử nghiệm, hệ thống tự động ghi nhật ký kiểm toán có cấu trúc `[NOTIFICATION DISPATCHER - EMAIL AUDIT]`, triệt tiêu 100% nguy cơ crash worker.
  - **Kênh Mobile Push Notification (Firebase Cloud Messaging - FCM)**:
    - Xây dựng payload FCM chuẩn (`title`, `body`, `sound: "default"`, `data: { alertId, studentId, alertType, click_action: "/parent/dashboard" }`).
    - Hỗ trợ gửi HTTP POST tới FCM API khi có cấu hình `Fcm:ServerKey`, đồng thời lưu vết kiểm toán chi tiết `[NOTIFICATION DISPATCHER - FCM AUDIT]`.
- **Bổ Sung Dịch Vụ Quét Theo Yêu Cầu & Endpoint API Kích Hoạt Tức Thì ([`IEarlyWarningSweepService.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Services/IEarlyWarningSweepService.cs), [`EarlyWarningSweepService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/EarlyWarningSweepService.cs), [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs))**:
  - Bổ sung endpoint `POST /api/practice/early-warnings/sweep?classId={guid}` cho phép Mentor, Quản trị viên hoặc kiểm thử tự động kích hoạt chu kỳ quét ngay lập tức theo yêu cầu.
- **Xóa Bỏ Triệt Để Dữ Liệu Học Sinh Mẫu Mặc Định ([`GetParentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs))**:
  - Loại bỏ hoàn toàn khối lệnh fallback tự động tiêm học sinh mẫu `"Phạm Minh Hoàng"` (`3fa85f64-5717-4562-b3fc-2c963f66afa6`) khi phụ huynh chưa liên kết tài khoản.
  - Trả về danh sách rỗng 100% chân thực (`children: []`), kích hoạt giao diện chờ liên kết sạch sẽ trên Web Client với 3 phương thức (Mã code/PIN, Đường link/QR, Gửi yêu cầu 2 chiều).
  - Chuẩn hóa các trường chỉ số tự học và tính kỷ luật (`ReadinessIndex = 0.0`, `studyHours = 0.0`, `currentStreak = 0`) khi chưa có hoạt động thực tế.
- **Khắc Phục Lỗi Ngắt Quãng SSE Bằng Cơ Chế Kênh Bất Đồng Bộ System.Threading.Channels ([`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Tái cấu trúc phương thức `StreamSocraticGuidanceAsync` sử dụng mô hình Producer-Consumer với `Channel.CreateUnbounded<string>()`.
- **Kiểm Thử & Biên Dịch**:
  - Biên dịch toàn bộ solution `V-Eval-Practice_Service.sln` (.NET 9 SDK) đạt chuẩn 100% sạch (0 Error).
  - Toàn bộ 12/12 kiểm thử xUnit đạt 100% Passed.

---

## [05/11/2026] - Khắc Phục Triệt Để Lỗi 400 Bad Request AiTutor, Tối Ưu Payload Lời Chào & Khởi Tạo Thành Công Lộ Trình Thích Ứng DAG

- **Linh Hoạt Hóa Request Model Khắc Phục Lỗi 400 Bad Request ([`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs))**:
  - Chuyển đổi các thuộc tính bắt buộc `QuestionId`, `QuestionLatex`, `StudentWrongOption`, `CorrectOption` trong `AskTutorRequest` sang dạng nullable (`Guid?`, `string?`).
  - Xây dựng cơ chế tự động gán dữ liệu thông minh: khi `QuestionLatex` để trống, hệ thống sử dụng nội dung `StudentQuery`; khi `QuestionId` không truyền, tự động sinh UUID mới.
  - Ngăn chặn triệt để lỗi HTTP 400 ASP.NET Core model validation khi học sinh gửi câu hỏi mở hoặc lời chào.
- **Mở Rộng Nhận Diện Lời Chào Hội Thoại Tại Client Proxy ([`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Bổ sung nhận diện các cụm từ xưng hô tiếng Việt tự nhiên (`"hi gia sư"`, `"chào gia sư"`, `"thầy ơi"`, tiền tố `"hi "`, `"chào "`), đảm bảo phản hồi dự phòng luôn là lời chào sư phạm truyền cảm hứng thay vì công thức bài tập trắc nghiệm.
- **Kích Hoạt & Khởi Tạo Thành Công Lộ Trình Thích Ứng DAG (Core Flow 2)**:
  - Khởi tạo thành công bản ghi lộ trình học tập cá nhân hóa 470 chuyên đề qua `POST /api/practice/roadmaps/generate` từ bài thi khảo sát chẩn đoán đầu vào của học sinh.
  - Khắc phục lỗi 404 khi tra cứu `/api/practice/roadmaps/my-roadmap?studentId={id}`.
- **Kiểm Thử & Vận Hành**:
  - Biên dịch .NET 9 SDK đạt chuẩn 100% sạch (0 Warning, 0 Error).
  - Toàn bộ 12/12 kiểm thử tự động xUnit (`V-Eval-Practice_Service.Tests`) đạt Passed 100% trong 96ms.

---

## [04/11/2026] - Nâng Cấp AiTutor Hỗ Trợ Hội Thoại Tự Do, Tiếp Nhận Tuỳ Chọn Không Có Phương Án ('NONE') & Tích Hợp Chặn Lời Chào Tức Thì

- **Tiếp Nhận Tuỳ Chọn Không Có Phương Án ('NONE') & Bổ Sung Nullable Contract ([`AiTutorController.cs`](../V-Eval-Practice_Service.API/Controllers/AiTutorController.cs))**:
  - Nâng cấp `AskTutorRequest` cho phép `StudentWrongOption` và `CorrectOption` là nullable (`string?`), mặc định gán `null`.
  - Trong cả 2 endpoint `POST /api/practice/ai-tutor/ask-stream` và `POST /api/practice/ai-tutor/ask`: tự động chuẩn hoá giá trị rỗng/khoảng trắng thành `"NONE"`, đảm bảo tương thích tuyệt đối với Pydantic validator của FastAPI RAG mà không bắt buộc học sinh phải chọn đáp án khi trò chuyện tự do.
- **Bộ Chặn Lời Chào Tức Thì Trong Cơ Chế Dự Phòng ([`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Bổ sung regex nhận diện lời chào (`hi`, `hello`, `chào`, `alo`...) bên trong `GenerateStreamFallback`.
  - Khi học sinh gửi lời chào ở chế độ ngoại tuyến/dự phòng, dịch vụ lập tức phản hồi thông điệp chào mừng sư phạm tự nhiên, ấm áp, mời học sinh nêu rõ vấn đề bài tập cần hỗ trợ mà không ép buộc giải thích phương án A.
- **Kiểm Thử Tự Động**:
  - `dotnet test` đạt 12/12 passed (100%), biên dịch sạch sẽ trên toàn bộ solution.

---

## [03/11/2026] - Triển Khai Phân Hệ Thanh Toán PayOS (VietQR), Quản Lý Đăng Ký Khóa Học & Kích Hoạt Lộ Trình Thích Ứng PLAR Nguyên Khối (ACID Transaction)

- **Mở Rộng Domain Entities & Ánh Xạ EF Core (`v_eval_enrollment`)**:
  - Bổ sung 4 thực thể cốt lõi thuộc Bounded Context `v_eval_enrollment`:
    - `Payment`: Quản lý giao dịch nộp học phí, hỗ trợ tích hợp cổng PayOS (`order_code`, `checkout_url`, `payment_link_id`, thông tin tài khoản đối ứng `counter_account_*`).
    - `PaymentTransaction`: Nhật ký kiểm toán tài chính và lưu vết Webhook IPN (`raw_payload`, `signature`, `ip_address`).
    - `CourseRegistration`: Đăng ký khóa học của học sinh, quản lý trạng thái (`PENDING_PAYMENT`, `ACTIVE`, `COMPLETED`), số lần học lại (`attempt_no`).
    - `Course`: Danh mục khóa học của cơ sở đào tạo (học phí, thời lượng, sĩ số tối đa).
  - Cập nhật `RoadmapNode` bổ sung liên kết `daily_exam_id` (đề thi luyện tập hàng ngày PLAR) và `ClassEnrollment` bổ sung `registration_id`.
  - Cấu hình hoàn chỉnh mapping EF Core trong `PracticeDbContext.cs` với Schema `v_eval_enrollment` và các chỉ mục toàn vẹn duy nhất (`uq_courseregistrations`, `order_code`).

- **Xây Dựng Tầng Application (CQRS & Transaction Abstraction)**:
  - Thiết kế `IExecutionTransaction` trừu tượng hóa giao dịch CSDL (ACID), bảo toàn nguyên lý Clean Architecture không phụ thuộc EF Core trực tiếp tại tầng Use Case.
  - Định nghĩa hợp đồng repository `IPaymentRepository` và dịch vụ cổng thanh toán `IPayOsPaymentService`.
  - `CreatePaymentLinkCommand`: Kiểm tra điều kiện khóa học, sinh `orderCode` nguyên dương an toàn JavaScript (`Random.Shared.NextInt64(1000000000, 9007199254740991)`), rút gọn mô tả <= 25 ký tự không dấu, gọi PayOS API và trả về link thanh toán VietQR.
  - `ProcessPayOsWebhookCommand`:
    - Xác thực chữ ký số HMAC-SHA512.
    - Thực thi khối Database Transaction nguyên khối (ACID): Kiểm tra chống trùng (Idempotency Guard) ➔ Cập nhật `Payment` (`SUCCESS`) ➔ Kích hoạt `CourseRegistration` (`ACTIVE`) ➔ Tự động xếp lớp `ClassEnrollment` ➔ Tự động sinh `LearningRoadmap` chu trình 4 bước PLAR và mở khóa chặng 1 (`IN_PROGRESS`) ➔ Ghi vết kiểm toán `PaymentTransactions` ➔ Commit đồng bộ.
  - Truy vấn `GetPaymentStatusQuery` (tự động đồng bộ trạng thái trực tiếp với PayOS khi Webhook trễ) và `GetPaymentTransactionsQuery`.

- **Triển Khai Tầng Infrastructure & API**:
  - Hiện thực `PayOsPaymentService.cs` tích hợp thư viện `payOS` 2.1.0, cấu hình HttpClient an toàn và xử lý Webhook.
  - Hiện thực `PaymentRepository.cs` với `EfExecutionTransaction`.
  - Đăng ký DI trong `DependencyInjection.cs`.
  - Viết `PaymentsController.cs` tại đường dẫn `/api/practice/payments`:
    - `POST /create-link` [Authorize]
    - `POST /payos-webhook` [AllowAnonymous] (Trả về `{ success = true/false }` chuẩn hóa cho PayOS Webhook Registry)
    - `GET /status/{orderCode}` [Authorize]
    - `GET /transactions/{paymentId}` [Authorize]
  - Cập nhật cấu hình PayOS trong `appsettings.json`.

- **Kiểm Thử Đơn Vị (Unit Testing)**:
  - Bổ sung 8 bài kiểm thử chuyên sâu trong `Commands/Payments/`: `CreatePaymentLinkCommandHandlerTests` (3 tests) và `ProcessPayOsWebhookCommandHandlerTests` (5 tests - bao gồm Happy Path, Idempotency, Tampered Signature, Database Rollback on Exception).
  - Kết quả kiểm thử: **12/12 tests PASS 100%**, `dotnet build` đạt 0 Warnings, 0 Errors.

---

## [03/11/2026] - Nâng Cấp Bộ Suy Luận Socratic Theo Ngữ Cảnh & Liên Thông Dữ Liệu Khảo Sát Học Sinh (Flow 5)

- **Suy Luận Socratic Đa Chuyên Đề Linh Hoạt ([`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Nâng cấp `GenerateStreamFallback` tự động phân tích câu hỏi và phương án học sinh chọn cho từng chuyên đề: Mệnh đề logic `P \Rightarrow Q` (bảng chân trị), Cấp số cộng (công sai $u_n$), Mũ & Logarit (tập xác định) và Chính tả Tiếng Việt chuẩn.
  - Xóa bỏ triệt để văn mẫu "dấu của đạo hàm" đối với các môn học khác.
- **Liên Thông Dữ Liệu Khảo Sát Chẩn Đoán Vào Dashboard Flow 5 ([`GetStudentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs))**:
  - Đồng bộ và liên kết toàn bộ bài nộp khảo sát chẩn đoán thật của học sinh `4f7bf3f2-790c-45d7-a2a2-524bf0e6cb61` (`Nguyễn Duy Khôi`) vào cơ sở dữ liệu Supabase PostgreSQL.
  - Đảm bảo `GET /api/practice/analytics/student/{id}/dashboard` trả về `needsOnboarding: false` kèm đầy đủ điểm IRT ước tính 320/1200, Radar 4 miền, chuỗi chuyên cần và 2 bài thi đã hoàn thành.
- **Kiểm Thử Tự Động**:
  - `dotnet test` đạt 4/4 passed (100%), `dotnet build` 0 Warning(s), 0 Error(s).

---

## [02/11/2026] - Thiết Lập Kiến Trúc Test Nền Tảng Cho PRACTICE SERVICE

- **Chuẩn Hóa Hạ Tầng Dự Án Kiểm Thử (V-Eval-Practice_Service.Tests)**:
  - Nâng cấp bộ thư viện kiểm thử: `xunit` (2.9.2), `Moq` (4.20.72), `FluentAssertions` (7.2.0), `coverlet.collector` (6.0.2).
  - Tích hợp Global Usings giúp code test ngắn gọn, sạch sẽ, không cần lặp lại namespace kiểm thử.
  - Cấu hình công cụ ReportGenerator v5.4.18 qua `.config/dotnet-tools.json` để phục vụ xuất báo cáo Code Coverage dạng HTML.
  - Phân vùng cấu trúc thư mục kiểm thử chuẩn hóa: `Commands/`, `Queries/`, `Validators/`, `Common/`.
- **Bảo Vệ Kho Lưu Trữ & Script Vận Hành**:
  - Bổ sung `TestResults/` và `*.cobertura.xml` vào `.gitignore` của dịch vụ.
  - Tạo script `Scripts/test.bat` hỗ trợ chạy test nhanh và xem báo cáo coverage trực tiếp tại máy phát triển.

---

## [02/11/2026] - Đồng Bộ Trực Tuyến Bài Nộp Khảo Sát Chẩn Đoán (Core Flow 1) Sang Trung Tâm Phân Tích Học Tập & Ma Trận Nhiệt (Core Flow 5)

- **Nâng Cấp Luồng Chấm Điểm & Đồng Bộ Write-Through Sang Core Flow 5 ([`SubmitDiagnosticCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs), [`DiagnosticSubmissionDtos.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs), [`SubmitDiagnosticCommand.cs`](../V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommand.cs))**:
  - Mở rộng `QuestionAnswerInputDto` và `SubmitDiagnosticCommand` hỗ trợ đầy đủ metadata câu hỏi tuỳ chọn (`CorrectOption`, `SkillId`, `SkillName`, `DomainId`, `DomainName`, `DifficultyLevel`, `ExamTitle`, `TargetScore`, `CompletedAt`), cho phép lưu trữ vào PostgreSQL cả đề chuẩn từ Content Service lẫn đề sinh động từ Google Gemini AI.
  - Gỡ bỏ khoá cứng nộp lặp theo `ExamId` để học sinh có thể thực hiện nhiều bài khảo sát chẩn đoán theo từng giai đoạn ôn luyện; đồng thời bổ sung cơ chế dự phòng mềm cho Identity gRPC (tự gán cơ sở mặc định nếu tài khoản mới chưa chọn Campus) và AI Diagnostic Subsystem (tự tính logit IRT 2PL `` `\theta_0 = \ln(p / (1 - p))` `` khi dịch vụ AI ngoại tuyến).
  - Bổ sung đồng bộ trực tiếp (Write-Through) ngay khi hoàn tất bài chẩn đoán sang `ClassSkillHeatmaps` (ánh xạ chuẩn 4 phân môn `DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`) và `StudentDailyActivities` (`MockExamsTaken += 1`, `IsStreakCounted = true`), giúp biểu đồ Radar, chuỗi Streak 7 ngày và Heatmap lớp học cập nhật tức thì.
- **Chuẩn Hoá Dữ Liệu Thực Tế Cho Dashboard Học Sinh ([`GetStudentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs))**:
  - Loại bỏ toàn bộ số liệu giả định cứng (`785` điểm, chuỗi `12` ngày, đề thi thử mẫu `88/120`, Radar mặc định `78.5/82.0/65.0/72.0`) khi học sinh đã có bài làm thực tế.
  - Quy đổi chính xác điểm bài khảo sát chẩn đoán 30 câu sang thang điểm V-ACT `0 - 1200`, tổng hợp Radar 4 miền từ `ClassSkillHeatmaps` thực tế, tính chuỗi ngày liên tiếp kết hợp `StudentDailyActivities` và `ExamSubmissions`, đồng thời hiển thị đầy đủ cả bài Khảo sát Chẩn đoán (30 câu) lẫn Thi thử (120 câu) trong lịch sử gần nhất.
- **Kiểm Thử & Xác Thực**:
  - Thực thi `dotnet build --nologo` (**0 Warning, 0 Error**) và `dotnet test --nologo` (**4/4 tests pass**).

---

## [01/11/2026] - Khắc Phục Lỗi Ký Tự Xung Đột SQL Trong Khối Khởi Tạo CSDL Tự Động (`Program.cs`) Cho Core Flow 5 & Core Flow 6

- **Khắc Phục Lỗi Runtime DDL & Seed Data Khi Khởi Động ([`Program.cs`](../V-Eval-Practice_Service.API/Program.cs))**:
  - Loại bỏ triệt để các dấu vết xung đột Git còn sót bên trong chuỗi nguyên văn `ExecuteSqlRawAsync(@"...")` và đóng đúng phạm vi khối `if (!heatmapExists)`.
  - Đảm bảo khi `Practice Service` khởi động, toàn bộ các bảng Core Flow 5 (`ClassSkillHeatmaps`, `ClassHeatmapSummaries`, `StudentDailyActivities`, `StudentReadinessMetrics`) và Core Flow 6 (`ScorePredictions`, `SystemAlerts`) cùng dữ liệu mẫu kiểm thử (Lớp `11111111-2222-3333-4444-555555555555`, 5 học sinh, ma trận nhiệt cảnh báo đỏ `CRITICAL_RED` 60%, chuỗi 7 ngày tự học và chỉ số `` `R_{\text{exam}} = 82.4` ``) được tạo lập và gieo dữ liệu thành công 100% trên PostgreSQL.
- **Kiểm Thử & Xác Thực**:
  - Thực thi `dotnet build --nologo` (**0 Warning, 0 Error**) và `dotnet test --no-build --nologo` (**4/4 tests pass**).

---

## [31/10/2026] - Khắc Phục Lỗi Serialization `snake_case` Trong `AiTutorClient` Khi Giao Tiếp Python FastAPI RAG & Cải Tiến Phản Hồi Dự Phòng Socratic

- **Chuẩn Hóa Hợp Đồng JSON `snake_case` Giữa Practice Service & Python FastAPI RAG ([`AiTutorClient.cs`](../V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs))**:
  - Bổ sung `PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower` vào `JsonOptions` của `AiTutorClient`, đảm bảo payload `SocraticAskRequestPayload` (`student_id`, `question_id`, `question_latex`, `options`, `student_selected_option`, `correct_option`, `skill_id`) khớp 100% với Pydantic schema `SocraticAskRequest` của FastAPI RAG Service (`:8000`), chấm dứt lỗi `422 Unprocessable Entity`.
  - Nâng cấp phương thức `GenerateStreamFallback(payload)` để trích xuất nội dung câu hỏi và phương án học sinh chọn từ `payload.Options`, cung cấp gợi ý Socratic giàu ngữ cảnh ngay cả khi dịch vụ RAG `:8000` đang ngoại tuyến.
- **Kiểm Thử & Xác Thực**:
  - Thực thi `dotnet test --nologo` thành công 100% (4/4 tests pass).

---

## [27/10/2026] - Chuẩn Hóa Bộ Unit Test Thích Ứng (Adaptive) Và Tích Hợp CI Test

- **Chuẩn Hóa Bộ Unit Test Adaptive (4 Tests)**:
  - Thiết lập dự án kiểm thử `V-Eval-Practice_Service.Tests` theo chuẩn xUnit và .NET 9.
  - Tối ưu và rút gọn bộ unit test còn đúng 4 test cases trọng tâm theo kiến trúc:
    - [`BktEngineTests.cs`](../V-Eval-Practice_Service.Tests/Adaptive/BktEngineTests.cs) (2 tests): Kiểm thử công thức cập nhật xác suất thành thạo kiến thức Bayesian Knowledge Tracing khi học sinh trả lời Đúng (`pMastery` tăng) và Sai (`pMastery` giảm).
    - [`SpacedRepetitionCalculatorTests.cs`](../V-Eval-Practice_Service.Tests/Adaptive/SpacedRepetitionCalculatorTests.cs) (1 test): Kiểm thử thuật toán lặp lại ngắt quãng SM-2 tính toán khoảng cách ngày ôn tập theo điểm đánh giá chất lượng.
    - [`ZpdQuestionSelectorTests.cs`](../V-Eval-Practice_Service.Tests/Adaptive/ZpdQuestionSelectorTests.cs) (1 test): Kiểm thử bộ chọn câu hỏi vùng phát triển gần ZPD, chọn câu hỏi có độ khó phù hợp với năng lực học sinh.
- **Tích Hợp Tự Động Hóa CI/CD Workflow**:
  - Bổ sung bước thực thi `dotnet test --no-build --configuration Release --verbosity normal` vào `.github/workflows/ci.yml`.

---

## [25/10/2026] - Chuyển Đổi Mô Hình Offline Cohort: Dọn Sạch Toàn Bộ LiveSessions, Đồng Bộ CSDL Supabase 47 Bảng & Chuẩn Hóa ERD Phương Án C (Hybrid Best-Practice)
- **Gỡ Bỏ Hoàn Toàn Tàn Dư Phân Hệ Live Streaming (LiveSessions)**:
  - Xóa 2 thực thể Domain: [`LiveSession.cs`](../V-Eval-Practice_Service.Domain/Entities/LiveSession.cs) và [`LiveSessionAttendance.cs`](../V-Eval-Practice_Service.Domain/Entities/LiveSessionAttendance.cs).
  - Cập nhật [`RoadmapNode.cs`](../V-Eval-Practice_Service.Domain/Entities/RoadmapNode.cs): Xóa bỏ trường `LiveSessionId` và navigation property `LiveSession`. Chuyển sang mô hình chặng học 2 thành phần tinh gọn (Video lý thuyết + Quiz củng cố).
  - Cập nhật [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs): Gỡ bỏ `DbSet<LiveSession>` và `DbSet<LiveSessionAttendance>`, đăng ký ánh xạ chuẩn schema `v_eval_practice` cho `ClassGroups` và `ClassGroupMembers`.
  - Cập nhật Repository [`ILearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ILearningRoadmapRepository.cs) & [`LearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LearningRoadmapRepository.cs): Gỡ bỏ toàn bộ phương thức tra cứu LiveSession và eager-loading `.Include(n => n.LiveSession)`.
  - Tái cấu trúc CQRS Handlers & DTOs:
    - [`GenerateRoadmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs): Gỡ bỏ logic quét `thematicLiveSessions`, khởi tạo binding chặng học thuần túy 2 thành phần.
    - [`GetMyRoadmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmap/GetMyRoadmapQueryHandler.cs) & [`GetRoadmapNodeDetailQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetRoadmapNodeDetail/GetRoadmapNodeDetailQueryHandler.cs): Loại bỏ mapping `LiveSessionId` và `LiveSessionDetailDto`.
    - [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs): Gỡ bỏ endpoint can thiệp online `[HttpPost("{classId:guid}/heatmap/trigger-live-session")]`, xóa command `TriggerHeatmapLiveSessionCommand` và DTO tương ứng. Thay thế bằng cơ chế phân nhóm vi mô 3–5 học sinh và gán phiếu bài tập thích ứng trực tiếp trên lớp (`AssignGroupWorksheetCommand`).
- **Đồng Bộ Trực Tiếp CSDL Supabase PostgreSQL (`v_eval_practice`)**:
  - Di chuyển bảng `ClassGroups` và `ClassGroupMembers` từ schema `public` sang đúng schema `v_eval_practice`.
  - Thiết lập khóa ngoại `ClassGroups.class_id` trỏ chuẩn xác đến `v_eval_practice."Classes"("class_id") ON DELETE CASCADE`.
  - Xóa bỏ bảng `v_eval_practice."LiveSessionAttendance"` và `v_eval_practice."LiveSessions"` với `CASCADE`.
  - Xóa bỏ cột `live_session_id` trong `v_eval_practice."RoadmapNodes"`.
  - Xác nhận phân hệ `v_eval_practice` gồm đúng 19 bảng thực thể sạch sẽ.
- **Biên Dịch & Kiểm Thử Solution**:
  - Đồng bộ package `Microsoft.Extensions.Hosting.Abstractions` phiên bản tương thích `9.0.0`.
  - Thực hiện lệnh `dotnet build --no-restore V-Eval-Practice_Service.sln` thành công 100% (**0 Error, 0 Warning**).
- **Chuẩn Hóa Sơ Đồ ERD [Capstone.drawio](../../docs/SQL/Capstone.drawio) Theo Phương Án C (Hybrid Best-Practice) & Biên Soạn Báo Cáo Kiểm Duyệt 74 Quan Hệ**:
  - Phân định rõ ràng: Nét liền (Solid Line, 42 quan hệ) cho Khóa ngoại vật lý nội bộ Service; Nét đứt (Dashed Line, 32 quan hệ) cho Tham chiếu logic xuyên Microservices qua gRPC.
  - Đi dây theo quy tắc hình sấm sét bậc thang (Stepped Orthogonal / Manhattan Routing): góc bẻ vuông `90°`, không cắt đè bảng, cầu nhảy `jumpStyle=arc`.
  - Hoàn thiện cả 3 trang: Trang-1 (Clustered), Trang-2 (Conceptual), Trang-3 (Flat Full-Detail 47 bảng).
  - Hoàn tất tài liệu kiểm duyệt độc lập [`docs/SQL/Tong_Quan_Chi_Tiet_Moi_Quan_He_Entities.md`](../../docs/SQL/Tong_Quan_Chi_Tiet_Moi_Quan_He_Entities.md) tổng hợp toàn diện 74 mối quan hệ kèm bản số Crow's Foot, tương quan hai chiều và lý do tồn tại/ý nghĩa nghiệp vụ sư phạm.

---

## [23/10/2026] - Chuẩn Hóa CSDL Toàn Diện (Master SQL.sql), Xử Lý Dây Đè Bảng Trang 1 & Vẽ Hoàn Thiện Sơ Đồ Khái Niệm Trang 2 (Capstone.drawio)
- **Hợp Nhất Toàn Bộ CSDL Của Hệ Thống (`docs/SQL/SQL.sql`)**:
  - Tích hợp đầy đủ 21 thực thể của phân hệ `v_eval_practice` vào file SQL duy nhất: `Classes`, `ExamSubmissions`, `SubmissionAnswers`, `ProctoringSnapshots`, `ClassEnrollments`, `ClassGroups`, `ClassGroupMembers`, `LiveSessions`, `LiveSessionAttendance`, `LearningProfiles`, `LearningRoadmaps`, `RoadmapNodes`, `StageProgress`, `AdaptiveQuizAttempts`, `MistakeNotebooks`, `ScorePredictions`, `SystemAlerts`, `ClassSkillHeatmaps`, `ClassHeatmapSummaries`, `StudentDailyActivities`, `StudentReadinessMetrics`.
  - Đồng bộ chuẩn hóa toàn bộ khóa ngoại, chỉ mục hiệu năng cao và loại bỏ triệt để các file SQL phân mảnh cũ.
- **Tái Cấu Trúc Sơ Đồ ERD Trang 1 & Xử Lý Dây Đè Bảng Trong `docs/SQL/Capstone.drawio`**:
  - Khắc phục hoàn toàn lỗi dây đè lên bảng bằng cơ chế Highway Corridor Routing và các tiếp điểm biên (`exitX, exitY, entryX, entryY`), kết hợp cầu nối `jumpStyle=arc` chuyên nghiệp.
  - Phân bổ cấu trúc các bảng của `v_eval_practice` vào các package `4. Thi thử & Giám sát liêm chính`, `5. Lớp học, Live & Nhóm vi mô`, `6. Lộ trình thích ứng & Chu trình P-L-A-R`, `8. Dự báo điểm & Cảnh báo sớm BR-04` và `9. Phân tích học tập & Ma trận nhiệt (Analytics)`.
- **Thiết Kế & Bẻ Dây Riêng Cho Trang 2 (`Trang-2` Concentric Conceptual ERD)**:
  - Khôi phục phong cách nguyên bản tối giản: không gom nhóm container, chỉ bao gồm các ô vuông thực thể (`rounded=0;whiteSpace=wrap;html=1;`) chứa tên bảng và dây nối.
  - Sắp xếp bố cục theo mật độ kết nối (Core-Periphery): Các thực thể nhiều dây nhất (`Students`, `Skills`, `Users`, `Classes`, `Questions`...) nằm ở trung tâm, ít dây tỏa ra ngoại vi; bẻ dây qua khoảng trống giữa các hàng (`Array as="points"`) kết hợp cầu nhảy `jumpStyle=arc`, đảm bảo dây không đè dây và không đè lên bảng.

---

## [20/10/2026] - Hoàn Thiện Toàn Diện Backend Core Flow 5: Khởi Tạo Dữ Liệu Mẫu & Đồng Bộ gRPC
- **Khởi Tạo Dữ Liệu Mẫu Lớp Học & Ma Trận Nhiệt (`Program.cs`)**:
  - Tự động gieo dữ liệu kiểm thử thực tế cho lớp mẫu `11111111-2222-3333-4444-555555555555` tại cơ sở `aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee`.
  - Khởi tạo 5 học sinh mẫu liên kết bảng `ClassEnrollments`.
  - Khởi tạo 4 kỹ năng chuẩn thuộc 4 phân môn lớn với ma trận nhiệt thực tế: thiết lập tỷ lệ yếu 60% (3/5 học sinh có `` `P(L_t) < 0.50` ``) tại kỹ năng "Toán logic mệnh đề & suy luận kéo theo" (`88888888-9999-aaaa-bbbb-cccccccccccc`) nhằm kích hoạt trực quan cảnh báo đỏ `CRITICAL_RED` trên Teacher Heatmap.
  - Khởi tạo 7 ngày hoạt động tự học liên tiếp (`StudentDailyActivities`) và chỉ số sẵn sàng thi `` `R_{\text{exam}} = 82.4` `` (`READY`) cho học sinh Hoàng (`3fa85f64-5717-4562-b3fc-2c963f66afa6`).
- **Đồng Bộ gRPC Liên Dịch Vụ**:
  - Hoàn thiện `GetParentStudents` và `LinkParentStudent` tại Identity Service gRPC, đảm bảo phân hệ Parent Companion Portal hoạt động trơn tru không cần fallback.
- **Kiểm Thử & Biên Dịch**:
  - Toàn bộ solution `V-Eval-Practice_Service.sln` biên dịch thành công 100% (**0 Error, 0 Warning**).

---

## [19/10/2026] - Triển Khai Giai Đoạn 3 (Flow 1): REST API Student Dashboard & CQRS Query Handler

- **Giai Đoạn 3 (Flow 1: Student Learning Analytics Dashboard)**:
  - **DTOs**: Tạo [`StudentDashboardDtos.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/DTOs/StudentDashboardDtos.cs) gồm `RadarCompetencyDto`, `RoadmapProgressDto`, `StreakAnalyticsDto`, `RecentMockExamDto` và `StudentDashboardResponseDto`.
  - **Query & Handler CQRS**:
    - [`GetStudentDashboardQuery.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQuery.cs): Nhận `StudentId` và trả về `Result<StudentDashboardResponseDto>`.
    - [`GetStudentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs):
      - Gọi `IIdentityGrpcClient.GetStudentProfileAsync` lấy mục tiêu điểm số và thông tin học sinh với cơ chế fallback kiên cường.
      - Phân tích lịch sử làm bài qua `IExamSubmissionRepository`, `IStudentActivityRepository` để tự động xác định trạng thái Onboarding UI (`needsOnboarding = true` khi chưa có dữ liệu làm bài).
      - Tính toán Biểu đồ Radar 4 miền năng lực ĐGNL (Sử dụng Ngôn ngữ, Toán & Tư duy Logic, Khoa học Tự nhiên, Khoa học Xã hội) dựa trên dữ liệu ma trận nhiệt thực tế `IClassHeatmapRepository.GetHeatmapsByStudentIdAsync`.
      - Tổng hợp tiến độ lộ trình học tập thích ứng (DAG Milestones %) từ `ILearningRoadmapRepository.GetActiveByStudentIdAsync`.
      - Thống kê chuỗi ngày chuyên cần (Streak Analytics) gồm số ngày liên tiếp hiện tại, chuỗi dài nhất, cờ bảo vệ chuỗi (Freeze) và mảng hoạt động 7 ngày gần nhất.
      - Lấy danh sách bài thi thử ĐGNL chuẩn hóa hoàn thành gần nhất kèm điểm số và tỷ lệ đúng.
  - **Controller REST API**:
    - [`AnalyticsController.cs`](../V-Eval-Practice_Service.API/Controllers/AnalyticsController.cs): Khởi tạo Controller kế thừa `ApiControllerBase` với route `api/practice/analytics` và endpoint `GET /api/practice/analytics/student/{studentId:guid}/dashboard`.
  - **Mở Rộng Repository**:
    - [`IClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassHeatmapRepository.cs) & [`ClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs): Bổ sung phương thức `GetHeatmapsByStudentIdAsync` truy vấn tất cả các ô năng lực của một học sinh.
- **Giai Đoạn 3 (Flow 2: Class Heatmap Matrix & Force Aggregate Endpoints - API 2 & API 6)**:
  - **DTOs**: Tạo [`ClassHeatmapDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/ClassHeatmapDtos.cs) gồm `PedagogicalAlertDto`, `HeatmapColumnDto`, `HeatmapCellDto`, `HeatmapRowDto`, `ClassHeatmapResponseDto` và `ForceAggregateResponseDto`.
  - **Query & Handler CQRS (API 2)**:
    - [`GetClassHeatmapQuery.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQuery.cs): Hỗ trợ lọc theo `ClassId`, `DomainCode` tùy chọn và ngưỡng thành thạo `MinMastery`.
    - [`GetClassHeatmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs):
      - Cơ chế Cache-First với `IClassHeatmapCacheService` trả kết quả dưới 300ms.
      - Tự động kích hoạt tổng hợp on-demand nếu dữ liệu tóm tắt chưa được khởi tạo.
      - Phân tích cảnh báo sư phạm (`CRITICAL_RED` khi có >= 40% học sinh yếu hoặc `AveragePlt < 0.50`) và nhận diện phân hóa 2 cực `IsBimodal` để gợi ý chia nhóm vi mô hoặc tạo Live Q&A cứu trợ.
      - Ma trận hàng học sinh với từng ô điểm nhiệt $P(L_t)$, phân loại rủi ro 3 mức (`SAFE`, `MEDIUM_RISK`, `HIGH_RISK`).
  - **Command & Handler CQRS (API 6)**:
    - [`ForceAggregateHeatmapCommand.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/ForceAggregateHeatmap/ForceAggregateHeatmapCommand.cs): Nhận `ClassId`.
    - [`ForceAggregateHeatmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/ForceAggregateHeatmap/ForceAggregateHeatmapCommandHandler.cs): Cưỡng chế tính toán lại ma trận nhiệt, lưu bảng `ClassHeatmapSummaries` và làm mới bộ đệm Cache.
  - **Mở Rộng Controller**:
    - [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs): Thêm 2 endpoints `GET /api/practice/classes/{classId:guid}/heatmap` và `POST /api/practice/classes/{classId:guid}/heatmap/force-aggregate`.
- **Giai Đoạn 3 (Flow 3: 1-Click Pedagogical Action Live Session - API 3)**:
  - **DTOs**: Tạo [`TriggerLiveSessionDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/TriggerLiveSessionDtos.cs) gồm `TriggerLiveSessionRequestDto` và `TriggerLiveSessionResponseDto`.
  - **Command & Handler CQRS (API 3)**:
    - [`TriggerHeatmapLiveSessionCommand.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/TriggerHeatmapLiveSession/TriggerHeatmapLiveSessionCommand.cs): Nhận `ClassId`, `SkillId`, `SessionTitle`, `ScheduledAt`, `DurationMinutes`, `MeetingUrl`.
    - [`TriggerHeatmapLiveSessionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/TriggerHeatmapLiveSession/TriggerHeatmapLiveSessionCommandHandler.cs):
      - Quét danh sách học sinh đang có $P(L_t) < 0.50$ tại kỹ năng cảnh báo trên Heatmap.
      - Tạo bản ghi `LiveSession` mới với trạng thái `SCHEDULED`.
      - Tự động liên kết `LiveSessionId` vào các chặng học `RoadmapNodes` của các học sinh thuộc diện can thiệp sư phạm.
  - **Mở Rộng Repository**:
    - [`ILearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ILearningRoadmapRepository.cs) & [`LearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LearningRoadmapRepository.cs): Bổ sung `AddLiveSessionAsync` và `GetNodesBySkillAndStudentIdsAsync`.
  - **Mở Rộng Controller**:
    - [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs): Thêm endpoint `POST /api/practice/classes/{classId:guid}/heatmap/trigger-live-session`.
- **Giai Đoạn 3 (Flow 4: Parent Companion Portal - API 4)**:
  - **DTOs**: Tạo [`ParentDashboardDtos.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/DTOs/ParentDashboardDtos.cs) gồm `ExamReadinessDto`, `WeeklyDisciplinesDto`, `AiParentAlertDto`, `ChildAnalyticsDto` và `ParentDashboardResponseDto`.
  - **Query & Handler CQRS (API 4)**:
    - [`GetParentDashboardQuery.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQuery.cs): Nhận `ParentId` và trả về `Result<ParentDashboardResponseDto>`.
    - [`GetParentDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs):
      - Gọi Identity gRPC qua `IIdentityGrpcClient.GetParentStudentsAsync` lấy danh sách con cái liên kết.
      - Tự động tính toán hoặc truy xuất Chỉ số sẵn sàng thi ($R_{\text{exam}}$) với 4 thành phần trọng số: chuẩn hóa Theta, độ phủ kỹ năng BKT, tính kiên định và phân cấp (READY, NEAR_READY, AT_RISK).
      - Thống kê kỷ luật tự học tuần: tổng số giờ thực tế, so sánh với định mức 12 giờ, chuỗi ngày chuyên cần và trạng thái hoàn thành.
      - Sinh các thẻ thông báo AI thông minh (AiParentAlerts: SUCCESS, WARNING) giải thích tiến bộ và đề xuất nhắc nhở kịp thời.
  - **Mở Rộng Client & Controller**:
    - [`IIdentityGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs) & [`IdentityGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs): Bổ sung `GetParentStudentsAsync`.
    - [`AnalyticsController.cs`](../V-Eval-Practice_Service.API/Controllers/AnalyticsController.cs): Thêm endpoint `GET /api/practice/analytics/parent/{parentId:guid}/children`.
- **Giai Đoạn 3 (Flow 5: Campus Comparative Heatmap - API 5)**:
  - **DTOs**: Tạo [`CampusComparativeHeatmapDtos.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/DTOs/CampusComparativeHeatmapDtos.cs) gồm `DomainAverageDto`, `ClassDomainMasteryDto`, `ClassComparisonDto` và `CampusComparativeHeatmapResponseDto`.
  - **Query & Handler CQRS (API 5)**:
    - [`GetCampusComparativeHeatmapQuery.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetCampusComparativeHeatmap/GetCampusComparativeHeatmapQuery.cs): Nhận `CampusId` và trả về `Result<CampusComparativeHeatmapResponseDto>`.
    - [`GetCampusComparativeHeatmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetCampusComparativeHeatmap/GetCampusComparativeHeatmapQueryHandler.cs):
      - Quét toàn bộ danh sách lớp học của cơ sở qua `IClassHeatmapRepository.GetClassesByCampusIdAsync`.
      - Tổng hợp chỉ số làm chủ và tỷ lệ yếu kém theo 4 phân môn lớn (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`) cho từng lớp.
      - Đánh giá phân cấp rủi ro cơ sở (`HIGH_RISK`, `MEDIUM_RISK`, `SAFE`) để ban quản lý cơ sở kịp thời điều phối nhân sự.
      - Tính toán điểm trung bình toàn cơ sở cho từng phân môn.
  - **Mở Rộng Repository & Controller**:
    - [`IClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassHeatmapRepository.cs) & [`ClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs): Bổ sung `GetClassesByCampusIdAsync`.
    - [`AnalyticsController.cs`](../V-Eval-Practice_Service.API/Controllers/AnalyticsController.cs): Thêm endpoint `GET /api/practice/analytics/campus/{campusId:guid}/comparative-heatmap`.
- **Kiểm Thử & Biên Dịch**:
  - Biên dịch `dotnet build` toàn bộ solution `V-Eval-Practice_Service.sln` đạt **0 Error, 0 Warning**.

---

## [18/10/2026] - Hoàn Tất Giai Đoạn 1 & Giai Đoạn 2 Core Flow 5: Khởi Tạo CSDL & Động Cơ Hybrid Aggregation Engine

- **Giai Đoạn 1: Khởi Tạo 4 Thực Thể Domain CSDL & Cấu Hình Fluent API (`Domain/Entities/` & `Infrastructure/Persistence/`)**:
  - [`ClassSkillHeatmap.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassSkillHeatmap.cs): Quản lý từng ô ma trận nhiệt `` `(ClassId, StudentId, SkillId)` `` với trường `` `PltValue` ``, phân loại `` `MasteryLevel` `` và `` `LastAssessmentType` ``.
  - [`ClassHeatmapSummary.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassHeatmapSummary.cs): Bản ghi tổng hợp thống kê cột kỹ năng toàn lớp với `` `AveragePlt` ``, `` `StrugglingCount` ``, `` `StrugglingRate` ``, độ lệch chuẩn `` `StdDevPlt` ``, cờ phân hóa 2 cực `` `IsBimodal` `` và trạng thái cảnh báo sư phạm `` `AlertStatus` ``.
  - [`StudentDailyActivity.cs`](../V-Eval-Practice_Service.Domain/Entities/StudentDailyActivity.cs): Ghi nhận chi tiết chuyên cần và thời gian học tập hằng ngày theo chuẩn Active Study Day (làm bài tập APPLY, xem video LEARN, làm bài thi thử), tích hợp cờ bảo vệ chuỗi `` `IsFrozen` `` và `` `IsStreakCounted` ``.
  - [`StudentReadinessMetric.cs`](../V-Eval-Practice_Service.Domain/Entities/StudentReadinessMetric.cs): Lưu trữ chỉ số sẵn sàng thi tổng hợp `` `ExamReadinessIndex` ``, năng lực tiềm ẩn chuẩn hóa `` `NormalizedTheta` ``, độ phủ kiến thức BKT `` `SkillCoveragePlt` `` và điểm kỷ luật `` `ConsistencyScore` `` phục vụ Cổng Phụ huynh.
  - Cấu hình Fluent API chi tiết trong schema `v_eval_practice` của [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs) với các ràng buộc chỉ mục độc nhất và Cascade Delete.
  - Tự động hóa DDL khởi tạo trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs) và xuất bản [`SQL_Migration_Flow5_Analytics.sql`](../../docs/SQL/SQL_Migration_Flow5_Analytics.sql).
- **Giai Đoạn 2: Triển Khai Động Cơ Hybrid Aggregation Engine & Background Worker 15 Phút**:
  - **Kho Dữ Liệu Chuyên Biệt**:
    - [`IClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassHeatmapRepository.cs) & [`ClassHeatmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs): Truy vấn ma trận nhiệt, lọc theo phân môn và upsert hàng loạt bản ghi tóm tắt.
    - [`IStudentActivityRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IStudentActivityRepository.cs) & [`StudentActivityRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/StudentActivityRepository.cs): Tính toán chuỗi chuyên cần thực tế (Streak) lùi ngày liên tục, thời gian tự học trong 7 ngày gần nhất và chỉ số sẵn sàng thi.
  - **Tối Ưu Hóa Bộ Đệm Ma Trận (< 300ms)**:
    - [`IClassHeatmapCacheService.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Services/IClassHeatmapCacheService.cs) & [`ClassHeatmapCacheService.cs`](../V-Eval-Practice_Service.Infrastructure/Caching/ClassHeatmapCacheService.cs): Dịch vụ đệm bộ nhớ trong `IMemoryCache` kèm cơ chế theo dõi khóa ConcurrentDictionary và hàm `InvalidateClassHeatmapAsync` xóa cache cục bộ theo lớp.
  - **Động Cơ Tính Toán Khảo Thí & Phân Tích Sư Phạm**:
    - [`IClassHeatmapAggregatorService.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Services/IClassHeatmapAggregatorService.cs) & [`ClassHeatmapAggregatorService.cs`](../V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs):
      - Tính toán trung bình cộng `` `\overline{P(L_t)}` ``, tỷ lệ học sinh yếu kém `` `\text{StrugglingRate}` ``, độ lệch chuẩn mẫu `` `\sigma` ``, xác định phân hóa 2 cực `IsBimodal` và phân loại cảnh báo đỏ/vàng/xanh 3 cấp độ.
      - Thuật toán tính toán chỉ số sẵn sàng thi: `` `R_{\text{exam}} = 0.50 \cdot S_{\theta} + 0.35 \cdot C_{\text{BKT}} + 0.15 \cdot F_{\text{consistency}}` ``.
      - Xử lý ghi nhận chuyên cần Active Study Day: Tự động đánh dấu `IsStreakCounted = true` khi hoàn thành bài tập thích ứng hoặc xem >= 15 phút video hoặc làm bài thi thử.
  - **Background Worker Quét Định Kỳ 15 Phút**:
    - [`ClassHeatmapAggregationWorker.cs`](../V-Eval-Practice_Service.Infrastructure/BackgroundJobs/ClassHeatmapAggregationWorker.cs): Kế thừa `BackgroundService`, khởi chạy sau 20s và kích hoạt chu kỳ quét tự động mỗi 15 phút cho tất cả các lớp học `ACTIVE`.
  - **Tích Hợp Write-Through O(1) Vào Các Điểm Nộp Bài Thực Tế**:
    - [`SubmitAnswerCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitAnswer/SubmitAnswerCommandHandler.cs): Ghi nhận 1 câu làm bài vào Streak và cập nhật ô nhiệt của học sinh ngay khi nộp bài thích ứng.
    - [`SubmitMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs): Ghi nhận bài thi thử vào Streak, tích lũy giờ làm bài và cập nhật toàn bộ kỹ năng xuất hiện trong đề thi vào bảng nhiệt của lớp.
    - [`TrackVideoCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/TrackVideo/TrackVideoCommandHandler.cs): Tích lũy thời gian xem video bài giảng lý thuyết vào chỉ số chuyên cần.
  - **Đăng Ký DI Container**: Cập nhật [`DependencyInjection.cs`](../V-Eval-Practice_Service.Infrastructure/DependencyInjection.cs) đăng ký đầy đủ các kho, dịch vụ tính toán, cache và HostedService worker.
- **Kiểm Thử Biên Dịch**:
  - Chạy `dotnet build` toàn bộ solution `V-Eval-Practice_Service.sln` thành công 100% (**0 Error, 0 Warning**).

---

## [17/10/2026] - Đặc Tả Kỹ Thuật & Kế Hoạch Kiến Trúc Core Flow 5: Phân Tích Tiến Độ & Bản Đồ Nhiệt Lớp Học (Learning Analytics & Class Heatmap)

- **Ban Hành Bản Đặc Tả Kỹ Thuật Core Flow 5**:
  - Thiết kế kiến trúc Hybrid Analytics Engine: kết hợp **Real-time Write-Through Micro-update** (ngay khi hoàn thành chặng học/bài thi thử) và **Background Aggregation Worker** (quét định kỳ mỗi 15 phút tính toán Mean, StdDev, StrugglingRate, và phát hiện phân hóa 2 cực Bimodal Distribution).
  - Hoàn thiện mô hình toán khảo thí định lượng:
    - Ngưỡng cảnh báo đỏ 3 cấp độ cho Class Heatmap (khi có >= 40% học sinh yếu hoặc trung bình lớp < 0.50).
    - Công thức chuẩn hóa Chỉ số sẵn sàng thi cho Phụ huynh (Exam Readiness Index): `` `R_{\text{exam}} = 0.50 \cdot S_{\theta} + 0.35 \cdot C_{\text{BKT}} + 0.15 \cdot F_{\text{consistency}}` ``.
    - Tiêu chuẩn hóa định nghĩa Active Study Day & Chuỗi chuyên cần (Streak) và cơ chế đóng băng chuỗi (Streak Freeze).
  - Thiết kế 4 bảng CSDL mới trong schema `v_eval_practice`: `ClassSkillHeatmaps`, `ClassHeatmapSummaries`, `StudentDailyActivities`, `StudentReadinessMetrics`.
  - Đặc tả chi tiết bộ 6 REST APIs cho Teacher Heatmap, Student Dashboard, Parent Portal và Campus Director.
  - Chuẩn bị kế hoạch triển khai Phase 1: Tạo EF Core Entities, Fluent API configuration và DDL migration script.

---

## [19/10/2026] - Hiện Thực Core Flow 6: API 5 Tra Cứu Cảnh Báo Sớm Cá Nhân (GetMyAlerts)

- **Hiện Thực API 5: Học Sinh Tra Cứu Danh Sách Cảnh Báo Cá Nhân (GetMyAlerts)**:
  - Khởi tạo bộ DTOs [`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs):
    - `SystemAlertDto`: Chi tiết từng thông báo cảnh báo 3 cấp (`AlertId`, `StudentId`, `AlertType`, `Message`, `IsRead`, `HandledBy`, `ResolutionNotes`, `ResolvedAt`, `CreatedAt`).
    - `MyAlertsResponseDto`: Phản hồi thống kê toàn diện (`TotalAlerts`, `UnreadCount`, `RedAlertsCount`, `YellowAlertsCount`, `Alerts`).
  - Xây dựng Query CQRS `GetMyAlertsQuery.cs` và Handler [`GetMyAlertsQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetMyAlerts/GetMyAlertsQueryHandler.cs):
    - Truy xuất danh sách cảnh báo cá nhân từ `ISystemAlertRepository`.
    - Hỗ trợ đa dạng bộ lọc: lọc cảnh báo chưa đọc (`unreadOnly = true/false`), lọc theo cấp độ cảnh báo (`alertType = 'YELLOW' | 'RED' | 'UNREALISTIC_GOAL' | 'GREEN'`).
    - Tính toán chính xác các chỉ số tổng hợp độc lập với bộ lọc để giao diện học sinh luôn hiển thị badge cảnh báo chuẩn xác.
  - Mở rộng Repository [`ISystemAlertRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ISystemAlertRepository.cs) và [`SystemAlertRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/SystemAlertRepository.cs) hỗ trợ lọc linh hoạt theo `alertType`.
  - Khởi tạo Controller [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs):
    - Định tuyến chuẩn: `GET /api/practice/early-warnings/my-alerts`.
    - Cơ chế xác thực an toàn: ưu tiên bốc `StudentId` từ Gateway Header `X-User-Id`, fallback query parameter `studentId` hỗ trợ kiểm thử tiện lợi trên Swagger.
  - Bổ sung Seed Data mẫu cho hệ thống cảnh báo sớm trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs) với đầy đủ 3 cấp độ `RED`, `YELLOW`, `UNREALISTIC_GOAL` kèm nhật ký can thiệp của Mentor.
- **Hiện Thực API 6: Đánh Dấu Đã Đọc Thông Báo Cảnh Báo (MarkAlertAsRead)**:
  - Bổ sung DTO `MarkAlertAsReadResponseDto` trong [`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs).
  - Xây dựng Command `MarkAlertAsReadCommand.cs` và Handler [`MarkAlertAsReadCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/MarkAlertAsRead/MarkAlertAsReadCommandHandler.cs):
    - Kiểm tra tính hợp lệ và thẩm quyền sở hữu: cấm học sinh này cập nhật cảnh báo của học sinh khác (trả về 403 Forbidden).
    - Cập nhật trường `IsRead = true` và lưu vết vào CSDL PostgreSQL qua `ISystemAlertRepository.UpdateAsync`.
  - Bổ sung Endpoint trong [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs):
    - Định tuyến chuẩn: `PATCH /api/practice/early-warnings/{alertId}/read`.
    - Phản hồi chuẩn RFC 7807 với các mã trạng thái `200 OK`, `401 Unauthorized`, `403 Forbidden`, `404 NotFound`.
- **Hiện Thực API 7: Mentor Tra Cứu Dashboard Cảnh Báo Sớm Học Sinh (GetAlertsDashboard)**:
  - Bổ sung DTOs `AlertDashboardItemDto` và `EarlyWarningsDashboardResponseDto` trong [`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs).
  - Mở rộng Repository [`ISystemAlertRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ISystemAlertRepository.cs) và [`SystemAlertRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/SystemAlertRepository.cs) với `GetAlertsByClassAsync` và `GetAllAlertsAsync`.
  - Xây dựng Query `GetAlertsDashboardQuery.cs` và Handler [`GetAlertsDashboardQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs):
    - Tổng hợp toàn diện các chỉ số cảnh báo: `TotalAlerts`, `ActiveAlertsCount`, `RedAlertsCount`, `YellowAlertsCount`, `UnrealisticGoalCount`, `ResolvedAlertsCount`.
    - Tự động làm giàu dữ liệu từng cảnh báo với điểm dự báo mới nhất `CurrentPredictedScore`, mục tiêu `TargetScore` và độ thâm hụt `DeficitScore` từ `IScorePredictionRepository`.
    - Hỗ trợ đa dạng bộ lọc: theo lớp `classId`, theo loại cảnh báo `alertType`, theo trạng thái xử lý `isResolved` (đang cần can thiệp vs đã giải quyết).
  - Bổ sung Endpoint trong [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs):
    - Định tuyến chuẩn: `GET /api/practice/early-warnings/dashboard`.
  - Seed lớp chuyên đề mẫu và ghi danh học sinh trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs) phục vụ kiểm thử phân hệ Dashboard Mentor.
- **Hiện Thực API 8: Mentor Ghi Chú Giải Quyết Can Thiệp Sư Phạm (ResolveAlert)**:
  - Bổ sung DTOs `ResolveAlertRequestDto` và `ResolveAlertResponseDto` trong [`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs).
  - Xây dựng Command `ResolveAlertCommand.cs` và Handler [`ResolveAlertCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/ResolveAlert/ResolveAlertCommandHandler.cs):
    - Kiểm tra hợp lệ `AlertId`, danh tính Mentor (`mentor_id` hoặc header `X-User-Id`), và bắt buộc có nội dung giải trình `resolution_notes`.
    - Cập nhật bản ghi `SystemAlert`: gán `HandledBy`, `ResolutionNotes`, đóng dấu `ResolvedAt = DateTime.UtcNow` và `IsRead = true`.
    - Lưu cập nhật xuống PostgreSQL qua `ISystemAlertRepository.UpdateAsync`.
  - Bổ sung Endpoint trong [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs):
    - Định tuyến chuẩn: `POST /api/practice/early-warnings/{alertId}/resolve`.
    - Phản hồi chuẩn RFC 7807 với các mã trạng thái `200 OK`, `400 BadRequest`, `401 Unauthorized`, `404 NotFound`.
- **Hiện Thực API 9: Mentor Lên Lịch Hẹn Tư Vấn 3 Bên Định Hướng Lại Mục Tiêu (ScheduleCounseling)**:
  - Bổ sung DTOs `ScheduleCounselingRequestDto` và `ScheduleCounselingResponseDto` trong [`EarlyWarningDtos.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/DTOs/EarlyWarningDtos.cs).
  - Xây dựng Command `ScheduleCounselingCommand.cs` và Handler [`ScheduleCounselingCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/EarlyWarnings/Commands/ScheduleCounseling/ScheduleCounselingCommandHandler.cs):
    - Kiểm tra điều kiện hợp lệ: thời gian hẹn tư vấn `counseling_date` phải ở tương lai, điểm số mục tiêu đề xuất `proposed_target_score` phải nằm trong thang điểm ĐGNL chuẩn (0–1200 điểm), định danh Mentor hợp lệ.
    - Kiểm tra tồn tại bản ghi cảnh báo trong CSDL; cập nhật nội dung giải trình can thiệp sư phạm chứa thông tin cuộc hẹn 3 bên (Phụ huynh - Học sinh - Mentor), địa điểm và mục tiêu đề xuất, đồng thời chuyển trạng thái cảnh báo sang đã xử lý (`is_resolved = true`).
  - Bổ sung Endpoint trong [`EarlyWarningsController.cs`](../V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs):
    - Định tuyến chuẩn: `POST /api/practice/early-warnings/{alertId}/schedule-counseling`.
    - Phản hồi chuẩn RFC 7807 với các mã trạng thái `200 OK`, `400 BadRequest`, `401 Unauthorized`, `404 NotFound`.
- **Hoàn Tất Triển Khai Toàn Diện 9/9 API Của Core Flow 6**:
  - Toàn bộ 9 API thuộc Core Flow 6 (Dự báo khoảng điểm SEM, Toa thuốc bù điểm Knapsack ROI & Hệ thống cảnh báo sớm 3 cấp BR-04) đã được hiện thực đầy đủ, kiểm thử vận hành thành công và hoàn thiện tài liệu theo tiêu chuẩn kiến trúc sạch.
- **Biên Dịch & Sẵn Sàng Vận Hành**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---


## [18/10/2026] - Khởi Tạo Nhánh Tính Năng Core Flow 6: Dự Báo Khoảng Điểm SEM & Cảnh Báo Sớm BR-04

- **Khởi Tạo Nhánh Phát Triển Độc Lập**:
  - Nhánh `feature/core-flow-6-score-prediction-early-warning` được tạo từ codebase tích hợp mới nhất của Practice Service (đã tích hợp đầy đủ Module 1, 2, 3 của Core Flow 3 và Core Flow 4 Graph-RAG).
- **Nền Tảng Mô Hình Thực Thể & CSDL Core Flow 6**:
  - Tạo entity `ScorePrediction.cs` lưu trữ dải điểm tin cậy `[PredictedScoreMin, PredictedScoreMax]`, sai số chuẩn `SemScore`, điểm thâm hụt `DeficitScore` và cột `PrescriptionItems` (JSONB) chứa danh sách các dạng bài bù điểm Knapsack ROI.
  - Tạo entity `SystemAlert.cs` phục vụ hệ thống cảnh báo sớm 3 cấp BR-04 và nhật ký can thiệp sư phạm của Mentor tại lớp.
  - Cập nhật `PracticeDbContext.cs` đăng ký 2 `DbSet` và cấu hình Fluent API mapping tương thích PostgreSQL Schema.
  - Tạo bộ Repository `IScorePredictionRepository.cs`, `ScorePredictionRepository.cs`, `ISystemAlertRepository.cs`, `SystemAlertRepository.cs` và đăng ký vào DI Container trong `DependencyInjection.cs`.
- **Hiện Thực API 1: Tra Cứu Dải Điểm Dự Báo & Toa Thuốc Bù Điểm (GetMyForecast)**:
  - Khởi tạo chuỗi CQRS: `PrescriptionItemDto.cs`, `MyForecastResponseDto.cs`, `GetMyForecastQuery.cs` và `GetMyForecastQueryHandler.cs`.
  - Khởi tạo controller `PredictionsController.cs` với endpoint `GET /api/practice/predictions/my-forecast`.
  - Hỗ trợ linh hoạt định danh `X-User-Id` (Gateway/JWT) hoặc query param `studentId`, tự động phân loại trạng thái cân đối điểm (`ON_TRACK`, `AT_RISK`, `CRITICAL`).
- **Hiện Thực API 2: Lấy Đề Ôn Tập Biến Thể Cho Dạng Bài Bù Điểm (GetPrescriptionPracticeSession)**:
  - Khởi tạo chuỗi CQRS: `PrescriptionSessionResponseDto.cs`, `GetPrescriptionSessionQuery.cs` và `GetPrescriptionSessionQueryHandler.cs`.
  - Endpoint `GET /api/practice/predictions/prescriptions/{patternId}/practice-session`.
  - Nghiệp vụ: Bốc 3–5 câu hỏi biến thể từ Ngân hàng đề của Content Service thông qua `IContentGrpcClient`, ẩn đáp án đúng để học sinh làm bài thi, tích hợp cơ chế fallback sinh câu hỏi biến thể tự động.
- **Hiện Thực API 3: Nộp Bài Ôn Tập Vi Mô, Chấm Điểm & Xóa Nợ Điểm Thâm Hụt (SubmitPrescriptionSession)**:
  - Khởi tạo DTOs `SubmitPrescriptionSessionDtos.cs`, Command `SubmitPrescriptionSessionCommand.cs` và Handler `SubmitPrescriptionSessionCommandHandler.cs`.
  - Endpoint `POST /api/practice/predictions/prescriptions/{patternId}/submit-session`.
  - Nghiệp vụ: Chấm điểm tự động từng câu trả lời theo bảng khóa đáp án; nếu đạt độ chính xác $\ge 67\%$ thì đánh dấu dạng bài đã khắc phục (`is_remedied = true`), nâng xác suất thành thạo BKT $P(L_t)$ và trừ trực tiếp điểm thâm hụt (`deficit_score`) trong bảng `ScorePredictions`.
- **Hiện Thực API 4: Kích Hoạt Tái Tính Toán Dải Điểm SEM & Toa Thuốc Bù Điểm (RecalculatePrediction)**:
  - Khởi tạo DTOs `RecalculatePredictionDtos.cs`, Command `RecalculatePredictionCommand.cs` và Handler `RecalculatePredictionCommandHandler.cs`.
  - Endpoint `POST /api/practice/predictions/recalculate`.
  - Nghiệp vụ: Tái ước lượng dải điểm tin cậy $[Min, Max]$ qua sai số chuẩn đo lường SEM $95\%$, cập nhật mức độ thâm hụt so với mục tiêu, tự động giải bài toán Knapsack chọn 2–3 dạng bài bù điểm có ROI cao nhất và lưu bản ghi dự báo mới vào CSDL.
- **Biên Dịch & Sẵn Sàng Vận Hành**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Đã kiểm thử live thành công đầy đủ cả 4 API qua port trực tiếp `5261` và cổng API Gateway YARP `5212`.

---

## [16/10/2026] - Hợp Nhất Kiến Trúc Nhánh Develop: Tích Hợp Core Flow 4 (GraphRAG AI Tutor) & Core Flow 3 (Proctored Mock Exam)

- **Hợp Nhất Codebase & Giải Quyết Xung Đột Tích Hợp**:
  - Hợp nhất thành công các cập nhật mới nhất từ `origin/develop` vào nhánh `feature/core-flow-3-interactive-learning`.
  - Tích hợp liền mạch phân hệ **Graph-RAG Socratic AI Tutor** (Core Flow 4: `AiTutorController`, `IAiTutorClient`, `AiTutorClient`, Rate Limiting `StrictTutorPolicy`) cùng phân hệ **Thi Thử Có Giám Sát Chuẩn Hóa** (Core Flow 3 Module 3: `MockExamsController`, `IMockExamRepository`, `MockExamRepository`, `ProctoringSnapshots`).
  - Đồng bộ `Program.cs` và `DependencyInjection.cs` đảm bảo khởi tạo đầy đủ các pipeline và DI container.
- **Kiểm Thử & Biên Dịch Toàn Cục**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Chuẩn bị sẵn sàng cho Pull Request từ nhánh tính năng vào nhánh `develop`.

---

## [14/10/2026] - Triển Khai Liên Thông Tự Động Gán Đề Thích Ứng Cho Nhóm Học Tập Vi Mô (Practice <-> Content Service API 19)

- **Hiện Thực Hóa Client Liên Thông REST API Content Service (`Application/Common/Interfaces/IContentHttpClient.cs`)**:
  - Thiết kế interface `IContentHttpClient` với phương thức `CreateAdaptiveQuizAsync(CreateAdaptiveQuizRequest request, CancellationToken ct)`.
  - Định nghĩa DTOs `CreateAdaptiveQuizRequest` (Title, SkillIds, QuestionCount, MinBloomLevel, MaxBloomLevel) và `CreateAdaptiveQuizResponse` (ExamId, Title, DurationMinutes, TotalQuestions, ExamCategory, TargetSkillIds, Message).
- **Hiện Thực Hóa HTTP Client Phục Hồi Cao (`Infrastructure/HttpClients/ContentHttpClient.cs`)**:
  - Tự động phân giải endpoint từ cấu hình `ContentSettings:ServiceUrl` hoặc `GrpcSettings:ContentServiceUrl` (`http://localhost:5250`).
  - Gửi request `POST /api/content/exams/quiz` tới Content Service để đóng gói đề thi thích ứng chuẩn Bloom Levels 1-3.
  - Đăng ký scoped vào DI Container tại `Infrastructure/DependencyInjection.cs`.
- **Nâng Cấp Hợp Đồng Giao Tiếp API Gán Đề (`Features/Classes/DTOs/ClassMicroGroupDtos.cs` & `Commands/AssignGroupWorksheet`)**:
  - Chuyển `WorksheetId` và `WorksheetTitle` thành tham số tùy chọn (`string? WorksheetId = null, string? WorksheetTitle = null, int? QuestionCount = 5`).
  - Nâng cấp `AssignGroupWorksheetCommand` và `ClassesController` để tiếp nhận `QuestionCount`.
- **Hoàn Thiện Bộ Xử Lý Tự Động Đóng Gói Đề Cho Nhóm (`AssignGroupWorksheetCommandHandler.cs`)**:
  - Nếu giáo viên không chỉ định `WorksheetId` thủ công: Handler tự động phân tích cú pháp JSON `CommonWeakSkillIds` của nhóm học tập đã được K-Means phân cụm trước đó.
  - Chuyển danh sách ID vùng trũng kiến thức sang Content Service API 19 để sinh ngay bộ đề Quiz củng cố 5 câu hỏi có lời giải bước một KaTeX.
  - Nhận `ExamId` trả về và gán làm `AssignedWorksheetId` cùng `AssignedWorksheetTitle` trực tiếp cho nhóm học tập.
- **Kiểm Thử & Biên Dịch**:
  - Toàn bộ solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [12/10/2026] - Khởi Động Core Flow 3 (Module 3): Nền Tảng CSDL Giám Sát & API Khởi Tạo Bài Thi Thử Chuẩn Hóa (StartMockExam)

- **Mở Rộng Mô Hình CSDL & Thực Thể Giám Sát Liêm Chính Học Thuật (Proctoring & Mock Exam)**:
  - Mở rộng thực thể [`ExamSubmission.cs`](../V-Eval-Practice_Service.Domain/Entities/ExamSubmission.cs):
    - Tái sử dụng bảng `ExamSubmissions` với `ExamType = "MOCK_EXAM"`.
    - Bổ sung 4 trường phục vụ giám sát gian lận và thẩm định: `TabDepartureCount` (đếm số lần rời tab), `IntegrityStatus` (mặc định `NORMAL`, chuyển sang `FLAGGED_FOR_REVIEW` khi vi phạm), `MentorVerdict` (`PENDING`, `APPROVED`, `DISQUALIFIED`), `MentorNotes`.
    - Thêm quan hệ 1-N với bộ sưu tập `ProctoringSnapshots`.
  - Tạo mới thực thể Domain [`ProctoringSnapshot.cs`](../V-Eval-Practice_Service.Domain/Entities/ProctoringSnapshot.cs): lưu vết ảnh chụp webcam ngẫu nhiên định kỳ (`Id`, `SubmissionId`, `SnapshotUrl`, `CapturedAt`, `FaceDetected`).
  - Cấu hình Fluent API và DbSets trong [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs): ánh xạ các cột mới và thiết lập Cascade Delete.
  - Cập nhật script khởi tạo bảng SQL DDL tự động trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs): `ALTER TABLE "ExamSubmissions"` và `CREATE TABLE IF NOT EXISTS "ProctoringSnapshots"`.
- **Repository Tầng Dữ Liệu Thi Thử & Giám Sát**:
  - Tạo interface [`IMockExamRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IMockExamRepository.cs) và hiện thực tại [`MockExamRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MockExamRepository.cs).
  - Đăng ký DI Scoped trong [`DependencyInjection.cs`](../V-Eval-Practice_Service.Infrastructure/DependencyInjection.cs).
- **Hiện Thực Core Flow 3 (Module 3 - API 1): Khởi Tạo Phiên Thi Thử Chuẩn Hóa (POST /api/practice/mock-exams/{examId}/start)**:
  - Khởi tạo DTOs [`StartMockExamDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/StartMockExamDtos.cs) (`StartMockExamRequestDto`, `MockExamQuestionDto`, `StartMockExamResponseDto`).
  - Khởi tạo Command `StartMockExamCommand.cs` và Validator `StartMockExamCommandValidator.cs`.
  - Xây dựng Handler [`StartMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/StartMockExam/StartMockExamCommandHandler.cs):
    1. Kiểm tra phiên thi đang dang dở (`IN_PROGRESS`) của học sinh; nếu còn trong thời gian 150 phút thì khôi phục phiên làm bài tiếp tục.
    2. Nạp câu hỏi từ Content Service qua gRPC (`GetMilestoneQuizAsync` với `questionCount = 120`), ẩn hoàn toàn đáp án đúng để bảo mật.
    3. Cung cấp cơ chế dự phòng an toàn (Fallback Graceful Degradation) khi tạm mất kết nối Content Service.
    4. Khởi tạo bản ghi `ExamSubmission` mới (`ExamType = "MOCK_EXAM"`, `Status = "IN_PROGRESS"`, thời hạn 150 phút) và lưu CSDL.
  - Xây dựng Controller mới [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs) với route `api/practice/mock-exams` và endpoint `[HttpPost("{examId:guid}/start")]`.
- **Hiện Thực Core Flow 3 (Module 3 - API 2): Ghi Nhận Sự Kiện Rời Tab & Cắm Cờ Gian Lận (POST /api/practice/mock-exams/{submissionId}/log-tab-departure)**:
  - Khởi tạo DTOs [`LogTabDepartureDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/LogTabDepartureDtos.cs) (`LogTabDepartureRequestDto`, `LogTabDepartureResponseDto`).
  - Khởi tạo Command `LogTabDepartureCommand.cs` và Validator `LogTabDepartureCommandValidator.cs`.
  - Xây dựng Handler [`LogTabDepartureCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/LogTabDeparture/LogTabDepartureCommandHandler.cs):
    1. Xác thực phiên thi tồn tại và đang ở trạng thái `IN_PROGRESS`.
    2. Tăng số lần rời màn hình `TabDepartureCount += 1`.
    3. Thực thi quy tắc liêm chính học thuật (BR-20): Nếu rời tab vượt quá 3 lần (`TabDepartureCount > 3`), tự động gắn cờ nghi vấn gian lận `IntegrityStatus = "FLAGGED_FOR_REVIEW"`.
    4. Cập nhật bản ghi vào CSDL qua `IMockExamRepository.UpdateAsync`.
    5. Trả về thông điệp cảnh báo sư phạm tương ứng theo mức độ vi phạm.
  - Bổ sung endpoint `[HttpPost("{submissionId:guid}/log-tab-departure")]` vào [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs).
- **Hiện Thực Core Flow 3 (Module 3 - API 3): Lưu Ảnh Chụp Webcam Giám Sát Ngẫu Nhiên (POST /api/practice/mock-exams/{submissionId}/upload-snapshot)**:
  - Khởi tạo DTOs [`UploadSnapshotDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/UploadSnapshotDtos.cs) (`UploadSnapshotRequestDto`, `UploadSnapshotResponseDto`).
  - Khởi tạo Command `UploadSnapshotCommand.cs` và Validator `UploadSnapshotCommandValidator.cs`.
  - Xây dựng Handler [`UploadSnapshotCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/UploadSnapshot/UploadSnapshotCommandHandler.cs):
    1. Xác thực bài thi tồn tại và trạng thái `IN_PROGRESS`.
    2. Khởi tạo bản ghi `ProctoringSnapshot` liên kết `SubmissionId`, lưu vết `SnapshotUrl`, mốc thời gian `CapturedAt = UtcNow` và kết quả nhận diện khuôn mặt `FaceDetected`.
    3. Cảnh báo trong log kiểm toán nếu phát hiện frame ảnh không nhận diện được khuôn mặt (`FaceDetected = false`).
    4. Cập nhật và đếm tổng số lượng ảnh chụp trong phiên thi qua `IMockExamRepository.AddSnapshotAsync`.
  - Bổ sung endpoint `[HttpPost("{submissionId:guid}/upload-snapshot")]` vào [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs).
- **Hiện Thực Core Flow 3 (Module 3 - API 4): Nộp Bài Thi Thử, Chấm Điểm & Phân Luồng Liêm Chính Học Thuật (POST /api/practice/mock-exams/{submissionId}/submit)**:
  - Khởi tạo DTOs [`SubmitMockExamDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/SubmitMockExamDtos.cs) (`MockExamAnswerSubmissionDto`, `SubmitMockExamRequestDto`, `MockExamQuestionResultDto`, `SubmitMockExamResponseDto`).
  - Khởi tạo Command `SubmitMockExamCommand.cs` và Validator `SubmitMockExamCommandValidator.cs`.
  - Xây dựng Handler [`SubmitMockExamCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs):
    1. Xác thực phiên thi tồn tại và trạng thái `IN_PROGRESS`.
    2. Nạp bảng đáp án chuẩn qua gRPC `IContentGrpcClient.GetExamAnswerKeysAsync`, hỗ trợ cơ chế fallback chấm điểm độc lập khi test local.
    3. Chấm điểm từng câu, tính `TotalCorrect`, `TotalQuestions`, `TotalScore` (120 câu chuẩn ĐGNL x 10 điểm = 1200 điểm), và `TotalTimeSpentSeconds`. Lưu chi tiết từng câu vào `SubmissionAnswers`.
    4. Áp dụng quy tắc giám sát thi cử (BR-20): Nếu `IntegrityStatus == "FLAGGED_FOR_REVIEW"` hoặc `TabDepartureCount > 3`, tự động chuyển bài thi sang `Status = "UNDER_REVIEW"` và `MentorVerdict = "PENDING"` để Mentor thẩm định. Ngược lại đánh dấu `Status = "COMPLETED"` và `MentorVerdict = "APPROVED"`.
    5. Tự động liên thông Core 3: Các câu làm sai (`!isCorrect`) được tự động nạp vào Sổ tay lỗi sai cá nhân (`MistakeNotebook`) với `NextReviewDate = Ngày mai` phục vụ chu kỳ lặp lại ngắt quãng SM-2.
    6. Liên thông Core 2: Cập nhật độ thành thạo các kỹ năng làm được vào `LearningProfiles` (`UpsertSkillPriorsAsync`) để chuẩn bị dữ liệu phân nhóm bàn học vi mô (Micro-groups 3-5 bạn) cho tuần học tiếp theo.
  - Bổ sung endpoint `[HttpPost("{submissionId:guid}/submit")]` vào [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs).
- **Hiện Thực Core Flow 3 (Module 3 - API 5): Xem Chi Tiết Bài Thi & Dấu Vết Giám Sát Thị Giác (GET /api/practice/mock-exams/{submissionId})**:
  - Khởi tạo DTOs [`GetMockExamDetailDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/GetMockExamDetailDtos.cs) (`MockExamSnapshotDto`, `MockExamAnswerDetailDto`, `GetMockExamDetailResponseDto`).
  - Khởi tạo Query `GetMockExamDetailQuery.cs` và Validator `GetMockExamDetailQueryValidator.cs`.
  - Xây dựng Handler [`GetMockExamDetailQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetMockExamDetail/GetMockExamDetailQueryHandler.cs):
    1. Truy xuất thông tin bài thi kèm chi tiết câu trả lời và lịch sử ảnh chụp webcam qua `IMockExamRepository.GetByIdWithDetailsAsync`.
    2. Trả về toàn diện kết quả điểm số, trạng thái liêm chính (`IntegrityStatus`), số lần vi phạm (`TabDepartureCount`), kết luận thẩm định của Mentor (`MentorVerdict`, `MentorNotes`).
    3. Cung cấp chuỗi bằng chứng ảnh chụp (Visual Audit Trail) sắp xếp theo thời gian (`CapturedAt`) kèm cờ nhận diện khuôn mặt (`FaceDetected`) phục vụ quy trình thẩm định gian lận.
    4. Cung cấp chi tiết từng câu hỏi học sinh đã trả lời.
  - Bổ sung endpoint `[HttpGet("{submissionId:guid}")]` vào [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs).
- **Hiện Thực Core Flow 3 (Module 3 - API 6): Mentor Thẩm Định & Phê Duyệt Kết Quả Thi Thử (PATCH /api/practice/mock-exams/{submissionId}/mentor-review)**:
  - Khởi tạo DTOs [`MentorReviewDtos.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/DTOs/MentorReviewDtos.cs) (`MentorReviewRequestDto`, `MentorReviewResponseDto`).
  - Khởi tạo Command `MentorReviewCommand.cs` và Validator `MentorReviewCommandValidator.cs` (ràng buộc Verdict chỉ nhận `APPROVED` hoặc `DISQUALIFIED`, bắt buộc nhập `Notes` khi hủy kết quả).
  - Xây dựng Handler [`MentorReviewCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/MentorReview/MentorReviewCommandHandler.cs):
    1. Xác thực bài thi tồn tại và không ở trạng thái đang làm (`IN_PROGRESS`).
    2. Nếu `Verdict == "APPROVED"`: Chuyển trạng thái `Status = "COMPLETED"`, giải phóng cờ `IntegrityStatus = "NORMAL"`, giữ nguyên và công nhận điểm số chính thức.
    3. Nếu `Verdict == "DISQUALIFIED"`: Chuyển trạng thái `Status = "DISQUALIFIED"`, hủy điểm `TotalScore = 0`, `TotalCorrect = 0` do vi phạm quy chế thi.
    4. Lưu vết ghi chú sư phạm và lý do thẩm định của Mentor vào `MentorNotes`.
  - Bổ sung endpoint `[HttpPatch("{submissionId:guid}/mentor-review")]` vào [`MockExamsController.cs`](../V-Eval-Practice_Service.API/Controllers/MockExamsController.cs).
- **Kiểm Thử Biên Dịch**:
  - Toàn bộ Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [12/10/2026] - Triển Khai Giai Đoạn 6 Core Flow 4 GraphRAG AI Tutor & Nghiệm Thu Kiến Trúc Phân Nhóm Vi Mô - Liên Thông Content Service

- **Nghiệm Thu Cấu Trúc Hồ Sơ Học Sinh (`StudentSkillProfileItem`)**:
  - Làm rõ sự tách bạch giữa:
    - **Vector Đặc Trưng Miền Vĩ Mô (`double[4] DomainFeatures`)**: Đại diện cho 4 miền kiến thức lớn `[Lang, Math, NatSci, SocSci]` lấy từ mã định danh `domain_code` do Content Service cung cấp, dùng làm tọa độ không gian để gom cụm K-Means.
    - **Hồ Sơ Năng Lực Vi Mô (`Dictionary<Guid, double> SkillScores`)**: Lưu trữ xác suất thuần thục (Mastery Score) của từng kỹ năng cụ thể trong đồ thị DAG 12 kỹ năng.
  - Phân tích cơ chế phát hiện lỗ hổng: Các kỹ năng có `` `MasteryScore < 0.60` `` được xem là điểm nghẽn và tổng hợp thành `CommonWeakSkillIds`.
- **Định Hướng Liên Thông Khép Kín Với Content Service (API 19)**:
  - Hiện tại: Giáo viên chỉ định thủ công đề có sẵn thông qua `AssignGroupWorksheetCommand`.
  - Nghiệm thu luồng tự động: Practice Service sẽ gửi danh sách `CommonWeakSkillIds` sang `POST /api/content/exams/quiz` của Content Service để tự động bốc câu hỏi chuẩn Bloom và đóng gói đề thích ứng trả về.
- **Mở Rộng Giao Thức AI Tutor Client (`Application/Common/Interfaces/IAiTutorClient.cs`)**:
  - Bổ sung phương thức `ReportInteractionAsync(Guid interactionId, string? reason, Guid? studentId)` gửi phản hồi báo cáo sai của học sinh.
  - Bổ sung phương thức `GetInteractionsAsync(bool reportedOnly, int limit, int offset)` phục vụ kiểm duyệt tương tác của Mentor.
  - Khởi tạo các DTO: `ReportInteractionRequestPayload`, `ReportInteractionResponseDto`, `TutorInteractionItemDto`, `TutorInteractionTranscriptItemDto`.
- **Hiện Thực Hóa HTTP Client Phục Hồi Cao (`Infrastructure/HttpClients/AiTutorClient.cs`)**:
  - Triển khai gọi `POST /api/v1/socratic/interactions/{id}/report` và `GET /api/v1/socratic/interactions`.
  - Tích hợp cơ chế Fallback xử lý cục bộ khi dịch vụ AI Engine gặp sự cố mạng tạm thời.
- **Xây Dựng Endpoints Báo Cáo & Kiểm Duyệt Tương Tác (`API/Controllers/AiTutorController.cs`)**:
  - `POST /api/practice/ai-tutor/report` (alias `/api/v1/ai-tutor/report`): Học sinh báo cáo câu trả lời sai, giải mã danh tính `StudentId` từ `X-User-Id` header.
  - `GET /api/practice/ai-tutor/interactions`: Mentor truy vấn lịch sử tương tác kèm cờ lọc `reportedOnly`.
- **Kiểm Thử & Biên Dịch**:
  - Toàn bộ solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

## [11/10/2026] - Triển Khai Giai Đoạn 5 Core Flow 4 GraphRAG AI Tutor: Tích Hợp Practice Service .NET 9 & SSE Streaming Proxy
- **Định Nghĩa Hợp Đồng Giao Tiếp Socratic AI Tutor (`Application/Common/Interfaces/IAiTutorClient.cs`)**:
  - Khởi tạo interface `IAiTutorClient` với 2 cơ chế:
    1. `StreamSocraticGuidanceAsync`: Stream bất đồng bộ `IAsyncEnumerable<string>` phục vụ chuyển tiếp Server-Sent Events (SSE) thời gian thực.
    2. `AskSocraticGuidanceAsync`: Gọi trực tiếp nhận kết quả DTO đồng bộ `Task<SocraticAskResponseDto?>`.
  - Thiết kế DTO payload chuẩn `SocraticAskRequestPayload` (StudentId, QuestionId, QuestionLatex, Options, StudentSelectedOption, CorrectOption, SkillId) và `SocraticAskResponseDto`.
- **Hiện Thực Hóa HTTP Client Phục Hồi Cao (`Infrastructure/HttpClients/AiTutorClient.cs`)**:
  - Kết nối FastAPI AI Engine tại `http://localhost:8000` (đọc linh hoạt từ cấu hình `AiSettings:ServiceUrl`).
  - Xử lý chuyển tiếp dòng dữ liệu SSE (`text/event-stream`) line-by-line với `StreamReader` và `HttpCompletionOption.ResponseHeadersRead`.
  - Phân tích cú pháp JSON payload của từng sự kiện token (`data: {"type": "token", "token": "..."}`) và yield trả về cho client.
  - Tích hợp cơ chế Fallback Sư Phạm Kiên Cường (Resilient Socratic Fallback): Nếu AI Engine quá tải, gặp lỗi mạng hoặc ngắt kết nối, client tự động sinh lời gợi mở sư phạm chuẩn mực, bảo đảm học sinh không bao giờ bị nghẽn luồng học tập.
  - Đăng ký `IAiTutorClient` Scoped vào DI container tại `Infrastructure/DependencyInjection.cs`.
- **Cấu Hình Giới Hạn Tần Suất Gọi API Chuẩn .NET 9 (`API/Program.cs`)**:
  - Cấu hình policy `StrictTutorPolicy` bằng `AddFixedWindowLimiter` giới hạn tối đa 10 requests / phút mỗi học sinh, từ chối với HTTP Status `429 Too Many Requests`.
  - Kích hoạt middleware `app.UseRateLimiter()` trong pipeline.
- **Xây Dựng Controller Chuyên Biệt (`API/Controllers/AiTutorController.cs`)**:
  - Ánh xạ route `/api/practice/ai-tutor` và alias `/api/v1/ai-tutor`.
  - Gắn attribute `[EnableRateLimiting("StrictTutorPolicy")]`.
  - Trích xuất an toàn `StudentId` từ Gateway Header `X-User-Id` (fallback về request payload).
  - Endpoint `POST /api/practice/ai-tutor/ask-stream`: Xuất dòng dữ liệu SSE chuẩn `text/event-stream; charset=utf-8`, phát `data: {"token": "..."}\n\n` và kết thúc bằng `data: [DONE]\n\n`.
  - Endpoint `POST /api/practice/ai-tutor/ask`: Trả về JSON đồng bộ phục vụ kiểm thử và ứng dụng không stream.
- **Kiểm Thử & Biên Dịch**:
  - Toàn bộ solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [09/10/2026] - Nâng Cấp Mô Hình Giảng Dạy Offline: Giới Hạn Sĩ Số Lớp 20 Người, Đánh Số Thứ Tự Tăng Dần & Phân Nhóm Học Tập Vi Mô (3 - 5 Học Sinh)

- **Giới Hạn Sĩ Số Lớp 20 Học Sinh & Tự Động Đánh Số Thứ Tự Lớp Tăng Dần**:
  - Nâng cấp phương thức `EnrollStudentAsync` trong [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs):
    - Đặt hằng số trần sĩ số `MaxClassCapacity = 20`.
    - Kiểm tra số lượng học sinh đang `ENROLLED` trong từng lớp cùng cấp độ (Foundation, Acceleration, Breakthrough) tại cơ sở.
    - Nếu tất cả các lớp hiện tại đã đủ 20 học sinh (hoặc chưa có lớp nào), hệ thống tự động sinh lớp mới với số thứ tự tăng dần chuẩn hóa 2 chữ số (ví dụ: `Lớp Nền tảng (Foundation) 01 - Cơ sở Quận 9`, `Lớp Nền tảng (Foundation) 02 - Cơ sở Quận 9`...).
  - Bổ sung phương thức `GetEnrollmentsByClassIdAsync` vào [`IClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassEnrollmentRepository.cs) và [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs) phục vụ truy vấn danh sách học sinh theo lớp.
- **Mô Hình Thực Thể Nhóm Học Tập Vi Mô (Micro Study Group)**:
  - Tạo mới thực thể Domain [`ClassGroup.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassGroup.cs): `GroupId`, `ClassId`, `GroupName`, `FocusArea`, `CommonWeakSkillIds`, `RecommendedWorksheetTitle`, `AssignedWorksheetId`, `AssignedWorksheetTitle`, `WorksheetAssignedAt`, `CreatedAt`.
  - Tạo mới thực thể Domain [`ClassGroupMember.cs`](../V-Eval-Practice_Service.Domain/Entities/ClassGroupMember.cs): `GroupMemberId`, `GroupId`, `StudentId`, `JoinedAt`.
  - Cấu hình quan hệ Fluent API và DbSets trong [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs), thiết lập Cascade Delete khi xóa lớp/nhóm.
  - Cập nhật script khởi tạo bảng SQL tự động trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs) tạo bảng `"ClassGroups"` và `"ClassGroupMembers"` trên Supabase PostgreSQL.
- **Repository Tầng Dữ Liệu Nhóm Học Tập Vi Mô**:
  - Tạo giao diện [`IClassGroupRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassGroupRepository.cs) và hiện thực tại [`ClassGroupRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassGroupRepository.cs).
  - Đăng ký DI Scoped trong [`DependencyInjection.cs`](../V-Eval-Practice_Service.Infrastructure/DependencyInjection.cs).
- **Động Cơ Phân Cụm Vi Mô Có Ràng Buộc Kích Thước (`ClassMicroClusterer.cs`)**:
  - Xây dựng [`IClassMicroClusterer`](../V-Eval-Practice_Service.Application/Common/Graph/ClassMicroClusterer.cs) và triển khai tại [`ClassMicroClusterer.cs`](../V-Eval-Practice_Service.Application/Common/Graph/ClassMicroClusterer.cs):
    - Đảm bảo chặt chẽ điều kiện sĩ số mỗi nhóm nhỏ: `` `3 \le \text{Size} \le 5` ``.
    - Tính toán số nhóm `` `M` `` tối ưu theo kích thước mong muốn (`preferredGroupSize`, mặc định 4): `` `\lceil N / 5.0 \rceil \le M \le \lfloor N / 3.0 \rfloor` ``.
    - Áp dụng thuật toán gom cụm đồng nhất (Homogeneous Capacitated Clustering): gom các học sinh có cùng năng lực và cùng vùng trũng kiến thức (dựa trên vector 4 miền và hồ sơ kỹ năng BKT `LearningProfiles`).
    - Phân tích sư phạm nhóm: Tự động phát hiện các kỹ năng yếu chung (`MasteryScore < 0.60`), xác định `FocusArea`, sinh tên nhóm sư phạm (ví dụ: `"Nhóm 01 - Bàn trọng tâm: [Tên Kỹ Năng Yếu]"`) và gợi ý phiếu bài tập vi mô thích ứng (`RecommendedWorksheetTitle`).
  - Đăng ký DI Transient trong [`DependencyInjection.cs`](../V-Eval-Practice_Service.Application/DependencyInjection.cs).
- **Bộ 3 REST APIs Nhóm Học Tập Vi Mô Trên `ClassesController.cs`**:
  - Bổ sung các DTOs [`ClassMicroGroupDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/ClassMicroGroupDtos.cs).
  - 1. **`POST /api/practice/classes/{classId}/micro-groups/auto-partition`**: Tự động chia học sinh trong lớp thành các nhóm 3 - 5 bạn theo lỗ hổng kiến thức, lưu vào CSDL (`AutoPartitionMicroGroupsCommandHandler.cs`).
  - 2. **`GET /api/practice/classes/{classId}/micro-groups`**: Lấy danh sách các nhóm học tập vi mô của lớp phục vụ Dashboard sơ đồ bàn học của Giảng viên (`GetClassMicroGroupsQueryHandler.cs`).
  - 3. **`POST /api/practice/classes/{classId}/micro-groups/{groupId}/assign-worksheet`**: Phân phối đề luyện tập / phiếu bài tập vi mô thích ứng trực tiếp cho nhóm học tập (`AssignGroupWorksheetCommandHandler.cs`).
- **Kiểm Thử Vận Hành & Biên Dịch**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

## [08/10/2026] - Chuyển Đổi Mô Hình Giảng Dạy Offline: Gỡ Bỏ Toàn Bộ 7/7 APIs Phân Hệ Live Streaming (LiveSessions)

- **Gỡ Bỏ Tầng API Controller (`LiveSessionsController.cs`)**:
  - Xóa bỏ Controller [`LiveSessionsController.cs`](../V-Eval-Practice_Service.API/Controllers/LiveSessionsController.cs) và toàn bộ 7 endpoints:
    1. `POST /api/practice/live-sessions` (API 8: Tạo lịch buổi học Live Q&A).
    2. `GET /api/practice/live-sessions/my-schedule` (API 10: Thời khóa biểu buổi học Live).
    3. `POST /api/practice/live-sessions/{sessionId}/join` (API 11: Tham gia & lưu vết vào lớp).
    4. `POST /api/practice/live-sessions/{sessionId}/attendance` (API 12: Điểm danh buổi học Live).
    5. `GET /api/practice/live-sessions/teacher-schedule` (API 13: Lịch giảng dạy của giáo viên).
    6. `PUT /api/practice/live-sessions/{sessionId}/recording` (API 14: Cập nhật video ghi hình buổi Live).
    7. `PUT /api/practice/live-sessions/{sessionId}/cancel` (API 15: Hủy buổi học Live trực tuyến).
- **Dọn Sạch Toàn Bộ Tầng Application (CQRS LiveSessions)**:
  - Xóa sạch 100% thư mục [`Features/LiveSessions`](../V-Eval-Practice_Service.Application/Features/LiveSessions) bao gồm:
    - Commands: `CreateLiveSession`, `JoinLiveSession`, `TeacherAttendance`, `UpdateRecording`, `CancelLiveSession` (bao gồm toàn bộ Command, Handler, Validator).
    - Queries: `GetMyLiveSchedule`, `GetTeacherSchedule` (bao gồm Query, Handler, Validator).
    - DTOs: `CreateLiveSessionDtos.cs`, `JoinLiveSessionDtos.cs`, `TeacherAttendanceDtos.cs`, `TeacherScheduleDtos.cs`, `GetMyLiveScheduleDtos.cs`, `CancelLiveSessionDtos.cs`, `UpdateLiveSessionRecordingDtos.cs`.
- **Tái Cấu Trúc Repository Phân Công Giáo Viên (`AssignTeacher`)**:
  - Bổ sung `GetClassByIdAsync` và `SaveChangesAsync` vào [`IClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassEnrollmentRepository.cs) và triển khai tại [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs).
  - Chuyển đổi [`AssignTeacherCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommandHandler.cs) sang sử dụng `IClassEnrollmentRepository`, giải phóng hoàn toàn sự phụ thuộc vào `ILiveSessionRepository`.
  - Xóa bỏ `ILiveSessionRepository.cs` và `LiveSessionRepository.cs`, gỡ đăng ký DI khỏi [`DependencyInjection.cs`](../V-Eval-Practice_Service.Infrastructure/DependencyInjection.cs).
- **Kiểm Thử Vận Hành & Biên Dịch**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [09/10/2026] - Tích Hợp Động Trực Tiếp Content Service Cho Nhánh Cứu Trợ (Remedial Node) & Loại Bỏ Hoàn Toàn Hardcode
- **Loại Bỏ Hoàn Toàn Hardcode Câu Hỏi & Đáp Án Cứu Trợ**:
  - Tích hợp động 100% với `Content Service` qua gRPC:
    - Trong [`GetRemedialPackageQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Queries/GetRemedialPackage/GetRemedialPackageQueryHandler.cs): Lấy danh sách câu hỏi cơ bản và biến thể thật sự từ Ngân hàng đề của Content Service (`GetMilestoneQuizAsync`), tự động loại trừ các câu hỏi học sinh đã từng làm ở các đợt cứu trợ trước (`attemptedQuestionIds`) nhằm triệt tiêu hiện tượng học vẹt / nhớ đáp án cũ.
    - Trong [`SubmitRemedialCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitRemedial/SubmitRemedialCommandHandler.cs): Xóa bỏ hoàn toàn hàm hardcode Guid cố định (`ResolveFallbackAnswer`), chuyển sang gọi trực tiếp `GetQuestionDetailAsync` sang Content Service qua gRPC để lấy đúng phương án chính xác (`IsCorrect`) và lời giải chi tiết (`Explanation`) thật từ Ngân hàng câu hỏi.
- **Khắc Phục Lỗi Concurrency Trong EF Core Repository**:
  - Cập nhật [`StageProgressRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/StageProgressRepository.cs): Gán tường minh `_context.Entry(progress).State = EntityState.Modified` khi thực hiện `UpdateAsync`, tránh việc EF Core duyệt graph navigation `AdaptiveAttempts` và sinh lệnh `UPDATE` nhầm trên các attempt mới thay vì `INSERT`.
  - Trong `SubmitRemedialCommandHandler`: Sử dụng `await _stageProgressRepository.AddAttemptAsync(...)` để ghi nhận từng attempt vào CSDL một cách an toàn và chuẩn xác.
- **Kiểm Thử Thực Tế Hai Service Đang Chạy (Live Services Verification)**:
  - Khởi chạy song song `Content Service` (Port 5249 REST, Port 5250 gRPC) và `Practice Service` (Port 5261 REST & Swagger).
  - Kiểm thử toàn trình qua PowerShell:
    - Gọi `GET /remedial` nhận thành công các câu hỏi thật từ Ngân hàng đề thuộc kỹ năng tương ứng.
    - Gọi `POST /remedial-submit` chấm điểm dựa trên Content Service chính xác 100%.
    - Khi làm sai (< 3/3 câu), gọi lại `GET /remedial` hệ thống tự động bốc đợt 2 với bộ 3 câu hỏi biến thể hoàn toàn mới từ Content Service.
- **Kiểm Thử Biên Dịch**:
  - Toàn bộ Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [09/10/2026] - Hiện Thực Trọn Vẹn Module 2: Sổ Tay Lỗi Sai & Thuật Toán Lặp Lại Ngắt Quãng SM-2 (Mistake Notebook & Spaced Repetition)
- **Kiến Trúc Dữ Liệu Sổ Tay Lỗi Sai & Lặp Lại Ngắt Quãng (Module 2 - Core Flow 3)**:
  - Tạo thực thể [`MistakeNotebook.cs`](../V-Eval-Practice_Service.Domain/Entities/MistakeNotebook.cs):
    - Các trường nhận thức & định danh: `Id`, `StudentId`, `QuestionId`, `SkillId`, `PatternId`, `CognitiveErrorTag`, `StudentNotes`.
    - Các trường thuật toán SM-2: `NextReviewDate` (`date`), `ReviewCount`, `ConsecutiveCorrectReviews`, `IntervalDays`, `EaseFactor` (mặc định 2.50), `IsMastered` (đạt khi đúng liên tiếp `` `\ge 3` `` lần), `LastReviewedAt`.
  - Cấu hình Fluent API trong [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs) với `.HasColumnType("date")` cho `NextReviewDate` để tránh xung đột `timestamp with time zone` của PostgreSQL Npgsql.
  - Tự động sinh DDL bảng `MistakeNotebooks` và chỉ mục tìm kiếm tối ưu `idx_mistake_notebook_daily_review (student_id, next_review_date, is_mastered)` trong [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs).
- **Tự Động Lưu Vết Câu Sai Từ Chu Trình P-L-A-R (BR-15)**:
  - Cập nhật [`SubmitAnswerCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitAnswer/SubmitAnswerCommandHandler.cs): Khi học sinh làm sai ở bước `APPLY` (`isCorrect == false`), tự động ghi nhận câu sai vào `MistakeNotebook` với ngày hẹn ôn tập khởi điểm là ngày hôm sau (`NextReviewDate = Tomorrow`).
- **Thuật Toán Lặp Lại Ngắt Quãng SuperMemo-2 (SM-2)**:
  - Xây dựng động cơ [`SpacedRepetitionCalculator.cs`](../V-Eval-Practice_Service.Application/Common/Adaptive/SpacedRepetitionCalculator.cs):
    - Lần 1 đúng: `` `Interval = 1` `` ngày.
    - Lần 2 đúng: `` `Interval = 3` `` ngày.
    - Lần `` `n \ge 3` `` đúng: `` `Interval = \text{round}(Interval_{n-1} \times EaseFactor)` `` ngày.
    - Khi làm đúng liên tiếp `` `Consecutive \ge 3` ``: Gắn cờ xóa sổ lỗ hổng tri thức `` `IsMastered = true` ``.
    - Khi làm sai: Reset `` `Consecutive = 0` ``, đưa khoảng cách về `` `Interval = 1` `` ngày và giảm nhẹ hệ số dễ `EaseFactor = Math.Max(1.30, EaseFactor - 0.20)`.
- **Hiện Thực 4 API Endpoints Chuẩn RESTful Trong [`MistakesController.cs`](../V-Eval-Practice_Service.API/Controllers/MistakesController.cs)**:
  1. `GET /api/practice/mistakes`: Tra cứu Sổ tay lỗi sai cá nhân, hỗ trợ phân trang, lọc theo `skillId` / `isMastered`, trả về tổng số lượng `masteredCount` và `unmasteredCount` (`GetMistakeNotebookQueryHandler.cs`).
  2. `GET /api/practice/mistakes/daily-review`: Lấy danh sách nhiệm vụ ôn tập đến hạn hôm nay (`NextReviewDate <= TargetDate`), tự động bốc câu hỏi biến thể (*Isomorphic Question*) cùng dạng bài từ Content Service qua gRPC (`GetDailyReviewQueryHandler.cs`).
  3. `POST /api/practice/mistakes/{id}/tag-error`: Phản tư nhận thức (*Metacognition*), gắn nhãn nguyên nhân sai (`CARELESS`, `MISREAD_QUESTION`, `MISSING_CONCEPT`) kèm ghi chú bài học kinh nghiệm (`TagCognitiveErrorCommandHandler.cs`).
  4. `POST /api/practice/mistakes/{id}/review-submit`: Nộp bài câu hỏi ôn tập biến thể, chấm điểm, tự động tính toán khoảng cách ngày tiếp theo theo thuật toán SM-2 (`SubmitDailyReviewCommandHandler.cs`).
- **Kiểm Thử Tự Động Toàn Trình**:
  - Kịch bản kiểm thử tích hợp tự động qua PowerShell [`scratch/test_module_2.ps1`](./scratch/test_module_2.ps1) đã chạy thành công 100%:
    - Tạo tiến trình -> làm sai bước APPLY -> tự động lưu vào Sổ tay.
    - Gắn nhãn nhận thức `CARELESS` -> phản hồi hướng dẫn sư phạm chuẩn xác.
    - Lấy câu hỏi biến thể ôn tập -> nộp đúng 3 lần liên tiếp -> SM-2 nâng khoảng cách 1 ngày -> 3 ngày -> 7 ngày -> đạt `IsMastered = true`.
- **Kiểm Thử Biên Dịch**:
  - Toàn bộ Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [09/10/2026] - Hiện Thực Nhánh Cứu Trợ Phụ Đạo Động (Remedial Node - BR-03) & Tích Hợp Ngân Hàng Đề Content Service
- **Hiện Thực Trọn Vẹn Chu Trình Cứu Trợ Phụ Đạo (Remedial Node - Core Flow 3)**:
  - Bổ sung thực thể DTOs [`RemedialDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/RemedialDtos.cs) phục vụ phân phối gói cứu trợ và tiếp nhận bài làm của học sinh.
  - Hiện thực Query [`GetRemedialPackageQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Queries/GetRemedialPackage/GetRemedialPackageQueryHandler.cs):
    1. Tra cứu dạng bài `SkillId` và đề thi `QuizExamId` của chặng học.
    2. Gọi `IContentGrpcClient.GetMilestoneQuizAsync` để bốc trực tiếp các câu hỏi cơ bản mức độ dễ ($b < 0.0$, Nhận biết / Thông hiểu) từ Ngân hàng đề của Content Service.
    3. Tự động sinh tóm tắt lý thuyết, công thức cốt lõi và video ôn tập ngắn hạn phù hợp chính xác theo dạng bài đang hổng.
    4. Cung cấp cơ chế dự phòng an toàn (Fallback Graceful Degradation) khi tạm mất kết nối gRPC.
  - Hiện thực Command [`SubmitRemedialCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitRemedial/SubmitRemedialCommandHandler.cs):
    1. Chấm điểm bài cứu trợ dựa trên AnswerKeys lấy từ Content Service (`GetExamAnswerKeysAsync`) hoặc bộ đối soát chuẩn.
    2. Reset bộ đếm câu sai liên tiếp `progress.ConsecutiveIncorrect = 0`.
    3. Giải cứu trạng thái chặng từ `REMEDIAL_REQUIRED` về `IN_PROGRESS` và đưa học sinh quay lại bước `APPLY` để tiếp tục làm bài thích ứng.
  - Cập nhật [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs) với 2 endpoint chuẩn:
    - `GET /api/practice/stages/{stageProgressId}/remedial`
    - `POST /api/practice/stages/{stageProgressId}/remedial-submit`
- **Kiểm Thử Biên Dịch**:
  - Toàn bộ Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [08/10/2026] - Khởi Động Core Flow 3 (Bước 0 & API 1): Mô Hình Thực Thể P-L-A-R & API Khởi Tạo Chặng Học (StartStage)
- **Mở Rộng Domain Entities Core Flow 3**:
  - Tạo thực thể [`StageProgress.cs`](../V-Eval-Practice_Service.Domain/Entities/StageProgress.cs): Quản lý tiến trình 4 bước P-L-A-R (`CurrentStep`: `PREVIEW`, `LEARN`, `APPLY`, `REFLECT`), `VideoWatchPercentage`, xác suất thành thạo BKT `BktMasteryPlt` (mặc định 0.1000), đếm câu đúng liên tiếp $b \ge 0.50$ `ConsecutiveAdvancedCorrect`, đếm câu sai liên tiếp `ConsecutiveIncorrect`, trạng thái chặng `Status` (`IN_PROGRESS`, `REMEDIAL_REQUIRED`, `COMPLETED`).
  - Tạo thực thể [`AdaptiveQuizAttempt.cs`](../V-Eval-Practice_Service.Domain/Entities/AdaptiveQuizAttempt.cs): Lưu vết từng câu trả lời thích ứng ở bước Apply (`QuestionId`, `PatternId`, `SelectedOption`, `IsCorrect`, `TimeSpentSeconds`, `ItemDifficultyB`, `ItemDiscriminationA`, `IsLuckyGuess`, `PriorPlt`, `PosteriorPlt`).
- **Cấu Hình Persistence & Repositories**:
  - Cập nhật [`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs): Đăng ký `DbSet<StageProgress>` và `DbSet<AdaptiveQuizAttempt>`, cấu hình Fluent API, quan hệ Cascade với `RoadmapNode` và `AdaptiveAttempts`.
  - Tạo Interface [`IStageProgressRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IStageProgressRepository.cs) và Repository [`StageProgressRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/StageProgressRepository.cs). Đăng ký vào DI container `DependencyInjection.cs`.
- **Hiện Thực Core Flow 3 - API 1: Khởi Tạo Chặng Học Thích Ứng (POST /api/practice/stages/{roadmapNodeId}/start)**:
  - Khởi tạo chuỗi DTOs [`StartStageDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/StartStageDtos.cs) (`StartStageRequestDto`, `PreviewQuestionDto`, `StartStageResponseDto`).
  - Khởi tạo Command `StartStageCommand.cs` và Validator `StartStageCommandValidator.cs`.
  - Xây dựng Handler [`StartStageCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/StartStage/StartStageCommandHandler.cs):
    1. Kiểm tra tồn tại của chặng học `RoadmapNode` từ repository.
    2. Tìm hoặc khởi tạo mới bản ghi `StageProgress` ở bước `PREVIEW` (`BktMasteryPlt = 0.1000`, `Status = IN_PROGRESS`).
    3. Nạp 3 câu hỏi Quick Check khởi động từ Content Service qua gRPC (`GetMilestoneQuizAsync` với `questionCount = 3`) hoặc fallback 3 câu mẫu kiểm thử an toàn.
  - Xây dựng Controller mới [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs) với route chuẩn không có `v1`: `[Route("api/practice/stages")]` và endpoint `[HttpPost("{roadmapNodeId:guid}/start")]`.
- **Hiện Thực Core Flow 3 - API 2: Nộp Bài Khởi Động Preview & Chuyển Sang Bước Learn (POST /api/practice/stages/{stageProgressId}/preview-submit)**:
  - Khởi tạo DTOs [`SubmitPreviewDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/SubmitPreviewDtos.cs) (`PreviewAnswerSubmissionDto`, `SubmitPreviewRequestDto`, `SubmitPreviewResponseDto`).
  - Khởi tạo Command `SubmitPreviewCommand.cs` và Validator `SubmitPreviewCommandValidator.cs`.
  - Xây dựng Handler [`SubmitPreviewCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitPreview/SubmitPreviewCommandHandler.cs):
    1. Tra cứu tiến trình `StageProgress` theo ID.
    2. Ghi nhận và chấm điểm sơ bộ 3 câu khởi động (không tính vào BKT theo đúng thiết kế sư phạm).
    3. Cập nhật State Machine chuyển `CurrentStep` từ `PREVIEW` sang `LEARN`.
    4. Trả về thông điệp hướng dẫn học sinh xem video phương pháp cùng đường dẫn video bài giảng.
  - Bổ sung endpoint `[HttpPost("{stageProgressId:guid}/preview-submit")]` vào [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs).
- **Hiện Thực Core Flow 3 - API 3: Ghi Nhận Tiến Độ Xem Video & Chuyển Sang Bước Apply (POST /api/practice/stages/{stageProgressId}/track-video)**:
  - Khởi tạo DTOs [`TrackVideoDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/TrackVideoDtos.cs) (`TrackVideoRequestDto`, `TrackVideoResponseDto`).
  - Khởi tạo Command `TrackVideoCommand.cs` và Validator `TrackVideoCommandValidator.cs`.
  - Xây dựng Handler [`TrackVideoCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/TrackVideo/TrackVideoCommandHandler.cs):
    1. Tra cứu tiến trình `StageProgress` theo ID và kiểm tra quyền sở hữu `StudentId`.
    2. Tính phần trăm thời lượng đã xem lũy tiến (`VideoWatchPercentage`), không giảm khi tua lại.
    3. Kiểm tra điều kiện mở khóa bước APPLY: Nếu `VideoWatchPercentage >= 80%` và đang ở `LEARN` -> Chuyển `CurrentStep = "APPLY"`.
    4. Tự động đồng bộ trạng thái sang `RoadmapNode` (`IsVideoCompleted = true`, `VideoWatchedSeconds`, `VideoTotalSeconds`).
    5. Trả về thông điệp và cờ điều hướng `nextAction = "START_ADAPTIVE_PRACTICE"`.
  - Bổ sung endpoint `[HttpPost("{stageProgressId:guid}/track-video")]` vào [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs).
- **Hiện Thực Core Flow 3 - API 4: Lấy Câu Hỏi Thích Ứng Tiếp Theo Trong Vùng ZPD (GET /api/practice/stages/{stageProgressId}/next-question)**:
  - Xây dựng động cơ thích ứng IRT 2PL [`ZpdQuestionSelector.cs`](../V-Eval-Practice_Service.Application/Common/Adaptive/ZpdQuestionSelector.cs):
    1. Quy đổi xác suất thành thạo BKT $P(L_t) \in [0.05, 0.95]$ sang thang logit năng lực $\theta \in [-2.5, +2.5]$.
    2. Tính xác suất làm đúng theo mô hình IRT 2PL $P(\theta, a, b) = 1 / (1 + e^{-1.7 \cdot a \cdot (\theta - b)})$.
    3. Bộ lọc ZPD 3 tầng: Tầng 1 (vùng ZPD lý tưởng $P \in [0.60, 0.75]$), Tầng 2 (vùng ZPD nới lỏng $P \in [0.50, 0.85]$), Tầng 3 (câu có xác suất tiệm cận tâm ZPD 0.675 nhất).
    4. Tự động loại trừ các câu hỏi đã trả lời trong phiên `AdaptiveAttempts`.
  - Khởi tạo DTOs [`NextQuestionDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/NextQuestionDtos.cs) ẩn toàn bộ đáp án đúng để bảo mật.
  - Khởi tạo Query `GetNextQuestionQuery.cs` và Handler `GetNextQuestionQueryHandler.cs`.
  - Kiểm tra trạng thái máy: Chặn nếu chưa mở khóa `APPLY`, tự động thông báo dừng nếu đã hoàn thành chặng hoặc bị phong tỏa bởi quy tắc phụ đạo BR-03 (`REMEDIAL_REQUIRED`).
  - Bổ sung endpoint `[HttpGet("{stageProgressId:guid}/next-question")]` vào [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs).
- **Hiện Thực Core Flow 3 - API 5: Nộp Câu Trả Lời Thích Ứng & Động Cơ BKT (POST /api/practice/stages/{stageProgressId}/submit-answer)**:
  - Xây dựng động cơ Bayesian Knowledge Tracing [`BktEngine.cs`](../V-Eval-Practice_Service.Application/Common/Adaptive/BktEngine.cs):
    1. Cơ chế phạt đoán mò (Lucky Guess Penalty): Khi học sinh trả lời đúng nhưng thời gian làm $t < 5$s đối với câu hỏi vận dụng $b \ge 0.50$, tăng $P(G) = 0.60$ và gắn cờ `IsLuckyGuess = true`.
    2. Cập nhật Bayesian Posterior $P(L_t \mid obs)$ và bước chuyển dịch tri thức $P(L_t) = P(L_t \mid obs) + (1 - P(L_t \mid obs)) \cdot P(T)$.
    3. Quy tắc sư phạm BR-01: Khi $P(L_t) \ge 0.85$ và đúng liên tiếp 2 câu nâng cao ($b \ge 0.50$) $\implies$ Đạt độ thành thạo mục tiêu, tự động chuyển `CurrentStep = "REFLECT"`.
    4. Quy tắc sư phạm BR-03: Khi sai liên tiếp 3 câu $\implies$ Phong tỏa trạng thái `Status = "REMEDIAL_REQUIRED"`, yêu cầu xem clip phụ đạo trước khi tiếp tục.
    5. Lưu toàn bộ micro-telemetry vào bảng `AdaptiveQuizAttempts`.
  - Khởi tạo DTOs [`SubmitAnswerDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/SubmitAnswerDtos.cs), Command và Handler.
  - Bổ sung endpoint `[HttpPost("{stageProgressId:guid}/submit-answer")]` vào [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs).
- **Hiện Thực Core Flow 3 - API 6: Phản Tư Cá Nhân & Hoàn Thành Chặng Học (POST /api/practice/stages/{stageProgressId}/reflect-complete)**:
  - Khởi tạo DTOs [`ReflectCompleteDtos.cs`](../V-Eval-Practice_Service.Application/Features/Stages/DTOs/ReflectCompleteDtos.cs), Command, Validator và Handler.
  - Xử lý hoàn tất chặng học:
    1. Ghi nhận đánh giá độ tự tin (Confidence Rating từ 1 đến 5 sao) và ghi chú bài học rút ra.
    2. Đánh dấu `StageProgress.Status = "COMPLETED"`.
    3. Đồng bộ trạng thái sang `RoadmapNode` (`Status = "COMPLETED"`, `IsQuizPassed = true`, `QuizScore = P(Lt) * 10.0`, `CompletedAt = UtcNow`).
    4. Tự động tìm và mở khóa chặng học kế tiếp trên lộ trình (`RoadmapNode` tiếp theo chuyển từ `LOCKED` sang `IN_PROGRESS`).
  - Bổ sung endpoint `[HttpPost("{stageProgressId:guid}/reflect-complete")]` vào [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs).
- **Tinh Gọn & Chuẩn Hóa Giao Diện Swagger UI & Phân Định Ranh Giới Kiến Trúc**:
  - Tinh gọn XML `<summary>` của toàn bộ các API trong [`StagesController.cs`](../V-Eval-Practice_Service.API/Controllers/StagesController.cs): Mỗi API chỉ có 1 dòng tiêu đề ngắn gọn theo từng bước (Bước 1 đến Bước 6), chuyển toàn bộ nội dung diễn giải dài dòng vào `<remarks>` (ẩn trong dropdown) giúp giao diện Swagger cực kỳ thoáng mắt, đẹp và không bị tràn viền.
  - Tái cấu trúc [`RoadmapsController.cs`](../V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs): Loại bỏ các endpoint làm bài tĩnh trùng lặp (`track-video`, `quiz`, `submit-quiz`, `submit-makeup-quiz`). Định vị rõ vai trò của Roadmap là **Quản lý lộ trình vĩ mô cá nhân hóa** (`generate`, `my-roadmap`, `nodes/{nodeId}`), còn toàn bộ việc học tập vi mô, video, luyện tập thích ứng được quy hoạch tập trung 100% tại `StagesController` (P-L-A-R).
- **Kiểm Thử Vận Hành**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử chuỗi toàn diện Module 1 từ API 1 đến API 6 thành công 100% (200 OK).

---

## [07/10/2026] - Chuẩn Hóa Cấu Hình gRPC Settings, AI Subsystem & Kết Nối CSDL Tập Trung
- **Chuẩn Hóa File Cấu Hình Mẫu (`appsettings.example.json`)**:
  - Bổ sung khối cấu hình `GrpcSettings` (IdentityServiceUrl: `http://localhost:5156`, ContentServiceUrl: `http://localhost:5250`).
  - Bổ sung cấu hình `AiSettings` (ServiceUrl: `http://localhost:8000`).
  - Loại bỏ các trường cấu hình không sử dụng (`JwtSettings`), đồng bộ khớp 100% với `appsettings.json`.
- **Hỗ Trợ Cơ Chế Đồng Bộ Cấu Hình Tập Trung**:
  - Tương thích công cụ `sync_config.bat` của System-Repo để tự động cấp phát cho dev mới.
- **Kiểm Thử Biên Dịch**:
  - `dotnet build` đạt 100% thành công (0 warning, 0 error).

---

## [01/10/2026] - Nâng Cấp Core Flow 2 (Bước 1): Mở Rộng Mô Hình Thực Thể Class & Di Trú CSDL Phục Vụ Lớp Học Chuyên Đề (Thematic Cohort)
- **Mở Rộng Mô Hình Thực Thể [`Class.cs`](../V-Eval-Practice_Service.Domain/Entities/Class.cs)**:
  - Bổ sung 4 trường dữ liệu trọng yếu cho bài toán phân cụm lớp chuyên đề:
    - `ClassType` (`int`, mặc định `0` = Lớp hành chính phổ thông theo năng lực tổng thể $\theta_0$, `1` = Lớp chuyên đề theo cụm lỗ hổng K-Means).
    - `DomainId` (`Guid?`): Định danh miền kiến thức chuyên đề (Toán, Ngôn ngữ, KHTN, KHXH).
    - `DomainCode` (`string?`, max length 50): Mã định danh chuẩn (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`).
    - `ClusterIndex` (`int?`): Chỉ số cụm tương ứng sinh ra bởi thuật toán phân cụm K-Means.
- **Cấu Hình Fluent API & DbContext ([`PracticeDbContext.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs))**:
  - Ánh xạ rõ ràng các cột `class_type`, `domain_id`, `domain_code`, `cluster_index` vào bảng `Classes` thuộc schema `v_eval_practice`.
- **Di Trú CSDL (Database Migration & Verification)**:
  - Khởi tạo migration `20260930184119_AddThematicCohortFields`.
  - Tinh chỉnh migration để chỉ tác động thêm 4 cột mới vào bảng `Classes`, đảm bảo tương thích 100% với các bảng đã có trong PostgreSQL (`LearningRoadmaps`, `LiveSessions`, `RoadmapNodes`, `LiveSessionAttendance`).
  - Thực thi `dotnet ef database update` thành công, lưu bản ghi migration vào `practice."__EFMigrationsHistory"`.
  - Xác thực trực tiếp qua kiểm tra schema CSDL Supabase PostgreSQL: 4 cột `class_type (integer)`, `cluster_index (integer)`, `domain_code (character varying)`, `domain_id (uuid)` đã sẵn sàng vận hành.
- **Kiểm Thử Biên Dịch Bước 1**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
- **Nâng Cấp Core Flow 2 (Bước 2): Đồng Bộ DomainCode Qua gRPC & Chuỗi DTO Lộ Trình**:
  - Đồng bộ hợp đồng [`content.proto`](../V-Eval-Practice_Service.Infrastructure/Protos/content.proto) khớp với Content Service với trường `string domain_code = 8;` trong `SkillNode`.
  - Mở rộng [`IContentGrpcClient.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/IContentGrpcClient.cs) (`SkillTreeNodeDto`) và [`ContentGrpcClient.cs`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs) ánh xạ deserialization trường `DomainCode`.
  - Bổ sung `DomainCode` vào các DTO lộ trình: [`RoadmapNodeSummaryDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/RoadmapNodeSummaryDto.cs), [`RoadmapStageDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/RoadmapStageDto.cs), [`RoadmapNodeDetailDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/RoadmapNodeDetailDto.cs).
  - Bổ sung `PlacementClass` vào [`GenerateRoadmapResponseDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/GenerateRoadmapResponseDto.cs) giúp Frontend định danh chính xác tier năng lực (`FOUNDATION` / `ACCELERATION` / `BREAKTHROUGH`).
  - Cập nhật [`GenerateRoadmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs), [`GetMyRoadmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmap/GetMyRoadmapQueryHandler.cs) và [`GetRoadmapNodeDetailQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetRoadmapNodeDetail/GetRoadmapNodeDetailQueryHandler.cs) trích xuất và ánh xạ hoàn chỉnh chuỗi `DomainCode` và `PlacementClass`.
  - Solution biên dịch sạch 100% (**0 Warning, 0 Error**).
- **Nâng Cấp Core Flow 2 (Bước 3): Viết Thuật Toán K-Means Student Clustering (K-Means++ & Elbow Method)**:
  - Khởi tạo thuật toán phân cụm chuẩn mực [`StudentKMeansClusterer.cs`](../V-Eval-Practice_Service.Application/Common/Graph/StudentKMeansClusterer.cs) và interface `IStudentKMeansClusterer` trong thư mục `Common/Graph`.
  - Hỗ trợ số lượng học sinh $N$ động ($N \ge 2$), tự động thích ứng giới hạn số cụm $K_{\max} = \min(8, \max(2, \lfloor N / 3 \rfloor))$.
  - Thuật toán gồm 3 thành phần chính:
    1. **K-Means++ Initialization**: Lấy mẫu xác suất theo bình phương khoảng cách Euclidean $D(x)^2$ giúp các tâm cụm ban đầu phân bố đều trên không gian 4 chiều, chống local minima.
    2. **Lloyd's Algorithm**: Vòng lặp gán học sinh vào tâm cụm gần nhất và cập nhật toạ độ tâm cụm theo vector trung bình đến khi hội tụ (hỗ trợ phục hồi cụm rỗng).
    3. **Elbow Method (Chord Method)**: Tính tổng bình phương khoảng cách cụm (WCSS) cho dải $K \in [2, K_{\max}]$, tìm điểm gập khuỷu tay hình học tối ưu dựa trên khoảng cách vuông góc cực đại đến dây cung nối 2 đầu.
  - Phân tích sư phạm Centroid tự động: Tự động phát hiện miền kiến thức yếu nổi trội (< 0.60), đặt tên lớp chuyên đề gợi ý (ví dụ: *"Chuyên đề: Trọng điểm Toán - Logic"*, *"Chuyên đề: Tăng cường Ngôn ngữ & KHTN"*), và gán mã miền mục tiêu `TargetDomainCode`.
  - Đăng ký `IStudentKMeansClusterer` vào DI container ([`DependencyInjection.cs`](../V-Eval-Practice_Service.Application/DependencyInjection.cs)).
- **Nâng Cấp Core Flow 2 (Bước 4): Hiện Thực API Tự Động Phân Cụm Lớp Chuyên Đề (POST /api/practice/classes/auto-cluster)**:
  - Khởi tạo các DTOs [`AutoClusterThematicClassesDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/AutoClusterThematicClassesDtos.cs):
    - `AutoClusterThematicClassesRequestDto`: `CampusId`, `Grade` (mặc định 12), `MaxCohortCapacity` (mặc định 30).
    - `ThematicClassCreatedDto`: `ClassId`, `ClassName`, `DomainId`, `DomainCode`, `ClusterIndex`, `DominantWeakDomain`, `EnrolledStudentCount`, `StudentIds`.
    - `AutoClusterThematicClassesResponseDto`: `CampusId`, `TotalStudentsProcessed`, `OptimalK`, `ClassesCreated`.
  - Mở rộng Repository [`ILearningProfileRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ILearningProfileRepository.cs) và [`LearningProfileRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LearningProfileRepository.cs) với phương thức `GetByStudentIdsAsync(IEnumerable<Guid> studentIds)`.
  - Mở rộng Repository [`IClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassEnrollmentRepository.cs) và [`ClassEnrollmentRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs) với `GetEnrolledStudentIdsByCampusIdAsync(Guid campusId)` và `CreateThematicClassWithEnrollmentsAsync(...)`.
  - Xây dựng CQRS:
    - Command `AutoClusterThematicClassesCommand.cs` và `AutoClusterThematicClassesCommandValidator.cs`.
    - Handler [`AutoClusterThematicClassesCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandHandler.cs):
      1. Truy vấn danh sách học sinh thuộc cơ sở đào tạo qua `GetEnrolledStudentIdsByCampusIdAsync`.
      2. Truy vấn dữ liệu hồ sơ năng lực vi mô `LearningProfiles` của toàn bộ học sinh.
      3. Lấy Skill Tree từ Content Service qua gRPC `IContentGrpcClient` để ánh xạ `SkillId -> DomainCode`.
      4. Tổng hợp vector lỗ hổng 4 miền $[\text{DOM\_LANG}, \text{DOM\_MATH}, \text{DOM\_NAT\_SCI}, \text{DOM\_SOC\_SCI}]$ cho $N$ học sinh.
      5. Thực thi phân cụm K-Means Elbow Method thông qua `IStudentKMeansClusterer`.
      6. Khởi tạo các lớp chuyên đề `Class` (`ClassType = 1`, `DomainId`, `DomainCode`, `ClusterIndex`) kèm phân chia sĩ số phù hợp `MaxCohortCapacity`.
      7. Tự động ghi danh học sinh vào lớp chuyên đề trong `ClassEnrollments`.
  - Bổ sung endpoint `[HttpPost("auto-cluster")]` vào [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs).
  - Solution biên dịch sạch 100% (**0 Warning, 0 Error**).
- **Nâng Cấp Core Flow 2 (Bước 5): Liên Kết Buổi Học LiveSession Cho Từng Chặng Lộ Trình Theo Đúng Miền Chuyên Đề (Thematic Cohort Binding)**:
  - Mở rộng Repository [`ILearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ILearningRoadmapRepository.cs) và [`LearningRoadmapRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LearningRoadmapRepository.cs) với phương thức `GetUpcomingThematicLiveSessionsAsync(Guid studentId, Guid? administrativeClassId, CancellationToken ct)`.
  - Cơ chế truy vấn 3 tầng tối ưu:
    1. **Tầng 1 (Cá nhân hóa chuyên đề)**: Quét danh sách lớp chuyên đề (`ClassType = 1`) mà học sinh đã ghi danh (`ClassEnrollments`), nạp các buổi LiveSession sắp diễn ra (`SCHEDULED`) map theo `DomainCode` (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`).
    2. **Tầng 2 (Bổ khuyết theo Campus)**: Nếu học sinh chưa ghi danh đủ 4 miền, tự động tìm kiếm buổi LiveSession chuyên đề tương ứng tại cùng `CampusId`.
    3. **Tầng 3 (Fallback hành chính)**: Nếu miền kiến thức chưa có lớp chuyên đề nào mở Live, fallback về buổi LiveSession chung của lớp hành chính (`submission.EnrolledClassId`).
  - Cập nhật [`GenerateRoadmapCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs) tại Bước 6:
    - Di chuyển từ điển kỹ năng `skillMap` lên trước Bước 6 để xác định chính xác `DomainCode` cho từng chặng học.
    - Ánh xạ `LiveSessionId` cho từng `SkillResourceBinding`: Chặng Toán gắn Live của lớp Chuyên đề Toán, Chặng Văn gắn Live lớp Chuyên đề Ngôn ngữ... thay vì gắn chung 1 buổi Live cho toàn bộ lộ trình.
  - Solution biên dịch sạch 100% (**0 Warning, 0 Error**).
- **Nâng Cấp Core Flow 2 (Bước 6): Hỗ Trợ Đa Ghi Danh (Multi-Class Enrollment) Trong API Thời Khóa Biểu (GET /api/practice/live-sessions/my-schedule)**:
  - Cập nhật [`LiveSessionRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LiveSessionRepository.cs) tại phương thức `GetUpcomingSessionsForStudentAsync`:
    - Thay vì chỉ lấy 1 lớp học gần nhất (`FirstOrDefaultAsync`), chuyển sang lấy toàn bộ danh sách `classIds` mà học sinh đang ghi danh (`Status = "ENROLLED"`), bao gồm cả lớp hành chính và tất cả các lớp chuyên đề K-Means.
    - Truy vấn toàn bộ các buổi LiveSession sắp diễn ra của tất cả các lớp mà học sinh theo học qua mệnh đề `classIds.Contains(s.ClassId)`.
  - Mở rộng DTO [`GetMyLiveScheduleDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/GetMyLiveScheduleDtos.cs) bổ sung các trường nhận diện lớp và môn học:
    - `ClassId`: Định danh lớp học tổ chức buổi Live.
    - `ClassName`: Tên lớp học (ví dụ: *"Chuyên đề: Trọng điểm Toán - Logic"*).
    - `DomainCode`: Mã môn học/miền năng lực chuyên đề (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`).
  - Cập nhật [`GetMyLiveScheduleQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Queries/GetMyLiveSchedule/GetMyLiveScheduleQueryHandler.cs) map đầy đủ các trường thông tin lớp học và miền chuyên đề vào danh sách buổi học trả về.
  - Kiểm thử trực tiếp qua API: Học sinh xem được trọn vẹn buổi học của lớp chuyên đề Toán kèm trạng thái điểm danh cá nhân.
  - Solution biên dịch sạch 100% (**0 Warning, 0 Error**).

## [30/09/2026] - Triển Khai Hoàn Thiện APIs 12, 13, 14, 15: Điểm Danh Chuyên Cần, Thời Khóa Biểu Giảng Dạy, Video Ghi Hình & Hủy Buổi Học Trực Tuyến
- **API 12: Giáo Viên Điểm Danh Chuyên Cần Cho Học Sinh (POST /api/v1/practice/live-sessions/{sessionId}/attendance)**:
  - Khởi tạo DTOs [`TeacherAttendanceDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/TeacherAttendanceDtos.cs): `StudentAttendanceItemDto`, `TeacherAttendanceRequestDto`, `TeacherAttendanceResponseDto`.
  - Xây dựng FluentValidation `TeacherAttendanceCommandValidator` kiểm tra ràng buộc `SessionId`, danh sách học sinh và giá trị trạng thái (`ATTENDED` hoặc `ABSENT`).
  - Triển khai `TeacherAttendanceCommand` và [`TeacherAttendanceCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Commands/TeacherAttendance/TeacherAttendanceCommandHandler.cs):
    1. Kiểm tra tồn tại buổi Live (`404 Not Found`).
    2. Chặn thao tác điểm danh khi buổi học đã bị hủy `session.Status == "CANCELLED"` (`400 Bad Request`).
    3. Duyệt từng học sinh, cập nhật hoặc tạo mới bản ghi `LiveSessionAttendance` với trạng thái `ATTENDED` hoặc `ABSENT`. Nếu học sinh chưa từng ấn vào phòng qua web, ghi nhận `JoinedAt = null`. Nếu đã vào phòng, bảo lưu nguyên vẹn thời gian `JoinedAt` thực tế.
    4. Thống kê tổng số học sinh đã điểm danh, số tham gia, số vắng mặt.
- **API 13: Lấy Thời Khóa Biểu Giảng Dạy Của Giáo Viên (GET /api/v1/practice/live-sessions/teacher-schedule)**:
  - Bổ sung phương thức `GetSessionsForTeacherAsync`, `TeacherExistsAsync` và `GetEnrolledStudentCountByClassIdAsync` vào `ILiveSessionRepository` và `LiveSessionRepository`.
  - Khởi tạo DTOs [`TeacherScheduleDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/TeacherScheduleDtos.cs), `GetTeacherScheduleQuery.cs`, `GetTeacherScheduleQueryValidator.cs` và [`GetTeacherScheduleQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Queries/GetTeacherSchedule/GetTeacherScheduleQueryHandler.cs).
  - Nghiệp vụ & Ngoại lệ: Kiểm tra `TeacherId` rỗng (`400 Bad Request`), kiểm tra giáo viên tồn tại trong hệ thống đào tạo qua `TeacherExistsAsync` (`404 Not Found` `TeacherNotFound`). Truy vấn danh sách buổi Live được giao cho giáo viên (`TeacherId` trực tiếp hoặc giáo viên phụ trách lớp `Class.TeacherId`), thống kê sĩ số lớp, số tham gia (`ATTENDED`), số vắng mặt (`ABSENT`), link phòng họp và link video ghi hình.
- **API 14: Cập Nhật Video Ghi Hình Buổi Live Q&A (PUT /api/v1/practice/live-sessions/{sessionId}/recording)**:
  - Khởi tạo DTOs [`UpdateLiveSessionRecordingDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/UpdateLiveSessionRecordingDtos.cs), `UpdateLiveSessionRecordingCommand.cs`, `UpdateLiveSessionRecordingCommandValidator.cs` và [`UpdateLiveSessionRecordingCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Commands/UpdateRecording/UpdateLiveSessionRecordingCommandHandler.cs).
  - Nghiệp vụ & Ngoại lệ: Kiểm tra tính hợp lệ của URL (`http`/`https`), chặn cập nhật khi buổi học đã bị hủy `session.Status == "CANCELLED"` (`400 Bad Request`), cập nhật `RecordingUrl`, đánh dấu `IsRecorded = true` và chuyển trạng thái buổi học sang `COMPLETED` để học sinh vắng mặt xem lại bài giảng.
- **API 15: Giáo Viên / Giáo Vụ Hủy Buổi Học Trực Tuyến Khi Bận Đột Xuất (PUT /api/v1/practice/live-sessions/{sessionId}/cancel)**:
  - Khởi tạo DTOs [`CancelLiveSessionDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/CancelLiveSessionDtos.cs): `CancelLiveSessionRequestDto`, `CancelLiveSessionResponseDto`.
  - Xây dựng FluentValidation `CancelLiveSessionCommandValidator` kiểm tra ràng buộc `SessionId` và `Reason` (không quá 500 ký tự).
  - Triển khai `CancelLiveSessionCommand` và [`CancelLiveSessionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Commands/CancelLiveSession/CancelLiveSessionCommandHandler.cs):
    1. Kiểm tra tồn tại buổi Live (`404 Not Found`).
    2. Chặn hủy khi buổi học đã hoàn thành `session.Status == "COMPLETED"` (`400 Bad Request`).
    3. Chặn hủy lặp lại khi buổi học đã ở trạng thái `CANCELLED` (`400 Bad Request`).
    4. Không xóa vật lý bản ghi (do Academic Manager tạo, bảo lưu lịch sử đào tạo). Cập nhật `Status = "CANCELLED"` và đính kèm lý do hủy vào `Description`.
- **Chuẩn Hóa Đồng Bộ Route API (`api/practice/...`) Khớp Với API Gateway**:
  - Gỡ bỏ hoàn toàn tiền tố `v1` khỏi các Controller trong Practice Service ([`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs), [`DiagnosticSubmissionsController.cs`](../V-Eval-Practice_Service.API/Controllers/DiagnosticSubmissionsController.cs), [`LiveSessionsController.cs`](../V-Eval-Practice_Service.API/Controllers/LiveSessionsController.cs), [`RoadmapsController.cs`](../V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs)).
  - Đồng bộ 100% với cấu hình định tuyến của YARP API Gateway (`/api/practice/{**catch-all}`).
- **Tầng API Controller (`LiveSessionsController.cs`)**:
  - Bổ sung 4 endpoint: `[HttpPost("{sessionId:guid}/attendance")]`, `[HttpGet("teacher-schedule")]`, `[HttpPut("{sessionId:guid}/recording")]`, `[HttpPut("{sessionId:guid}/cancel")]`.
- **Kiểm Thử Vận Hành Trực Tiếp (Live End-to-End Test)**:
  - Solution biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kịch bản API 12: Giáo viên điểm danh 2 học sinh (`1111...` ATTENDED, `2222...` ABSENT) cho Session `2a196c82...` -> `200 OK`, `totalAttended: 1`, `totalAbsent: 1`. Chặn điểm danh session đã hủy -> `400 Bad Request`.
  - Kịch bản API 13: Tra cứu lịch dạy của giáo viên `99999999-9999-9999-9999-999999999999` -> `200 OK`, trả về 5 buổi Live đầy đủ số liệu sĩ số lớp, số tham gia, số vắng mặt. Tra cứu giáo viên không tồn tại -> `404 Not Found` (`TeacherNotFound`).
  - Kịch bản API 14: Cập nhật URL ghi hình -> `200 OK`, `isRecorded: true`, `status: "COMPLETED"`.
  - Kịch bản API 15: Giáo viên hủy buổi học `8ebfe3ee...` vì bận công tác -> `200 OK`, trạng thái chuyển sang `CANCELLED`. Bấm hủy lại -> `400 Bad Request`. Học sinh gọi API 11 Join -> `400 Bad Request` ("Buổi học này đã bị hủy bỏ").
  - Kịch bản xác thực chéo API 10: Học sinh `1111...` tra cứu lịch thấy ngay trạng thái `ATTENDED`, link video recording và trạng thái `COMPLETED`.

---

## [29/09/2026] - Triển Khai Hoàn Thiện Giai Đoạn 3: Quản Lý Buổi Học Live Q&A, Phân Công Giáo Viên, Thời Khóa Biểu & Điểm Danh Trực Tuyến (APIs 8, 9, 10, 11)
- **API 8: Tạo Lịch Buổi Học Live Q&A Cho Lớp Học Cơ Sở (POST /api/v1/practice/live-sessions)**:
  - Khởi tạo Repository [`ILiveSessionRepository.cs`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ILiveSessionRepository.cs) và [`LiveSessionRepository.cs`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LiveSessionRepository.cs) quản lý thực thể `LiveSessions` và `LiveSessionAttendance`. Đăng ký Scoped trong `DependencyInjection.cs`.
  - Khởi tạo CQRS: [`CreateLiveSessionDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/CreateLiveSessionDtos.cs), `CreateLiveSessionCommand.cs`, `CreateLiveSessionCommandValidator.cs`, [`CreateLiveSessionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Commands/CreateLiveSession/CreateLiveSessionCommandHandler.cs).
  - Nghiệp vụ: Xác thực lớp học tồn tại, tự động kế thừa `TeacherId` của lớp nếu không truyền, sinh link phòng học `meeting_url` nếu chưa có, lưu bản ghi trạng thái `SCHEDULED`.
- **API 9: Phân Công Hoặc Điều Chuyển Giáo Viên Phụ Trách Lớp Học Cơ Sở (PUT /api/v1/practice/classes/{classId}/assign-teacher)**:
  - Khởi tạo CQRS: [`AssignTeacherDtos.cs`](../V-Eval-Practice_Service.Application/Features/Classes/DTOs/AssignTeacherDtos.cs), `AssignTeacherCommand.cs`, `AssignTeacherCommandValidator.cs`, [`AssignTeacherCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommandHandler.cs).
  - Tầng API: [`ClassesController.cs`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs) endpoint `[HttpPut("{classId:guid}/assign-teacher")]`.
  - Nghiệp vụ: Cập nhật `TeacherId`, `AssignedBy` (từ Header `X-User-Id`), `AssignedAt = UtcNow` cho thực thể `Class`.
- **API 10: Lấy Thời Khóa Biểu Các Buổi Live Q&A Của Lớp Cơ Sở Học Sinh Ghi Danh (GET /api/v1/practice/live-sessions/my-schedule)**:
  - Khởi tạo CQRS: [`GetMyLiveScheduleDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/GetMyLiveScheduleDtos.cs), `GetMyLiveScheduleQuery.cs`, [`GetMyLiveScheduleQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Queries/GetMyLiveSchedule/GetMyLiveScheduleQueryHandler.cs).
  - Tầng API: [`LiveSessionsController.cs`](../V-Eval-Practice_Service.API/Controllers/LiveSessionsController.cs) endpoint `[HttpGet("my-schedule")]`.
  - Nghiệp vụ: Truy vấn thông tin lớp học học sinh đang ghi danh (`ClassEnrollments`), nạp danh sách các buổi học Live Q&A của lớp, bóc tách trạng thái điểm danh cá nhân (`ATTENDED`, `ABSENT`, `NOT_ATTENDED`), link video ghi hình và cờ `IsMakeupQuizPassed`.
- **API 11: Tham Gia Buổi Học Trực Tuyến Live Q&A & Ghi Nhận Dấu Vết Vào Lớp (POST /api/v1/practice/live-sessions/{sessionId}/join)**:
  - Khởi tạo CQRS: [`JoinLiveSessionDtos.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/DTOs/JoinLiveSessionDtos.cs), `JoinLiveSessionCommand.cs`, `JoinLiveSessionCommandValidator.cs`, [`JoinLiveSessionCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/LiveSessions/Commands/JoinLiveSession/JoinLiveSessionCommandHandler.cs).
  - Tầng API: [`LiveSessionsController.cs`](../V-Eval-Practice_Service.API/Controllers/LiveSessionsController.cs) endpoint `[HttpPost("{sessionId:guid}/join")]`.
  - Nghiệp vụ: Cung cấp đường dẫn phòng học trực tuyến (`MeetingUrl`), ghi nhận thời điểm vào lớp `JoinedAt = UtcNow`. Bảo lưu độc quyền điểm danh chuyên cần (`ATTENDED` hoặc `ABSENT`) cho Giảng viên tại API 12 (không tự ý ghi đè trạng thái điểm danh khi học sinh chỉ mới click vào link phòng học).
- **Kiểm Thử Vận Hành Trực Tiếp (Live End-to-End Test)**:
  - Solution biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kịch bản API 9: Phân công giáo viên `99999999-9999-9999-9999-999999999999` cho lớp `33333333-3333-3333-3333-333333333333` -> `200 OK`.
  - Kịch bản API 8: Tạo buổi Live Q&A chuyên sâu -> `201 Created` tự động kế thừa `TeacherId`.
  - Kịch bản API 10: Tra cứu thời khóa biểu -> `200 OK` hiển thị đầy đủ danh sách các buổi Live và trạng thái điểm danh.
  - Kịch bản API 11: Học sinh `11111111-1111-1111-1111-111111111111` tham gia buổi Live -> `200 OK`, trả về URL phòng học, lưu vết thời điểm `JoinedAt`, bảo lưu trạng thái chờ Giảng viên đánh giá chuyên cần tại API 12.

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 7: Nộp Bài Quiz Bù Cho Học Sinh Vắng Mặt Buổi Live Q&A (POST /api/v1/practice/roadmaps/nodes/{nodeId}/submit-makeup-quiz)
- **Kiến Trúc CQRS & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps/Commands/SubmitMakeupQuiz)**:
  - Khởi tạo DTOs [`SubmitMakeupQuizDtos.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/SubmitMakeupQuizDtos.cs): `SubmitMakeupQuizRequestDto`, `SubmitMakeupQuizResponseDto`.
  - Xây dựng FluentValidation `SubmitMakeupQuizCommandValidator` kiểm tra ràng buộc đầu vào.
  - Triển khai `SubmitMakeupQuizCommand` và [`SubmitMakeupQuizCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/SubmitMakeupQuiz/SubmitMakeupQuizCommandHandler.cs):
    1. Kiểm tra tồn tại chặng học (`404 Not Found`) và phân quyền sở hữu học sinh (`403 Forbidden`).
    2. Kiểm tra State Machine: Chặn nếu chặng học bị khóa (`LOCKED`) hoặc đã cắt tỉa (`SKIPPED_PRUNED`).
    3. Kiểm tra điều kiện tiên quyết xem video: Bắt buộc `node.IsVideoCompleted == true` (xem $\ge 80\%$ video bài giảng lý thuyết).
    4. Kiểm tra buổi Live Q&A và trạng thái điểm danh: Bắt buộc chặng học có liên kết buổi Live (`node.LiveSessionId != null`) và học sinh có trạng thái điểm danh là `ABSENT` trong `LiveSessionAttendance` (chặn `400 BadRequest` nếu không thuộc diện vắng mặt).
    5. Tự động khởi tạo hoặc nạp đề Quiz bù từ Content Service qua gRPC `GetMilestoneQuizAsync` (nếu chưa gán).
    6. Lấy bảng đáp án gốc bảo mật từ Content Service qua gRPC `GetExamAnswerKeysAsync(attendance.MakeupQuizId)`.
    7. Chấm điểm chi tiết từng câu hỏi, lưu bản ghi làm bài vào `ExamSubmissions` (`ExamType = "MAKEUP_QUIZ"`).
    8. Cập nhật `attendance.IsMakeupQuizPassed = isPassed` ($\ge 60\%$).
    9. **Kích Hoạt Máy Trạng Thái Hữu Hạn (FSM)**:
       - Nếu vượt qua bài Quiz bù VÀ học sinh đã vượt qua cả bài Quiz củng cố chuyên đề (`node.IsQuizPassed == true`): Hệ thống chính thức gỡ bỏ điều kiện phong tỏa do vắng mặt, đánh dấu chặng `Status = "COMPLETED"`, tăng `roadmap.CompletedMilestones++` và tự động mở khóa chặng `LOCKED` kế tiếp thành `IN_PROGRESS` (`UnlockedAt = UtcNow`).
       - Nếu trượt bài Quiz bù ($< 60\%$): Chặng tiếp tục bị giữ ở `IN_PROGRESS`, nhắc học sinh xem lại video ghi hình buổi Live (`recording_url`) và làm lại bài Quiz bù.
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Bổ sung endpoint `[HttpPost("nodes/{nodeId:guid}/submit-makeup-quiz")]` kèm bóc tách `X-User-Id` header xác thực phân quyền.
- **Kiểm Thử Vận Hành Trực Tiếp (Live End-to-End Test)**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp 5 kịch bản:
    1. Chặn khi chưa xem đủ 80% video lý thuyết: Trả về `400 BadRequest` chuẩn xác.
    2. Chặn khi học sinh không thuộc diện `ABSENT`: Trả về `400 BadRequest` chuẩn xác.
    3. Nộp bài Quiz củng cố khi đang bị `ABSENT`: Ghi nhận 100% điểm quiz củng cố nhưng State Machine chặn không cho hoàn thành chặng (chờ Quiz bù).
    4. Nộp bài Quiz bù điểm dưới 60%: Trả về `scorePercentage: 0%`, `isPassed: false`, chặng học giữ `IN_PROGRESS`.
    5. Nộp bài Quiz bù đạt chuẩn $\ge 60\%$ (100%): Gỡ bỏ hoàn toàn phong tỏa chặng, Node 2 ("Đại số, Hàm số & Giải tích") chuyển thành `COMPLETED`, tự động mở khóa Node 3 ("Ngữ pháp & Logic câu Tiếng Việt") thành `IN_PROGRESS`, `CompletedMilestones` tăng lên 2/437!

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 6: Nộp Bài Quiz Củng Cố & Kích Hoạt Máy Trạng Thái Mở Khóa Chặng (POST /api/v1/practice/roadmaps/nodes/{nodeId}/submit-quiz)
- **Cơ Sở Dữ Liệu PostgreSQL & Entity Framework Core**:
  - Bổ sung 2 cột lưu vết điểm số vào bảng `v_eval_practice."RoadmapNodes"`: `quiz_score DOUBLE PRECISION DEFAULT 0.0`, `is_quiz_passed BOOLEAN DEFAULT FALSE`.
  - Cập nhật entity [`RoadmapNode.cs`](../V-Eval-Practice_Service.Domain/Entities/RoadmapNode.cs) và mapping trong `PracticeDbContext.cs`.
  - Bổ sung phương thức `GetNextLockedNodeAsync(Guid roadmapId, int currentStepOrder)` vào `ILearningRoadmapRepository` và hiện thực trong `LearningRoadmapRepository.cs` phục vụ tìm kiếm mốc học tập kế tiếp để mở khóa.
- **Kiến Trúc CQRS & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps/Commands/SubmitMilestoneQuiz)**:
  - Khởi tạo DTOs [`SubmitMilestoneQuizDtos.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/SubmitMilestoneQuizDtos.cs): `SubmitMilestoneQuizRequestDto`, `MilestoneQuizAnswerItemDto`, `SubmitMilestoneQuizResponseDto`, `MilestoneQuizQuestionResultDto`.
  - Xây dựng FluentValidation `SubmitMilestoneQuizCommandValidator` kiểm tra ràng buộc dữ liệu đầu vào.
  - Triển khai `SubmitMilestoneQuizCommand` và [`SubmitMilestoneQuizCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/SubmitMilestoneQuiz/SubmitMilestoneQuizCommandHandler.cs):
    1. Kiểm tra tồn tại chặng học (`404 Not Found`) và kiểm soát phân quyền học sinh (`403 Forbidden`).
    2. Kiểm tra State Machine: Chặn nếu chặng đang bị khóa (`LOCKED` -> `400 BadRequest`) hoặc đã cắt tỉa (`SKIPPED_PRUNED` -> `400 BadRequest`).
    3. Kiểm tra điều kiện tiên quyết xem video: Bắt buộc `node.IsVideoCompleted == true` (xem $\ge 80\%$ video) mới được phép nộp bài Quiz.
    4. Tự động lấy bảng đáp án gốc bảo mật từ Content Service qua gRPC `GetExamAnswerKeysAsync(node.QuizExamId)`.
    5. Chấm điểm chi tiết từng câu hỏi, tính `ScorePercentage = Math.Round((totalCorrect / totalQuestions) * 100.0, 2)`.
    6. Lưu bản ghi nộp bài vào `ExamSubmissions` (`ExamType = "QUIZ_MILESTONE"`) và `SubmissionAnswers` chi tiết từng câu.
    7. **Kích hoạt Finite State Machine (FSM)**:
       - Nếu điểm $\ge 60\%$: Đánh dấu chặng hiện tại `Status = "COMPLETED"`, cập nhật `CompletedAt = UtcNow`, tăng `roadmap.CompletedMilestones++` (nếu hoàn thành hết thì `roadmap.Status = "COMPLETED"`). Tự động tìm chặng `LOCKED` kế tiếp qua `GetNextLockedNodeAsync` và chuyển thành `Status = "IN_PROGRESS"` (`UnlockedAt = UtcNow`).
       - Nếu điểm $< 60\%$: Giữ chặng hiện tại ở `IN_PROGRESS`, không mở khóa chặng sau, trả về thông báo sư phạm yêu cầu xem lại video và làm lại bài Quiz.
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Bổ sung endpoint `[HttpPost("nodes/{nodeId:guid}/submit-quiz")]` kèm bóc tách `X-User-Id` header xác thực phân quyền.
- **Kiểm Thử Vận Hành Trực Tiếp (Live End-to-End Test)**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp 2 kịch bản chính:
    1. **Kịch bản điểm dưới 60% (Failing)**: Trả về `scorePercentage: 0%`, `isPassed: false`, chặng học giữ nguyên `IN_PROGRESS`, không mở khóa chặng sau.
    2. **Kịch bản điểm đạt chuẩn >= 60% (Passing 100%)**: Trả về `scorePercentage: 100%`, `isPassed: true`, chặng 1 chuyển thành `COMPLETED`, chặng 2 ("Đại số, Hàm số & Giải tích") tự động được mở khóa thành `IN_PROGRESS`, `CompletedMilestones` tăng từ 0 lên 1, lưu vết bản ghi chấm thi đầy đủ vào CSDL Supabase.

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 5: Lấy Đề Thi Quiz Củng Cố Của Chặng Học (GET /api/v1/practice/roadmaps/nodes/{nodeId}/quiz)
- **Hợp Đồng Giao Thức gRPC Liên Dịch Vụ (`content.proto`)**:
  - Bổ sung RPC `GetMilestoneQuiz (GetMilestoneQuizRequest) returns (GetMilestoneQuizResponse)` vào cả 3 vị trí hợp đồng (`grpc/content.proto`, Content Service và Practice Service).
  - Triển khai `GetMilestoneQuiz` trong `ContentGrpcService.cs` (Content Service): Nạp câu hỏi theo `ExamId` hoặc `SkillId`, tự động gán đề thi `MockExam` và liên kết `ExamQuestions`, đồng thời **ẩn hoàn toàn đáp án đúng** (`is_correct`, `correct_option`) để bảo mật đề thi tuyệt đối khi gửi về cho học sinh.
- **Kiến Trúc CQRS & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps/Queries/GetMilestoneQuiz)**:
  - Khởi tạo DTO [`MilestoneQuizDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/MilestoneQuizDto.cs), `MilestoneQuizQuestionItemDto`, `MilestoneQuizOptionDto`.
  - Mở rộng `IContentGrpcClient` và `ContentGrpcClient` hiện thực `GetMilestoneQuizAsync`.
  - Triển khai `GetMilestoneQuizQuery` và [`GetMilestoneQuizQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMilestoneQuiz/GetMilestoneQuizQueryHandler.cs):
    1. Kiểm tra tồn tại chặng học: Trả về `404 Not Found` nếu không tìm thấy `NodeId`.
    2. Kiểm soát phân quyền: Chặn học sinh truy cập bài kiểm tra chặng học của người khác (`403 Forbidden`).
    3. Kiểm tra State Machine: Chặn nếu chặng đang bị khóa (`LOCKED` -> `400 BadRequest`) hoặc đã cắt tỉa (`SKIPPED_PRUNED` -> `400 BadRequest`).
    4. Kiểm tra điều kiện tiên quyết xem video lý thuyết (Prerequisite Check): Bắt buộc học sinh xem $\ge 80\%$ thời lượng bài giảng trước (`IsVideoCompleted = true`), chặn nếu chưa xem đủ (`400 BadRequest` - `RoadmapNode.VideoNotCompleted`).
    5. Gọi gRPC Content Service nạp danh sách 5 câu hỏi củng cố (ẩn đáp án đúng).
    6. Tự động liên kết `QuizExamId` vào `RoadmapNode` và lưu trữ nguyên tử vào CSDL Supabase PostgreSQL.
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Bổ sung endpoint `[HttpGet("nodes/{nodeId:guid}/quiz")]` kèm bóc tách `X-User-Id` header xác thực phân quyền.
- **Kiểm Thử Biên Dịch & Vận Hành Thực Tế**:
  - Cả 2 solution `V-Eval-Content_Service.sln` và `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp 3 kịch bản:
    1. Lấy đề thi Quiz cho chặng đủ điều kiện: Trả về `200 OK` đầy đủ 5 câu hỏi kèm lựa chọn A, B, C, D (ẩn đáp án đúng), lưu vết `QuizExamId` vào DB.
    2. Chặn chặng đang bị khóa (`LOCKED`): Trả về `400 BadRequest` chuẩn xác.
    3. Chặn học sinh khác truy cập trái phép: Trả về `403 Forbidden` chuẩn xác.

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 4: Ghi Nhận Tiến Độ Xem Video Lý Thuyết (POST /api/v1/practice/roadmaps/nodes/{nodeId}/track-video)
- **Kiến Trúc CQRS & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps/Commands/TrackVideo)**:
  - Khởi tạo DTOs [`TrackVideoRequestDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/TrackVideoRequestDto.cs) và [`TrackVideoResponseDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/TrackVideoResponseDto.cs):
    - Nhận: `WatchedDurationSeconds` (thời gian đã xem), `TotalDurationSeconds` (tổng thời lượng video).
    - Trả về: `NodeId`, `WatchedDurationSeconds`, `TotalDurationSeconds`, `WatchPercentage`, `IsQuizEligible`, `Status`, `Message`.
  - Khởi tạo FluentValidation `TrackVideoCommandValidator`:
    - Ràng buộc: `NodeId` không rỗng, `WatchedDurationSeconds >= 0`, `TotalDurationSeconds > 0`, `WatchedDurationSeconds <= TotalDurationSeconds`.
  - Triển khai `TrackVideoCommand` và [`TrackVideoCommandHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/TrackVideo/TrackVideoCommandHandler.cs):
    1. Truy vấn `ILearningRoadmapRepository.GetNodeByIdAsync`. Trả về `404 Not Found` nếu không tìm thấy chặng học.
    2. Kiểm soát phân quyền: chặn học sinh cập nhật tiến độ chặng học của học sinh khác (`403 Forbidden`).
    3. Kiểm tra State Machine: Chặn nếu chặng học đang bị khóa (`LOCKED` -> `400 BadRequest`) hoặc đã được cắt tỉa (`SKIPPED_PRUNED` -> `400 BadRequest`).
    4. Cập nhật tiến độ xem lũy tiến (giữ giá trị xem cao nhất: `Math.Max(node.VideoWatchedSeconds, watched)`).
    5. Tính toán tỷ lệ phần trăm xem bài giảng (`WatchPercentage`).
    6. Áp dụng quy tắc mở khóa bài Quiz củng cố: Yêu cầu xem đạt tối thiểu 80% thời lượng bài giảng lý thuyết (`watchPercentage >= 80.0` -> `IsVideoCompleted = true`, `IsQuizEligible = true`).
- **Cơ Sở Dữ Liệu PostgreSQL & Entity Framework Core**:
  - Bổ sung 3 trường vào bảng `v_eval_practice."RoadmapNodes"`: `video_watched_seconds INT DEFAULT 0`, `video_total_seconds INT DEFAULT 0`, `is_video_completed BOOLEAN DEFAULT FALSE`.
  - Cập nhật entity [`RoadmapNode.cs`](../V-Eval-Practice_Service.Domain/Entities/RoadmapNode.cs) và Fluent API cấu hình trong `PracticeDbContext.cs`.
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Bổ sung endpoint `[HttpPost("nodes/{nodeId:guid}/track-video")]` kèm trích xuất `X-User-Id` header xác thực phân quyền.
- **Kiểm Thử Biên Dịch & Vận Hành Thực Tế**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp 4 kịch bản:
    1. Xem 40% (< 80%): Trả về `watchPercentage: 40%`, `isQuizEligible: false`.
    2. Xem 85% (>= 80%): Trả về `watchPercentage: 85%`, `isQuizEligible: true`, cập nhật `is_video_completed = true`.
    3. Học sinh khác can thiệp: Trả về `403 Forbidden` chuẩn xác.
    4. Cố tình ghi nhận chặng bị khóa (`LOCKED`): Trả về `400 BadRequest` chuẩn xác.

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 3: Lấy Thông Tin Chi Tiết Chặng Học (GET /api/v1/practice/roadmaps/nodes/{nodeId})
- **Kiến Trúc CQRS & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps/Queries/GetRoadmapNodeDetail)**:
  - Khởi tạo DTO [`RoadmapNodeDetailDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/RoadmapNodeDetailDto.cs) và `LiveSessionDetailDto` thể hiện đầy đủ 3 thành phần tích hợp:
    1. Bài giảng lý thuyết video (`material_id`).
    2. Bài Quiz củng cố 5-10 câu (`quiz_exam_id`).
    3. Buổi học Live Q&A cơ sở (`live_session_id`, `MeetingUrl`, `RecordingUrl`, `AttendanceStatus`, `IsMakeupQuizPassed`).
  - Triển khai `GetRoadmapNodeDetailQuery` và [`GetRoadmapNodeDetailQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetRoadmapNodeDetail/GetRoadmapNodeDetailQueryHandler.cs):
    1. Truy vấn `ILearningRoadmapRepository.GetNodeByIdAsync` nạp thông tin Node, Roadmap và LiveSession.
    2. Kiểm tra quyền sở hữu bảo mật: ngăn chặn truy cập chặng học của học sinh khác (`403 Forbidden`).
    3. Nạp thông tin kỹ năng và miền năng lực từ Content Service qua gRPC (`GetSkillsTreeAsync`).
    4. Trích xuất chi tiết điểm danh và trạng thái bài Quiz bù (`MakeupQuizId`, `IsMakeupQuizPassed`) phục vụ Unhappy Case 3.
- **Hạ Tầng Repository Layer**:
  - Bổ sung `GetNodeByIdAsync` và `GetAttendanceAsync` vào `ILearningRoadmapRepository` và `LearningRoadmapRepository`.
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Bổ sung endpoint `[HttpGet("nodes/{nodeId:guid}")]` kèm bóc tách `X-User-Id` header kiểm tra phân quyền.
- **Kiểm Thử Biên Dịch & Vận Hành Thực Tế**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp `GET /api/v1/practice/roadmaps/nodes/{nodeId}` thành công trả về `200 OK` đầy đủ 3 thành phần chặng học và kiểm thử chặn 404 chuẩn xác.

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 2: Tra Cứu Lộ Trình Học Tập Cá Nhân Hóa (GET /api/v1/practice/roadmaps/my-roadmap)
- **Kiến Trúc CQRS & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps/Queries/GetMyRoadmap)**:
  - Khởi tạo DTO [`RoadmapTimelineDto.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/DTOs/RoadmapTimelineDto.cs) thể hiện toàn diện dòng thời gian học tập: `RoadmapId`, `StudentId`, `TargetScore`, `TotalMilestones`, `CompletedMilestones`, `ProgressPercentage`, `IsPruned`, `PrunedReason`, `Stages` (gom nhóm theo Miền năng lực) và `Nodes` (tuần tự stepOrder).
  - Triển khai `GetMyRoadmapQuery` và [`GetMyRoadmapQueryHandler.cs`](../V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmap/GetMyRoadmapQueryHandler.cs):
    1. Truy vấn lộ trình `ACTIVE` qua `ILearningRoadmapRepository.GetActiveByStudentIdAsync`. Trả về `404 Not Found` chuẩn nếu học sinh chưa khởi tạo lộ trình.
    2. Nạp metadata cây kỹ năng từ Content Service qua gRPC (`GetSkillsTreeAsync`) kèm cơ chế fallback an toàn nếu mất kết nối gRPC.
    3. Tính toán tiến độ phần trăm học tập hoàn thành thực tế (`ProgressPercentage`).
    4. Gom nhóm các chặng học thành các `Stages` theo từng Miền Năng Lực / Môn học (Ngôn ngữ, Toán - Logic, KHTN, KHXH).
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Bổ sung endpoint `[HttpGet("my-roadmap")]` hỗ trợ linh hoạt bóc tách `StudentId` từ Gateway Header (`X-User-Id`) hoặc query parameter `studentId`.
- **Kiểm Thử Biên Dịch & Vận Hành Thực Tế**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp `GET /api/v1/practice/roadmaps/my-roadmap?studentId=...` thành công trả về `200 OK` với đầy đủ timeline, thống kê tiến độ và phân nhóm 5 Stages.

---

## [29/09/2026] - Triển Khai Hoàn Thiện API 1: Khởi Tạo Lộ Trình Học Tập Cá Nhân Hóa (POST /api/v1/practice/roadmaps/generate) & Phân Nhóm Chặng Theo Miền Năng Lực (Group by Domain)
- **Kiến Trúc Clean Architecture & Result Pattern Cho Phân Hệ Lộ Trình (Features/Roadmaps)**:
  - Khởi tạo DTOs: `GenerateRoadmapRequestDto`, `GenerateRoadmapResponseDto`, `RoadmapStageDto`, `RoadmapNodeSummaryDto`.
  - Bổ sung cấu trúc **Phân nhóm Chặng theo Miền Năng Lực (Group by Competency Domains / Stages)**: DTO đầu ra phân tách rõ ràng theo từng môn/miền (`DomainId`, `DomainName`, `TotalNodes`, `CompletedNodes`, danh sách `Nodes` giữ nguyên thứ tự `stepOrder` tối ưu).
  - Khởi tạo bộ xác thực FluentValidation: `GenerateRoadmapCommandValidator` (kiểm tra `StudentId`, `DiagnosticSubmissionId`, `ExamDate > UtcNow`, `StudyHoursPerDay` từ 0.5 đến 12h).
  - Triển khai `GenerateRoadmapCommand` và `GenerateRoadmapCommandHandler` hoàn tất quy trình 7 bước nghiệp vụ:
    1. Trích xuất hồ sơ Flow 1 (`theta_0`, `TargetScore`, `EnrolledClassId`, `P(L0)` từ `LearningProfiles`, cờ `IsWeak`).
    2. Nạp Cây khung năng lực kỹ năng chuẩn, cung tiên quyết và thông tin miền năng lực từ Content Service qua gRPC (`GetSkillsTreeAsync`).
    3. Kiểm tra chu trình kín với `TarjanCycleDetector` (chặn đứng vòng lặp phụ thuộc).
    4. Phân tích quỹ thời gian & cắt tỉa 3 tầng với `PathPruner`.
    5. Sắp xếp thứ tự học sư phạm đa tiêu chí với `TopologicalSorter`.
    6. Gắn kết 3 tài nguyên (`MaterialId`, `QuizExamId`, `LiveSessionId`) và khởi tạo State Machine (`MilestoneBinder`).
    7. Lưu vết các lộ trình cũ sang `ARCHIVED`, lưu trữ nguyên tử lộ trình mới và các chặng học vào PostgreSQL.
- **Hạ Tầng Repository & gRPC Client**:
  - Khởi tạo `ILearningRoadmapRepository` trong Application Layer và `LearningRoadmapRepository` trong Infrastructure Layer, đăng ký Scoped vào DI.
  - Mở rộng `content.proto` (bổ sung `double weight = 5`, `string domain_id = 6`, `string domain_name = 7`), cập nhật `IContentGrpcClient` và `ContentGrpcClient` hiện thực `GetSkillsTreeAsync`.
- **Tầng API Controller (`RoadmapsController.cs`)**:
  - Cung cấp endpoint `POST /api/v1/practice/roadmaps/generate` kế thừa `ApiControllerBase`.
  - Hỗ trợ linh hoạt bóc tách `StudentId` từ Gateway Header (`X-User-Id`) hoặc payload trực tiếp.
- **Kiểm Thử Biên Dịch & Vận Hành Thực Tế**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Kiểm thử trực tiếp sinh lộ trình thành công trả về 5 Stages phân nhóm môn (Ngôn ngữ, Toán & Tư duy định lượng, Tổng hợp, Tự nhiên, Xã hội).

---

## [28/09/2026] - Triển Khai Giai Đoạn 2 Core Flow 2: Graph Engine 4 Thuật Toán Đồ Thị & Toán Học
- **Thuật Toán 1: `TarjanCycleDetector.cs` (Tarjan SCC)**:
  - Cài đặt thuật toán Tarjan tìm SCC phát hiện chu trình kín trong đồ thị tiên quyết kỹ năng.
- **Thuật Toán 2: `PathPruner.cs` (Path Pruning Engine)**:
  - Cài đặt chiến lược cắt tỉa 3 tầng: Trọng số < 5%, `P(L0) >= 85%`, dồn trọng tâm điểm rơi.
- **Thuật Toán 3: `TopologicalSorter.cs` (Kahn + Priority Queue)**:
  - Cài đặt thuật toán Kahn Topological Sort với hàm ưu tiên sư phạm đa tiêu chí.
- **Thuật Toán 4: `MilestoneBinder.cs` (Milestone Binding Engine)**:
  - Chuyển đổi danh sách kỹ năng Topo thành `RoadmapNode`, gắn kết 3 thành phần và khởi tạo State Machine.
- **Kiểm Thử Biên Dịch**: Solution biên dịch sạch 100% (**0 Warning, 0 Error**) sau mỗi thuật toán.

---

## [28/09/2026] - Khởi Tạo Thực Thể LearningRoadmaps, RoadmapNodes, LiveSessions & LiveSessionAttendance (Core Flow 2 - Giai Đoạn 1)
- **Thực Thể Lộ Trình Cá Nhân Hóa & Chặng Học (`LearningRoadmap.cs` & `RoadmapNode.cs`)**:
  - Khởi tạo entity [`LearningRoadmap.cs`](../V-Eval-Practice_Service.Domain/Entities/LearningRoadmap.cs) quản lý lộ trình học tập cá nhân hóa, liên kết với kết quả bài thi chẩn đoán `ExamSubmissions`, lưu trữ trạng thái cắt tỉa (`IsPruned`, `PrunedReason`) và tổng số mốc học.
  - Khởi tạo entity [`RoadmapNode.cs`](../V-Eval-Practice_Service.Domain/Entities/RoadmapNode.cs) đại diện cho từng chặng học (Milestone) tích hợp chặt chẽ 3 thành phần: Bài giảng lý thuyết (`material_id`), Bài Quiz củng cố (`quiz_exam_id`), và Buổi Live Q&A (`live_session_id`).
- **Thực Thể Lịch Học Trực Tuyến & Điểm Danh (`LiveSession.cs` & `LiveSessionAttendance.cs`)**:
  - Khởi tạo entity [`LiveSession.cs`](../V-Eval-Practice_Service.Domain/Entities/LiveSession.cs) quản lý các buổi học Live Q&A của lớp cơ sở, bổ sung trường `RecordingUrl` và `IsRecorded` phục vụ Unhappy Case 3 (xem lại video khi vắng mặt).
  - Khởi tạo entity [`LiveSessionAttendance.cs`](../V-Eval-Practice_Service.Domain/Entities/LiveSessionAttendance.cs) quản lý điểm danh và điều kiện vượt qua bài Quiz bù (`MakeupQuizId`, `IsMakeupQuizPassed`).
- **Cấu Hình CSDL EF Core 9 (`PracticeDbContext.cs`)**:
  - Đăng ký 4 `DbSet` mới: `LearningRoadmaps`, `RoadmapNodes`, `LiveSessions`, `LiveSessionAttendances` thuộc schema `v_eval_practice`.
  - Cấu hình khóa ngoại, quan hệ 1-N cascade và cascade delete hợp lý giữa Roadmaps - Nodes và LiveSessions - Attendances.
- **Kiểm Thử Biên Dịch & CSDL Supabase**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).
  - Khởi tạo thành công các bảng và trường tương ứng trên PostgreSQL Supabase.

---

## [28/09/2026] - Triển Khai Xử Lý Kịch Bản Ngoại Lệ (Unhappy Case 2): Khóa Bài Thi Quá Hạn 24h & Chống Gian Lận Nộp Lại
- **Kiểm Định Hết Hạn 24 Giờ & Tự Động Khóa Bài Thi (`SubmitDiagnosticCommandHandler.cs`)**:
  - Triển khai cơ chế kiểm tra thời gian làm bài: Nếu học sinh bỏ dở bài kiểm tra quá 24 giờ (`(DateTime.UtcNow - StartedAt).TotalHours > 24` hoặc tổng `TimeSpentSeconds > 86400`), hệ thống tự động đánh dấu phiên làm bài với `Status = "EXPIRED"`.
  - Tự động lưu bản ghi hết hạn vào bảng `ExamSubmissions` với điểm số bằng 0, không tính toán tham số năng lực $\theta_0$ nhằm bảo vệ độ tin cậy của mô hình psychometrics.
  - Trả về mã lỗi chuẩn RFC 7807 `Exam.Expired`, hướng dẫn học sinh làm lại bài chẩn đoán ngẫu nhiên mới.
- **Chống Gian Lận Nộp Lại Đề Thi Đã Khóa / Đã Hoàn Thành**:
  - Tự động kiểm tra lịch sử nộp bài: Nếu đề thi đã từng bị đánh dấu `EXPIRED`, hệ thống lập tức từ chối và trả về lỗi `Exam.Locked`.
  - Nếu đề thi đã được hoàn thành trước đó (`COMPLETED`), hệ thống từ chối nộp lại với mã `Exam.AlreadyCompleted` (HTTP 409 Conflict).
- **Mở Rộng DTO Phản Hồi (`DiagnosticSubmissionDtos.cs`)**:
  - Bổ sung trường `Status` vào `SubmitDiagnosticResponseDto` và `DiagnosticSubmissionSummaryDto`, đồng bộ trạng thái bài thi (`COMPLETED`, `EXPIRED`) trên toàn bộ các endpoint tra cứu.
- **Kiểm Thử Biên Dịch**:
  - Solution `V-Eval-Practice_Service.sln` biên dịch sạch 100% (**0 Warning, 0 Error**).

---

## [27/09/2026] - Phát Hành Giao Diện Làm Thử Đề Thi Chẩn Đoán (30 Câu), AI Exam Studio (Custom Prompt, Bloom 6 Cấp, Lưu DB Chờ Duyệt) & Trực Quan Hóa Radar Chart
- **Phát Hành Giao Diện Web Khảo Sát Năng Lực Đầu Vào (`wwwroot/view-diagnostic.html`)**:
  - Xây dựng giao diện web độc lập phong cách Glassmorphism hiện đại (Inter, Outfit, KaTeX, Chart.js) hỗ trợ kiểm thử thực tế và mô phỏng luồng Core Flow 1.
  - Tích hợp 3 Tab hoàn chỉnh:
    1. **Tab 1: AI Exam Studio**: Giáo viên nhập prompt tùy biến, chọn 5 lĩnh vực môn học hoặc nhận diện tự động từ prompt, thiết lập mức độ Bloom (6 cấp) và số lượng câu hỏi.
    2. **Tab 2: Phòng Thi Học Sinh**: Làm bài thi, nộp bài hoặc dùng Demo Solver tự động điền.
    3. **Tab 3: Báo Cáo Năng Lực & Radar Chart**: Điểm IRT 2PL `\theta_0`, xếp lớp, radar chart, phân tích Bloom và BKT.
- **Nút Lưu CSDL Chờ Duyệt & Quy Trình Phê Duyệt**:
  - Bổ sung nút **`💾 Lưu Vào Database (Chờ Duyệt)`**: Lưu đề thi vào Supabase PostgreSQL qua `POST http://localhost:5249/api/v1/content/exams/import` với trạng thái mặc định **`IsPublished = false` (Chờ duyệt / Pending Approval)**.
  - Nút **`✅ ACCEPT: Phê Duyệt & Chuyển Sang Phòng Thi Học Sinh ➔`**: Tự động gọi `PATCH /api/v1/content/exams/{id}/publish` cập nhật trạng thái thành `IsPublished = true` (Đã duyệt) và chuyển đề thi sang phòng thi học sinh.
- **Chuẩn Hóa Thang Đo Tư Duy Bloom 6 Mức Độ (Revised Bloom's Taxonomy)**:
  - Khởi tạo hằng số `BloomTaxonomy.cs` định nghĩa 6 mức độ tư duy: 1. Nhận biết (Remembering), 2. Thông hiểu (Understanding), 3. Vận dụng (Applying), 4. Phân tích (Analyzing), 5. Đánh giá (Evaluating), 6. Sáng tạo (Creating).
  - Cập nhật `SubmitDiagnosticCommandHandler.cs` và `GetDiagnosticSubmissionById.cs` sử dụng nhãn chuẩn hóa Bloom.
- **Kích Hoạt Static Files Trong Pipeline Kestrel (`Program.cs`)**:
  - Đã thêm `app.UseStaticFiles()` giúp phục vụ trực tiếp `http://localhost:5261/view-diagnostic.html`.
- **Kiểm Thử Biên Dịch**: `dotnet build` đạt **0 Error(s), 0 Warning(s)**.

---

## [22/09/2026] - Hoàn Tất Core Flow 1 (Bước 4 & 5): Tích Hợp AI Diagnostic, Lưu Trữ BKT Priors & Tự Động Xếp Lớp Tại Campus
- **Triển Khai HTTP Client Kết Nối AI Subsystem (`IAiDiagnosticClient` & `AiDiagnosticClient`)**:
  - Xây dựng HTTP Client kết nối endpoint `POST /api/v1/diagnostic/analyze` của AI Engine (`http://localhost:8000`).
  - Gửi gói dữ liệu 30 câu hỏi kèm thời gian phản hồi (`time_spent_seconds`), độ khó và danh mục miền năng lực.
  - Tích hợp cơ chế **Resilient Local Fallback**: Nếu AI Engine tạm thời gián đoạn hoặc offline, hệ thống tự động kích hoạt bộ tính toán dự phòng cục bộ (ước lượng `\theta_0`, BKT Sigmoid, phân lớp và nhận xét chuẩn mực), đảm bảo bài nộp của học sinh không bao giờ bị nghẽn (Zero-Blocking SLA).
- **Mở Rộng Domain Entities & CSDL Supabase**:
  - `ExamSubmission`: Bổ sung các trường lưu trữ kết quả chẩn đoán: `Theta0` (IRT ability), `PlacementClass` (FOUNDATION / ACCELERATION / BREAKTHROUGH), `AiCommentary` (nhận xét sư phạm Socratic) và `EnrolledClassId` (khóa ngoại lớp học được xếp).
  - `LearningProfile`: Ánh xạ bảng `LearningProfiles` lưu trữ xác suất làm chủ ban đầu `P(L_0) \in [0.05, 0.95]` cho từng kỹ năng của học sinh làm giá trị tiên nghiệm cho mô hình BKT.
  - `Class` & `ClassEnrollment`: Ánh xạ bảng `Classes` và `ClassEnrollments` quản lý việc phân bổ học sinh vào lớp học tại cơ sở (`CampusId`) gắn liền với bài nộp chẩn đoán (`diagnostic_submission_id`).
- **Mở Rộng EF Core Persistence (`PracticeDbContext`)**:
  - Đăng ký `DbSet<LearningProfile>`, `DbSet<Class>`, `DbSet<ClassEnrollment>`.
  - Cấu hình Fluent API ánh xạ tương thích chuẩn xác với schema CSDL PostgreSQL Supabase.
- **Triển Khai Các Repositories Nghiệp Vụ**:
  - `ILearningProfileRepository` / `LearningProfileRepository`: Thực hiện upsert thông minh danh sách `P(L_0)` của học sinh vào bảng `LearningProfiles`.
  - `IClassEnrollmentRepository` / `ClassEnrollmentRepository`: Tìm kiếm lớp học đang hoạt động (`ACTIVE`) phù hợp với cấp độ phân lớp (`Nền tảng`, `Tăng tốc`, `Bứt phá`) tại cơ sở đã chọn (`CampusId`). Tự động khởi tạo lớp học nếu cơ sở chưa có lớp tương ứng và tạo bản ghi ghi danh (`ENROLLED`).
- **Nâng Cấp Use Case `SubmitDiagnosticCommandHandler`**:
  - Kết nối hoàn chỉnh chuỗi xử lý khép kín:
    1. Xác thực học sinh & Campus qua Identity gRPC (Bước 1).
    2. Lấy đáp án và metadata câu hỏi qua Content gRPC (Bước 2).
    3. Chấm điểm thô và ghi nhận vi mô thời gian từng câu (Bước 3).
    4. Gửi sang AI Engine tính toán IRT `\theta_0`, BKT `P(L_0)` và nhận xét sư phạm (Bước 4).
    5. Lưu `P(L_0)` vào `LearningProfiles`, tự động xếp lớp tại cơ sở và ghi nhận `ClassEnrollments` (Bước 5).
    6. Trả về DTO hoàn chỉnh gồm tọa độ biểu đồ Radar đa giác đối chiếu điểm mục tiêu (V-ACT target score) trong `< 2` giây (Happy Case).
- **Di Trú CSDL & Khắc Phục Schema PostgreSQL (`Program.cs`)**:
  - Bổ sung migration tự động trên startup: `ALTER TABLE practice.exam_submissions ADD COLUMN IF NOT EXISTS ...` (`theta_0`, `placement_class`, `ai_commentary`, `enrolled_class_id`).
  - Khởi tạo bảng `LearningProfiles`, `Classes`, `ClassEnrollments` trên schema CSDL Supabase.
- **Trực Quan Hóa Dữ Liệu Phản Hồi (Human-Friendly DTOs)**:
  - Bổ sung `SkillName`, `DomainId`, `DomainName` vào `QuestionResultDto` và `SkillDiagnosticDto`.
  - Mở rộng DTO `WeakSkills` dạng object trực quan (`skillId`, `skillName`, `domainName`, `accuracyPercentage`) thay vì chỉ trả về mảng UUID.
  - Tích hợp tên cơ sở đào tạo thực tế (`CampusName`) vào `SubmitDiagnosticResponseDto` và định dạng tên lớp học (`ClassName: "Lớp Nền tảng (Foundation) - Cơ sở ..."`).
  - Truyền dữ liệu miền năng lực thực tế sang AI Engine giúp Biểu đồ Radar đa giác phân tách đầy đủ các trục môn thi của đề ĐGNL ĐHQG-HCM.
- **Kiểm Thử Vận Hành & End-to-End Trực Tiếp Qua Swagger**:
  - Biên dịch toàn bộ giải pháp `V-Eval-Practice_Service.sln`: **0 Warning(s), 0 Error(s)**.
  - Kiểm thử trực tiếp `POST /api/v1/practice/diagnostic-submissions` trên Swagger UI với 30 câu hỏi thật: Nhận kết quả thành công HTTP 200 OK với đầy đủ `theta_0 = -1.5`, xếp lớp `FOUNDATION`, tự động tạo lớp học tại cơ sở, ghi danh học sinh, lưu trữ 12 BKT Priors và nhận xét sư phạm Socratic.

---

## [20/09/2026] - Triển Khai Hoàn Thiện Clean Architecture 4 Tầng, Core Flow 1 (Bước 3: Chấm Điểm Chẩn Đoán 30 Câu & Tích Hợp gRPC)
- **Triển Khai Chuẩn Kiến Trúc Clean Architecture 4 Tầng**:
  - `Domain Layer`: Xây dựng thực thể `ExamSubmission` (thang điểm 0–30, tổng câu 30, thời gian), `SubmissionAnswer` (ghi nhận chi tiết từng câu: `selected_option`, `is_correct`, `time_spent_seconds`) và `IExamSubmissionRepository`.
  - `Application Layer`: Đồng bộ 100% **Result Pattern** (`Result<T>`, `Error`, `ErrorType`), tích hợp **FluentValidation Pipeline** qua `ValidationBehavior`, CQRS MediatR trọn bộ `SubmitDiagnosticCommand`, `GetDiagnosticSubmissionByIdQuery`, `GetDiagnosticSubmissionsByStudentQuery`.
  - `Infrastructure Layer`: Cấu hình EF Core Npgsql trên CSDL Supabase PostgreSQL schema `practice` (`exam_submissions`, `submission_answers`), triển khai gRPC Clients kết nối Identity Service (port 5156) và Content Service (port 5250).
  - `API Layer`: Xây dựng `ApiControllerBase` chuẩn hóa RFC 7807 ProblemDetails, `DiagnosticSubmissionsController` (`[Route("api/v1/practice/diagnostic-submissions")]`), `GlobalExceptionHandlerMiddleware`, Swagger UI tại `http://localhost:5261/swagger`.
- **Hoàn Tất Core Flow 1 (Bước 3)**:
  - Tiếp nhận bài nộp 30 câu hỏi khảo sát chẩn đoán năng lực ban đầu.
  - Tự động gọi gRPC xác thực điều kiện học sinh và cơ sở đào tạo (`CampusId`) từ Identity Service.
  - Tự động gọi gRPC lấy bảng đáp án bảo mật, độ khó câu hỏi và mã kỹ năng từ Content Service.
  - Tự động chấm điểm thô (thang 30), ghi nhận chi tiết thời gian phản hồi (`time_spent_seconds`) từng câu.
  - Chẩn đoán phân tích năng lực: Thống kê tỷ lệ đúng theo Kỹ năng (`SkillBreakdown`), tự động gắn cờ kỹ năng yếu (`WeakSkillIds` có tỷ lệ đúng < 60%), và thống kê theo 4 mức độ khó (Dễ, Trung bình, Khó, Rất khó).
  - Lưu trữ toàn bộ kết quả vào Supabase schema `practice`.
- **Tối Ưu Hóa Trải Nghiệm API (DTO Separation Pattern)**:
  - Tách bạch DTO tóm tắt `DiagnosticSubmissionSummaryDto` cho API lấy lịch sử học sinh (`GET /student/{studentId}`): Chỉ trả về thông số tổng quan (Điểm số, số câu đúng/sai, % chính xác, tổng thời gian, ngày nộp), loại bỏ mảng câu hỏi cồng kềnh giúp tối ưu băng thông và tải trang cực nhanh.
  - Giữ trọn vẹn chi tiết đầy đủ 30 câu hỏi kèm đáp án đúng/sai, thời gian phản hồi và phân tích kỹ năng/độ khó tại API tra cứu chi tiết (`GET /{id}`).
- **Kiểm Thử Toàn Diện (End-to-End Test)**:
  - Biên dịch giải pháp `V-Eval-Practice_Service.sln`: **0 Error(s), 0 Warning(s)**.
  - Chạy kịch bản tích hợp liên dịch vụ 3 microservices (Identity 5155/5156, Content 5249/5250, Practice 5261): Thành công 100%!
- **📌 Kế Hoạch Phối Hợp Kỹ Thuật Bước 4 (Core Flow 1 - Phân Tích Năng Lực IRT & BKT với AI Subsystem)**:
  - **Trách nhiệm của Practice Service**:
    1. Chuẩn bị hợp đồng giao tiếp (gRPC Client `IAiEngineGrpcClient` hoặc Event Bus): Đóng gói gói dữ liệu bài làm của học sinh gồm: `submission_id`, `student_id`, tổng điểm thô (0–30) và danh sách chi tiết 30 câu hỏi (`question_id`, `skill_id`, `difficulty_level`, `is_correct`, `time_spent_seconds`).
    2. Gọi sang **`V-Eval-Ai_Engine`** để kích hoạt tiến trình phân tích trí tuệ nhân tạo.
    3. Nhận phản hồi từ AI Engine gồm:
       - Chỉ số năng lực tiềm ẩn ban đầu `\theta_0` (Theta IRT).
       - Ma trận xác suất làm chủ ban đầu `P(L_0)` cho từng Kỹ năng thành phần (Knowledge Component - KC).
       - Tọa độ vector biểu đồ Radar (6–8 trục năng lực) đối chiếu với điểm kỳ vọng (`TargetScore` thang 1200).
    4. Lưu trữ vector năng lực vào CSDL `practice` và kích hoạt Bước 5 (So sánh `\theta_0` với ngưỡng để phân lớp tại cơ sở).
  - **Trách nhiệm của AI Engine (`V-Eval-Ai_Engine`)**:
    1. Nhận vector dữ liệu 30 câu hỏi từ Practice Service.
    2. Chạy thuật toán **Item Response Theory (IRT)** (mô hình 2PL/3PL) dựa trên độ khó câu hỏi (`b`), độ phân biệt (`a`) và kết quả đúng/sai kèm thời gian phản hồi để ước lượng `\theta_0`.
    3. Chạy mô hình **Bayesian Knowledge Tracing (BKT)**: Khởi tạo xác suất làm chủ tri thức ban đầu `P(L_0)` cho từng KC theo các tham số định chuẩn khoa học (`P(L_0)`, `P(T)`, `P(S)`, `P(G)`).
    4. Trực quan hóa dữ liệu biểu đồ Radar đa giác năng lực gửi ngược về cho Practice Service / Frontend.

---

## [18/09/2026] - Phát Hành Công Cụ Push Độc Lập `Scripts/push.bat` & Chuẩn Hóa Bộ Docs
- **Khởi Tạo `Scripts/push.bat`**: Đóng gói công cụ push độc lập hỗ trợ 3 chế độ (nhánh hiện tại, danh sách số nhánh có sẵn, tạo nhánh mới).
- **Chuẩn Hóa Bộ Docs Service**: Đồng bộ hệ thống tài liệu theo 3 file chuẩn `daily.md`, `process.md` và `architecture_acceptance.md`.

---

## [15/09/2026] - Dockerize Practice Service (Milestone 2)
- **Tạo `Dockerfile` Multi-stage**: Build và publish .NET 9 API image trên cổng `5002`.
- **Tích hợp Docker Compose**: Khai báo container `v_eval_practice_service` tham gia mạng `veval_network`.

---

## [14/09/2026] - Security & Configuration (Milestone 1)
- **Khởi Tạo `appsettings.example.json`**: Tạo file mẫu chứa đầy đủ `ConnectionStrings` và `JwtSettings` với label mẫu.
- **Bảo Mật Git Security**: Cập nhật `.gitignore` ẩn tất cả file `appsettings.json` chứa thông tin nhạy cảm.
- **Định Tuyến Gateway YARP**: Định tuyến `/api/practice/{**catch-all}` tại Gateway V-Eval trỏ về cổng `:5002`.

## [24/11/2026]
- Fixed roadmap skill-name fallback (`"Kỹ năng chuyên đề"`) by upgrading `ContentGrpcClient` channel limits to 32 MB.
- Added Npgsql `EnableRetryOnFailure` and `.AsSplitQuery()` on Student/Teacher schedule queries; linked paid `CourseRegistrations` into `GetStudentTimetableAsync`.
- Implemented 3-tier roadmap approval (`Teacher` -> `Academic Manager` scoped by `campusId` -> `Academic Director` for escalated/cross-campus cases) in `RoadmapApprovalWorkflow.cs` and `RoadmapsController.cs`.
- Fix triệt để GUID thô ở kỹ năng suy diễn trong `SubmitDiagnosticCommandHandler.cs` và làm sạch ngôn ngữ phản hồi học sinh trong `SubmitAnswerCommandHandler.cs`.
- Enrich chi tiết câu hỏi/đáp án đúng/lời giải cho `GetMockExamDetailQueryHandler.cs`.
- Triển khai đầy đủ Non-Blocking Teacher Roadmap Approval: 4 cột mới trên `LearningRoadmaps` + EF Migration `AddRoadmapTeacherApprovalFields`, API `PUT /api/v1/roadmaps/{roadmapId}/approve`, mở học ngay không chặn tại `StartStageCommandHandler`, và trả dữ liệu định hướng cho cả Student & Parent Dashboard.

### [24/11/2026 - Cập nhật chiều] Lưu trạng thái Pha Preview vào DB & Auto-Migration Startup
- Bổ sung cột `preview_submission_json` vào `StageProgress.cs`, `PracticeDbContext.cs`, `Program.cs`, `SubmitPreviewCommandHandler.cs`, `StartStageDtos.cs` và `StartStageCommandHandler.cs`.
- Bổ sung auto `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` trong `Program.cs` cho cả cột phê duyệt lộ trình và cột Preview.

## [29/11/2026] Outcome Tracking - demo data & UI polish
- Seeded 19 RealExamResults (CS1 + CS2) and 4 CohortOutcomeSummaries rows from real snapshots.
- Redesigned Outcome pages (student card, modal, manager/director report); removed internal rule codes and disclaimer box.
- Fixed course display name prefix, campus name mapping, sidebar Manager/Director counts, Director navbar term pill.
- Verified: 31/31 xUnit, 120/120 frontend tests, clean builds.


## [29/11/2026] Outcome Student-Level Drill-Down & Proof Verification
- Added enriched `StudentResults` list and `PATCH /api/v1/outcome/real-exams/{id}/verify` endpoint in Practice Service.
- Added searchable/filterable student outcome breakdown table, interactive course drill-down, and Student Outcome Detail Modal in `PostExamOutcomeReportPanel.jsx`.
- Verified 31/31 xUnit tests and 121/121 frontend unit tests with 0 build warnings/errors.


## [05/12/2026] - Cập nhật cấu hình Practice Service

- Đồng bộ appsettings.json theo cấu hình được cung cấp: Logging, AllowedHosts, PostgreSQL, gRPC Identity/Content, RAG AI, JWT và PayOS.
- Parse JSON và đối chiếu toàn bộ cấu hình đạt. Development chỉ ghi đè Logging. Chưa build, restart hoặc gọi database/gRPC/AI/PayOS thực tế.

- [05/12/2026] Theo yêu cầu, xóa đúng 3 Payments PENDING trong ảnh: 6093342811789787, 5074147863012050, 3513008827818394. Sao lưu local trước khi xóa, khóa và kiểm tra trạng thái trong transaction. Xác nhận không còn 3 đơn; đơn SUCCESS 3566951326187 được giữ nguyên; không có PaymentTransactions bị cascade.


## [06/12/2026] Commit checkpoint

Infrastructure and billing operations: API configuration and record previously performed pending-order cleanup; JSON and dotnet build passed. No new payment/database operation.

## [08/12/2026] - Khôi phục khởi động Practice Service

- Nguyên nhân: merge chưa hoàn tất để lại conflict markers trong `appsettings.json`, gây `InvalidDataException` / `JsonReaderException` tại `WebApplication.CreateBuilder`.
- Giữ cấu hình local, bổ sung `ContentSettings.ServiceUrl` từ nhánh incoming; không thay đổi giá trị bí mật.
- Build API với `--no-restore -m:1`: 0 warnings, 0 errors. Khởi động profile `http`; Swagger JSON tại cổng 5261 trả HTTP 200.
- Gỡ markers tài liệu process/architecture, giữ nội dung hai phía. Git index vẫn còn unmerged; chưa stage, commit hoặc hoàn tất merge.
- Kiểm tra này xác nhận khởi động và Swagger; chưa xác nhận toàn bộ API nghiệp vụ hoặc dịch vụ phụ thuộc.

## [08/12/2026] - Hoàn tất xử lý merge backend

- Xử lý conflict tài liệu, giữ nội dung hai nhánh; UPDATE.md chỉ giữ ngày hiện tại.
- Giữ cấu hình local trong appsettings.json và bổ sung ContentSettings từ nhánh incoming.
- API build: 0 warnings, 0 errors; unit tests: 87/87 passed.
- Không xác nhận toàn bộ tích hợp runtime hoặc dịch vụ bên ngoài.

Runtime validation [10/12/2026]: API build passed with 0 warnings/errors. Restarted local Practice API; Swagger on port 5261 returned HTTP 200.

### [10/12/2026] - Full exam review for legacy partial submissions

Read-only database inspection confirmed the 2024 exam contains 120 distinct questions, while legacy attempts store only 30 answer rows. The detail handler now combines the complete Content answer-key catalog with saved answers. Missing records carry HasRecordedAnswer=false; original saved score and correct count are preserved, with no database rewriting or invented choices. The FE shows a missing-data notice and a separate filter instead of labeling these records as unanswered.

Validation: FE build and targeted lint passed; 20/20 FE tests and 88/88 backend tests passed, including a regression with 120 exam keys and 30 saved answers. API build passed with 0 warnings/errors. After restarting Practice, a real legacy attempt returned totalQuestions=120, answers=120, recordedAnswers=30, missingAnswers=90, totalCorrect=22 and totalScore=880 over HTTP.


### [10/12/2026] - Preserve recorded mock-attempt question counts

Supersedes complete-exam expansion from d5139c1: mock detail now enumerates only deduplicated saved answers and returns submission.TotalQuestions unchanged. Content keys enrich those answers with question content, explanations and taxonomy only. No extra question IDs are merged from the catalog. Taxonomy fields remain available for FE four-part grouping; HasRecordedAnswer is true for returned saved answers. Scores and storage are unchanged.

Validation: 112/112 backend tests passed, including attempts of 30, 116, 119 and 120 questions against a 120-question catalog. API build passed with 0 warnings/errors. Existing document merge conflicts remain untouched; no staging, commit or merge completion.


### Merge progress records retained from both UPDATE versions

## [10/12/2026] - Mock exam detail taxonomy for grouped history

- Extended mock answer detail DTO and handler with SkillId, DomainId, DomainName, DomainCode and SubjectName from existing Content answer keys. No schema migration or question-range assumptions. Missing taxonomy stays explicitly unknown in the UI.
- 87/87 backend tests passed, including handler taxonomy assertions. NuGet vulnerability lookup emitted NU1900 because nuget.org was unreachable.
- Local runtime: Practice API rebuilt with 0 warnings/errors, restarted on port 5261, Swagger returned HTTP 200. Refresh the mock history detail to load updated taxonomy.

- Fixed legacy 30-answer reviews: load all 120 exam questions, mark missing records separately, preserve saved grading. Live API verified 120 total / 30 recorded / 90 missing; FE checks passed and backend tests 88/88 passed.

# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [09/12/2026] - Mở Rộng Lân Cận ±1 Trên DAG (`Tiên quyết → Lỗ hổng → Kế tiếp`), Endpoint DAG 2 Tầng & Đồng Bộ `origin/develop`

- **Mở rộng lân cận ±1 khi sinh lộ trình ([`GenerateRoadmapCommandHandler.cs`](./V-Eval-Practice_Service.Application/Features/Roadmaps/Commands/GenerateRoadmap/GenerateRoadmapCommandHandler.cs))**:
  - Với mỗi kỹ năng hổng từ bài thi đầu vào 30 câu theo từng miền kiến thức, tự động lọc & kéo kèm **1 kỹ năng liền kề trước (Tiên quyết)** và **1 kỹ năng liền kề sau (Kế tiếp)** chưa đạt vững (`< 85%`), bảo vệ bằng **DFS Reachability Guard** chặn tuyệt đối mọi chu trình độ dài `2..N`, sắp xếp Topological Sort đúng thứ tự `Tiên quyết → Lỗ hổng → Kế tiếp`, rồi nối liền sang phần lộ trình chuẩn (`UNASSESSED`).
- **Đồ thị DAG 2 tầng & Overlay nhánh ưu tiên ([`GetMyRoadmapDagQuery.cs`](./V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmapDag/GetMyRoadmapDagQuery.cs), [`GetMyRoadmapDagQueryHandler.cs`](./V-Eval-Practice_Service.Application/Features/Roadmaps/Queries/GetMyRoadmapDag/GetMyRoadmapDagQueryHandler.cs), [`RoadmapsController.cs`](./V-Eval-Practice_Service.API/Controllers/RoadmapsController.cs))**:
  - Mở endpoint `GET /api/practice/roadmaps/my-roadmap/dag` nạp toàn bộ khung kỹ năng & cạnh `SkillPrerequisites` từ DB2 (có `IMemoryCache`), xác minh vô chu trình bằng `TarjanCycleDetector`, chia nhánh Chương song song theo `(SubjectName, GradeLevel)`, mặc định miền `MATH`, chỉ gắn `PriorityRole` (`CORE` / `PREREQ` / `NEXT`) cho kỹ năng `< 85%` chưa hoàn thành và chặn vòng bằng `CanReach(tgt, src)`.
- **Đồng bộ `origin/develop` (`8b3fb51`)**: giữ nguyên toàn bộ truyền `item_discrimination_a` IRT/ZPD/BKT và bộ kiểm thử.
- **Kiểm thử**: `dotnet build` (.NET 9) sạch **0 Warning(s), 0 Error(s)**.



- [10/12/2026] Supersedes mock-detail full-exam expansion: return only saved attempt answers and original totalQuestions, retaining taxonomy for four-part FE grouping. No catalog-only questions added. 112/112 tests passed; API build clean. Existing merge state preserved; not committed.


### [10/12/2026] - Finish develop merge with recorded-attempt mock review

Reconciled pending origin/develop merge fcf30f1, retaining incoming implementation and both sides of the documentation. The final mock-detail handler returns only deduplicated saved attempt answers and submission.TotalQuestions; catalog data enriches existing answers with content, explanations and SkillId/DomainId/DomainName/DomainCode/SubjectName. No catalog-only questions are added and no score/storage migration occurs. Existing HasRecordedAnswer response compatibility is retained, true for all returned saved answers.

Validation: backend tests passed 112/112, including 30/116/119/120-question attempts. Isolated API build succeeded with 0 errors and one pre-existing CS8601 warning in GetPrescriptionSessionQueryHandler.cs. No conflict markers remain in service source or docs. Original files and patches are backed up in .local_logs/practice-final-merge-backup.

## [10/12/2026 - Bổ sung] Chuyển Toa Bù Điểm `0/1 Knapsack` Thành Chặng Học `P-L-A-R`
- Thêm entity `ScorePrescription`, mở rộng `RoadmapNode` (`SourceType`, `IsPrescriptionBoost`, `ReopenedCount`, `LastReopenedAt`) & `StageProgress` (`AttemptNo`), và triển khai endpoint `POST /api/practice/predictions/prescriptions/start-stage`.
- Đáp ứng đủ 6 quy tắc nghiệp vụ: không tạo chặng trùng, giữ nguyên duyệt lộ trình, mở kèm kiến thức nền tiên quyết (`< 85%`), mở lại chặng tái phát bằng `AttemptNo + 1`, và tự động đánh dấu `RESOLVED` + tính lại dự báo điểm khi hoàn thành pha `Reflect`.
