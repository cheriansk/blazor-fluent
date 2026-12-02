// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Base;

namespace BlazorEnterprise.Core.Domain.Resources;

/// <summary>
/// Hourly billing/cost rate assigned to a project resource.
/// </summary>
public class ResourceRateEntity : ProjectScopedEntity, IUnversionedEntity, ISoftDeletableEntity
{
    // Inherits ProjectId from ProjectScopedEntity

    public required Guid ProjectResourceId { get; set; }

    public decimal HourlyRate { get; set; }

    public string CurrencyCode { get; set; } = string.Empty;

    public DateTime? EffectiveFromDate { get; set; }

    public DateTime? EffectiveToDate { get; set; }

    // --- ISoftDeletableEntity ---
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    // --- Navigation Properties ---
    public ProjectResourceEntity? ProjectResource { get; set; }
}
