// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Base;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Domain.Versioning;

/// <summary>
/// Intermediate versionable draft row storing proposed values (PayloadJson),
/// live-row baseline snapshot (BaseSnapshotJson), and per-field merge decisions (FieldDecisionsJson).
/// Implements <see cref="IVersionableEntity"/>; references live domain rows by soft Guid (<see cref="DomainRowId"/>).
/// </summary>
public class VersionedRowEntity : ProjectScopedEntity, IVersionableEntity, ISoftDeletableEntity
{
    /// <summary>
    /// Soft link to the governing <see cref="VersionedHeaderEntity"/> (no cross-boundary FK per TG008).
    /// </summary>
    public required Guid VersionedHeaderId { get; set; }

    /// <summary>
    /// Logical entity type name matching the key in VersioningMergeProfiles.json (e.g., "CalendarEntity").
    /// </summary>
    public required string EntityType { get; set; }

    /// <summary>
    /// Soft Guid of the matched live domain row; null indicates a brand-new row to be inserted on finalization.
    /// </summary>
    public Guid? DomainRowId { get; set; }

    /// <summary>
    /// Optional parent VersionedRowEntity Id for hierarchical parent-before-child finalization ordering.
    /// </summary>
    public Guid? ParentVersionedRowId { get; set; }

    public required VersionedRowChangeTypeEnum ChangeType { get; set; }

    /// <summary>
    /// Proposed row data serialized as JSON (stored as PostgreSQL jsonb).
    /// </summary>
    public required string PayloadJson { get; set; }

    /// <summary>
    /// Snapshot of the live domain row at the time the draft was created (stored as PostgreSQL jsonb).
    /// </summary>
    public string? BaseSnapshotJson { get; set; }

    /// <summary>
    /// Per-field user approval map for Merge 1-by-1 mode (stored as PostgreSQL jsonb).
    /// </summary>
    public string? FieldDecisionsJson { get; set; }

    // --- IVersionableEntity ---
    public Guid RelId { get; set; }
    public int VerNum { get; set; }
    public Guid ParentRowId { get; set; }

    public void SetVersionNumber(int newVersion)
    {
        if (newVersion <= VerNum)
        {
            throw new InvalidOperationException($"New version ({newVersion}) must be greater than current version ({VerNum}).");
        }
        VerNum = newVersion;
    }

    // --- ISoftDeletableEntity ---
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
}
