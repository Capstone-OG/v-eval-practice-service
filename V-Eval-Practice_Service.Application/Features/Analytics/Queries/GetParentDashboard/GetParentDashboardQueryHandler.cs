using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Analytics.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Analytics.Queries.GetParentDashboard;

public class GetParentDashboardQueryHandler : IRequestHandler<GetParentDashboardQuery, Result<ParentDashboardResponseDto>>
{
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly IStudentActivityRepository _activityRepo;
    private readonly IClassHeatmapRepository _heatmapRepo;
    private readonly IClassHeatmapAggregatorService _aggregatorService;
    private readonly IClassEnrollmentRepository _classEnrollmentRepo;
    private readonly ILearningRoadmapRepository _roadmapRepo;
    private readonly ISystemAlertRepository? _alertRepo;
    private readonly ILogger<GetParentDashboardQueryHandler> _logger;

    public GetParentDashboardQueryHandler(
        IIdentityGrpcClient identityGrpcClient,
        IStudentActivityRepository activityRepo,
        IClassHeatmapRepository heatmapRepo,
        IClassHeatmapAggregatorService aggregatorService,
        IClassEnrollmentRepository classEnrollmentRepo,
        ILearningRoadmapRepository roadmapRepo,
        ILogger<GetParentDashboardQueryHandler> logger,
        ISystemAlertRepository? alertRepo = null)
    {
        _identityGrpcClient = identityGrpcClient;
        _activityRepo = activityRepo;
        _heatmapRepo = heatmapRepo;
        _aggregatorService = aggregatorService;
        _classEnrollmentRepo = classEnrollmentRepo;
        _roadmapRepo = roadmapRepo;
        _alertRepo = alertRepo;
        _logger = logger;
    }

    public async Task<Result<ParentDashboardResponseDto>> Handle(GetParentDashboardQuery request, CancellationToken ct)
    {
        var parentId = request.ParentId;
        _logger.LogInformation("[Parent Portal] Truy vấn dữ liệu con cho Phụ huynh {ParentId}...", parentId);

        // 1. Gọi Identity gRPC lấy danh sách học sinh liên kết
        var linkedStudents = await _identityGrpcClient.GetParentStudentsAsync(parentId, ct);

        var childrenList = new List<ChildAnalyticsDto>();

        // Nếu phụ huynh chưa liên kết với học sinh nào trong cơ sở dữ liệu, trả về danh sách rỗng 100% thực tế (không dùng mock fallback)
        if (!linkedStudents.Any())
        {
            return Result<ParentDashboardResponseDto>.Success(new ParentDashboardResponseDto(parentId, childrenList));
        }

        foreach (var student in linkedStudents)
        {
            var studentId = student.StudentId;

            // 2. Truy vấn lớp học thực tế của học sinh từ ClassEnrollments
            var enrollment = await _classEnrollmentRepo.GetEnrollmentByStudentIdAsync(studentId, ct);
            var enrolledClass = enrollment?.Class;

            // Xác định Khối lớp thật
            string grade = !string.IsNullOrWhiteSpace(enrolledClass?.Name)
                ? enrolledClass.Name
                : "Chưa phân lớp";

            // Xác định Trường THPT thật
            string school = !string.IsNullOrWhiteSpace(student.SchoolName)
                ? student.SchoolName
                : (!string.IsNullOrWhiteSpace(student.CampusId) ? $"Cơ sở {student.CampusId}" : "Chưa cập nhật");

            // Xác định Ngành mục tiêu thực tế theo TargetScore
            string targetMajor = student.TargetScore > 0
                ? $"Mục tiêu xét tuyển ĐGNL ({student.TargetScore} điểm)"
                : "Chưa thiết lập mục tiêu";

            // 3. Truy vấn giảng viên phụ trách thực tế từ Class -> TeacherId -> Identity Service
            string teacherName = "Chưa có giáo viên phụ trách";
            string teacherPhone = "Chưa có";

            var teacherGuid = enrolledClass?.TeacherId;
            if (teacherGuid.HasValue && teacherGuid.Value != Guid.Empty)
            {
                var teacherProfile = await _identityGrpcClient.GetTeacherProfileAsync(teacherGuid.Value, ct);
                if (teacherProfile.Exists && !string.IsNullOrWhiteSpace(teacherProfile.FullName))
                {
                    teacherName = teacherProfile.FullName;
                    if (!string.IsNullOrWhiteSpace(teacherProfile.Phone))
                    {
                        teacherPhone = teacherProfile.Phone;
                    }
                }
            }

            // 4. Lấy hoặc tính toán Chỉ số sẵn sàng thi (Readiness Metric R_exam)
            var metric = await _activityRepo.GetReadinessMetricAsync(studentId, ct);
            if (metric == null)
            {
                await _aggregatorService.ComputeStudentReadinessAsync(studentId, ct);
                metric = await _activityRepo.GetReadinessMetricAsync(studentId, ct);
            }

            var readinessDto = new ExamReadinessDto(
                ReadinessIndex: metric?.ExamReadinessIndex ?? 0.0,
                ReadinessTier: metric?.ReadinessTier ?? "PREPARING",
                NormalizedThetaScore: metric?.NormalizedTheta ?? 0.0,
                SkillCoverageScore: metric?.SkillCoveragePlt ?? 0.0,
                ConsistencyScore: metric?.ConsistencyScore ?? 0.0
            );

            // 5. Tính toán kỷ luật tự học tuần (Weekly Disciplines)
            double studyHours = await _activityRepo.CalculateStudyHoursInPastDaysAsync(studentId, 7, ct);
            if (studyHours < 0) studyHours = 0;

            int currentStreak = await _activityRepo.CalculateCurrentStreakAsync(studentId, ct);
            if (currentStreak < 0) currentStreak = 0;

            double recommendedHours = await _identityGrpcClient.GetStudentWeeklyCommittedHoursAsync(studentId, ct);
            if (recommendedHours <= 0) recommendedHours = 10.0;
            string completionStatus = studyHours >= recommendedHours
                ? "EXCEEDED_GOAL"
                : (studyHours >= recommendedHours * 0.7 ? "ON_TRACK" : "NEEDS_IMPROVEMENT");

            var disciplinesDto = new WeeklyDisciplinesDto(
                StudyHoursThisWeek: studyHours,
                RecommendedHours: recommendedHours,
                CurrentStreak: currentStreak,
                CompletionStatus: completionStatus
            );

            // 6. Sinh cảnh báo AI thông minh dành riêng cho phụ huynh theo dữ liệu thực (ưu tiên SystemAlerts đang mở)
            var aiAlerts = new List<AiParentAlertDto>();
            if (_alertRepo != null)
            {
                var studentAlerts = await _alertRepo.GetByStudentIdAsync(studentId, unreadOnly: false, alertType: null, ct);
                var openAlerts = studentAlerts.Where(a => a.ResolvedAt == null).OrderByDescending(a => a.CreatedAt).ToList();
                var redOrUrgent = openAlerts.FirstOrDefault(a =>
                    string.Equals(a.AlertType, "RED", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.AlertType, "UNREALISTIC_GOAL", StringComparison.OrdinalIgnoreCase));

                if (redOrUrgent != null)
                {
                    aiAlerts.Add(new(
                        Type: "CRITICAL",
                        Title: redOrUrgent.CounselingDate != null
                            ? "Có lịch Họp 3 Bên cần Phụ huynh xác nhận"
                            : "Cảnh báo học tập Mức 3 - Cần gia đình phối hợp",
                        Description: redOrUrgent.Message
                    ));
                }
                else
                {
                    var yellowAlert = openAlerts.FirstOrDefault(a =>
                        string.Equals(a.AlertType, "YELLOW", StringComparison.OrdinalIgnoreCase));
                    if (yellowAlert != null)
                    {
                        aiAlerts.Add(new("WARNING", "Cảnh báo nhắc nhở tiến độ học tập", yellowAlert.Message));
                    }
                }
            }

            if (aiAlerts.Count == 0)
            {
                if (metric != null && metric.ExamReadinessIndex >= 80)
                {
                    aiAlerts.Add(new(
                        Type: "SUCCESS",
                        Title: "Tiến độ học tập xuất sắc",
                        Description: $"{student.Name} duy trì chỉ số sẵn sàng thi ở mức cao ({metric.ExamReadinessIndex:F1}/100)."
                    ));
                }
                else if (studyHours < recommendedHours * 0.6)
                {
                    aiAlerts.Add(new(
                        Type: "WARNING",
                        Title: "Cần cải thiện thời lượng tự học",
                        Description: $"{student.Name} ghi nhận {studyHours:F1} giờ tự học tuần này (cam kết {recommendedHours:F1} giờ). Gia đình nên nhắc nhở và động viên con."
                    ));
                }
                else
                {
                    aiAlerts.Add(new(
                        Type: "INFO",
                        Title: "Đang duy trì tiến độ học tập",
                        Description: $"{student.Name} đang học tập đều đặn với chuỗi streak {currentStreak} ngày."
                    ));
                }
            }

            var resolvedCampusId = !string.IsNullOrWhiteSpace(student.CampusId)
                ? student.CampusId
                : (enrolledClass != null && enrolledClass.CampusId != Guid.Empty
                    ? enrolledClass.CampusId.ToString()
                    : null);

            var latestRoadmap = await _roadmapRepo.GetLatestByStudentIdAsync(studentId, ct);
            int resolvedTargetScore = student.TargetScore > 0
                ? student.TargetScore
                : (latestRoadmap?.TargetScore ?? 0);

            childrenList.Add(new ChildAnalyticsDto(
                StudentId: studentId,
                StudentName: student.Name,
                Grade: grade,
                School: school,
                TargetMajor: targetMajor,
                AssignedTeacherName: teacherName,
                TeacherContactPhone: teacherPhone,
                ExamReadiness: readinessDto,
                WeeklyDisciplines: disciplinesDto,
                AiParentAlerts: aiAlerts,
                CampusId: resolvedCampusId,
                RoadmapId: latestRoadmap?.RoadmapId,
                IsTeacherApproved: latestRoadmap?.IsTeacherApproved ?? false,
                ApprovedByTeacherId: latestRoadmap?.ApprovedByTeacherId,
                ApprovedAt: latestRoadmap?.ApprovedAt,
                TeacherKickoffNote: latestRoadmap?.TeacherKickoffNote,
                TargetScore: resolvedTargetScore
            ));
        }

        var response = new ParentDashboardResponseDto(parentId, childrenList);
        return Result<ParentDashboardResponseDto>.Success(response);
    }
}
