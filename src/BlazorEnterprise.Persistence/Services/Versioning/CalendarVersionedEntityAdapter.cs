// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Calendar;
using BlazorEnterprise.Core.Domain.Versioning;
using BlazorEnterprise.Persistence.Context;
using BlazorEnterprise.Shared.DataListTypes;
using Microsoft.EntityFrameworkCore;

namespace BlazorEnterprise.Persistence.Services.Versioning;

/// <summary>
/// Adapter plugging <see cref="CalendarEntity"/> (ProgramCalendar &amp; ProjectCalendar) into the generic versioning engine.
/// </summary>
public sealed class CalendarVersionedEntityAdapter : IPersistenceVersionedEntityAdapter
{
    private readonly IEntityMatcher<CalendarEntity> _matcher;
    private readonly IEntityCopier<CalendarEntity> _copier;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public CalendarVersionedEntityAdapter(
        IEntityMatcher<CalendarEntity> matcher,
        IEntityCopier<CalendarEntity> copier)
    {
        _matcher = matcher;
        _copier = copier;
    }

    public bool CanHandle(VersionedFeatureTypeEnum featureType) =>
        featureType is VersionedFeatureTypeEnum.ProgramCalendar or VersionedFeatureTypeEnum.ProjectCalendar;

    public string EntityTypeName => nameof(CalendarEntity);

    public async Task PopulateDraftRowsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<DraftRowInputDto>? inputRows,
        VersioningMergeProfile profile,
        CancellationToken ct = default)
    {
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
                    EntityType = EntityTypeName,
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
            matchedLive ??= liveRows.FirstOrDefault(l => !matchedLiveIds.Contains(l.Id) && _matcher.IsMatch(l, doc.RootElement, profile));

            var rowId = input.RowId ?? Guid.CreateVersion7();
            VersionedRowChangeTypeEnum changeType;
            string? baseSnapshot = null;

            if (matchedLive != null)
            {
                matchedLiveIds.Add(matchedLive.Id);
                baseSnapshot = SerializeCalendarEntity(matchedLive);
                var diffs = _copier.ComputeDiff(matchedLive, doc.RootElement, profile);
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
                EntityType = EntityTypeName,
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
                EntityType = EntityTypeName,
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

    public async Task<IReadOnlyList<VersionedRowDiffDto>> ComputeDraftDiffsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<VersionedRowEntity> draftRows,
        VersioningMergeProfile profile,
        CancellationToken ct = default)
    {
        var domainIds = draftRows.Where(r => r.DomainRowId.HasValue).Select(r => r.DomainRowId!.Value).Distinct().ToList();
        var liveMap = await context.Calendars
            .AsNoTracking()
            .Where(c => domainIds.Contains(c.Id) && !c.IsDeleted)
            .ToDictionaryAsync(c => c.Id, ct);

        var results = new List<VersionedRowDiffDto>(draftRows.Count);
        foreach (var row in draftRows)
        {
            using var doc = JsonDocument.Parse(row.PayloadJson);
            var decisions = string.IsNullOrWhiteSpace(row.FieldDecisionsJson)
                ? null
                : JsonSerializer.Deserialize<Dictionary<string, bool>>(row.FieldDecisionsJson, JsonOptions);

            var displayLabel = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(doc.RootElement, "Title", out var t)
                ? t.GetString() ?? row.EntityType
                : row.EntityType;

            var diffs = new List<FieldDiffDto>();
            if (row.DomainRowId.HasValue && liveMap.TryGetValue(row.DomainRowId.Value, out var liveRow) &&
                row.ChangeType != VersionedRowChangeTypeEnum.Missing)
            {
                diffs.AddRange(_copier.ComputeDiff(liveRow, doc.RootElement, profile, decisions));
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

    public async Task<int> ApplyDraftRowsAsync(
        AppDbContext context,
        VersionedHeaderEntity header,
        IReadOnlyList<VersionedRowEntity> draftRows,
        VersioningMergeProfile profile,
        MergeModeEnum mergeMode,
        DateTime now,
        CancellationToken ct = default)
    {
        var domainIds = draftRows.Where(r => r.DomainRowId.HasValue).Select(r => r.DomainRowId!.Value).Distinct().ToList();
        var liveMap = await context.Calendars
            .AsTracking()
            .Where(c => domainIds.Contains(c.Id) && !c.IsDeleted)
            .ToDictionaryAsync(c => c.Id, ct);

        var draftToDomainIdMap = new Dictionary<Guid, Guid>();
        var appliedCount = 0;

        foreach (var row in draftRows)
        {
            if (row.ChangeType is VersionedRowChangeTypeEnum.Missing or VersionedRowChangeTypeEnum.Unchanged)
            {
                if (row.DomainRowId.HasValue)
                {
                    draftToDomainIdMap[row.Id] = row.DomainRowId.Value;
                }
                continue;
            }

            using var doc = JsonDocument.Parse(row.PayloadJson);
            var decisions = string.IsNullOrWhiteSpace(row.FieldDecisionsJson)
                ? null
                : JsonSerializer.Deserialize<Dictionary<string, bool>>(row.FieldDecisionsJson, JsonOptions);

            if (row.DomainRowId.HasValue && liveMap.TryGetValue(row.DomainRowId.Value, out var liveRow))
            {
                _copier.CopyApprovedFields(liveRow, doc.RootElement, profile, mergeMode, decisions);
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

        return appliedCount;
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
}
