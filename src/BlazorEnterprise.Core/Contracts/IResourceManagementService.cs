// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Domain.Identity;
using BlazorEnterprise.Core.Domain.Resources;
using BlazorEnterprise.Core.Dtos;
using BlazorEnterprise.Shared.DataListTypes;

namespace BlazorEnterprise.Core.Contracts;

public interface IResourceManagementService
{
    // --- Resource Roster ---
    Task<List<ProjectResourceDto>> GetProjectResourcesAsync(Guid projectId, CancellationToken cancellationToken = default);
    Task<List<UserEntity>> GetAvailableProjectUsersAsync(Guid projectId, CancellationToken cancellationToken = default);
    Task<ProjectResourceEntity> AddResourceAsync(Guid projectId, Guid userEntityId, ProjectResourceRoleEnum role, CancellationToken cancellationToken = default);
    Task RemoveResourceAsync(Guid projectResourceId, CancellationToken cancellationToken = default);
    Task UpdateResourceRoleAsync(Guid projectResourceId, ProjectResourceRoleEnum newRole, CancellationToken cancellationToken = default);

    // --- Allocation Plan ---
    Task<ResourcePlanSummaryDto> GetResourcePlanSummaryAsync(Guid projectId, CancellationToken cancellationToken = default);
    Task SetResourceAllocationAsync(Guid projectId, Guid projectResourceId, DateTime date, int allocationPercentage, CancellationToken cancellationToken = default);
    Task BulkSetAllocationAsync(Guid projectId, Guid projectResourceId, DateTime startDate, DateTime endDate, int allocationPercentage, CancellationToken cancellationToken = default);
    Task CopyPreviousDayAllocationAsync(Guid projectId, Guid projectResourceId, DateTime targetDate, CancellationToken cancellationToken = default);

    // --- Rates & Rate Card ---
    Task<List<ProjectResourceDto>> GetRateCardAsync(Guid projectId, CancellationToken cancellationToken = default);
    Task SetResourceRateAsync(Guid projectId, Guid projectResourceId, decimal hourlyRate, string currency = "USD", CancellationToken cancellationToken = default);
    Task BulkSetRateByRoleAsync(Guid projectId, ProjectResourceRoleEnum role, decimal hourlyRate, string currency = "USD", CancellationToken cancellationToken = default);
}
