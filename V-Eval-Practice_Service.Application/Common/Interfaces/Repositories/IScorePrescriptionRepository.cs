using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;

/// <summary>
/// Repository quản lý danh sách từng chuyên đề Toa bù điểm 0/1 Knapsack nối sang RoadmapNodes P-L-A-R.
/// </summary>
public interface IScorePrescriptionRepository
{
    Task<List<ScorePrescription>> GetByPredictionIdAsync(Guid predictionId, CancellationToken ct = default);
    Task<ScorePrescription?> GetByPredictionAndSkillAsync(Guid predictionId, Guid skillId, CancellationToken ct = default);
    Task<List<ScorePrescription>> GetActiveByStudentAndSkillAsync(Guid studentId, Guid skillId, CancellationToken ct = default);
    Task<List<ScorePrescription>> GetActiveByStudentAndNodeAsync(Guid studentId, Guid roadmapNodeId, CancellationToken ct = default);
    Task AddRangeAsync(IEnumerable<ScorePrescription> items, CancellationToken ct = default);
    Task UpdateAsync(ScorePrescription item, CancellationToken ct = default);
    Task UpdateRangeAsync(IEnumerable<ScorePrescription> items, CancellationToken ct = default);
    Task SupersedeOpenForStudentAsync(Guid studentId, Guid exceptPredictionId, CancellationToken ct = default);
}
