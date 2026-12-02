// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Base;
using BlazorEnterprise.Core.Domain.Tasks;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Domain.Sprints;

/// <summary>
/// Assignment of a task item to a sprint iteration, tracking movement and effort.
/// </summary>
public class SprintItemVersionEntity : ProjectScopedEntity, IUnversionedEntity, ISoftDeletableEntity
{
    // Inherits ProjectId from ProjectScopedEntity

    public required Guid ItemId { get; set; }

    public Guid? SprintId { get; set; }

    public double EstimatedHours { get; set; }

    public double ActualHours { get; set; }

    public TaskStatusEnum Status { get; set; }

    public DateTime EffectiveFromDate { get; set; }

    public DateTime? EffectiveToDate { get; set; }

    // --- ISoftDeletableEntity ---
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    // --- Navigation Properties ---
    public SprintEntity? Sprint { get; set; }
    public TaskEntity? Item { get; set; }
}
