using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Root of the internal asset repair module (SPEC-003). Shows the technician's hardware work, the selected internal asset's
/// identity and append-only histories read-only, and opens a repair record linked to the ticket and the asset by explicit
/// type and key. Asset loads are cancellable and latest-wins: a late answer for an earlier selection is discarded.
/// It never registers assets, issues tags, transfers custody or holds stock.
/// </summary>
public sealed partial class AssetRepairViewModel : ObservableObject, Goldtech.Desktop.Core.Modules.IModuleReset
{
    private readonly IAssetRepairApi _api;
    private readonly SessionState? _session;
    private readonly IdempotencyKeys _openKeys = new();
    private CancellationTokenSource? _loadCts;
    private long _loadSequence;
    private InternalAssetKey? _requested;

    public AssetRepairViewModel(IAssetRepairApi api, SessionState? session = null)
    {
        _api = api;
        _session = session;
    }

    public ObservableCollection<RepairWorkItem> WorkItems { get; } = [];

    public ObservableCollection<InstalledComponent> Components { get; } = [];

    public ObservableCollection<ComponentHistoryEntry> ComponentHistory { get; } = [];

    public ObservableCollection<MaintenanceEntry> MaintenanceHistory { get; } = [];

    public ObservableCollection<RepairRecord> Repairs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAsset))]
    [NotifyCanExecuteChangedFor(nameof(OpenRepairCommand))]
    private InternalAsset? asset;

    /// <summary>The ticket the asset was opened from. Null when the asset was only looked up for reading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpenRepairHint))]
    [NotifyCanExecuteChangedFor(nameof(OpenRepairCommand))]
    private RepairWorkItem? activeWork;

    [ObservableProperty]
    private string serviceTagQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChange))]
    private ComponentChangeViewModel? change;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelLoadCommand))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenRepairCommand))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenRepairCommand))]
    private bool isReadOnly;

    [ObservableProperty]
    private string? errorMessage;

    public bool HasAsset => Asset is not null;

    public bool HasChange => Change is not null;

    public string OpenRepairHint => ActiveWork is null
        ? "Read-only lookup. Open the asset from one of your tickets to record a component change."
        : $"Linked to ticket {ActiveWork.TicketShortId}: {ActiveWork.TicketTitle}";

    [RelayCommand]
    private async Task LoadWorkAsync(CancellationToken ct)
    {
        var result = await _api.ListRepairWorkAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            Report(result.Error!);
            return;
        }

        ErrorMessage = null;
        Replace(WorkItems, result.Value!);
    }

    /// <summary>Opens the internal asset named by one of the technician's tickets.</summary>
    [RelayCommand]
    private Task OpenWorkItemAsync(RepairWorkItem? item) =>
        item is null ? Task.CompletedTask : SelectAsync(item.Asset, item);

    /// <summary>Read-only lookup by service tag (typed or keyboard-wedge scanned). The server decides what the tag denotes.</summary>
    [RelayCommand]
    private Task LookUpAsync()
    {
        if (string.IsNullOrWhiteSpace(ServiceTagQuery))
        {
            ErrorMessage = "Enter or scan a service tag.";
            return Task.CompletedTask;
        }

        return SelectAsync(new InternalAssetKey(ServiceTagQuery), null);
    }

    [RelayCommand(CanExecute = nameof(IsLoading))]
    private void CancelLoad() => _loadCts?.Cancel();

    private bool CanOpenRepair() => HasAsset && ActiveWork is not null && !IsBusy && !IsReadOnly;

    [RelayCommand(CanExecute = nameof(CanOpenRepair), AllowConcurrentExecutions = true)]
    private async Task OpenRepairAsync()
    {
        if (!CanOpenRepair())
        {
            return;
        }

        var work = ActiveWork!;
        var key = _openKeys.KeyFor("open-repair", string.Empty, $"{work.TicketId}|{work.Asset}");
        IsBusy = true;
        try
        {
            var result = await _api.OpenRepairAsync(work.TicketId, work.Asset, key, default).ConfigureAwait(true);
            if (ActiveWork != work)
            {
                return; // the user moved on; this answer belongs to an earlier selection
            }

            if (!result.IsSuccess)
            {
                Report(result.Error!);
                return;
            }

            _openKeys.Reset();
            ErrorMessage = null;
            Change = new ComponentChangeViewModel(_api, result.Value!, Components, OnChildError, () => RefreshAsync(work.Asset));
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync(work.Asset).ConfigureAwait(true);
    }

    /// <summary>Selecting another asset discards the previous form and supersedes any in-flight load.</summary>
    private Task SelectAsync(InternalAssetKey key, RepairWorkItem? work)
    {
        Change = null;
        ActiveWork = work;
        IsReadOnly = false;
        _openKeys.Reset();
        ClearAsset();
        return LoadAssetAsync(key);
    }

    /// <summary>Re-reads the asset only if it is still the one the user asked for.</summary>
    private Task RefreshAsync(InternalAssetKey key) => _requested == key ? LoadAssetAsync(key) : Task.CompletedTask;

    private async Task LoadAssetAsync(InternalAssetKey key)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var sequence = ++_loadSequence;
        _requested = key;
        IsLoading = true;
        try
        {
            var result = await _api.GetAssetAsync(key, cts.Token).ConfigureAwait(true);
            if (sequence != _loadSequence)
            {
                return; // latest wins: never let a late answer overwrite a newer selection
            }

            if (cts.IsCancellationRequested)
            {
                ErrorMessage = "Cancelled.";
                return;
            }

            if (!result.IsSuccess)
            {
                Report(result.Error!); // keep what is shown; a failed refresh never invents or clears data silently
                return;
            }

            ErrorMessage = null;
            Apply(result.Value!);
        }
        catch (OperationCanceledException)
        {
            if (sequence == _loadSequence)
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (sequence == _loadSequence)
            {
                IsLoading = false;
            }
        }
    }

    private void Apply(InternalAssetDetail detail)
    {
        Asset = detail.Asset;
        Replace(Components, detail.Components);
        Replace(ComponentHistory, [.. detail.ComponentHistory.OrderByDescending(h => h.At)]);
        Replace(MaintenanceHistory, [.. detail.MaintenanceHistory.OrderByDescending(h => h.At)]);
        Replace(Repairs, detail.Repairs);
    }

    /// <summary>Drops every record and unsaved input and cancels an in-flight load (sign-out, or a different user signs in).</summary>
    public void Reset()
    {
        _loadCts?.Cancel();
        ClearAsset();
        Change = null;
        ActiveWork = null;
        ServiceTagQuery = string.Empty;
        ErrorMessage = null;
        IsReadOnly = false;
    }

    private void ClearAsset()
    {
        Asset = null;
        Components.Clear();
        ComponentHistory.Clear();
        MaintenanceHistory.Clear();
        Repairs.Clear();
    }

    private void OnChildError(ApiError error)
    {
        if (error.Kind == ApiErrorKind.Unauthorized)
        {
            _session?.ReportExpired();
        }
    }

    private void Report(ApiError error)
    {
        ErrorMessage = AssetRepairMessages.For(error);
        if (error.Kind == ApiErrorKind.Forbidden)
        {
            IsReadOnly = true;
        }

        OnChildError(error);
    }

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
