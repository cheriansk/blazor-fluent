// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Base;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Domain.Versioning;

/// <summary>
/// Lightweight batch/draft envelope grouping intermediate <see cref="VersionedRowEntity"/> records
/// for a single file import or user edit session.
/// Enforces at most 1 Open draft per (TenantId, FeatureType, ProgramId, ProjectId) and 4-year retention after finalization.
/// </summary>
public class VersionedHeaderEntity : ProjectScopedEntity, IUnversionedEntity, ISoftDeletableEntity
{
    public required VersionedFeatureTypeEnum FeatureType { get; set; }

    public required TaskLevelEnum ScopeLevel { get; set; }

    public required VersionedSourceEnum Source { get; set; }

    /// <summary>
    /// Soft link to the originating ImportFileEntity when Source is FileImport.
    /// </summary>
    public Guid? SourceImportFileId { get; set; }

    /// <summary>
    /// Optional soft link to the originating staging record when Source is FileImport.
    /// </summary>
    public Guid? SourceStagedImportId { get; set; }

    /// <summary>
    /// Monotonic version number within the (TenantId, FeatureType, ProgramId, ProjectId) scope.
    /// </summary>
    public int VerNum { get; set; }

    /// <summary>
    /// Optional user-provided label for manual UserEdit drafts (FileImport drafts resolve display name from ImportFileEntity.OriginalFileName).
    /// </summary>
    public string? Name { get; set; }

    public required string OwnerUserId { get; set; }

    public required VersionedHeaderStatusEnum Status { get; set; }

    public DateTime? FinalizedAtUtc { get; set; }

    public string? FinalizedBy { get; set; }

    /// <summary>
    /// Retention expiry timestamp (FinalizedAtUtc + 4 years).
    /// </summary>
    public DateTime? RetentionUntilUtc { get; set; }

    // --- ISoftDeletableEntity ---
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
}
