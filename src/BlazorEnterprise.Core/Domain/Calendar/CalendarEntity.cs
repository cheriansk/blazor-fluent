// [NEED-HUMAN-REVIEW]
using System;
using System.Collections.Generic;
using BlazorEnterprise.Core.Domain.Base;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Domain.Calendar;

/// <summary>
/// Unified timeline and milestone calendar entity across Program and Project levels.
/// Associated with Program or Project via Hierarchy Scoping (<c>ProgramRelationEntity</c> / <c>ProjectRelationEntity</c>).
/// </summary>
public class CalendarEntity : BaseCalendarEntity, IUnversionedEntity
{
    /// <summary>
    /// Optional identifier linking project-level milestone gates to parent program timeline entries.
    /// </summary>
    public Guid? ParentProgramCalendarId { get; set; }

    // --- Navigation Properties ---

    /// <summary>
    /// Governing parent timeline row when this entry is a Milestone.
    /// </summary>
    public CalendarEntity? ParentTimeline { get; set; }

    /// <summary>
    /// Child milestones scheduled under this timeline row.
    /// </summary>
    public ICollection<CalendarEntity> Milestones { get; set; } = new List<CalendarEntity>();
}
