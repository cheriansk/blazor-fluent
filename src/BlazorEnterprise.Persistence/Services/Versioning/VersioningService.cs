// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Calendar;
using BlazorEnterprise.Core.Domain.Versioning;
using BlazorEnterprise.Core.Dtos.Response;
using BlazorEnterprise.Persistence.Context;
using BlazorEnterprise.Shared.DataListTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlazorEnterprise.Persistence.Services.Versioning;

/// <summary>
/// Draft-area versioning engine managing VersionedHeaderEntity and VersionedRowEntity lifecycles.
/// Uses Guidewire-style IEntityMatcher and IEntityCopier driven by allowlist JSON merge profiles.
/// </summary>
public sealed class VersioningService : IVersioningService
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IMergeProfileProvider _profileProvider;
    private readonly IEntityMatcher<CalendarEntity> _calendarMatcher;
    private readonly IEntityCopier<CalendarEntity> _calendarCopier;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ILogger<VersioningService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public VersioningService(
        IDbContextFactory<AppDbContext> dbFactory,
        IMergeProfileProvider profileProvider,
        IEntityMatcher<CalendarEntity> calendarMatcher,
        IEntityCopier<CalendarEntity> calendarCopier,
        ICurrentUser currentUser,
        IDateTimeProvider dateTimeProvider,
        ILogger<VersioningService> logger)
    {
        _dbFactory = dbFactory;
        _profileProvider = profileProvider;
        _calendarMatcher = calendarMatcher;
        _calendarCopier = calendarCopier;
        _currentUser = currentUser;
        _dateTimeProvider = dateTimeProvider;
        _logger = logger;
    }

    public async Task<VersionedHeaderSummaryDto?> GetOpenDraftAsync(
        Guid tenantId,
        VersionedFeatureTypeEnum featureType,
        Guid? programId = null,
        Guid? projectId = null,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var header = await context.VersionedHeaders
            .AsNoTracking()
            .FirstOrDefaultAsync(h =>
                h.TenantId == tenantId &&
                h.FeatureType == featureType &&
                h.ProgramId == programId &&
                h.ProjectId == projectId &&
                h.Status == VersionedHeaderStatusEnum.Open &&
                !h.IsDeleted, ct);

        if (header == null) return null;
        return await BuildHeaderSummaryAsync(context, header, ct);
    }

    public async Task<Result<VersionedHeaderSummaryDto>> CreateDraftAsync(
        Guid tenantId,
        VersionedFeatureTypeEnum featureType,
        TaskLevelEnum scopeLevel,
        VersionedSourceEnum source,
        string? name = null,
        IReadOnlyList<DraftRowInputDto>? rows = null,
        Guid? programId = null,
        Guid? projectId = null,
        Guid? sourceImportFileId = null,
        Guid? sourceStagedImportId = null,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);

        var existingOpen = await context.VersionedHeaders
            .AsNoTracking()
            .AnyAsync(h =>
                h.TenantId == tenantId &&
                h.FeatureType == featureType &&
                h.ProgramId == programId &&
                h.ProjectId == projectId &&
                h.Status == VersionedHeaderStatusEnum.Open &&
                !h.IsDeleted, ct);

        if (existingOpen)
        {
            return Result<VersionedHeaderSummaryDto>.Failure(
                "An open draft already exists for this scope. Finalize or discard the current open draft before creating a new one.");
        }

        var maxVer = await context.VersionedHeaders
            .AsNoTracking()
            .Where(h =>
                h.TenantId == tenantId &&
                h.FeatureType == featureType &&
                h.ProgramId == programId &&
                h.ProjectId == projectId)
            .Select(h => (int?)h.VerNum)
            .MaxAsync(ct) ?? 0;

        var ownerUserId = _currentUser.IsAuthenticated
            ? (!string.IsNullOrWhiteSpace(_currentUser.Email) ? _currentUser.Email : _currentUser.UserId)
            : "system@local";

        var header = new VersionedHeaderEntity
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            ProgramId = programId,
            ProjectId = projectId,
            FeatureType = featureType,
            ScopeLevel = scopeLevel,
            Source = source,
            SourceImportFileId = sourceImportFileId,
            SourceStagedImportId = sourceStagedImportId,
            VerNum = maxVer + 1,
            Name = name,
            OwnerUserId = ownerUserId,
            Status = VersionedHeaderStatusEnum.Open
        };

        context.VersionedHeaders.Add(header);

        if (featureType is VersionedFeatureTypeEnum.ProgramCalendar or VersionedFeatureTypeEnum.ProjectCalendar)
        {
            await PopulateCalendarDraftRowsAsync(context, header, rows, ct);
        }

        context.IsTransactionScopeCommitAuthorized = true;
        try
        {
            await context.SaveChangesAsync(ct);
        }
        finally
        {
            context.IsTransactionScopeCommitAuthorized = false;
        }

        var summary = await BuildHeaderSummaryAsync(context, header, ct);
        return Result<VersionedHeaderSummaryDto>.Success(summary);
    }

    public async Task<Result<int>> SaveDraftRowsAsync(
        Guid versionedHeaderId,
        IReadOnlyList<DraftRowInputDto> rows,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var header = await context.VersionedHeaders
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == versionedHeaderId && !h.IsDeleted, ct);

        if (header == null) return Result<int>.Failure("Draft header not found.");
        if (header.Status != VersionedHeaderStatusEnum.Open)
            return Result<int>.Failure("Only Open drafts can be edited.");

        var existingRows = await context.VersionedRows
            .AsTracking()
            .Where(r => r.VersionedHeaderId == versionedHeaderId && !r.IsDeleted)
            .ToListAsync(ct);

        var existingById = existingRows.ToDictionary(r => r.Id);
        var updatedCount = 0;

        foreach (var input in rows)
        {
            if (input.RowId.HasValue && existingById.TryGetValue(input.RowId.Value, out var existing))
            {
                existing.PayloadJson = input.PayloadJson;
                existing.ChangeType = existing.DomainRowId.HasValue
                    ? VersionedRowChangeTypeEnum.Modified
                    : VersionedRowChangeTypeEnum.Added;
                updatedCount++;
            }
            else
            {
                var newRowId = input.RowId ?? Guid.CreateVersion7();
                var newRow = new VersionedRowEntity
                {
                    Id = newRowId,
                    TenantId = header.TenantId,
                    ProgramId = header.ProgramId,
                    ProjectId = header.ProjectId,
                    VersionedHeaderId = header.Id,
                    EntityType = input.EntityType,
                    DomainRowId = input.DomainRowId,
                    ParentVersionedRowId = input.ParentDraftRowId,
                    ChangeType = input.DomainRowId.HasValue
                        ? VersionedRowChangeTypeEnum.Modified
                        : VersionedRowChangeTypeEnum.Added,
                    PayloadJson = input.PayloadJson,
                    RelId = newRowId,
                    VerNum = header.VerNum,
                    ParentRowId = Guid.Empty
                };
                context.VersionedRows.Add(newRow);
                updatedCount++;
            }
        }

        context.IsTransactionScopeCommitAuthorized = true;
        try
        {
            await context.SaveChangesAsync(ct);
        }
        finally
        {
            context.IsTransactionScopeCommitAuthorized = false;
        }

        return Result<int>.Success(updatedCount);
    }

    public async Task<IReadOnlyList<VersionedRowDiffDto>> GetDraftRowDiffsAsync(
        Guid versionedHeaderId,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var header = await context.VersionedHeaders
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == versionedHeaderId && !h.IsDeleted, ct);

        if (header == null) return [];

        var draftRows = await context.VersionedRows
            .AsNoTracking()
            .Where(r => r.VersionedHeaderId == versionedHeaderId && !r.IsDeleted)
            .OrderBy(r => r.ParentVersionedRowId.HasValue ? 1 : 0)
            .ThenBy(r => r.Created)
            .ToListAsync(ct);

        if (header.FeatureType is VersionedFeatureTypeEnum.ProgramCalendar or VersionedFeatureTypeEnum.ProjectCalendar)
        {
            var profile = _profileProvider.GetProfile(nameof(CalendarEntity));
            var domainIds = draftRows.Where(r => r.DomainRowId.HasValue).Select(r => r.DomainRowId!.Value).Distinct().ToList();
            var liveMap = await context.Calendars
                .AsNoTracking()
                .Where(c => domainIds.Contains(c.Id) && !c.IsDeleted)
                .ToDictionaryAsync(c => c.Id, ct);

            var results = new List<VersionedRowDiffDto>(draftRows.Count);
            foreach (var row in draftRows)
            {
                using var doc = JsonDocument.Parse(row.PayloadJson);
                var decisions = ParseDecisions(row.FieldDecisionsJson);
                var displayLabel = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(doc.RootElement, "Title", out var t)
                    ? t.GetString() ?? row.EntityType
                    : row.EntityType;

                var diffs = new List<FieldDiffDto>();
                if (row.DomainRowId.HasValue && liveMap.TryGetValue(row.DomainRowId.Value, out var liveRow) &&
                    row.ChangeType != VersionedRowChangeTypeEnum.Missing)
                {
                    diffs.AddRange(_calendarCopier.ComputeDiff(liveRow, doc.RootElement, profile, decisions));
                }

                results.Add(new VersionedRowDiffDto
                {
                    RowId = row.Id,
                    DomainRowId = row.DomainRowId,
                    ParentVersionedRowId = row.ParentVersionedRowId,
                    EntityType = row.EntityType,
                    ChangeType = row.ChangeType,
                    DisplayLabel = displayLabel,
                    PayloadJson = row.PayloadJson,
                    FieldDiffs = diffs
                });
            }

            return results;
        }

        return [];
    }

    public async Task<Result<bool>> SaveFieldDecisionsAsync(
        Guid versionedRowId,
        IReadOnlyDictionary<string, bool> fieldDecisions,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var row = await context.VersionedRows
            .AsTracking()
            .FirstOrDefaultAsync(r => r.Id == versionedRowId && !r.IsDeleted, ct);

        if (row == null) return Result<bool>.Failure("Draft row not found.");

        row.FieldDecisionsJson = JsonSerializer.Serialize(fieldDecisions, JsonOptions);

        context.IsTransactionScopeCommitAuthorized = true;
        try
        {
            await context.SaveChangesAsync(ct);
        }
        finally
        {
            context.IsTransactionScopeCommitAuthorized = false;
        }

        return Result<bool>.Success(true);
    }

    public async Task<Result<int>> FinalizeDraftAsync(
        Guid versionedHeaderId,
        MergeModeEnum mergeMode,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var header = await context.VersionedHeaders
            .AsTracking()
            .FirstOrDefaultAsync(h => h.Id == versionedHeaderId && !h.IsDeleted, ct);

        if (header == null) return Result<int>.Failure("Draft header not found.");
        if (header.Status != VersionedHeaderStatusEnum.Open)
            return Result<int>.Failure("Only Open drafts can be finalized.");

        var draftRows = await context.VersionedRows
            .AsNoTracking()
            .Where(r => r.VersionedHeaderId == versionedHeaderId && !r.IsDeleted)
            .OrderBy(r => r.ParentVersionedRowId.HasValue ? 1 : 0)
            .ThenBy(r => r.Created)
            .ToListAsync(ct);

        var appliedCount = 0;
        var now = _dateTimeProvider.UtcNow;

        if (header.FeatureType is VersionedFeatureTypeEnum.ProgramCalendar or VersionedFeatureTypeEnum.ProjectCalendar)
        {
            var profile = _profileProvider.GetProfile(nameof(CalendarEntity));
            var domainIds = draftRows.Where(r => r.DomainRowId.HasValue).Select(r => r.DomainRowId!.Value).Distinct().ToList();
            var liveMap = await context.Calendars
                .AsTracking()
                .Where(c => domainIds.Contains(c.Id) && !c.IsDeleted)
                .ToDictionaryAsync(c => c.Id, ct);

            var draftToDomainIdMap = new Dictionary<Guid, Guid>();

            foreach (var row in draftRows)
            {
                if (row.ChangeType == VersionedRowChangeTypeEnum.Missing || row.ChangeType == VersionedRowChangeTypeEnum.Unchanged)
                {
                    if (row.DomainRowId.HasValue)
                    {
                        draftToDomainIdMap[row.Id] = row.DomainRowId.Value;
                    }
                    continue;
                }

                using var doc = JsonDocument.Parse(row.PayloadJson);
                var decisions = ParseDecisions(row.FieldDecisionsJson);

                if (row.DomainRowId.HasValue && liveMap.TryGetValue(row.DomainRowId.Value, out var liveRow))
                {
                    _calendarCopier.CopyApprovedFields(liveRow, doc.RootElement, profile, mergeMode, decisions);
                    draftToDomainIdMap[row.Id] = liveRow.Id;
                    appliedCount++;
                }
                else
                {
                    var newEntity = CreateCalendarEntityFromJson(header, row, doc.RootElement, draftToDomainIdMap, now);
                    context.Calendars.Add(newEntity);
                    draftToDomainIdMap[row.Id] = newEntity.Id;
                    appliedCount++;
                }
            }
        }

        header.Status = VersionedHeaderStatusEnum.Finalized;
        header.FinalizedAtUtc = now;
        header.FinalizedBy = _currentUser.IsAuthenticated
            ? (!string.IsNullOrWhiteSpace(_currentUser.Email) ? _currentUser.Email : _currentUser.UserId)
            : "system@local";
        header.RetentionUntilUtc = now.AddYears(4);

        context.IsTransactionScopeCommitAuthorized = true;
        try
        {
            await context.SaveChangesAsync(ct);
        }
        finally
        {
            context.IsTransactionScopeCommitAuthorized = false;
        }

        _logger.LogInformation("Finalized VersionedHeader {HeaderId} (Mode: {MergeMode}, Applied: {AppliedCount}).",
            versionedHeaderId, mergeMode, appliedCount);

        return Result<int>.Success(appliedCount);
    }

    public async Task<Result<bool>> DiscardDraftAsync(Guid versionedHeaderId, CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var header = await context.VersionedHeaders
            .AsTracking()
            .FirstOrDefaultAsync(h => h.Id == versionedHeaderId && !h.IsDeleted, ct);

        if (header == null) return Result<bool>.Failure("Draft header not found.");
        if (header.Status != VersionedHeaderStatusEnum.Open)
            return Result<bool>.Failure("Only Open drafts can be discarded.");

        header.Status = VersionedHeaderStatusEnum.Discarded;

        context.IsTransactionScopeCommitAuthorized = true;
        try
        {
            await context.SaveChangesAsync(ct);
        }
        finally
        {
            context.IsTransactionScopeCommitAuthorized = false;
        }

        return Result<bool>.Success(true);
    }

    public async Task<IReadOnlyList<VersionedHeaderSummaryDto>> GetDraftHistoryAsync(
        Guid tenantId,
        VersionedFeatureTypeEnum featureType,
        Guid? programId = null,
        Guid? projectId = null,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var headers = await context.VersionedHeaders
            .AsNoTracking()
            .Where(h =>
                h.TenantId == tenantId &&
                h.FeatureType == featureType &&
                h.ProgramId == programId &&
                h.ProjectId == projectId &&
                !h.IsDeleted)
            .OrderByDescending(h => h.VerNum)
            .ToListAsync(ct);

        var headerIds = headers.Select(h => h.Id).ToList();
        var rowCounts = await context.VersionedRows
            .AsNoTracking()
            .Where(r => headerIds.Contains(r.VersionedHeaderId) && !r.IsDeleted)
            .GroupBy(r => new { r.VersionedHeaderId, r.ChangeType })
            .Select(g => new { g.Key.VersionedHeaderId, g.Key.ChangeType, Count = g.Count() })
            .ToListAsync(ct);

        var countLookup = rowCounts
            .GroupBy(x => x.VersionedHeaderId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.ChangeType, x => x.Count));

        var fileIds = headers.Where(h => h.SourceImportFileId.HasValue).Select(h => h.SourceImportFileId!.Value).Distinct().ToList();
        var fileNameLookup = fileIds.Count > 0
            ? await context.ImportFiles
                .AsNoTracking()
                .Where(f => fileIds.Contains(f.Id))
                .ToDictionaryAsync(f => f.Id, f => f.OriginalFileName, ct)
            : new Dictionary<Guid, string>();

        return headers.Select(h =>
        {
            countLookup.TryGetValue(h.Id, out var counts);
            string? fileName = h.SourceImportFileId.HasValue && fileNameLookup.TryGetValue(h.SourceImportFileId.Value, out var fn) ? fn : null;
            return MapHeaderSummary(h, counts, fileName);
        }).ToList();
    }

    private async Task PopulateCalendarDraftRowsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<DraftRowInputDto>? inputRows,
        CancellationToken ct)
    {
        var profile = _profileProvider.GetProfile(nameof(CalendarEntity));

        var liveQuery = context.Calendars
            .AsNoTracking()
            .Where(c => c.TenantId == header.TenantId && !c.IsDeleted);

        liveQuery = header.FeatureType == VersionedFeatureTypeEnum.ProgramCalendar
            ? liveQuery.Where(c => c.ProgramId == header.ProgramId)
            : liveQuery.Where(c => c.ProjectId == header.ProjectId);

        var liveRows = await liveQuery.OrderBy(c => c.StartDate).ToListAsync(ct);

        if (header.Source == VersionedSourceEnum.UserEdit && (inputRows == null || inputRows.Count == 0))
        {
            foreach (var live in liveRows)
            {
                var snapshot = SerializeCalendarEntity(live);
                var rowId = Guid.CreateVersion7();
                context.VersionedRows.Add(new VersionedRowEntity
                {
                    Id = rowId,
                    TenantId = header.TenantId,
                    ProgramId = header.ProgramId,
                    ProjectId = header.ProjectId,
                    VersionedHeaderId = header.Id,
                    EntityType = nameof(CalendarEntity),
                    DomainRowId = live.Id,
                    ChangeType = VersionedRowChangeTypeEnum.Unchanged,
                    PayloadJson = snapshot,
                    BaseSnapshotJson = snapshot,
                    RelId = live.Id,
                    VerNum = header.VerNum,
                    ParentRowId = Guid.Empty
                });
            }
            return;
        }

        var matchedLiveIds = new HashSet<Guid>();

        foreach (var input in inputRows ?? [])
        {
            using var doc = JsonDocument.Parse(input.PayloadJson);
            CalendarEntity? matchedLive = null;

            if (input.DomainRowId.HasValue)
            {
                matchedLive = liveRows.FirstOrDefault(l => l.Id == input.DomainRowId.Value);
            }
            matchedLive ??= liveRows.FirstOrDefault(l => !matchedLiveIds.Contains(l.Id) && _calendarMatcher.IsMatch(l, doc.RootElement, profile));

            var rowId = input.RowId ?? Guid.CreateVersion7();
            VersionedRowChangeTypeEnum changeType;
            string? baseSnapshot = null;

            if (matchedLive != null)
            {
                matchedLiveIds.Add(matchedLive.Id);
                baseSnapshot = SerializeCalendarEntity(matchedLive);
                var diffs = _calendarCopier.ComputeDiff(matchedLive, doc.RootElement, profile);
                changeType = diffs.Count > 0 ? VersionedRowChangeTypeEnum.Modified : VersionedRowChangeTypeEnum.Unchanged;
            }
            else
            {
                changeType = VersionedRowChangeTypeEnum.Added;
            }

            context.VersionedRows.Add(new VersionedRowEntity
            {
                Id = rowId,
                TenantId = header.TenantId,
                ProgramId = header.ProgramId,
                ProjectId = header.ProjectId,
                VersionedHeaderId = header.Id,
                EntityType = nameof(CalendarEntity),
                DomainRowId = matchedLive?.Id,
                ParentVersionedRowId = input.ParentDraftRowId,
                ChangeType = changeType,
                PayloadJson = input.PayloadJson,
                BaseSnapshotJson = baseSnapshot,
                RelId = matchedLive?.Id ?? rowId,
                VerNum = header.VerNum,
                ParentRowId = Guid.Empty
            });
        }

        // Delete semantics for file imports: live rows absent from the import are marked as Missing
        foreach (var live in liveRows)
        {
            if (matchedLiveIds.Contains(live.Id)) continue;
            var snapshot = SerializeCalendarEntity(live);
            var rowId = Guid.CreateVersion7();
            context.VersionedRows.Add(new VersionedRowEntity
            {
                Id = rowId,
                TenantId = header.TenantId,
                ProgramId = header.ProgramId,
                ProjectId = header.ProjectId,
                VersionedHeaderId = header.Id,
                EntityType = nameof(CalendarEntity),
                DomainRowId = live.Id,
                ChangeType = VersionedRowChangeTypeEnum.Missing,
                PayloadJson = snapshot,
                BaseSnapshotJson = snapshot,
                RelId = live.Id,
                VerNum = header.VerNum,
                ParentRowId = Guid.Empty
            });
        }
    }

    private static CalendarEntity CreateCalendarEntityFromJson(
        VersionedHeaderEntity header,
        VersionedRowEntity row,
        JsonElement payload,
        IReadOnlyDictionary<Guid, Guid> draftToDomainIdMap,
        DateTime now)
    {
        var title = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(payload, "Title", out var t)
            ? t.GetString() ?? "Untitled"
            : "Untitled";

        var startDate = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(payload, "StartDate", out var sd) &&
                        DateTime.TryParse(sd.GetString(), out var parsedSd)
            ? DateTime.SpecifyKind(parsedSd, DateTimeKind.Utc)
            : now.Date;

        DateTime? endDate = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(payload, "EndDate", out var ed) &&
                            ed.ValueKind == JsonValueKind.String &&
                            DateTime.TryParse(ed.GetString(), out var parsedEd)
            ? DateTime.SpecifyKind(parsedEd, DateTimeKind.Utc)
            : null;

        var entryType = CalendarEntryTypeEnum.Timeline;
        if (DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(payload, "EntryType", out var et))
        {
            entryType = (et.ValueKind == JsonValueKind.String ? et.GetString() : et.ToString()).ToEnum(CalendarEntryTypeEnum.Timeline);
        }

        var status = CalendarEntryStatusEnum.New;
        if (DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(payload, "Status", out var st))
        {
            status = (st.ValueKind == JsonValueKind.String ? st.GetString() : st.ToString()).ToEnum(CalendarEntryStatusEnum.New);
        }

        var ownerEmails = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(payload, "OwnerEmails", out var oe)
            ? oe.GetString()
            : null;

        Guid? parentTimelineId = null;
        if (row.ParentVersionedRowId.HasValue && draftToDomainIdMap.TryGetValue(row.ParentVersionedRowId.Value, out var resolvedParentId))
        {
            parentTimelineId = resolvedParentId;
        }

        return new CalendarEntity
        {
            Id = Guid.CreateVersion7(),
            TenantId = header.TenantId,
            ProgramId = header.ProgramId,
            ProjectId = header.ProjectId,
            ParentTimelineId = parentTimelineId,
            Title = title,
            StartDate = startDate,
            EndDate = endDate,
            EntryType = entryType,
            Status = status,
            OwnerEmails = ownerEmails
        };
    }

    private static string SerializeCalendarEntity(CalendarEntity entity) =>
        JsonSerializer.Serialize(new
        {
            entity.Title,
            StartDate = entity.StartDate.ToString("O"),
            EndDate = entity.EndDate?.ToString("O"),
            EntryType = entity.EntryType.ToString(),
            Status = entity.Status.ToString(),
            entity.OwnerEmails,
            entity.Comments
        }, JsonOptions);

    private static Dictionary<string, bool>? ParseDecisions(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, bool>>(json, JsonOptions);

    private static async Task<VersionedHeaderSummaryDto> BuildHeaderSummaryAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        CancellationToken ct)
    {
        var counts = await context.VersionedRows
            .AsNoTracking()
            .Where(r => r.VersionedHeaderId == header.Id && !r.IsDeleted)
            .GroupBy(r => r.ChangeType)
            .Select(g => new { ChangeType = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ChangeType, x => x.Count, ct);

        string? fileName = null;
        if (header.SourceImportFileId.HasValue)
        {
            fileName = await context.ImportFiles
                .AsNoTracking()
                .Where(f => f.Id == header.SourceImportFileId.Value)
                .Select(f => f.OriginalFileName)
                .FirstOrDefaultAsync(ct);
        }

        return MapHeaderSummary(header, counts, fileName);
    }

    private static VersionedHeaderSummaryDto MapHeaderSummary(
        VersionedHeaderEntity header,
        IReadOnlyDictionary<VersionedRowChangeTypeEnum, int>? counts,
        string? sourceFileName = null)
    {
        var displayName = !string.IsNullOrWhiteSpace(header.Name)
            ? header.Name
            : (!string.IsNullOrWhiteSpace(sourceFileName) ? sourceFileName : $"v{header.VerNum}");

        return new VersionedHeaderSummaryDto
        {
            Id = header.Id,
            FeatureType = header.FeatureType,
            ScopeLevel = header.ScopeLevel,
            ProgramId = header.ProgramId,
            ProjectId = header.ProjectId,
            Source = header.Source,
            SourceImportFileId = header.SourceImportFileId,
            VerNum = header.VerNum,
            Name = displayName,
            OwnerUserId = header.OwnerUserId,
            Status = header.Status,
            CreatedUtc = header.Created,
            FinalizedAtUtc = header.FinalizedAtUtc,
            FinalizedBy = header.FinalizedBy,
            RetentionUntilUtc = header.RetentionUntilUtc,
            AddedCount = counts != null && counts.TryGetValue(VersionedRowChangeTypeEnum.Added, out var a) ? a : 0,
            ModifiedCount = counts != null && counts.TryGetValue(VersionedRowChangeTypeEnum.Modified, out var m) ? m : 0,
            UnchangedCount = counts != null && counts.TryGetValue(VersionedRowChangeTypeEnum.Unchanged, out var u) ? u : 0,
            MissingCount = counts != null && counts.TryGetValue(VersionedRowChangeTypeEnum.Missing, out var ms) ? ms : 0
        };
    }
}
