// [NEED-HUMAN-REVIEW]
using System.ComponentModel.DataAnnotations;
using BlazorEnterprise.Shared.Attributes;

namespace BlazorEnterprise.Shared.DataListTypes;

/// <summary>
/// Domain feature participating in the draft-area versioning framework.
/// </summary>
[ClassificationEnum]
public enum VersionedFeatureTypeEnum
{
    [Display(Name = "Program Calendar", Description = "Program-level timeline and milestone calendar")]
    ProgramCalendar = 1,

    [Display(Name = "Project Calendar", Description = "Project-level timeline and milestone calendar")]
    ProjectCalendar = 2,

    [Display(Name = "Resource Allocation", Description = "Project resource daily allocation plan")]
    ResourceAllocation = 3,

    [Display(Name = "Resource Rate Card", Description = "Project resource hourly rate card")]
    ResourceRate = 4,

    [Display(Name = "Tasks", Description = "Project or program tasks")]
    Tasks = 5
}

/// <summary>
/// Origin of a versioned draft header.
/// </summary>
[ClassificationEnum]
public enum VersionedSourceEnum
{
    [Display(Name = "File Import", Description = "Created from a staged file import batch")]
    FileImport = 1,

    [Display(Name = "User Edit", Description = "Created manually by a user in the UI for iterative draft editing")]
    UserEdit = 2
}

/// <summary>
/// Lifecycle status of a VersionedHeaderEntity.
/// </summary>
[LifecycleEnum]
public enum VersionedHeaderStatusEnum
{
    [Display(Name = "Open", Description = "Active working draft open for review or continuous editing")]
    Open = 1,

    [Display(Name = "Finalized", Description = "Approved and merged into live domain rows")]
    Finalized = 2,

    [Display(Name = "Discarded", Description = "Abandoned without modifying live domain rows")]
    Discarded = 3
}

public static class VersionedHeaderStatusEnumDefinitions
{
    public static readonly IReadOnlyDictionary<VersionedHeaderStatusEnum, IReadOnlySet<VersionedHeaderStatusEnum>> AllowedTransitions =
        new Dictionary<VersionedHeaderStatusEnum, IReadOnlySet<VersionedHeaderStatusEnum>>
        {
            [VersionedHeaderStatusEnum.Open] = new HashSet<VersionedHeaderStatusEnum>
            {
                VersionedHeaderStatusEnum.Finalized,
                VersionedHeaderStatusEnum.Discarded
            },
            [VersionedHeaderStatusEnum.Finalized] = new HashSet<VersionedHeaderStatusEnum>(),
            [VersionedHeaderStatusEnum.Discarded] = new HashSet<VersionedHeaderStatusEnum>()
        };
}

/// <summary>
/// Diff classification of a VersionedRowEntity compared against the live domain table.
/// </summary>
[ClassificationEnum]
public enum VersionedRowChangeTypeEnum
{
    [Display(Name = "Added", Description = "New row not present in the live domain table")]
    Added = 1,

    [Display(Name = "Modified", Description = "Existing live row with one or more differing compareAndOverwrite fields")]
    Modified = 2,

    [Display(Name = "Unchanged", Description = "Existing live row with no differing compareAndOverwrite fields")]
    Unchanged = 3,

    [Display(Name = "Missing", Description = "Live domain row absent from the new file import or marked removed in draft")]
    Missing = 4
}

/// <summary>
/// Strategy selected by the user when finalizing a VersionedHeaderEntity.
/// </summary>
[ClassificationEnum]
public enum MergeModeEnum
{
    [Display(Name = "Overwrite All", Description = "Copy all compareAndOverwrite fields for all draft rows into live domain rows")]
    OverwriteAll = 1,

    [Display(Name = "Merge 1-by-1", Description = "Apply only the per-field decisions approved by the user")]
    MergeOneByOne = 2
}
