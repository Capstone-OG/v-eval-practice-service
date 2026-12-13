using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Analytics.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Analytics.Queries.GetCampusComparativeHeatmap;

public class GetCampusComparativeHeatmapQueryHandler : IRequestHandler<GetCampusComparativeHeatmapQuery, Result<CampusComparativeHeatmapResponseDto>>
{
    private readonly IClassHeatmapRepository _heatmapRepo;
    private readonly ILogger<GetCampusComparativeHeatmapQueryHandler> _logger;

    public GetCampusComparativeHeatmapQueryHandler(
        IClassHeatmapRepository heatmapRepo,
        ILogger<GetCampusComparativeHeatmapQueryHandler> logger)
    {
        _heatmapRepo = heatmapRepo;
        _logger = logger;
    }

    public async Task<Result<CampusComparativeHeatmapResponseDto>> Handle(GetCampusComparativeHeatmapQuery request, CancellationToken ct)
    {
        var campusId = request.CampusId;
        _logger.LogInformation("[Campus Heatmap] Bắt đầu tổng hợp số liệu so sánh cấp cơ sở cho Campus {CampusId}...", campusId);

        var classes = await _heatmapRepo.GetClassesByCampusIdAsync(campusId, ct);

        var domains = new List<(string Code, string Name)>
        {
            ("DOM_LANG", "Sử dụng Ngôn ngữ"),
            ("DOM_MATH", "Toán & Tư duy Logic"),
            ("DOM_NAT_SCI", "Khoa học Tự nhiên"),
            ("DOM_SOC_SCI", "Khoa học Xã hội")
        };

        var classComparisons = new List<ClassComparisonDto>();

        foreach (var c in classes)
        {
            int studentCount = await _heatmapRepo.GetClassStudentCountAsync(c.ClassId, ct);

            var summaries = await _heatmapRepo.GetSummariesByClassIdAsync(c.ClassId, ct);

            var domainMasteries = new List<ClassDomainMasteryDto>();
            foreach (var (code, _) in domains)
            {
                var domainSummaries = summaries.Where(s => s.DomainCode == code).ToList();
                double avgPlt = domainSummaries.Any()
                    ? Math.Round(domainSummaries.Average(s => s.AveragePlt), 2)
                    : 0.0;

                double strugglingRate = domainSummaries.Any()
                    ? Math.Round(domainSummaries.Average(s => s.StrugglingRate), 2)
                    : 0.0;

                domainMasteries.Add(new ClassDomainMasteryDto(code, avgPlt, strugglingRate));
            }

            bool hasAnySummary = summaries.Any();
            string riskLevel = "SAFE";
            if (hasAnySummary && domainMasteries.Any(d => d.StrugglingRate >= 0.25 || (d.AveragePlt > 0 && d.AveragePlt < 0.60)))
            {
                riskLevel = "HIGH_RISK";
            }
            else if (hasAnySummary && domainMasteries.Any(d => d.StrugglingRate >= 0.15 || (d.AveragePlt > 0 && d.AveragePlt < 0.70)))
            {
                riskLevel = "MEDIUM_RISK";
            }

            classComparisons.Add(new ClassComparisonDto(
                ClassId: c.ClassId,
                ClassName: c.Name,
                TeacherName: "Chưa phân công",
                TotalStudents: studentCount,
                DomainMasteries: domainMasteries,
                OverallRiskLevel: riskLevel
            ));
        }

        // Tính trung bình toàn cơ sở cho 4 phân môn từ dữ liệu thực tế
        var domainAverages = domains.Select(d =>
        {
            var allClassDomainMasteries = classComparisons
                .SelectMany(comp => comp.DomainMasteries)
                .Where(m => m.DomainCode == d.Code && m.AveragePlt > 0)
                .ToList();

            double avg = allClassDomainMasteries.Any()
                ? Math.Round(allClassDomainMasteries.Average(m => m.AveragePlt) * 100.0, 1)
                : 0.0;

            return new DomainAverageDto(d.Code, d.Name, avg);
        }).ToList();

        var response = new CampusComparativeHeatmapResponseDto(
            CampusId: campusId,
            CampusName: "Cơ sở Đào tạo V-Eval",
            TotalClasses: classComparisons.Count,
            LastUpdated: DateTime.UtcNow,
            DomainAverages: domainAverages,
            ClassComparisons: classComparisons
        );

        return Result<CampusComparativeHeatmapResponseDto>.Success(response);
    }
}
