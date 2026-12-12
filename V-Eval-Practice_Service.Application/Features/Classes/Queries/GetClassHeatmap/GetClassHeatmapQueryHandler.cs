using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Graph;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Queries.GetClassHeatmap;

public class GetClassHeatmapQueryHandler : IRequestHandler<GetClassHeatmapQuery, Result<ClassHeatmapResponseDto>>
{
    private readonly IClassHeatmapRepository _heatmapRepo;
    private readonly IStudentActivityRepository _activityRepo;
    private readonly IClassHeatmapCacheService _cacheService;
    private readonly IClassHeatmapAggregatorService _aggregatorService;
    private readonly IIdentityGrpcClient _identityGrpcClient;
    private readonly IContentGrpcClient _contentGrpcClient;
    private readonly ILearningProfileRepository _learningProfileRepository;
    private readonly ILogger<GetClassHeatmapQueryHandler> _logger;

    public GetClassHeatmapQueryHandler(
        IClassHeatmapRepository heatmapRepo,
        IStudentActivityRepository activityRepo,
        IClassHeatmapCacheService cacheService,
        IClassHeatmapAggregatorService aggregatorService,
        IIdentityGrpcClient identityGrpcClient,
        IContentGrpcClient contentGrpcClient,
        ILearningProfileRepository learningProfileRepository,
        ILogger<GetClassHeatmapQueryHandler> logger)
    {
        _heatmapRepo = heatmapRepo;
        _activityRepo = activityRepo;
        _cacheService = cacheService;
        _aggregatorService = aggregatorService;
        _identityGrpcClient = identityGrpcClient;
        _contentGrpcClient = contentGrpcClient;
        _learningProfileRepository = learningProfileRepository;
        _logger = logger;
    }

    public async Task<Result<ClassHeatmapResponseDto>> Handle(GetClassHeatmapQuery request, CancellationToken ct)
    {
        // 1. Kiểm tra lớp học tồn tại và nạp cây kỹ năng để chuẩn hóa miền (không phụ thuộc cứng dữ liệu cũ)
        var classEntity = await _heatmapRepo.GetClassByIdAsync(request.ClassId, ct);
        if (classEntity == null)
        {
            return Result<ClassHeatmapResponseDto>.Failure(
                Error.NotFound("Class.NotFound", $"Không tìm thấy lớp học với ID {request.ClassId}."));
        }

        var (skillNameMap, skillDomainMap) = await MicroGroupDomainHelper.TryLoadSkillMapsAsync(
            _contentGrpcClient, _logger, ct);

        string? teacherSpecialty = string.IsNullOrWhiteSpace(classEntity.DomainCode)
            ? await MicroGroupDomainHelper.TryGetTeacherSpecialtyAsync(_identityGrpcClient, classEntity.TeacherId, _logger, ct)
            : null;

        string? effectiveDomainCode = MicroGroupDomainHelper.ResolveEffectiveDomainCode(
            request.DomainCode,
            classEntity,
            teacherSpecialty,
            null,
            skillDomainMap
        );

        string cacheKey = $"heatmap:v4:{request.ClassId}:{effectiveDomainCode ?? "all"}";

        // 2. Kiểm tra bộ đệm Cache (< 300ms) khi không có bộ lọc động minMastery
        if (!request.MinMastery.HasValue)
        {
            var cached = await _cacheService.GetAsync<ClassHeatmapResponseDto>(cacheKey, ct);
            if (cached != null)
            {
                bool hasMaskedNames = cached.Rows.Any(r => r.StudentName.StartsWith("Học sinh #"));
                bool hasCrossDomainColumns = !string.IsNullOrWhiteSpace(effectiveDomainCode)
                    && skillDomainMap.Count > 0
                    && cached.Columns.Any(c => skillDomainMap.TryGetValue(c.SkillId, out var canonicalDom)
                        && !string.Equals(canonicalDom, effectiveDomainCode, StringComparison.OrdinalIgnoreCase));

                if (!hasMaskedNames && !hasCrossDomainColumns)
                {
                    _logger.LogInformation("[Heatmap] Trả kết quả từ bộ đệm Cache cho Lớp {ClassId} (Key: {Key}).", request.ClassId, cacheKey);
                    return Result<ClassHeatmapResponseDto>.Success(cached);
                }
            }
        }

        // 3. Lấy dữ liệu tổng hợp cột (ClassHeatmapSummary) & lọc theo đúng miền chuẩn từ Taxonomy
        var summaries = await _heatmapRepo.GetSummariesByClassIdAsync(request.ClassId, ct);
        if (!summaries.Any())
        {
            _logger.LogInformation("[Heatmap] Chưa có bảng tổng hợp, thực thi quét tổng hợp trực tiếp cho Lớp {ClassId}...", request.ClassId);
            await _aggregatorService.AggregateClassHeatmapAsync(request.ClassId, ct);
            summaries = await _heatmapRepo.GetSummariesByClassIdAsync(request.ClassId, ct);
        }

        string ResolveCanonicalDomain(Guid skillId, string? storedDomain) =>
            skillDomainMap.TryGetValue(skillId, out var mapped)
                ? mapped
                : (MicroGroupDomainHelper.NormalizeDomainCode(storedDomain) ?? storedDomain ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(effectiveDomainCode))
        {
            summaries = summaries
                .Where(s => string.Equals(
                    ResolveCanonicalDomain(s.SkillId, s.DomainCode),
                    effectiveDomainCode,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // 4. Lấy danh sách học sinh ghi danh và các ô ma trận nhiệt thực tế (bổ sung từ LearningProfiles nếu thiếu)
        var enrollments = await _heatmapRepo.GetClassEnrollmentsAsync(request.ClassId, ct);
        var cells = await _heatmapRepo.GetHeatmapsByClassIdAsync(request.ClassId, null, ct);
        if (!string.IsNullOrWhiteSpace(effectiveDomainCode))
        {
            cells = cells
                .Where(c => string.Equals(
                    ResolveCanonicalDomain(c.SkillId, c.DomainCode),
                    effectiveDomainCode,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var studentIds = enrollments.Select(e => e.StudentId).Distinct().ToList();
        var enrolledSet = studentIds.ToHashSet();
        var summaryBySkill = summaries.ToDictionary(s => s.SkillId, s => s);

        // Đồng bộ bổ sung đầy đủ điểm thật từ LearningProfiles (kể cả chuyên đề chưa có dòng ClassHeatmapSummary)
        if (studentIds.Count > 0)
        {
            var profiles = await _learningProfileRepository.GetByStudentIdsAsync(studentIds, ct);
            var existingPairs = cells.Select(c => (c.StudentId, c.SkillId)).ToHashSet();

            foreach (var prof in profiles)
            {
                if (!enrolledSet.Contains(prof.StudentId))
                    continue;

                string domCode = ResolveCanonicalDomain(prof.SkillId, null);
                if (!string.IsNullOrWhiteSpace(effectiveDomainCode)
                    && !string.Equals(domCode, effectiveDomainCode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string skName = skillNameMap.TryGetValue(prof.SkillId, out var mappedName) && !string.IsNullOrWhiteSpace(mappedName)
                    ? mappedName
                    : (summaryBySkill.TryGetValue(prof.SkillId, out var existingSum) ? existingSum.SkillName : "Chuyên đề");

                if (!existingPairs.Contains((prof.StudentId, prof.SkillId)))
                {
                    cells.Add(new Domain.Entities.ClassSkillHeatmap
                    {
                        ClassId = request.ClassId,
                        StudentId = prof.StudentId,
                        SkillId = prof.SkillId,
                        SkillName = skName,
                        DomainCode = domCode,
                        PltValue = Math.Clamp(prof.MasteryScore, 0.0, 1.0),
                        MasteryLevel = prof.MasteryScore < 0.30 ? "CRITICAL" : prof.MasteryScore < 0.50 ? "WEAK" : prof.MasteryScore < 0.70 ? "DEVELOPING" : "MASTERED",
                        LastAssessmentType = "LEARNING_PROFILE",
                        UpdatedAt = prof.LastUpdated
                    });
                    existingPairs.Add((prof.StudentId, prof.SkillId));
                }

                if (!summaryBySkill.ContainsKey(prof.SkillId))
                {
                    var dynamicSummary = new Domain.Entities.ClassHeatmapSummary
                    {
                        ClassId = request.ClassId,
                        SkillId = prof.SkillId,
                        SkillName = skName,
                        DomainCode = domCode,
                        AveragePlt = Math.Clamp(prof.MasteryScore, 0.0, 1.0),
                        StrugglingCount = prof.MasteryScore < 0.50 ? 1 : 0,
                        TotalStudents = 1,
                        StrugglingRate = prof.MasteryScore < 0.50 ? 1.0 : 0.0,
                        StdDevPlt = 0.0,
                        AlertStatus = prof.MasteryScore < 0.70 ? "WARNING_AMBER" : "SAFE_GREEN",
                        IsBimodal = false,
                        CalculatedAt = prof.LastUpdated
                    };
                    summaries.Add(dynamicSummary);
                    summaryBySkill[prof.SkillId] = dynamicSummary;
                }
            }
        }

        var cellsBySkill = cells
            .Where(c => enrolledSet.Contains(c.StudentId))
            .GroupBy(c => c.SkillId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 5. Tính toán nhất quán cột & cảnh báo sư phạm trực tiếp trên các ô thực tế
        // Chuyên đề mới chỉ có 1–2 em chạm tới (< max(2, 25% sĩ số)) chưa đủ độ phủ để báo động đỏ cấp lớp hay chiếm Top Trọng tâm yếu
        int enrolledCount = enrollments.Count;
        int minSampleForClassAlert = enrolledCount >= 4
            ? Math.Max(2, (int)Math.Ceiling(enrolledCount * 0.25))
            : Math.Min(2, enrolledCount);

        var evaluatedColumns = new List<(HeatmapColumnDto Column, bool HasSufficientSample, int StrugglingCount)>();
        var pedagogicalAlerts = new List<PedagogicalAlertDto>();

        foreach (var s in summaries)
        {
            string resolvedDomain = ResolveCanonicalDomain(s.SkillId, s.DomainCode);
            string resolvedName = skillNameMap.TryGetValue(s.SkillId, out var mappedName) && !string.IsNullOrWhiteSpace(mappedName)
                ? mappedName
                : s.SkillName;

            double avgPlt = s.AveragePlt;
            int strugglingCount = s.StrugglingCount;
            double strugglingRate = s.StrugglingRate;
            bool isBimodal = s.IsBimodal;
            string alertStatus = s.AlertStatus;
            bool hasSufficientSample = false;

            if (cellsBySkill.TryGetValue(s.SkillId, out var skillCells) && skillCells.Count > 0)
            {
                var plts = skillCells.Select(c => c.PltValue).ToList();
                hasSufficientSample = plts.Count >= minSampleForClassAlert;
                avgPlt = Math.Round(plts.Average(), 4);
                strugglingCount = plts.Count(p => p < 0.50);
                strugglingRate = Math.Round((double)strugglingCount / plts.Count, 4);
                double variance = plts.Sum(p => Math.Pow(p - avgPlt, 2)) / plts.Count;
                double stdDev = Math.Round(Math.Sqrt(variance), 4);
                isBimodal = hasSufficientSample && stdDev >= 0.28 && strugglingRate >= 0.30;

                if (!hasSufficientSample)
                {
                    alertStatus = (strugglingCount > 0 || avgPlt < 0.70) ? "WARNING_AMBER" : "SAFE_GREEN";
                }
                else
                {
                    alertStatus = (strugglingRate >= 0.40 || avgPlt < 0.50)
                        ? "CRITICAL_RED"
                        : (strugglingRate >= 0.20 || avgPlt < 0.70 ? "WARNING_AMBER" : "SAFE_GREEN");
                }
            }
            else
            {
                isBimodal = false;
                alertStatus = "SAFE_GREEN";
            }

            evaluatedColumns.Add((
                Column: new HeatmapColumnDto(
                    SkillId: s.SkillId,
                    SkillName: resolvedName,
                    DomainCode: resolvedDomain,
                    ClassAveragePlt: avgPlt,
                    AlertStatus: alertStatus,
                    IsBimodal: isBimodal
                ),
                HasSufficientSample: hasSufficientSample,
                StrugglingCount: strugglingCount
            ));

            if (hasSufficientSample && (alertStatus == "CRITICAL_RED" || strugglingRate >= 0.40))
            {
                pedagogicalAlerts.Add(new PedagogicalAlertDto(
                    SkillId: s.SkillId,
                    SkillName: resolvedName,
                    DomainCode: resolvedDomain,
                    StrugglingRate: strugglingRate,
                    StrugglingCount: strugglingCount,
                    AveragePlt: avgPlt,
                    AlertLevel: alertStatus,
                    SuggestedAction: isBimodal
                        ? "Phát hiện phân hóa 2 cực: Khuyến nghị phân nhóm vi mô 3-5 bạn để kèm riêng và giao bài phân hóa."
                        : "Tổ chức buổi Live Q&A chuyên đề 30 - 45 phút để chữa lại dạng bài này."
                ));
            }
        }

        var columns = evaluatedColumns
            .OrderByDescending(x => x.HasSufficientSample)
            .ThenByDescending(x => x.Column.AlertStatus == "CRITICAL_RED")
            .ThenByDescending(x => x.Column.IsBimodal)
            .ThenByDescending(x => x.Column.AlertStatus == "WARNING_AMBER")
            .ThenByDescending(x => x.StrugglingCount)
            .ThenBy(x => x.Column.ClassAveragePlt)
            .Select(x => x.Column)
            .ToList();

        pedagogicalAlerts = pedagogicalAlerts
            .OrderByDescending(a => a.StrugglingCount)
            .ThenByDescending(a => a.StrugglingRate)
            .ToList();

        // 6. Dựng hàng học sinh
        var cellsByStudent = cells.GroupBy(c => c.StudentId).ToDictionary(g => g.Key, g => g.ToList());
        var studentNames = await _identityGrpcClient.GetStudentNamesAsync(studentIds, ct);

        var rows = new List<HeatmapRowDto>();

        foreach (var enrollment in enrollments)
        {
            var studentId = enrollment.StudentId;
            cellsByStudent.TryGetValue(studentId, out var studentCellsList);
            studentCellsList ??= new List<Domain.Entities.ClassSkillHeatmap>();

            if (request.MinMastery.HasValue)
            {
                studentCellsList = studentCellsList.Where(c => c.PltValue >= request.MinMastery.Value).ToList();
            }

            var cellDtos = studentCellsList.Select(c => new HeatmapCellDto(
                SkillId: c.SkillId,
                Plt: c.PltValue,
                MasteryLevel: c.MasteryLevel,
                LastUpdated: c.UpdatedAt
            )).ToList();

            int weakCount = studentCellsList.Count(c => c.PltValue < 0.50);
            string riskStatus = weakCount >= 2
                ? "HIGH_RISK"
                : (weakCount == 1 ? "MEDIUM_RISK" : "SAFE");

            double avgPlt = studentCellsList.Any()
                ? Math.Round(studentCellsList.Average(c => c.PltValue), 2)
                : 0.50;

            string studentName = studentNames.TryGetValue(studentId, out var resolvedName) && !string.IsNullOrWhiteSpace(resolvedName)
                ? resolvedName
                : $"Học sinh #{studentId.ToString()[..6].ToUpper()}";

            rows.Add(new HeatmapRowDto(
                StudentId: studentId,
                StudentName: studentName,
                AvatarUrl: null,
                ThetaScore: avgPlt,
                RiskStatus: riskStatus,
                SkillCells: cellDtos
            ));
        }

        var response = new ClassHeatmapResponseDto(
            ClassId: request.ClassId,
            ClassName: classEntity.Name ?? "Lớp học Cơ sở V-Eval",
            TotalStudents: enrollments.Count,
            LastAggregatedAt: summaries.FirstOrDefault()?.CalculatedAt ?? DateTime.UtcNow,
            PedagogicalAlerts: pedagogicalAlerts,
            Columns: columns,
            Rows: rows
        );

        // 7. Lưu vào Cache nếu không có filter động minMastery (TTL: 20 phút)
        if (!request.MinMastery.HasValue)
        {
            await _cacheService.SetAsync(cacheKey, response, TimeSpan.FromMinutes(20), ct);
        }

        return Result<ClassHeatmapResponseDto>.Success(response);
    }
}
