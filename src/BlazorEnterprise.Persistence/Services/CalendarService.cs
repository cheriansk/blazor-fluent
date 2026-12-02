// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Persistence.Extensions;
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Shared.DataListTypes;
using BlazorEnterprise.Core.Domain.Calendar;
using BlazorEnterprise.Core.Dtos.Response;
using BlazorEnterprise.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlazorEnterprise.Persistence.Services;

public class CalendarService : ICalendarService
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IEnumerable<IWorkItemRollupProvider> _rollupProviders;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<CalendarService> _logger;

    public CalendarService(
        IDbContextFactory<AppDbContext> dbFactory,
        IEnumerable<IWorkItemRollupProvider> rollupProviders,
        ICurrentUser currentUser,
        ILogger<CalendarService> logger)
    {
        _dbFactory = dbFactory;
        _rollupProviders = rollupProviders;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<IReadOnlyList<CalendarItemDto>> GetProgramCalendarAsync(
        Guid tenantId,
        Guid programId,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        var query = _context.Calendars
            .AsNoTracking()
            .Where(c => c.ProgramId == programId && !c.IsDeleted &&
                        c.StartDate <= endUtc && (c.EndDate ?? c.StartDate) >= startUtc);

        if (tenantId != Guid.Empty)
        {
            query = query.Where(c => c.TenantId == tenantId);
        }

        var directEntries = await query.ToListAsync(ct);

        var directDtos = directEntries.Select(c => new CalendarItemDto
        {
            Id = c.Id,
            Title = c.Title,
            Description = c.Description ?? string.Empty,
            StartUtc = c.StartDate,
            EndUtc = c.EndDate ?? c.StartDate,
            IsAllDay = true,
            ItemCategory = c.EntryType.ToString(),
            PriorityOrCriticality = "Normal",
            Status = c.Status.ToString(),
            OwnerOrAssignee = c.OwnerEmails ?? string.Empty,
            OwnerEmails = c.OwnerEmails,
            Comments = c.Comments,
            ParentTimelineId = c.ParentTimelineId,
            ColorHex = "#0078d4",
            BadgeIcon = "Calendar",
            ScopeId = c.ProgramId,
            Level = TaskLevelEnum.Program
        }).ToList();

        var combinedRollups = new List<CalendarItemDto>();
        foreach (var provider in _rollupProviders)
        {
            var rollupItems = await provider.GetCalendarRollupItemsAsync(
                tenantId, TaskLevelEnum.Program, programId, null, startUtc, endUtc, ct);
            combinedRollups.AddRange(rollupItems);
        }

        return directDtos.Concat(combinedRollups)
            .OrderBy(i => i.StartUtc)
            .ThenBy(i => i.EndUtc)
            .ToList();
    }

    public async Task<IReadOnlyList<CalendarItemDto>> GetProjectCalendarAsync(
        Guid tenantId,
        Guid projectId,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        var query = _context.Calendars
            .AsNoTracking()
            .Where(c => c.ProjectId == projectId && !c.IsDeleted &&
                        c.StartDate <= endUtc && (c.EndDate ?? c.StartDate) >= startUtc);

        if (tenantId != Guid.Empty)
        {
            query = query.Where(c => c.TenantId == tenantId);
        }

        var directEntries = await query.ToListAsync(ct);

        var directDtos = directEntries.Select(c => new CalendarItemDto
        {
            Id = c.Id,
            Title = c.Title,
            Description = c.Description ?? string.Empty,
            StartUtc = c.StartDate,
            EndUtc = c.EndDate ?? c.StartDate,
            IsAllDay = true,
            ItemCategory = c.EntryType.ToString(),
            PriorityOrCriticality = "Normal",
            Status = c.Status.ToString(),
            OwnerOrAssignee = c.OwnerEmails ?? string.Empty,
            OwnerEmails = c.OwnerEmails,
            Comments = c.Comments,
            ParentTimelineId = c.ParentTimelineId,
            ColorHex = "#107c41",
            BadgeIcon = "Calendar",
            ScopeId = c.ProjectId,
            Level = TaskLevelEnum.Project
        }).ToList();

        var combinedRollups = new List<CalendarItemDto>();
        foreach (var provider in _rollupProviders)
        {
            var rollupItems = await provider.GetCalendarRollupItemsAsync(
                tenantId, TaskLevelEnum.Project, projectId, null, startUtc, endUtc, ct);
            combinedRollups.AddRange(rollupItems);
        }

        return directDtos.Concat(combinedRollups)
            .OrderBy(i => i.StartUtc)
            .ThenBy(i => i.EndUtc)
            .ToList();
    }

    public async Task<IReadOnlyList<CalendarItemDto>> GetUserCalendarAsync(
        Guid tenantId,
        string userId,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        Guid.TryParse(userId, out var userGuid);
        var directEntries = await _context.UserCalendars
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.UserId == userGuid && !c.IsDeleted &&
                        c.StartDate <= endUtc && (c.EndDate ?? c.StartDate) >= startUtc)
            .ToListAsync(ct);

        var directDtos = directEntries.Select(c => new CalendarItemDto
        {
            Id = c.Id,
            Title = c.Title,
            Description = c.Description ?? string.Empty,
            StartUtc = c.StartDate,
            EndUtc = c.EndDate ?? c.StartDate,
            DueDate = c.DueDate,
            IsAllDay = true,
            ItemCategory = c.EntryType.ToString(),
            PriorityOrCriticality = "Normal",
            Status = c.Status.ToString(),
            OwnerOrAssignee = c.OwnerEmails ?? string.Empty,
            OwnerEmails = c.OwnerEmails,
            Comments = c.Comments,
            ParentTimelineId = c.ParentTimelineId,
            ColorHex = "#8764b8",
            BadgeIcon = "Calendar",
            Level = TaskLevelEnum.User
        }).ToList();

        var combinedRollups = new List<CalendarItemDto>();
        foreach (var provider in _rollupProviders)
        {
            var rollupItems = await provider.GetCalendarRollupItemsAsync(
                tenantId, TaskLevelEnum.User, null, userId, startUtc, endUtc, ct);
            combinedRollups.AddRange(rollupItems);
        }

        return directDtos.Concat(combinedRollups)
            .OrderBy(i => i.StartUtc)
            .ThenBy(i => i.EndUtc)
            .ToList();
    }

    public async Task<IReadOnlyList<CalendarEntity>> GetProgramCalendarEntitiesAsync(
        Guid tenantId,
        Guid programId,
        bool forEdit = false,
        CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        var query = _context.Calendars
            .WithTracking(forEdit)
            .Where(c => c.ProgramId == programId && !c.IsDeleted);

        if (tenantId != Guid.Empty)
        {
            query = query.Where(c => c.TenantId == tenantId);
        }

        return await query.OrderBy(c => c.StartDate).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CalendarEntity>> GetProjectCalendarEntitiesAsync(
        Guid tenantId,
        Guid projectId,
        bool forEdit = false,
        CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        var query = _context.Calendars
            .WithTracking(forEdit)
            .Where(c => c.ProjectId == projectId && !c.IsDeleted);

        if (tenantId != Guid.Empty)
        {
            query = query.Where(c => c.TenantId == tenantId);
        }

        return await query.OrderBy(c => c.StartDate).ToListAsync(ct);
    }

    public async Task<Result<CalendarEntity>> CreateProgramCalendarEntryAsync(CalendarEntity entry, CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        try
        {
            var existing = await _context.Calendars.AsTracking().FirstOrDefaultAsync(c => c.Id == entry.Id, ct);
            if (existing != null)
            {
                existing.ProgramId = entry.ProgramId;
                existing.ParentTimelineId = entry.ParentTimelineId;
                existing.Title = entry.Title;
                existing.Description = entry.Description;
                existing.OwnerEmails = entry.OwnerEmails;
                existing.StartDate = entry.StartDate;
                existing.EndDate = entry.EndDate;
                existing.EntryType = entry.EntryType;
                existing.Status = entry.Status;
                existing.Comments = entry.Comments;
            }
            else
            {
                await _context.Calendars.AddAsync(entry, ct);
            }
            _context.IsTransactionScopeCommitAuthorized = true; try { await _context.SaveChangesAsync(ct); } finally { _context.IsTransactionScopeCommitAuthorized = false; }
            return Result<CalendarEntity>.Success(existing ?? entry);
        }
        catch (Exception ex)
        {
            if (_context.Entry(entry).State == EntityState.Added)
            {
                _context.Entry(entry).State = EntityState.Detached;
            }
            _logger.LogError(ex, "Failed to create program calendar entry for Program {ProgramId}", entry.ProgramId);
            return Result<CalendarEntity>.Failure($"Failed to create entry: {ex.Message}");
        }
    }

    public async Task<Result<CalendarEntity>> CreateProjectCalendarEntryAsync(CalendarEntity entry, CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        try
        {
            if (entry.ProgramId == null || entry.ProgramId == Guid.Empty)
            {
                var proj = await _context.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == entry.ProjectId, ct);
                if (proj?.ProgramId != null)
                {
                    entry.ProgramId = proj.ProgramId;
                }
            }

            var existing = await _context.Calendars.AsTracking().FirstOrDefaultAsync(c => c.Id == entry.Id, ct);
            if (existing != null)
            {
                existing.ProjectId = entry.ProjectId;
                existing.ParentProgramCalendarId = entry.ParentProgramCalendarId;
                existing.ProgramId = entry.ProgramId;
                existing.ParentTimelineId = entry.ParentTimelineId;
                existing.Title = entry.Title;
                existing.Description = entry.Description;
                existing.OwnerEmails = entry.OwnerEmails;
                existing.StartDate = entry.StartDate;
                existing.EndDate = entry.EndDate;
                existing.EntryType = entry.EntryType;
                existing.Status = entry.Status;
                existing.Comments = entry.Comments;
            }
            else
            {
                await _context.Calendars.AddAsync(entry, ct);
            }
            _context.IsTransactionScopeCommitAuthorized = true; try { await _context.SaveChangesAsync(ct); } finally { _context.IsTransactionScopeCommitAuthorized = false; }
            return Result<CalendarEntity>.Success(existing ?? entry);
        }
        catch (Exception ex)
        {
            if (_context.Entry(entry).State == EntityState.Added)
            {
                _context.Entry(entry).State = EntityState.Detached;
            }
            _logger.LogError(ex, "Failed to create project calendar entry for Project {ProjectId}", entry.ProjectId);
            return Result<CalendarEntity>.Failure($"Failed to create entry: {ex.Message}");
        }
    }

    public async Task<Result<UserCalendarEntity>> CreateUserCalendarEntryAsync(UserCalendarEntity entry, CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        try
        {
            await _context.UserCalendars.AddAsync(entry, ct);
            _context.IsTransactionScopeCommitAuthorized = true; try { await _context.SaveChangesAsync(ct); } finally { _context.IsTransactionScopeCommitAuthorized = false; }
            return Result<UserCalendarEntity>.Success(entry);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create user calendar entry for User {UserId}", entry.UserId);
            return Result<UserCalendarEntity>.Failure($"Failed to create entry: {ex.Message}");
        }
    }

    public async Task<Result<bool>> DeleteCalendarEntryAsync(Guid entryId, TaskLevelEnum level, CancellationToken ct = default)
    {
        await using var _context = await _dbFactory.CreateDbContextAsync(ct);
        try
        {
            if (level == TaskLevelEnum.Program || level == TaskLevelEnum.Project)
            {
                var entry = await _context.Calendars.AsTracking().FirstOrDefaultAsync(c => c.Id == entryId, ct);
                if (entry == null) return Result<bool>.Failure("Entry not found.");
                entry.IsDeleted = true;
                entry.DeletedAtUtc = DateTime.UtcNow;
                entry.DeletedBy = _currentUser.Email ?? _currentUser.UserId;
            }
            else if (level == TaskLevelEnum.User)
            {
                var entry = await _context.UserCalendars.AsTracking().FirstOrDefaultAsync(c => c.Id == entryId, ct);
                if (entry == null) return Result<bool>.Failure("Entry not found.");
                entry.IsDeleted = true;
                entry.DeletedAtUtc = DateTime.UtcNow;
                entry.DeletedBy = _currentUser.Email ?? _currentUser.UserId;
            }

            _context.IsTransactionScopeCommitAuthorized = true; try { await _context.SaveChangesAsync(ct); } finally { _context.IsTransactionScopeCommitAuthorized = false; }
            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete calendar entry {EntryId}", entryId);
            return Result<bool>.Failure($"Failed to delete entry: {ex.Message}");
        }
    }

    public async Task<Result<int>> SaveProgramCalendarScheduleAsync(
        Guid tenantId,
        Guid programId,
        IReadOnlyList<BlazorEnterprise.Core.Dtos.ProgramTimelineRowDto> timelineRows,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);

        if (context.Database.CurrentTransaction != null)
        {
            return await ExecuteSaveProgramCalendarScheduleAsync(context, tenantId, programId, timelineRows, ct);
        }

        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            try
            {
                var result = await ExecuteSaveProgramCalendarScheduleAsync(context, tenantId, programId, timelineRows, ct);
                if (result.Succeeded)
                {
                    await transaction.CommitAsync(ct);
                }
                else
                {
                    await transaction.RollbackAsync(ct);
                }
                return result;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Failed to persist Program Calendar schedule for Program {ProgramId}.", programId);
                return Result<int>.Failure($"Failed to persist program calendar: {ex.Message}");
            }
        });
    }

    private async Task<Result<int>> ExecuteSaveProgramCalendarScheduleAsync(
        AppDbContext context,
        Guid tenantId,
        Guid programId,
        IReadOnlyList<BlazorEnterprise.Core.Dtos.ProgramTimelineRowDto> timelineRows,
        CancellationToken ct)
    {
        var actingUser = !string.IsNullOrWhiteSpace(_currentUser.Email) ? _currentUser.Email : _currentUser.UserId ?? "system@local";
        var now = DateTime.UtcNow;

        var existingRows = await context.Calendars
            .AsTracking()
            .Where(c => c.TenantId == tenantId && c.ProgramId == programId && !c.IsDeleted)
            .ToListAsync(ct);

        var activeTimelineIds = new HashSet<Guid>();
        var activeMilestoneIds = new HashSet<Guid>();
        var rowsCommitted = 0;

        if (timelineRows != null)
        {
            foreach (var row in timelineRows)
            {
                var rowId = row.Id == Guid.Empty ? Guid.CreateVersion7() : row.Id;
                activeTimelineIds.Add(rowId);
                var rowStatus = row.Status.ToEnum(CalendarEntryStatusEnum.New);

                var existingTimeline = existingRows.FirstOrDefault(c => c.Id == rowId);
                if (existingTimeline != null)
                {
                    existingTimeline.Title = row.Title;
                    existingTimeline.StartDate = row.StartDate ?? now.Date;
                    existingTimeline.EndDate = row.EndDate;
                    existingTimeline.Status = rowStatus;
                    existingTimeline.Comments = row.Comments;
                    existingTimeline.Updated = now;
                    existingTimeline.UpdatedBy = actingUser;
                }
                else
                {
                    var newTimeline = new CalendarEntity
                    {
                        Id = rowId,
                        TenantId = tenantId,
                        ProgramId = programId,
                        Title = row.Title,
                        StartDate = row.StartDate ?? now.Date,
                        EndDate = row.EndDate,
                        Status = rowStatus,
                        Comments = row.Comments,
                        EntryType = CalendarEntryTypeEnum.Timeline,
                        Created = now,
                        CreatedBy = actingUser,
                        Updated = now,
                        UpdatedBy = actingUser
                    };
                    context.Calendars.Add(newTimeline);
                }
                rowsCommitted++;

                foreach (var m in row.Milestones ?? [])
                {
                    var milestoneId = m.Id == Guid.Empty ? Guid.CreateVersion7() : m.Id;
                    activeMilestoneIds.Add(milestoneId);
                    var mStatus = m.Status.ToEnum(CalendarEntryStatusEnum.New);

                    var existingMilestone = existingRows.FirstOrDefault(c => c.Id == milestoneId);
                    if (existingMilestone != null)
                    {
                        existingMilestone.ParentTimelineId = rowId;
                        existingMilestone.Title = m.Title;
                        existingMilestone.StartDate = m.StartDate ?? row.StartDate ?? now.Date;
                        existingMilestone.EndDate = m.EndDate ?? row.EndDate ?? now.Date;
                        existingMilestone.OwnerEmails = m.OwnerEmails;
                        existingMilestone.Status = mStatus;
                        existingMilestone.Comments = m.Comments;
                        existingMilestone.Updated = now;
                        existingMilestone.UpdatedBy = actingUser;
                    }
                    else
                    {
                        var newMilestone = new CalendarEntity
                        {
                            Id = milestoneId,
                            TenantId = tenantId,
                            ProgramId = programId,
                            ParentTimelineId = rowId,
                            Title = m.Title,
                            StartDate = m.StartDate ?? row.StartDate ?? now.Date,
                            EndDate = m.EndDate ?? row.EndDate ?? now.Date,
                            OwnerEmails = m.OwnerEmails,
                            Status = mStatus,
                            Comments = m.Comments,
                            EntryType = CalendarEntryTypeEnum.Milestone,
                            Created = now,
                            CreatedBy = actingUser,
                            Updated = now,
                            UpdatedBy = actingUser
                        };
                        context.Calendars.Add(newMilestone);
                    }
                    rowsCommitted++;
                }
            }
        }

        foreach (var entry in existingRows)
        {
            if (entry.EntryType == CalendarEntryTypeEnum.Timeline && !activeTimelineIds.Contains(entry.Id))
            {
                entry.IsDeleted = true;
                entry.DeletedAtUtc = now;
                entry.DeletedBy = actingUser;
            }
            else if (entry.EntryType == CalendarEntryTypeEnum.Milestone && !activeMilestoneIds.Contains(entry.Id))
            {
                entry.IsDeleted = true;
                entry.DeletedAtUtc = now;
                entry.DeletedBy = actingUser;
            }
        }

        context.IsTransactionScopeCommitAuthorized = true; try { await context.SaveChangesAsync(ct); } finally { context.IsTransactionScopeCommitAuthorized = false; }
        _logger.LogInformation("Saved Program {ProgramId} Calendar schedule. Committed {Count} rows.", programId, rowsCommitted);

        return Result<int>.Success(rowsCommitted);
    }

    public async Task<Result<int>> SaveProjectCalendarScheduleAsync(
        Guid tenantId,
        Guid projectId,
        Guid? programId,
        IReadOnlyList<BlazorEnterprise.Core.Dtos.ProjectPhaseDto> phases,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);

        if (context.Database.CurrentTransaction != null)
        {
            return await ExecuteSaveProjectCalendarScheduleAsync(context, tenantId, projectId, programId, phases, ct);
        }

        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            try
            {
                var result = await ExecuteSaveProjectCalendarScheduleAsync(context, tenantId, projectId, programId, phases, ct);
                if (result.Succeeded)
                {
                    await transaction.CommitAsync(ct);
                }
                else
                {
                    await transaction.RollbackAsync(ct);
                }
                return result;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Failed to persist Project Calendar schedule for Project {ProjectId}.", projectId);
                return Result<int>.Failure($"Failed to persist project calendar: {ex.Message}");
            }
        });
    }

    private async Task<Result<int>> ExecuteSaveProjectCalendarScheduleAsync(
        AppDbContext context,
        Guid tenantId,
        Guid projectId,
        Guid? programId,
        IReadOnlyList<BlazorEnterprise.Core.Dtos.ProjectPhaseDto> phases,
        CancellationToken ct)
    {
        var actingUser = !string.IsNullOrWhiteSpace(_currentUser.Email) ? _currentUser.Email : _currentUser.UserId ?? "system@local";
        var now = DateTime.UtcNow;

        var resolvedProgramId = programId ?? Guid.Empty;
        if (resolvedProgramId == Guid.Empty)
        {
            var proj = await context.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.TenantId == tenantId, ct);
            resolvedProgramId = proj?.ProgramId ?? Guid.Empty;
        }

        var existingRows = await context.Calendars
            .AsTracking()
            .Where(c => c.TenantId == tenantId && c.ProjectId == projectId && !c.IsDeleted)
            .ToListAsync(ct);

        var activePhaseIds = new HashSet<Guid>();
        var activeMilestoneIds = new HashSet<Guid>();
        var rowsCommitted = 0;

        if (phases != null)
        {
            foreach (var phase in phases)
            {
                var phaseId = phase.Id == Guid.Empty ? Guid.CreateVersion7() : phase.Id;
                activePhaseIds.Add(phaseId);
                var phaseStatus = phase.Status.ToEnum(CalendarEntryStatusEnum.New);

                var existingPhase = existingRows.FirstOrDefault(c => c.Id == phaseId);
                if (existingPhase != null)
                {
                    existingPhase.Title = phase.Title;
                    existingPhase.StartDate = phase.StartDate ?? now.Date;
                    existingPhase.EndDate = phase.EndDate;
                    existingPhase.Status = phaseStatus;
                    existingPhase.Comments = phase.Comments;
                    existingPhase.Updated = now;
                    existingPhase.UpdatedBy = actingUser;
                }
                else
                {
                    var newPhase = new CalendarEntity
                    {
                        Id = phaseId,
                        TenantId = tenantId,
                        ProjectId = projectId,
                        ProgramId = resolvedProgramId,
                        Title = phase.Title,
                        StartDate = phase.StartDate ?? now.Date,
                        EndDate = phase.EndDate,
                        Status = phaseStatus,
                        Comments = phase.Comments,
                        EntryType = CalendarEntryTypeEnum.Timeline,
                        Created = now,
                        CreatedBy = actingUser,
                        Updated = now,
                        UpdatedBy = actingUser
                    };
                    context.Calendars.Add(newPhase);
                }
                rowsCommitted++;

                foreach (var m in phase.Milestones ?? [])
                {
                    var milestoneId = m.Id == Guid.Empty ? Guid.CreateVersion7() : m.Id;
                    activeMilestoneIds.Add(milestoneId);
                    var mStatus = m.Status.ToEnum(CalendarEntryStatusEnum.New);

                    var existingMilestone = existingRows.FirstOrDefault(c => c.Id == milestoneId);
                    if (existingMilestone != null)
                    {
                        existingMilestone.ParentTimelineId = phaseId;
                        existingMilestone.Title = m.Title;
                        existingMilestone.StartDate = m.StartDate ?? phase.StartDate ?? now.Date;
                        existingMilestone.EndDate = m.EndDate ?? phase.EndDate ?? now.Date;
                        existingMilestone.OwnerEmails = m.OwnerEmails;
                        existingMilestone.Status = mStatus;
                        existingMilestone.Comments = m.Comments;
                        existingMilestone.Updated = now;
                        existingMilestone.UpdatedBy = actingUser;
                    }
                    else
                    {
                        var newMilestone = new CalendarEntity
                        {
                            Id = milestoneId,
                            TenantId = tenantId,
                            ProjectId = projectId,
                            ProgramId = resolvedProgramId,
                            ParentTimelineId = phaseId,
                            Title = m.Title,
                            StartDate = m.StartDate ?? phase.StartDate ?? now.Date,
                            EndDate = m.EndDate ?? phase.EndDate ?? now.Date,
                            OwnerEmails = m.OwnerEmails,
                            Status = mStatus,
                            Comments = m.Comments,
                            EntryType = CalendarEntryTypeEnum.Milestone,
                            Created = now,
                            CreatedBy = actingUser,
                            Updated = now,
                            UpdatedBy = actingUser
                        };
                        context.Calendars.Add(newMilestone);
                    }
                    rowsCommitted++;
                }
            }
        }

        foreach (var entry in existingRows)
        {
            if (entry.EntryType == CalendarEntryTypeEnum.Timeline && !activePhaseIds.Contains(entry.Id))
            {
                entry.IsDeleted = true;
                entry.DeletedAtUtc = now;
                entry.DeletedBy = actingUser;
            }
            else if (entry.EntryType == CalendarEntryTypeEnum.Milestone && !activeMilestoneIds.Contains(entry.Id))
            {
                entry.IsDeleted = true;
                entry.DeletedAtUtc = now;
                entry.DeletedBy = actingUser;
            }
        }

        context.IsTransactionScopeCommitAuthorized = true; try { await context.SaveChangesAsync(ct); } finally { context.IsTransactionScopeCommitAuthorized = false; }
        _logger.LogInformation("Saved Project {ProjectId} Calendar schedule. Committed {Count} rows.", projectId, rowsCommitted);

        return Result<int>.Success(rowsCommitted);
    }
}
