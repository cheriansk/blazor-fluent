// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Domain.Identity;
using BlazorEnterprise.Core.Dtos;
using BlazorEnterprise.Shared.DataListTypes;
using BlazorEnterprise.Shared.Extensions;
using Microsoft.AspNetCore.Components;

namespace BlazorEnterprise.Web.Components.Pages.Resources;

public partial class ResourceManagementPage : ComponentBase, IDisposable
{
    [Inject] private IResourceManagementService ResourceService { get; set; } = default!;
    [Inject] private IProjectContext ProjectContext { get; set; } = default!;
    [Inject] private NavigationManager NavManager { get; set; } = default!;
    [Inject] private ILogger<ResourceManagementPage> Logger { get; set; } = default!;

    private ResourcePlanSummaryDto? _planSummary;
    private bool _isReadOnly => false;

    private string _filterName = string.Empty;
    private string _filterRole = string.Empty;

    private bool _showAddResourceModal;
    private List<UserEntity> _availableUsers = new();

    private IEnumerable<ResourceDailyAllocationDto> FilteredResources
    {
        get
        {
            if (_planSummary == null) return Enumerable.Empty<ResourceDailyAllocationDto>();

            var list = _planSummary.Resources.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(_filterName))
            {
                list = list.Where(r => r.ResourceName.Contains(_filterName, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(_filterRole) && _filterRole.TryToEnum<ProjectResourceRoleEnum>(out var roleVal))
            {
                list = list.Where(r => r.Role == roleVal);
            }
            return list;
        }
    }

    protected override async Task OnInitializedAsync()
    {
        ProjectContext.OnChange += HandleProjectChanged;
        await LoadPageDataAsync();
    }

    private async void HandleProjectChanged()
    {
        try
        {
            await InvokeAsync(async () =>
            {
                await LoadPageDataAsync();
                StateHasChanged();
            });
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to refresh resource management page on project change.");
            await DispatchExceptionAsync(ex);
        }
    }

    private async Task LoadPageDataAsync()
    {
        if (!ProjectContext.HasProject) return;

        var projectId = ProjectContext.ProjectId!.Value;
        _planSummary = await ResourceService.GetResourcePlanSummaryAsync(projectId);
    }

    private async Task OpenAddResourceModal()
    {
        if (!ProjectContext.HasProject) return;
        _availableUsers = await ResourceService.GetAvailableProjectUsersAsync(ProjectContext.ProjectId!.Value);
        _showAddResourceModal = true;
    }

    private async Task HandleUsersSelected(List<(Guid UserId, ProjectResourceRoleEnum Role)> selections)
    {
        _showAddResourceModal = false;
        if (!ProjectContext.HasProject) return;

        foreach (var (userId, role) in selections)
        {
            await ResourceService.AddResourceAsync(ProjectContext.ProjectId!.Value, userId, role);
        }

        await LoadPageDataAsync();
    }

    private async Task RemoveResource(Guid projectResourceId)
    {
        await ResourceService.RemoveResourceAsync(projectResourceId);
        await LoadPageDataAsync();
    }

    private async Task UpdateResourceRole(Guid projectResourceId, string? roleStr)
    {
        if (roleStr.TryToEnum<ProjectResourceRoleEnum>(out var roleVal))
        {
            await ResourceService.UpdateResourceRoleAsync(projectResourceId, roleVal);
            await LoadPageDataAsync();
        }
    }

    private async Task SetCellAllocation(Guid projectResourceId, DateTime date, string? valueStr)
    {
        if (_planSummary == null || !ProjectContext.HasProject) return;
        if (int.TryParse(valueStr, out var pct))
        {
            pct = Math.Clamp(pct, 0, 100);
            await ResourceService.SetResourceAllocationAsync(ProjectContext.ProjectId!.Value, projectResourceId, date, pct);
            await LoadPageDataAsync();
        }
    }

    private static string GetCellCssClass(int pct) => pct switch
    {
        0 => "cell-0",
        <= 50 => "cell-partial",
        < 100 => "cell-high",
        _ => "cell-full"
    };

    public void Dispose()
    {
        ProjectContext.OnChange -= HandleProjectChanged;
    }
}
