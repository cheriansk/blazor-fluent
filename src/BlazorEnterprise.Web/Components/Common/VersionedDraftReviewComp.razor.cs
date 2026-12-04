// [NEED-HUMAN-REVIEW]
using System.Text.Json;
using BlazorEnterprise.Core.Contracts;
using BlazorEnterprise.Core.Contracts.Versioning;
using BlazorEnterprise.Core.Domain.Calendar;
using BlazorEnterprise.Shared.Contracts.Engine.Client;
using BlazorEnterprise.Shared.DataListTypes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace BlazorEnterprise.Web.Components.Common;

public partial class VersionedDraftReviewComp : ComponentBase
{
    [Inject] private IVersioningService VersioningService { get; set; } = default!;
    [Inject] private ITenantContext TenantContext { get; set; } = default!;
    [Inject] private ICorrelationContext CorrelationContext { get; set; } = default!;
    [Inject] private ILogger<VersionedDraftReviewComp> Logger { get; set; } = default!;

    [Parameter, EditorRequired] public VersionedFeatureTypeEnum FeatureType { get; set; }
    [Parameter] public TaskLevelEnum ScopeLevel { get; set; } = TaskLevelEnum.Project;
    [Parameter] public Guid? ProgramId { get; set; }
    [Parameter] public Guid? ProjectId { get; set; }
    [Parameter] public EventCallback OnDraftFinalized { get; set; }

    private VersionedHeaderSummaryDto? _openDraft;
    private List<VersionedHeaderSummaryDto> _history = [];
    private List<VersionedRowDiffDto> _rowDiffs = [];
    private List<EditableCalendarDraftRow> _editableRows = [];
    private string _newDraftName = string.Empty;
    private bool _isBusy;
    private string? _errorMessage;

    private bool _isCompareMode;
    private Guid _leftCompareHeaderId;
    private Guid _rightCompareHeaderId;
    private VersionComparisonReportDto? _comparisonReport;
    private string? _exportedMarkdown;

    protected override async Task OnParametersSetAsync()
    {
        await LoadOpenDraftAsync();
    }

    public async Task LoadOpenDraftAsync()
    {
        if (!TenantContext.HasActiveTenant) return;
        try
        {
            _errorMessage = null;
            _history = (await VersioningService.GetDraftHistoryAsync(TenantContext.TenantId, FeatureType, ProgramId, ProjectId)).ToList();
            if (_history.Count >= 2 && (_leftCompareHeaderId == Guid.Empty || _rightCompareHeaderId == Guid.Empty))
            {
                _rightCompareHeaderId = _history[0].Id;
                _leftCompareHeaderId = _history[1].Id;
            }
            _openDraft = await VersioningService.GetOpenDraftAsync(TenantContext.TenantId, FeatureType, ProgramId, ProjectId);
            if (_openDraft != null)
            {
                _rowDiffs = (await VersioningService.GetDraftRowDiffsAsync(_openDraft.Id)).ToList();
                _editableRows = _openDraft.Source == VersionedSourceEnum.UserEdit
                    ? _rowDiffs.Select(ParseEditableRow).ToList()
                    : [];
            }
            else
            {
                _rowDiffs.Clear();
                _editableRows.Clear();
            }
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to load open draft for {FeatureType}. CorrelationId: {CorrelationId}", FeatureType, corrId);
            _errorMessage = $"Unable to load draft review. Please try again or share Reference ID: {corrId} with your administrator.";
        }
    }

    private async Task CreateUserDraftAsync()
    {
        if (!TenantContext.HasActiveTenant || _isBusy) return;
        _isBusy = true;
        _errorMessage = null;
        try
        {
            var result = await VersioningService.CreateDraftAsync(
                tenantId: TenantContext.TenantId,
                featureType: FeatureType,
                scopeLevel: ScopeLevel,
                source: VersionedSourceEnum.UserEdit,
                name: string.IsNullOrWhiteSpace(_newDraftName) ? null : _newDraftName.Trim(),
                rows: null,
                programId: ProgramId,
                projectId: ProjectId);

            if (!result.Succeeded)
            {
                _errorMessage = result.Errors.FirstOrDefault() ?? "Unable to create draft.";
                return;
            }

            _newDraftName = string.Empty;
            await LoadOpenDraftAsync();
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to create user draft for {FeatureType}. CorrelationId: {CorrelationId}", FeatureType, corrId);
            _errorMessage = $"Unable to create draft. Please try again or share Reference ID: {corrId} with your administrator.";
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task SaveDraftEditsAsync()
    {
        if (_openDraft == null || _isBusy) return;
        _isBusy = true;
        _errorMessage = null;
        try
        {
            var inputs = _editableRows.Select(r => new DraftRowInputDto
            {
                RowId = r.RowId,
                DomainRowId = r.DomainRowId,
                EntityType = nameof(CalendarEntity),
                PayloadJson = JsonSerializer.Serialize(new
                {
                    r.Title,
                    StartDate = r.StartDateText,
                    EndDate = string.IsNullOrWhiteSpace(r.EndDateText) ? null : r.EndDateText,
                    r.EntryType,
                    r.Status,
                    r.OwnerEmails
                })
            }).ToList();

            var result = await VersioningService.SaveDraftRowsAsync(_openDraft.Id, inputs);
            if (!result.Succeeded)
            {
                _errorMessage = result.Errors.FirstOrDefault() ?? "Unable to save draft edits.";
                return;
            }

            await LoadOpenDraftAsync();
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to save draft edits for {HeaderId}. CorrelationId: {CorrelationId}", _openDraft.Id, corrId);
            _errorMessage = $"Unable to save draft edits. Please try again or share Reference ID: {corrId} with your administrator.";
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task ToggleFieldDecisionAsync(VersionedRowDiffDto row, FieldDiffDto diff, bool approved)
    {
        diff.IsApproved = approved;
        try
        {
            var decisions = row.FieldDiffs.ToDictionary(f => f.FieldName, f => f.IsApproved);
            await VersioningService.SaveFieldDecisionsAsync(row.RowId, decisions);
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to save field decision for Row {RowId}. CorrelationId: {CorrelationId}", row.RowId, corrId);
            _errorMessage = $"Unable to save merge decision. Reference ID: {corrId}";
        }
    }

    private Task FinalizeOverwriteAllAsync() => FinalizeAsync(MergeModeEnum.OverwriteAll);
    private Task FinalizeMergeOneByOneAsync() => FinalizeAsync(MergeModeEnum.MergeOneByOne);

    private async Task FinalizeAsync(MergeModeEnum mode)
    {
        if (_openDraft == null || _isBusy) return;
        _isBusy = true;
        _errorMessage = null;
        try
        {
            var result = await VersioningService.FinalizeDraftAsync(_openDraft.Id, mode);
            if (!result.Succeeded)
            {
                _errorMessage = result.Errors.FirstOrDefault() ?? "Unable to finalize draft.";
                return;
            }

            await LoadOpenDraftAsync();
            if (OnDraftFinalized.HasDelegate)
            {
                await OnDraftFinalized.InvokeAsync();
            }
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to finalize draft {HeaderId}. CorrelationId: {CorrelationId}", _openDraft.Id, corrId);
            _errorMessage = $"Unable to finalize draft. Please try again or share Reference ID: {corrId} with your administrator.";
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task DiscardAsync()
    {
        if (_openDraft == null || _isBusy) return;
        _isBusy = true;
        _errorMessage = null;
        try
        {
            await VersioningService.DiscardDraftAsync(_openDraft.Id);
            await LoadOpenDraftAsync();
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to discard draft {HeaderId}. CorrelationId: {CorrelationId}", _openDraft.Id, corrId);
            _errorMessage = $"Unable to discard draft. Please try again or share Reference ID: {corrId} with your administrator.";
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void SwitchToDraftMode()
    {
        _isCompareMode = false;
        _exportedMarkdown = null;
    }

    private void SwitchToCompareMode()
    {
        _isCompareMode = true;
    }

    private void OnLeftVersionChanged(ChangeEventArgs e)
    {
        if (Guid.TryParse(e.Value?.ToString(), out var id)) _leftCompareHeaderId = id;
    }

    private void OnRightVersionChanged(ChangeEventArgs e)
    {
        if (Guid.TryParse(e.Value?.ToString(), out var id)) _rightCompareHeaderId = id;
    }

    private async Task RunVersionComparisonAsync()
    {
        if (_leftCompareHeaderId == Guid.Empty || _rightCompareHeaderId == Guid.Empty || _isBusy) return;
        _isBusy = true;
        _errorMessage = null;
        _exportedMarkdown = null;
        try
        {
            var result = await VersioningService.CompareVersionsAsync(_leftCompareHeaderId, _rightCompareHeaderId);
            if (!result.Succeeded)
            {
                _errorMessage = result.Errors.FirstOrDefault() ?? "Unable to compare versions.";
                return;
            }
            _comparisonReport = result.Data;
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to compare versions {Left} vs {Right}. CorrelationId: {CorrelationId}", _leftCompareHeaderId, _rightCompareHeaderId, corrId);
            _errorMessage = $"Unable to compare versions. Reference ID: {corrId}";
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task GenerateMarkdownReportAsync()
    {
        if (_leftCompareHeaderId == Guid.Empty || _rightCompareHeaderId == Guid.Empty || _isBusy) return;
        _isBusy = true;
        _errorMessage = null;
        try
        {
            var result = await VersioningService.ExportComparisonMarkdownAsync(_leftCompareHeaderId, _rightCompareHeaderId);
            if (result.Succeeded)
            {
                _exportedMarkdown = result.Data;
            }
            else
            {
                _errorMessage = result.Errors.FirstOrDefault() ?? "Unable to generate report.";
            }
        }
        catch (Exception ex)
        {
            var corrId = CorrelationContext?.CorrelationId ?? "unknown";
            Logger.LogError(ex, "Failed to export comparison report. CorrelationId: {CorrelationId}", corrId);
            _errorMessage = $"Unable to generate report. Reference ID: {corrId}";
        }
        finally
        {
            _isBusy = false;
        }
    }

    private static EditableCalendarDraftRow ParseEditableRow(VersionedRowDiffDto row)
    {
        using var doc = JsonDocument.Parse(row.PayloadJson);
        var root = doc.RootElement;
        return new EditableCalendarDraftRow
        {
            RowId = row.RowId,
            DomainRowId = row.DomainRowId,
            Title = ReadString(root, "title") ?? row.DisplayLabel,
            StartDateText = NormalizeDate(ReadString(root, "startDate")),
            EndDateText = NormalizeDate(ReadString(root, "endDate")),
            EntryType = ReadString(root, "entryType") ?? "Timeline",
            Status = ReadString(root, "status") ?? "Scheduled",
            OwnerEmails = ReadString(root, "ownerEmails") ?? string.Empty
        };
    }

    private static string? ReadString(JsonElement root, string name)
    {
        foreach (var p in root.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
            }
        }
        return null;
    }

    private static string NormalizeDate(string? raw) =>
        DateTime.TryParse(raw, out var dt) ? dt.ToString("yyyy-MM-dd") : (raw ?? string.Empty);

    private sealed class EditableCalendarDraftRow
    {
        public Guid RowId { get; set; }
        public Guid? DomainRowId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string StartDateText { get; set; } = string.Empty;
        public string EndDateText { get; set; } = string.Empty;
        public string EntryType { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string OwnerEmails { get; set; } = string.Empty;
    }
}
