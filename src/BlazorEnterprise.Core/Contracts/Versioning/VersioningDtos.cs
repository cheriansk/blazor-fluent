// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Contracts.Versioning;

/// <summary>
/// Allowlist merge profile loaded from VersioningMergeProfiles.json for a single entity type.
/// Any field not listed in CompareAndOverwrite is automatically ignored.
/// </summary>
public sealed class VersioningMergeProfile
{
    public string EntityType { get; set; } = string.Empty;
    public List<string> MatchKeys { get; set; } = [];
    public List<string> CompareAndOverwrite { get; set; } = [];
}

/// <summary>
/// Single field-level difference between a live domain row and a VersionedRowEntity draft payload.
/// </summary>
public sealed class FieldDiffDto
{
    public string FieldName { get; set; } = string.Empty;
    public string? LiveValue { get; set; }
    public string? DraftValue { get; set; }
    public bool IsApproved { get; set; }
}

/// <summary>
/// Summary of a VersionedHeaderEntity for UI review and history lists.
/// </summary>
public sealed class VersionedHeaderSummaryDto
{
    public Guid Id { get; set; }
    public VersionedFeatureTypeEnum FeatureType { get; set; }
    public TaskLevelEnum ScopeLevel { get; set; }
    public Guid? ProgramId { get; set; }
    public Guid? ProjectId { get; set; }
    public VersionedSourceEnum Source { get; set; }
    public Guid? SourceImportFileId { get; set; }
    public int VerNum { get; set; }
    public string Name { get; set; } = string.Empty;
    public string OwnerUserId { get; set; } = string.Empty;
    public VersionedHeaderStatusEnum Status { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? FinalizedAtUtc { get; set; }
    public string? FinalizedBy { get; set; }
    public DateTime? RetentionUntilUtc { get; set; }
    public int AddedCount { get; set; }
    public int ModifiedCount { get; set; }
    public int UnchangedCount { get; set; }
    public int MissingCount { get; set; }
}

/// <summary>
/// Reviewable diff row combining VersionedRowEntity metadata with computed field diffs.
/// </summary>
public sealed class VersionedRowDiffDto
{
    public Guid RowId { get; set; }
    public Guid? DomainRowId { get; set; }
    public Guid? ParentVersionedRowId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public VersionedRowChangeTypeEnum ChangeType { get; set; }
    public string DisplayLabel { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public List<FieldDiffDto> FieldDiffs { get; set; } = [];
}

/// <summary>
/// Input row submitted when creating or updating an open draft.
/// </summary>
public sealed class DraftRowInputDto
{
    public Guid? RowId { get; set; }
    public Guid? DomainRowId { get; set; }
    public Guid? ParentDraftRowId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
}

/// <summary>
/// Comparison report between any two VersionedHeaderEntity snapshots (e.g., v1 vs v3, or Last Finalized vs Open Draft).
/// </summary>
public sealed class VersionComparisonReportDto
{
    public VersionedHeaderSummaryDto LeftHeader { get; set; } = new();
    public VersionedHeaderSummaryDto RightHeader { get; set; } = new();
    public int AddedCount { get; set; }
    public int ModifiedCount { get; set; }
    public int UnchangedCount { get; set; }
    public int MissingCount { get; set; }
    public List<VersionedRowDiffDto> RowDiffs { get; set; } = [];
}
