# CẬP NHẬT TIẾN ĐỘ - V-EVAL PRACTICE SERVICE

## [28/11/2026] - Lọc Nhóm Học Tập Vi Mô & Ma Trận Nhiệt Đúng Môn/Chuyên Môn Của Giáo Viên

- **Lọc đúng môn học & chuyên môn giảng viên (`MicroGroupDomainHelper.cs`, `ClassMicroClusterer.cs`, `AutoPartitionMicroGroupsCommandHandler.cs`, `GetClassMicroGroupsQueryHandler.cs`)**:
  - Xác định miền hiệu dụng từ `DomainCode` của lớp hoặc `Specialty` của giảng viên (qua `IdentityGrpcClient.GetTeacherProfileAsync`), lọc chặt `LearningProfiles`, vector K-Means, danh sách chuyên đề yếu và điểm `Mastery` theo đúng miền/môn của lớp (loại bỏ triệt để hiện tượng lớp Sử dụng Ngôn ngữ gợi ý nhầm chuyên đề Toán/Lý/Sử).
  - Mở rộng `AutoPartitionMicroGroupsRequestDto` & `AutoPartitionMicroGroupsCommand` hỗ trợ `DomainCode`, `FocusSkillId`, `FocusSkillName`, `TargetStudentIds` và kiểm tra quyền `targetClass.TeacherId` cho role `TEACHER` tại `ClassesController.cs`.
  - Đồng bộ lọc `GetClassHeatmapQueryHandler.cs` theo `effectiveDomainCode` cho các lớp chuyên đề (`ClassType == 1`).
- **Kiểm thử**: `dotnet test --no-restore` đạt **31/31 Passed** (gồm `MicroGroupDomainScopingTests.cs`); `dotnet build V-Eval-Practice_Service.API.csproj` đạt **0 lỗi, 0 cảnh báo**.
