// [NEED-HUMAN-REVIEW]
using System.Globalization;
using System.Text;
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
/// Generic, feature-agnostic draft-area versioning engine managing VersionedHeaderEntity and VersionedRowEntity lifecycles.
/// Delegates domain-specific live-row operations to registered <see cref="IPersistenceVersionedEntityAdapter"/> plugins,
/// and supports comparing any two versions (e.g., v1 vs v3) across all features via JSON merge profiles.
/// </summary>
public sealed class VersioningService : IVersioningService
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IMergeProfileProvider _profileProvider;
    private readonly IEnumerable<IPersistenceVersionedEntityAdapter> _adapters;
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
        IEnumerable<IPersistenceVersionedEntityAdapter> adapters,
        ICurrentUser currentUser,
        IDateTimeProvider dateTimeProvider,
        ILogger<VersioningService> logger)
    {
        _dbFactory = dbFactory;
        _profileProvider = profileProvider;
        _adapters = adapters;
        _currentUser = currentUser;
        _dateTimeProvider = dateTimeProvider;
        _logger = logger;
    }

    private IPersistenceVersionedEntityAdapter ResolveAdapter(VersionedFeatureTypeEnum featureType) =>
        _adapters.FirstOrDefault(a => a.CanHandle(featureType))
        ?? throw new NotSupportedException($"No IPersistenceVersionedEntityAdapter registered for feature '{featureType}'.");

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

        var adapter = ResolveAdapter(featureType);
        var profile = _profileProvider.GetProfile(adapter.EntityTypeName);
        await adapter.PopulateDraftRowsAsync(context, header, rows, profile, ct);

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

        var adapter = ResolveAdapter(header.FeatureType);
        var profile = _profileProvider.GetProfile(adapter.EntityTypeName);
        return await adapter.ComputeDraftDiffsAsync(context, header, draftRows, profile, ct);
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

        var now = _dateTimeProvider.UtcNow;
        var adapter = ResolveAdapter(header.FeatureType);
        var profile = _profileProvider.GetProfile(adapter.EntityTypeName);
        var appliedCount = await adapter.ApplyDraftRowsAsync(context, header, draftRows, profile, mergeMode, now, ct);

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

        _logger.LogInformation("Finalized VersionedHeader {HeaderId} (Feature: {FeatureType}, Mode: {MergeMode}, Applied: {AppliedCount}).",
            versionedHeaderId, header.FeatureType, mergeMode, appliedCount);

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

    public async Task<Result<VersionComparisonReportDto>> CompareVersionsAsync(
        Guid leftHeaderId,
        Guid rightHeaderId,
        CancellationToken ct = default)
    {
        await using var context = await _dbFactory.CreateDbContextAsync(ct);
        var leftHeader = await context.VersionedHeaders.AsNoTracking().FirstOrDefaultAsync(h => h.Id == leftHeaderId && !h.IsDeleted, ct);
        var rightHeader = await context.VersionedHeaders.AsNoTracking().FirstOrDefaultAsync(h => h.Id == rightHeaderId && !h.IsDeleted, ct);

        if (leftHeader == null || rightHeader == null)
            return Result<VersionComparisonReportDto>.Failure("One or both selected versions could not be found.");

        if (leftHeader.FeatureType != rightHeader.FeatureType)
            return Result<VersionComparisonReportDto>.Failure("Cannot compare versions from different feature types.");

        var leftRows = await context.VersionedRows
            .AsNoTracking()
            .Where(r => r.VersionedHeaderId == leftHeaderId && !r.IsDeleted && r.ChangeType != VersionedRowChangeTypeEnum.Missing)
            .ToListAsync(ct);

        var rightRows = await context.VersionedRows
            .AsNoTracking()
            .Where(r => r.VersionedHeaderId == rightHeaderId && !r.IsDeleted && r.ChangeType != VersionedRowChangeTypeEnum.Missing)
            .ToListAsync(ct);

        var entityType = rightRows.FirstOrDefault()?.EntityType ?? leftRows.FirstOrDefault()?.EntityType ?? ResolveAdapter(leftHeader.FeatureType).EntityTypeName;
        var profile = _profileProvider.GetProfile(entityType);

        var leftByKey = new Dictionary<string, VersionedRowEntity>(StringComparer.OrdinalIgnoreCase);
        foreach (var lr in leftRows)
        {
            var key = ComputeRowIdentityKey(lr, profile);
            leftByKey[key] = lr;
        }

        var matchedLeftKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diffs = new List<VersionedRowDiffDto>();
        int added = 0, modified = 0, unchanged = 0, missing = 0;

        foreach (var rr in rightRows)
        {
            var key = ComputeRowIdentityKey(rr, profile);
            using var rightDoc = JsonDocument.Parse(rr.PayloadJson);
            var label = ExtractDisplayLabel(rightDoc.RootElement, rr.EntityType);

            if (leftByKey.TryGetValue(key, out var matchedLeft))
            {
                matchedLeftKeys.Add(key);
                using var leftDoc = JsonDocument.Parse(matchedLeft.PayloadJson);
                var fieldDiffs = ComputeJsonToJsonDiff(leftDoc.RootElement, rightDoc.RootElement, profile);

                var changeType = fieldDiffs.Count > 0 ? VersionedRowChangeTypeEnum.Modified : VersionedRowChangeTypeEnum.Unchanged;
                if (changeType == VersionedRowChangeTypeEnum.Modified) modified++; else unchanged++;

                diffs.Add(new VersionedRowDiffDto
                {
                    RowId = rr.Id,
                    DomainRowId = rr.DomainRowId,
                    ParentVersionedRowId = rr.ParentVersionedRowId,
                    EntityType = rr.EntityType,
                    ChangeType = changeType,
                    DisplayLabel = label,
                    PayloadJson = rr.PayloadJson,
                    FieldDiffs = fieldDiffs
                });
            }
            else
            {
                added++;
                diffs.Add(new VersionedRowDiffDto
                {
                    RowId = rr.Id,
                    DomainRowId = rr.DomainRowId,
                    ParentVersionedRowId = rr.ParentVersionedRowId,
                    EntityType = rr.EntityType,
                    ChangeType = VersionedRowChangeTypeEnum.Added,
                    DisplayLabel = label,
                    PayloadJson = rr.PayloadJson,
                    FieldDiffs = []
                });
            }
        }

        foreach (var lr in leftRows)
        {
            var key = ComputeRowIdentityKey(lr, profile);
            if (matchedLeftKeys.Contains(key)) continue;

            using var leftDoc = JsonDocument.Parse(lr.PayloadJson);
            missing++;
            diffs.Add(new VersionedRowDiffDto
            {
                RowId = lr.Id,
                DomainRowId = lr.DomainRowId,
                ParentVersionedRowId = lr.ParentVersionedRowId,
                EntityType = lr.EntityType,
                ChangeType = VersionedRowChangeTypeEnum.Missing,
                DisplayLabel = ExtractDisplayLabel(leftDoc.RootElement, lr.EntityType),
                PayloadJson = lr.PayloadJson,
                FieldDiffs = []
            });
        }

        var report = new VersionComparisonReportDto
        {
            LeftHeader = await BuildHeaderSummaryAsync(context, leftHeader, ct),
            RightHeader = await BuildHeaderSummaryAsync(context, rightHeader, ct),
            AddedCount = added,
            ModifiedCount = modified,
            UnchangedCount = unchanged,
            MissingCount = missing,
            RowDiffs = diffs
        };

        return Result<VersionComparisonReportDto>.Success(report);
    }

    public async Task<Result<string>> ExportComparisonMarkdownAsync(
        Guid leftHeaderId,
        Guid rightHeaderId,
        CancellationToken ct = default)
    {
        var cmpResult = await CompareVersionsAsync(leftHeaderId, rightHeaderId, ct);
        if (!cmpResult.Succeeded || cmpResult.Data == null)
            return Result<string>.Failure(cmpResult.Errors);

        var r = cmpResult.Data;
        var sb = new StringBuilder();
        sb.AppendLine($"# Version Comparison Report — {r.LeftHeader.FeatureType}");
        sb.AppendLine();
        sb.AppendLine($"- **Left (Baseline)**: v{r.LeftHeader.VerNum} — {r.LeftHeader.Name} ({r.LeftHeader.Status})");
        sb.AppendLine($"- **Right (Target)**: v{r.RightHeader.VerNum} — {r.RightHeader.Name} ({r.RightHeader.Status})");
        sb.AppendLine();
        sb.AppendLine("## Summary");
        sb.AppendLine("| Change Type | Count |");
        sb.AppendLine("| :--- | :---: |");
        sb.AppendLine($"| Added | {r.AddedCount} |");
        sb.AppendLine($"| Modified | {r.ModifiedCount} |");
        sb.AppendLine($"| Unchanged | {r.UnchangedCount} |");
        sb.AppendLine($"| Missing / Removed | {r.MissingCount} |");
        sb.AppendLine();

        var changedRows = r.RowDiffs.Where(x => x.ChangeType != VersionedRowChangeTypeEnum.Unchanged).ToList();
        if (changedRows.Count > 0)
        {
            sb.AppendLine("## Detailed Differences");
            sb.AppendLine("| Item | Change | Field | Left Value | Right Value |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
            foreach (var row in changedRows)
            {
                if (row.FieldDiffs.Count == 0)
                {
                    sb.AppendLine($"| {row.DisplayLabel} | {row.ChangeType} | — | — | — |");
                }
                else
                {
                    foreach (var fd in row.FieldDiffs)
                    {
                        sb.AppendLine($"| {row.DisplayLabel} | {row.ChangeType} | {fd.FieldName} | {fd.LiveValue ?? "—"} | {fd.DraftValue ?? "—"} |");
                    }
                }
            }
        }

        return Result<string>.Success(sb.ToString());
    }

    private static string ComputeRowIdentityKey(VersionedRowEntity row, VersioningMergeProfile profile)
    {
        if (row.DomainRowId.HasValue && row.DomainRowId.Value != Guid.Empty)
            return $"DOM:{row.DomainRowId.Value:N}";

        using var doc = JsonDocument.Parse(row.PayloadJson);
        if (profile.MatchKeys.Count > 0)
        {
            var parts = profile.MatchKeys.Select(k =>
                DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(doc.RootElement, k, out var val)
                    ? NormalizeJsonString(val)
                    : string.Empty);
            return "KEY:" + string.Join("|", parts);
        }

        return $"REL:{row.RelId:N}";
    }

    private static List<FieldDiffDto> ComputeJsonToJsonDiff(JsonElement left, JsonElement right, VersioningMergeProfile profile)
    {
        var diffs = new List<FieldDiffDto>();
        foreach (var field in profile.CompareAndOverwrite)
        {
            var hasLeft = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(left, field, out var leftVal);
            var hasRight = DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(right, field, out var rightVal);
            if (!hasLeft && !hasRight) continue;

            var leftStr = hasLeft ? NormalizeJsonString(leftVal) : null;
            var rightStr = hasRight ? NormalizeJsonString(rightVal) : null;

            if (!string.Equals(leftStr, rightStr, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add(new FieldDiffDto
                {
                    FieldName = field,
                    LiveValue = leftStr,
                    DraftValue = rightStr,
                    IsApproved = false
                });
            }
        }
        return diffs;
    }

    private static string? NormalizeJsonString(JsonElement el)
    {
        if (el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var raw = el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return raw.Trim();
    }

    private static string ExtractDisplayLabel(JsonElement root, string fallback)
    {
        foreach (var candidate in new[] { "Title", "Name", "Code" })
        {
            if (DefaultJsonEntityMatcher<CalendarEntity>.TryGetJsonPropertyIgnoreCase(root, candidate, out var val) &&
                val.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(val.GetString()))
            {
                return val.GetString()!;
            }
        }
        return fallback;
    }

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
