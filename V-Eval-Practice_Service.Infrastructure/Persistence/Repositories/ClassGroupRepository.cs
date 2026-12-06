using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using V_Eval_Practice_Service.Application.Common.Interfaces.Repositories;
using V_Eval_Practice_Service.Domain.Entities;

namespace V_Eval_Practice_Service.Infrastructure.Persistence.Repositories;

public class ClassGroupRepository : IClassGroupRepository
{
    private readonly PracticeDbContext _context;
    private readonly ILogger<ClassGroupRepository> _logger;

    public ClassGroupRepository(PracticeDbContext context, ILogger<ClassGroupRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ClassGroup>> GetGroupsByClassIdAsync(Guid classId, CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);
        return await _context.ClassGroups
            .Include(g => g.Members)
            .Where(g => g.ClassId == classId)
            .OrderBy(g => g.GroupName)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ClassGroup>> GetAssignedGroupsByStudentIdAsync(Guid studentId, CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);
        return await _context.ClassGroupMembers
            .AsNoTracking()
            .Include(m => m.Group)
                .ThenInclude(g => g!.Class)
            .Where(m => m.StudentId == studentId
                && m.Group != null
                && !string.IsNullOrWhiteSpace(m.Group.AssignedWorksheetId))
            .Select(m => m.Group!)
            .OrderByDescending(g => g.WorksheetAssignedAt ?? g.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<ClassGroup?> GetGroupByIdAsync(Guid groupId, CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);
        return await _context.ClassGroups
            .Include(g => g.Members)
            .FirstOrDefaultAsync(g => g.GroupId == groupId, ct);
    }

    public async Task CreateGroupsAsync(IEnumerable<ClassGroup> groups, CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);
        await _context.ClassGroups.AddRangeAsync(groups, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteGroupsByClassIdAsync(Guid classId, CancellationToken ct = default)
    {
        var existingGroups = await _context.ClassGroups
            .Where(g => g.ClassId == classId)
            .ToListAsync(ct);

        if (existingGroups.Count > 0)
        {
            _context.ClassGroups.RemoveRange(existingGroups);
            await _context.SaveChangesAsync(ct);
            _logger.LogInformation("Deleted {Count} old micro-groups for class {ClassId}", existingGroups.Count, classId);
        }
    }

    public async Task<bool> AssignWorksheetAsync(
        Guid groupId,
        string worksheetId,
        string worksheetTitle,
        CancellationToken ct = default)
    {
        var group = await _context.ClassGroups.FirstOrDefaultAsync(g => g.GroupId == groupId, ct);
        if (group == null)
            return false;

        group.AssignedWorksheetId = worksheetId;
        group.AssignedWorksheetTitle = worksheetTitle;
        group.WorksheetAssignedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);
        _logger.LogInformation("Assigned worksheet '{WorksheetTitle}' ({WorksheetId}) to micro-group {GroupId}",
            worksheetTitle, worksheetId, groupId);
        return true;
    }

    public async Task<bool> MoveMemberAsync(
        Guid classId,
        Guid studentId,
        Guid targetGroupId,
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        bool targetGroupExists = await _context.ClassGroups
            .AnyAsync(g => g.ClassId == classId && g.GroupId == targetGroupId, ct);
        if (!targetGroupExists) return false;

        var membership = await _context.ClassGroupMembers
            .Include(m => m.Group)
            .FirstOrDefaultAsync(m => m.StudentId == studentId && m.Group != null && m.Group.ClassId == classId, ct);
        if (membership == null) return false;

        if (membership.GroupId == targetGroupId) return true;

        membership.GroupId = targetGroupId;
        membership.JoinedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation("Moved student {StudentId} in class {ClassId} to micro-group {TargetGroupId}",
            studentId, classId, targetGroupId);
        return true;
    }

    public async Task<bool> SaveRemedialScheduleAsync(
        Guid groupId,
        string remedialScheduleJson,
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        var group = await _context.ClassGroups.FirstOrDefaultAsync(g => g.GroupId == groupId, ct);
        if (group == null) return false;

        group.RemedialScheduleJson = remedialScheduleJson;
        await _context.SaveChangesAsync(ct);
        _logger.LogInformation("Saved remedial schedule for micro-group {GroupId}", groupId);
        return true;
    }

    public async Task<IReadOnlyList<ClassGroup>> GetScheduledGroupsByTeacherIdAsync(
        Guid teacherId,
        Guid? classId = null,
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        var query = _context.ClassGroups
            .AsNoTracking()
            .Include(g => g.Class)
            .Include(g => g.Members)
            .Where(g => g.Class != null
                && !string.IsNullOrWhiteSpace(g.RemedialScheduleJson)
                && (teacherId == Guid.Empty || g.Class.TeacherId == teacherId));

        if (classId.HasValue && classId.Value != Guid.Empty)
        {
            query = query.Where(g => g.ClassId == classId.Value);
        }

        return await query
            .OrderByDescending(g => g.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ClassGroup>> GetScheduledGroupsByStudentIdAsync(
        Guid studentId,
        CancellationToken ct = default)
    {
        await PracticeFlow2SchemaEnsurer.EnsureInitializedAsync(_context, ct);

        return await _context.ClassGroupMembers
            .AsNoTracking()
            .Include(m => m.Group)
                .ThenInclude(g => g!.Class)
            .Include(m => m.Group)
                .ThenInclude(g => g!.Members)
            .Where(m => m.StudentId == studentId
                && m.Group != null
                && !string.IsNullOrWhiteSpace(m.Group.RemedialScheduleJson))
            .Select(m => m.Group!)
            .Distinct()
            .OrderByDescending(g => g.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        return await _context.SaveChangesAsync(ct);
    }
}
