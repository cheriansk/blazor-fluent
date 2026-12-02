// [NEED-HUMAN-REVIEW]
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Dtos;
using BlazorEnterprise.Shared.DataListTypes;
using Microsoft.AspNetCore.Components;

namespace BlazorEnterprise.Web.Components.Pages.Settings;

public partial class SettingsRateCardTab : ComponentBase, IDisposable
{
    [Inject] private IResourceManagementService ResourceService { get; set; } = default!;
    [Inject] private IProjectContext ProjectContext { get; set; } = default!;
    [Inject] private ILogger<SettingsRateCardTab> Logger { get; set; } = default!;

    private List<ProjectResourceDto> _resources = new();
    private string _searchTerm = string.Empty;

    private ProjectResourceRoleEnum _bulkRole = ProjectResourceRoleEnum.Developer;
    private decimal _bulkRate = 100m;

    private int _lastResourceCount = -1;
    private string _lastSearch = "";

    protected override bool ShouldRender()
    {
        var should = _resources.Count != _lastResourceCount ||
                     _searchTerm != _lastSearch;

        if (should)
        {
            _lastResourceCount = _resources.Count;
            _lastSearch = _searchTerm;
        }

        return should;
    }

    private IEnumerable<ProjectResourceDto> FilteredResources => _resources
        .Where(r => string.IsNullOrWhiteSpace(_searchTerm) ||
                    r.UserName.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase) ||
                    r.UserEmail.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase));

    protected override async Task OnInitializedAsync()
    {
        ProjectContext.OnChange += HandleProjectChanged;
        await LoadRatesAsync();
    }

    private async void HandleProjectChanged()
    {
        try
        {
            await InvokeAsync(async () =>
            {
                await LoadRatesAsync();
                StateHasChanged();
            });
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to refresh rate card tab on project change.");
            await DispatchExceptionAsync(ex);
        }
    }

    private async Task LoadRatesAsync()
    {
        if (!ProjectContext.HasProject) return;

        var projectId = ProjectContext.ProjectId!.Value;
        _resources = await ResourceService.GetRateCardAsync(projectId);
    }

    private async Task UpdateHourlyRate(Guid resourceId, string? rateStr)
    {
        if (!ProjectContext.HasProject) return;
        if (decimal.TryParse(rateStr, out var rate))
        {
            await ResourceService.SetResourceRateAsync(ProjectContext.ProjectId!.Value, resourceId, rate);
            await LoadRatesAsync();
        }
    }

    private async Task ApplyBulkRate()
    {
        if (!ProjectContext.HasProject) return;
        await ResourceService.BulkSetRateByRoleAsync(
            ProjectContext.ProjectId!.Value,
            _bulkRole,
            _bulkRate);
        await LoadRatesAsync();
    }

    public void Dispose()
    {
        ProjectContext.OnChange -= HandleProjectChanged;
    }
}
