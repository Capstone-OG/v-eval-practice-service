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

namespace V_Eval_Practice_Service.Application.Features.Classes.Queries.GetClassMicroGroups;

public class GetClassMicroGroupsQueryHandler : IRequestHandler<GetClassMicroGroupsQuery, Result<List<ClassMicroGroupDto>>>
{
    private readonly IClassGroupRepository _classGroupRepository;
    private readonly IClassEnrollmentRepository _classEnrollmentRepository;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly IClassHeatmapRepository? _classHeatmapRepository;
    private readonly ILogger<GetClassMicroGroupsQueryHandler> _logger;

    public GetClassMicroGroupsQueryHandler(
        IClassGroupRepository classGroupRepository,
        IClassEnrollmentRepository classEnrollmentRepository,
        IIdentityGrpcClient identityGrpcClient,
        IContentGrpcClient contentGrpcClient,
        ILearningProfileRepository learningProfileRepository,
        ILogger<GetClassMicroGroupsQueryHandler> logger,
        IClassHeatmapRepository? classHeatmapRepository = null)
    {
        _classGroupRepository = classGroupRepository;
        _classEnrollmentRepository = classEnrollmentRepository;
        _identityGrpcClient = identityGrpcClient;
        _contentGrpcClient = contentGrpcClient;
        _learningProfileRepository = learningProfileRepository;
        _logger = logger;
        _classHeatmapRepository = classHeatmapRepository;
    }

    public async Task<Result<List<ClassMicroGroupDto>>> Handle(
        GetClassMicroGroupsQuery request,
        CancellationToken cancellationToken)
    {
        var targetClass = await _classEnrollmentRepository.GetClassByIdAsync(request.ClassId, cancellationToken);
        if (targetClass == null)
        {
            return Result<List<ClassMicroGroupDto>>.Failure(
                Error.NotFound("Class.NotFound", $"Không tìm thấy lớp học với ID {request.ClassId}."));
        }

        var groups = await _classGroupRepository.GetGroupsByClassIdAsync(request.ClassId, cancellationToken);

        // Thu thập toàn bộ ID học sinh trong các nhóm để nạp tên thật từ Identity Service
        var studentIds = groups.SelectMany(g => g.Members.Select(m => m.StudentId)).Distinct().ToList();
        var studentNames = new Dictionary<Guid, string>();
        if (studentIds.Count > 0)
        {
            try
            {
                studentNames = await _identityGrpcClient.GetStudentNamesAsync(studentIds, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể lấy tên học sinh từ Identity qua gRPC trong GetClassMicroGroups.");
            }
        }

        string? teacherSpecialty = await MicroGroupDomainHelper.TryGetTeacherSpecialtyAsync(
            _identityGrpcClient, targetClass.TeacherId, _logger, cancellationToken);

        // Nạp cây kỹ năng để ánh xạ ID kỹ năng sang tên thật & lọc đúng miền phụ trách
        var (skillNameMap, skillDomainMap) = await MicroGroupDomainHelper.TryLoadSkillMapsAsync(
            _contentGrpcClient, _logger, cancellationToken);

        string? effectiveDomainCode = MicroGroupDomainHelper.ResolveEffectiveDomainCode(
            null,
            targetClass,
            teacherSpecialty,
            null,
            skillDomainMap
        );

        // Nạp hồ sơ năng lực thực tế đồng bộ theo Heatmap lớp để hiển thị đúng % độ làm chủ
        var (profilesByStudent, allowedClassSkillIds) = await MicroGroupDomainHelper.LoadScopedClassSkillProfilesAsync(
            request.ClassId,
            studentIds,
            effectiveDomainCode,
            skillDomainMap,
            _learningProfileRepository,
            _classHeatmapRepository,
            cancellationToken);

        var dtos = MicroGroupDomainHelper.BuildGroupDtos(
            groups,
            studentNames,
            profilesByStudent,
            skillNameMap,
            skillDomainMap,
            effectiveDomainCode,
            allowedClassSkillIds
        );

        return Result<List<ClassMicroGroupDto>>.Success(dtos);
    }
}
