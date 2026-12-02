// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Base;

namespace BlazorEnterprise.Core.Domain.Resources;

/// <summary>
/// Daily resource allocation percentage for a project resource.
/// </summary>
public class ResourceAllocationEntity : ProjectScopedEntity, IUnversionedEntity, ISoftDeletableEntity
{
    // Inherits ProjectId from ProjectScopedEntity

    public required Guid ProjectResourceId { get; set; }

    public required DateTime AllocationDate { get; set; }

    /// <summary>
    /// Allocation percentage for this day (0 - 100).
    /// </summary>
    public int AllocationPercentage { get; set; }

    // --- ISoftDeletableEntity ---
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    // --- Navigation Properties ---
    public ProjectResourceEntity? ProjectResource { get; set; }
}
