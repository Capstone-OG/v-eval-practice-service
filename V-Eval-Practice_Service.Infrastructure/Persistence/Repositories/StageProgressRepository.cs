using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Infrastructure.Persistence.Repositories;

public class StageProgressRepository : IStageProgressRepository
{
    private readonly PracticeDbContext _context;

    public StageProgressRepository(PracticeDbContext _context)
    {
        this._context = _context;
    }

    public async Task<StageProgress?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await _context.StageProgresses
            .Include(s => s.AdaptiveAttempts)
            .Include(s => s.RoadmapNode)
                .ThenInclude(n => n!.Roadmap)
                    .ThenInclude(r => r.Nodes)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
    }

    public async Task<StageProgress?> GetByStudentAndNodeAsync(Guid studentId, Guid roadmapNodeId, CancellationToken ct = default)
    {
        return await _context.StageProgresses
            .Include(s => s.AdaptiveAttempts)
            .Include(s => s.RoadmapNode)
                .ThenInclude(n => n!.Roadmap)
            .Where(s => s.StudentId == studentId && s.RoadmapNodeId == roadmapNodeId)
            .OrderByDescending(s => s.AttemptNo)
            .ThenByDescending(s => s.UpdatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<StageProgress>> GetByStudentAndNodeIdsAsync(
        Guid studentId,
        IEnumerable<Guid> roadmapNodeIds,
        CancellationToken ct = default)
    {
        var ids = roadmapNodeIds.ToList();
        if (ids.Count == 0) return Array.Empty<StageProgress>();

        var rows = await _context.StageProgresses
            .AsNoTracking()
            .Where(s => s.StudentId == studentId && ids.Contains(s.RoadmapNodeId))
            .OrderByDescending(s => s.AttemptNo)
            .ThenByDescending(s => s.UpdatedAt)
            .ToListAsync(ct);

        // Chỉ trả về lượt học mới nhất của mỗi chặng để giữ an toàn cho ToDictionary(RoadmapNodeId)
        return rows
            .GroupBy(s => s.RoadmapNodeId)
            .Select(g => g.First())
            .ToList();
    }

    public async Task AddAsync(StageProgress progress, CancellationToken ct = default)
    {
        await _context.StageProgresses.AddAsync(progress, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(StageProgress progress, CancellationToken ct = default)
    {
        progress.UpdatedAt = DateTime.UtcNow;
        if (_context.Entry(progress).State == EntityState.Detached)
        {
            _context.StageProgresses.Attach(progress);
        }
        _context.Entry(progress).State = EntityState.Modified;
        await _context.SaveChangesAsync(ct);
    }

    public async Task AddAttemptAsync(AdaptiveQuizAttempt attempt, CancellationToken ct = default)
    {
        await _context.AdaptiveQuizAttempts.AddAsync(attempt, ct);
        await _context.SaveChangesAsync(ct);
    }
}
