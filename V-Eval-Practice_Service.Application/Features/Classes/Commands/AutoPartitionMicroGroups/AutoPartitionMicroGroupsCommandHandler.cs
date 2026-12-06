using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Features.Classes.Commands.AutoPartitionMicroGroups;

public class AutoPartitionMicroGroupsCommandHandler : IRequestHandler<AutoPartitionMicroGroupsCommand, Result<AutoPartitionMicroGroupsResponseDto>>
{
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly IClassGroupRepository _classGroupRepository;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly IClassMicroClusterer _microClusterer;
    private readonly IClassHeatmapRepository? _classHeatmapRepository;
    private readonly ILogger<AutoPartitionMicroGroupsCommandHandler> _logger;

    public AutoPartitionMicroGroupsCommandHandler(
        IClassEnrollmentRepository classEnrollmentRepository,
        IClassGroupRepository classGroupRepository,
        ILearningProfileRepository learningProfileRepository,
        IContentGrpcClient contentGrpcClient,
        IIdentityGrpcClient identityGrpcClient,
        IClassMicroClusterer microClusterer,
        ILogger<AutoPartitionMicroGroupsCommandHandler> logger,
        IClassHeatmapRepository? classHeatmapRepository = null)
    {
        _classEnrollmentRepository = classEnrollmentRepository;
        _classGroupRepository = classGroupRepository;
        _learningProfileRepository = learningProfileRepository;
        _contentGrpcClient = contentGrpcClient;
        _identityGrpcClient = identityGrpcClient;
        _microClusterer = microClusterer;
        _logger = logger;
        _classHeatmapRepository = classHeatmapRepository;
    }

    public async Task<Result<AutoPartitionMicroGroupsResponseDto>> Handle(
        AutoPartitionMicroGroupsCommand request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Bắt đầu tự động phân chia nhóm vi mô (3 - 5 bạn) cho lớp {ClassId}", request.ClassId);

        // 1. Kiểm tra lớp học tồn tại & quyền phụ trách của giảng viên
        var targetClass = await _classEnrollmentRepository.GetClassByIdAsync(request.ClassId, cancellationToken);
        if (targetClass == null)
        {
            return Result<AutoPartitionMicroGroupsResponseDto>.Failure(
                Error.NotFound("Class.NotFound", $"Không tìm thấy lớp học với ID {request.ClassId}."));
        }

        if (request.IsTeacherOnly && request.RequestingTeacherId.HasValue
            && (!targetClass.TeacherId.HasValue || targetClass.TeacherId.Value != request.RequestingTeacherId.Value))
        {
            return Result<AutoPartitionMicroGroupsResponseDto>.Failure(
                Error.Forbidden("Class.Forbidden", "Bạn chỉ có quyền phân nhóm học tập cho các lớp học được phân công phụ trách."));
        }

        // 2. Lấy danh sách học sinh đang ghi danh trong lớp (lọc theo TargetStudentIds nếu có)
        var enrollments = await _classEnrollmentRepository.GetEnrollmentsByClassIdAsync(request.ClassId, cancellationToken);
        var studentIds = enrollments.Select(e => e.StudentId).Distinct().ToList();

        if (request.TargetStudentIds is { Count: > 0 })
        {
            var targetSet = request.TargetStudentIds.ToHashSet();
            var filteredIds = studentIds.Where(id => targetSet.Contains(id)).ToList();
            if (filteredIds.Count > 0)
            {
                studentIds = filteredIds;
            }
        }

        bool hasExplicitFocus = (request.FocusSkillId.HasValue && request.FocusSkillId.Value != Guid.Empty)
            || !string.IsNullOrWhiteSpace(request.FocusSkillName);

        if (studentIds.Count == 0 || (!hasExplicitFocus && studentIds.Count < 3))
        {
            return Result<AutoPartitionMicroGroupsResponseDto>.Failure(
                Error.Validation("Class.InsufficientStudents",
                    $"Lớp '{targetClass.Name}' hiện chỉ có {studentIds.Count} học sinh. Cần tối thiểu 3 học sinh để phân nhóm học tập vi mô (3 - 5 bạn/bàn)."));
        }

        // Lấy họ tên học sinh thật & chuyên môn giảng viên từ Identity Service qua gRPC
        var studentNames = new Dictionary<Guid, string>();
        try
        {
            studentNames = await _identityGrpcClient.GetStudentNamesAsync(studentIds, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể kết nối gRPC Identity Service để lấy họ tên học sinh.");
        }

        string? teacherSpecialty = await MicroGroupDomainHelper.TryGetTeacherSpecialtyAsync(
            _identityGrpcClient, targetClass.TeacherId, _logger, cancellationToken);

        // 3. Nạp cây kỹ năng từ Content Service qua gRPC (ánh xạ tên kỹ năng và mã miền chuẩn hóa)
        var (skillNameMap, skillDomainMap) = await MicroGroupDomainHelper.TryLoadSkillMapsAsync(
            _contentGrpcClient, _logger, cancellationToken);

        // Xác định đúng Miền / Môn học của lớp & giảng viên (ví dụ DOM_LANG cho lớp Sử dụng Ngôn ngữ)
        string? effectiveDomainCode = MicroGroupDomainHelper.ResolveEffectiveDomainCode(
            request.DomainCode,
            targetClass,
            teacherSpecialty,
            request.FocusSkillId,
            skillDomainMap
        );

        // 4. Nạp ma trận điểm P(Lt) thực tế theo đúng tập chuyên đề trên Heatmap của lớp (fallback LearningProfiles nếu lớp mới chưa có Heatmap)
        var (profilesByStudent, allowedClassSkillIds) = await MicroGroupDomainHelper.LoadScopedClassSkillProfilesAsync(
            request.ClassId,
            studentIds,
            effectiveDomainCode,
            skillDomainMap,
            _learningProfileRepository,
            _classHeatmapRepository,
            cancellationToken);

        // 5. Chuẩn bị hồ sơ kỹ năng cho thuật toán phân nhóm vi mô (đồng bộ 100% nguồn dữ liệu với Heatmap)
        var studentProfileItems = new List<StudentSkillProfileItem>();
        int targetSlot = MicroGroupDomainHelper.GetDomainSlotIndex(effectiveDomainCode);

        foreach (var sId in studentIds)
        {
            var item = new StudentSkillProfileItem { StudentId = sId };

            var scopedProfiles = profilesByStudent.TryGetValue(sId, out var sProfs)
                ? sProfs
                : new List<LearningProfile>();

            if (scopedProfiles.Count > 0)
            {
                var langList = new List<double>();
                var mathList = new List<double>();
                var natList = new List<double>();
                var socList = new List<double>();

                foreach (var p in scopedProfiles)
                {
                    item.SkillScores[p.SkillId] = p.MasteryScore;

                    if (skillDomainMap.TryGetValue(p.SkillId, out var dCode))
                    {
                        switch (dCode)
                        {
                            case StudentKMeansClusterer.CodeLang: langList.Add(p.MasteryScore); break;
                            case StudentKMeansClusterer.CodeMath: mathList.Add(p.MasteryScore); break;
                            case StudentKMeansClusterer.CodeNatSci: natList.Add(p.MasteryScore); break;
                            case StudentKMeansClusterer.CodeSocSci: socList.Add(p.MasteryScore); break;
                        }
                    }
                }

                if (targetSlot >= 0)
                {
                    item.DomainFeatures = new[] { 0.0, 0.0, 0.0, 0.0 };
                    item.DomainFeatures[targetSlot] = Math.Round(scopedProfiles.Average(p => p.MasteryScore), 4);
                }
                else
                {
                    item.DomainFeatures[0] = langList.Count > 0 ? langList.Average() : 0.50;
                    item.DomainFeatures[1] = mathList.Count > 0 ? mathList.Average() : 0.50;
                    item.DomainFeatures[2] = natList.Count > 0 ? natList.Average() : 0.50;
                    item.DomainFeatures[3] = socList.Count > 0 ? socList.Average() : 0.50;
                }
            }
            else if (targetSlot >= 0)
            {
                item.DomainFeatures = new[] { 0.0, 0.0, 0.0, 0.0 };
                item.DomainFeatures[targetSlot] = 0.50;
            }
            else
            {
                item.DomainFeatures = new[] { 0.50, 0.50, 0.50, 0.50 };
            }

            studentProfileItems.Add(item);
        }

        // 6. Chạy thuật toán phân nhóm vi mô (đảm bảo 3 <= size <= 5 và đúng chuyên đề trong miền)
        int prefSize = request.PreferredGroupSize ?? 4;
        var partitionResults = _microClusterer.Partition(
            studentProfileItems,
            skillNameMap,
            prefSize,
            targetDomainCode: effectiveDomainCode,
            focusSkillId: request.FocusSkillId,
            focusSkillName: request.FocusSkillName
        );

        // 7. Xóa các nhóm cũ của lớp này (nếu có) và tạo mới
        await _classGroupRepository.DeleteGroupsByClassIdAsync(request.ClassId, cancellationToken);

        var newClassGroups = new List<ClassGroup>();
        foreach (var pRes in partitionResults)
        {
            var group = new ClassGroup
            {
                GroupId = Guid.NewGuid(),
                ClassId = request.ClassId,
                GroupName = pRes.GroupName,
                FocusArea = pRes.FocusArea,
                CommonWeakSkillIds = JsonSerializer.Serialize(pRes.WeakSkillIds.Select(id => id.ToString())),
                RecommendedWorksheetTitle = pRes.RecommendedWorksheetTitle,
                CreatedAt = DateTime.UtcNow
            };

            foreach (var stId in pRes.StudentIds)
            {
                group.Members.Add(new ClassGroupMember
                {
                    GroupMemberId = Guid.NewGuid(),
                    GroupId = group.GroupId,
                    StudentId = stId,
                    JoinedAt = DateTime.UtcNow
                });
            }

            newClassGroups.Add(group);
        }

        await _classGroupRepository.CreateGroupsAsync(newClassGroups, cancellationToken);
        _logger.LogInformation("Đã phân chia thành công {GroupCount} nhóm vi mô cho lớp '{ClassName}' ({TotalStudents} học sinh)",
            newClassGroups.Count, targetClass.Name, studentIds.Count);

        // 8. Đóng gói DTO phản hồi với họ tên học sinh thật, tên kỹ năng & mastery đúng theo Heatmap của lớp
        var groupDtos = MicroGroupDomainHelper.BuildGroupDtos(
            newClassGroups,
            studentNames,
            profilesByStudent,
            skillNameMap,
            skillDomainMap,
            effectiveDomainCode,
            allowedClassSkillIds
        );

        var response = new AutoPartitionMicroGroupsResponseDto(
            ClassId: targetClass.ClassId,
            ClassName: targetClass.Name,
            TotalStudents: studentIds.Count,
            TotalGroups: groupDtos.Count,
            Groups: groupDtos,
            Message: $"Tự động phân chia thành công {groupDtos.Count} nhóm học tập vi mô (3 - 5 bạn/nhóm) theo điểm nghẽn kiến thức tương đồng."
        );

        return Result<AutoPartitionMicroGroupsResponseDto>.Success(response);
    }
}
