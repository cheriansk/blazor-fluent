// [NEED-HUMAN-REVIEW]
using System.Globalization;
using System.Text.Json;
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Calendar;
using BlazorEnterprise.Core.Domain.Imports;
using BlazorEnterprise.Core.Dtos;
using BlazorEnterprise.Core.Events.Imports;
using BlazorEnterprise.Persistence.Context;
using BlazorEnterprise.Shared.Common;
using BlazorEnterprise.Shared.Contracts.Engine.Transforms;
using BlazorEnterprise.Shared.DataListTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlazorEnterprise.Jobs.FileImports.Committers;

/// <summary>
/// Domain committer for CalendarEntity records.
/// Emits validated calendar rows into <see cref="IVersioningService"/> as an Open FileImport draft
/// so the importing user can review Added/Modified/Missing rows and finalize via Overwrite All or Merge 1-by-1.
/// </summary>
public sealed class CalendarBatchDomainCommitter : IBatchDomainCommitter
{
    private readonly IVersioningService _versioningService;
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly ILogger<CalendarBatchDomainCommitter> _logger;

    public CalendarBatchDomainCommitter(
        IVersioningService versioningService,
        IDbContextFactory<AppDbContext> dbFactory,
        ILogger<CalendarBatchDomainCommitter> logger)
    {
        _versioningService = versioningService;
        _dbFactory = dbFactory;
        _logger = logger;
    }

    public bool CanCommit(string targetEntityName) =>
        string.Equals(targetEntityName, "CalendarEntity", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(targetEntityName, "CalendarEntity", StringComparison.OrdinalIgnoreCase);

    public async Task<Result<int>> CommitProcessedRowsAsync(
        ImportFileEntity file,
        IReadOnlyList<ProcessedDomainRowDto> rows,
        FileImportBatchJobEvent jobEvent,
        CancellationToken ct = default)
    {
        if (file.TenantId != jobEvent.TenantId)
        {
            _logger.LogCritical("Zero-Trust Security Violation: File TenantId '{FileTenant}' does not match JobEvent TenantId '{JobTenant}'. Commit rejected.",
                file.TenantId, jobEvent.TenantId);
            return Result<int>.Failure("Zero-Trust Security Violation: Cross-tenant commit detected.");
        }

        await using var _dbContext = await _dbFactory.CreateDbContextAsync(ct);

        var isProgram = rows.Any(r => string.Equals(r.TargetEntityName, "CalendarEntity", StringComparison.OrdinalIgnoreCase));

        if (isProgram)
        {
            // Resolve ProgramId from ProgramCode on rows or Project.ProgramId
            Guid resolvedProgramId = Guid.Empty;
            var explicitCode = rows.FirstOrDefault(r => r.DomainProperties.TryGetValue("ProgramCode", out var code) && !string.IsNullOrWhiteSpace(code))
                ?.DomainProperties["ProgramCode"];

            if (!string.IsNullOrWhiteSpace(explicitCode))
            {
                var program = await _dbContext.Programs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.TenantId == file.TenantId && p.Code == explicitCode && !p.IsDeleted, ct);
                if (program != null)
                {
                    resolvedProgramId = program.Id;
                }
            }

            if (resolvedProgramId == Guid.Empty)
            {
                var project = await _dbContext.Projects
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.TenantId == file.TenantId && p.Id == file.ProjectId && !p.IsDeleted, ct);
                resolvedProgramId = project?.ProgramId ?? Guid.Empty;
            }

            if (resolvedProgramId == Guid.Empty)
            {
                _logger.LogError("Unable to resolve ProgramId for ProgramCalendar batch import. FileId={FileId}.", file.Id);
                return Result<int>.Failure("Unable to resolve target Program for ProgramCalendar batch. Specify ProgramCode or ensure the active Project is linked to a Program.");
            }

            // Reconstruct ProgramTimelineRowDto list and emit as an Open FileImport draft
            var timelineRows = BuildProgramTimelineRows(rows);
            var draftInputs = BuildDraftInputsFromProgramTimelines(timelineRows);

            var draftResult = await _versioningService.CreateDraftAsync(
                tenantId: file.TenantId,
                featureType: VersionedFeatureTypeEnum.ProgramCalendar,
                scopeLevel: TaskLevelEnum.Program,
                source: VersionedSourceEnum.FileImport,
                name: null,
                rows: draftInputs,
                programId: resolvedProgramId,
                projectId: null,
                sourceImportFileId: file.Id,
                ct: ct);

            return draftResult.Succeeded
                ? Result<int>.Success(draftInputs.Count)
                : Result<int>.Failure(draftResult.Errors);
        }
        else
        {
            // Project Calendar
            var project = await _dbContext.Projects
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == file.TenantId && p.Id == file.ProjectId && !p.IsDeleted, ct);

            if (project == null)
            {
                _logger.LogError("Project {ProjectId} not found for ProjectCalendar import. FileId={FileId}.", file.ProjectId, file.Id);
                return Result<int>.Failure($"Project '{file.ProjectId}' was not found in tenant '{file.TenantId}'.");
            }

            var phases = BuildProjectPhases(rows);
            var draftInputs = BuildDraftInputsFromProjectPhases(phases);

            var draftResult = await _versioningService.CreateDraftAsync(
                tenantId: file.TenantId,
                featureType: VersionedFeatureTypeEnum.ProjectCalendar,
                scopeLevel: TaskLevelEnum.Project,
                source: VersionedSourceEnum.FileImport,
                name: null,
                rows: draftInputs,
                programId: project.ProgramId,
                projectId: project.Id,
                sourceImportFileId: file.Id,
                ct: ct);

            return draftResult.Succeeded
                ? Result<int>.Success(draftInputs.Count)
                : Result<int>.Failure(draftResult.Errors);
        }
    }

    private static List<DraftRowInputDto> BuildDraftInputsFromProgramTimelines(IReadOnlyList<ProgramTimelineRowDto> timelines)
    {
        var inputs = new List<DraftRowInputDto>();
        foreach (var t in timelines)
        {
            var timelineRowId = t.Id == Guid.Empty ? Guid.CreateVersion7() : t.Id;
            inputs.Add(new DraftRowInputDto
            {
                RowId = timelineRowId,
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    t.Title,
                    StartDate = t.StartDate?.ToString("O"),
                    EndDate = t.EndDate?.ToString("O"),
                    EntryType = CalendarEntryTypeEnum.Timeline.ToString(),
                    t.Status,
                    t.Comments
                })
            });

            foreach (var m in t.Milestones ?? [])
            {
                inputs.Add(new DraftRowInputDto
                {
                    RowId = m.Id == Guid.Empty ? Guid.CreateVersion7() : m.Id,
                    ParentDraftRowId = timelineRowId,
                    EntityType = nameof(CalendarEntity),
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        m.Title,
                        StartDate = (m.StartDate ?? t.StartDate)?.ToString("O"),
                        EndDate = (m.EndDate ?? t.EndDate)?.ToString("O"),
                        EntryType = CalendarEntryTypeEnum.Milestone.ToString(),
                        m.Status,
                        m.OwnerEmails,
                        m.Comments
                    })
                });
            }
        }
        return inputs;
    }

    private static List<DraftRowInputDto> BuildDraftInputsFromProjectPhases(IReadOnlyList<ProjectPhaseDto> phases)
    {
        var inputs = new List<DraftRowInputDto>();
        foreach (var p in phases)
        {
            var phaseRowId = p.Id == Guid.Empty ? Guid.CreateVersion7() : p.Id;
            inputs.Add(new DraftRowInputDto
            {
                RowId = phaseRowId,
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    p.Title,
                    StartDate = p.StartDate?.ToString("O"),
                    EndDate = p.EndDate?.ToString("O"),
                    EntryType = CalendarEntryTypeEnum.Timeline.ToString(),
                    p.Status,
                    p.Comments
                })
            });

            foreach (var m in p.Milestones ?? [])
            {
                inputs.Add(new DraftRowInputDto
                {
                    RowId = m.Id == Guid.Empty ? Guid.CreateVersion7() : m.Id,
                    ParentDraftRowId = phaseRowId,
                    EntityType = nameof(CalendarEntity),
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        m.Title,
                        StartDate = (m.StartDate ?? p.StartDate)?.ToString("O"),
                        EndDate = (m.EndDate ?? p.EndDate)?.ToString("O"),
                        EntryType = CalendarEntryTypeEnum.Milestone.ToString(),
                        m.Status,
                        m.OwnerEmails,
                        m.Comments
                    })
                });
            }
        }
        return inputs;
    }

    private static List<ProgramTimelineRowDto> BuildProgramTimelineRows(IReadOnlyList<ProcessedDomainRowDto> rows)
    {
        var timelines = new List<ProgramTimelineRowDto>();
        var timelineMap = new Dictionary<Guid, ProgramTimelineRowDto>();

        foreach (var r in rows)
        {
            r.DomainProperties.TryGetValue("EntryType", out var entryType);
            r.DomainProperties.TryGetValue("Title", out var title);
            r.DomainProperties.TryGetValue("StartDateUtc", out var startStr);
            r.DomainProperties.TryGetValue("EndDateUtc", out var endStr);
            r.DomainProperties.TryGetValue("Status", out var status);
            r.DomainProperties.TryGetValue("Comments", out var comments);

            DateTime? start = DateTime.TryParse(startStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var s) ? s : null;
            DateTime? end = DateTime.TryParse(endStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var e) ? e : null;

            if (string.Equals(entryType, "Timeline", StringComparison.OrdinalIgnoreCase))
            {
                var timeline = new ProgramTimelineRowDto
                {
                    Id = r.SourceRowId,
                    Title = title ?? "Untitled Timeline",
                    StartDate = start,
                    EndDate = end,
                    Status = status ?? "New",
                    Comments = comments,
                    Milestones = []
                };
                timelines.Add(timeline);
                timelineMap[r.SourceRowId] = timeline;
            }
            else // Milestone
            {
                r.DomainProperties.TryGetValue("OwnerEmails", out var ownerEmails);
                r.DomainProperties.TryGetValue("ParentTimelineSourceRowId", out var parentRowIdStr);

                var milestone = new ProgramMilestoneDto
                {
                    Id = r.SourceRowId,
                    Title = title ?? "Untitled Milestone",
                    StartDate = start,
                    EndDate = end,
                    OwnerEmails = ownerEmails ?? string.Empty,
                    Status = status ?? "New",
                    Comments = comments
                };

                if (!string.IsNullOrWhiteSpace(parentRowIdStr) &&
                    Guid.TryParse(parentRowIdStr, out var parentGuid) &&
                    timelineMap.TryGetValue(parentGuid, out var parentTimeline))
                {
                    milestone.ParentTimelineId = parentTimeline.Id;
                    parentTimeline.Milestones.Add(milestone);
                }
                else if (timelines.Count > 0)
                {
                    // Fallback to the latest timeline
                    var last = timelines[^1];
                    milestone.ParentTimelineId = last.Id;
                    last.Milestones.Add(milestone);
                }
            }
        }

        return timelines;
    }

    private static List<ProjectPhaseDto> BuildProjectPhases(IReadOnlyList<ProcessedDomainRowDto> rows)
    {
        var phases = new List<ProjectPhaseDto>();
        var phaseMap = new Dictionary<Guid, ProjectPhaseDto>();

        foreach (var r in rows)
        {
            r.DomainProperties.TryGetValue("EntryType", out var entryType);
            r.DomainProperties.TryGetValue("Title", out var title);
            r.DomainProperties.TryGetValue("StartDateUtc", out var startStr);
            r.DomainProperties.TryGetValue("EndDateUtc", out var endStr);
            r.DomainProperties.TryGetValue("Status", out var status);
            r.DomainProperties.TryGetValue("Comments", out var comments);

            DateTime? start = DateTime.TryParse(startStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var s) ? s : null;
            DateTime? end = DateTime.TryParse(endStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var e) ? e : null;

            if (string.Equals(entryType, "Timeline", StringComparison.OrdinalIgnoreCase))
            {
                var phase = new ProjectPhaseDto
                {
                    Id = r.SourceRowId,
                    Title = title ?? "Untitled Phase",
                    StartDate = start,
                    EndDate = end,
                    Status = status ?? "New",
                    Comments = comments,
                    Milestones = []
                };
                phases.Add(phase);
                phaseMap[r.SourceRowId] = phase;
            }
            else // Milestone
            {
                r.DomainProperties.TryGetValue("OwnerEmails", out var ownerEmails);
                r.DomainProperties.TryGetValue("ParentTimelineSourceRowId", out var parentRowIdStr);

                var milestone = new ProjectMilestoneDto
                {
                    Id = r.SourceRowId,
                    Title = title ?? "Untitled Milestone",
                    StartDate = start,
                    EndDate = end,
                    OwnerEmails = ownerEmails ?? string.Empty,
                    Status = status ?? "New",
                    Comments = comments
                };

                if (!string.IsNullOrWhiteSpace(parentRowIdStr) &&
                    Guid.TryParse(parentRowIdStr, out var parentGuid) &&
                    phaseMap.TryGetValue(parentGuid, out var parentPhase))
                {
                    milestone.ParentTimelineId = parentPhase.Id;
                    parentPhase.Milestones.Add(milestone);
                }
                else if (phases.Count > 0)
                {
                    var last = phases[^1];
                    milestone.ParentTimelineId = last.Id;
                    last.Milestones.Add(milestone);
                }
            }
        }

        return phases;
    }
}
