using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Infrastructure.Persistence.Repositories;

public class ScorePrescriptionRepository : IScorePrescriptionRepository
{
    private readonly PracticeDbContext _context;

    public ScorePrescriptionRepository(PracticeDbContext context)
    {
        _context = context;
    }

    public async Task<List<ScorePrescription>> GetByPredictionIdAsync(Guid predictionId, CancellationToken ct = default)
    {
        return await _context.ScorePrescriptions
            .Where(p => p.PredictionId == predictionId)
            .OrderBy(p => p.PriorityRank)
            .ToListAsync(ct);
    }

    public async Task<ScorePrescription?> GetByPredictionAndSkillAsync(Guid predictionId, Guid skillId, CancellationToken ct = default)
    {
        return await _context.ScorePrescriptions
            .FirstOrDefaultAsync(p => p.PredictionId == predictionId && p.SkillId == skillId, ct);
    }

    public async Task<List<ScorePrescription>> GetActiveByStudentAndSkillAsync(Guid studentId, Guid skillId, CancellationToken ct = default)
    {
        return await _context.ScorePrescriptions
            .Where(p => p.StudentId == studentId
                        && p.SkillId == skillId
                        && p.Status != "RESOLVED"
                        && p.Status != "SUPERSEDED")
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<List<ScorePrescription>> GetActiveByStudentAndNodeAsync(Guid studentId, Guid roadmapNodeId, CancellationToken ct = default)
    {
        return await _context.ScorePrescriptions
            .Where(p => p.StudentId == studentId
                        && p.RoadmapNodeId == roadmapNodeId
                        && p.Status != "RESOLVED"
                        && p.Status != "SUPERSEDED")
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task AddRangeAsync(IEnumerable<ScorePrescription> items, CancellationToken ct = default)
    {
        var list = items.ToList();
        if (list.Count == 0) return;
        await _context.ScorePrescriptions.AddRangeAsync(list, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(ScorePrescription item, CancellationToken ct = default)
    {
        _context.ScorePrescriptions.Update(item);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateRangeAsync(IEnumerable<ScorePrescription> items, CancellationToken ct = default)
    {
        var list = items.ToList();
        if (list.Count == 0) return;
        _context.ScorePrescriptions.UpdateRange(list);
        await _context.SaveChangesAsync(ct);
    }

    public async Task SupersedeOpenForStudentAsync(Guid studentId, Guid exceptPredictionId, CancellationToken ct = default)
    {
        var openItems = await _context.ScorePrescriptions
            .Where(p => p.StudentId == studentId
                        && p.PredictionId != exceptPredictionId
                        && p.Status != "RESOLVED"
                        && p.Status != "SUPERSEDED")
            .ToListAsync(ct);

        if (openItems.Count == 0) return;
        foreach (var item in openItems)
        {
            item.Status = "SUPERSEDED";
        }
        await _context.SaveChangesAsync(ct);
    }
}
