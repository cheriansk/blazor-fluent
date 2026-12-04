// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Dtos.Response;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Contracts.Versioning;

/// <summary>
/// Core draft-area versioning service managing VersionedHeaderEntity and VersionedRowEntity lifecycles.
/// Enforces at most 1 Open draft per (TenantId, FeatureType, ProgramId, ProjectId), self-service approval,
/// Overwrite All vs Merge 1-by-1 finalization, Missing row detection, and 4-year retention.
/// </summary>
public interface IVersioningService
{
    /// <summary>
    /// Gets the currently open draft for the specified scope, or null if none exists.
    /// </summary>
    Task<VersionedHeaderSummaryDto?> GetOpenDraftAsync(
        Guid tenantId,
        VersionedFeatureTypeEnum featureType,
        Guid? programId = null,
        Guid? projectId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Creates a new Open draft populated from imported rows (FileImport) or copied from live rows (UserEdit).
    /// Fails if an Open draft already exists for the same scope.
    /// </summary>
    Task<Result<VersionedHeaderSummaryDto>> CreateDraftAsync(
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
        CancellationToken ct = default);

    /// <summary>
    /// Updates rows inside an existing Open draft (supports continuous editing for non-import scenarios).
    /// </summary>
    Task<Result<int>> SaveDraftRowsAsync(
        Guid versionedHeaderId,
        IReadOnlyList<DraftRowInputDto> rows,
        CancellationToken ct = default);

    /// <summary>
    /// Returns all draft rows with computed field-level diffs against current live domain rows.
    /// </summary>
    Task<IReadOnlyList<VersionedRowDiffDto>> GetDraftRowDiffsAsync(
        Guid versionedHeaderId,
        CancellationToken ct = default);

    /// <summary>
    /// Persists per-field user approval decisions for Merge 1-by-1 mode.
    /// </summary>
    Task<Result<bool>> SaveFieldDecisionsAsync(
        Guid versionedRowId,
        IReadOnlyDictionary<string, bool> fieldDecisions,
        CancellationToken ct = default);

    /// <summary>
    /// Finalizes an Open draft by merging approved fields into live domain rows in a single transaction.
    /// Marks the header Finalized and sets RetentionUntilUtc = now + 4 years.
    /// </summary>
    Task<Result<int>> FinalizeDraftAsync(
        Guid versionedHeaderId,
        MergeModeEnum mergeMode,
        CancellationToken ct = default);

    /// <summary>
    /// Discards an Open draft without modifying live domain rows.
    /// </summary>
    Task<Result<bool>> DiscardDraftAsync(
        Guid versionedHeaderId,
        CancellationToken ct = default);

    /// <summary>
    /// Lists historical drafts (Open, Finalized, Discarded) for a scope, ordered newest first.
    /// </summary>
    Task<IReadOnlyList<VersionedHeaderSummaryDto>> GetDraftHistoryAsync(
        Guid tenantId,
        VersionedFeatureTypeEnum featureType,
        Guid? programId = null,
        Guid? projectId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Compares any two VersionedHeaderEntity snapshots (e.g., v1 Finalized vs v3 Finalized, or Finalized vs Open Draft)
    /// using the entity's allowlist JSON merge profile (matchKeys + compareAndOverwrite).
    /// </summary>
    Task<Result<VersionComparisonReportDto>> CompareVersionsAsync(
        Guid leftHeaderId,
        Guid rightHeaderId,
        CancellationToken ct = default);

    /// <summary>
    /// Generates a Markdown summary report comparing two VersionedHeaderEntity snapshots.
    /// </summary>
    Task<Result<string>> ExportComparisonMarkdownAsync(
        Guid leftHeaderId,
        Guid rightHeaderId,
        CancellationToken ct = default);
}
