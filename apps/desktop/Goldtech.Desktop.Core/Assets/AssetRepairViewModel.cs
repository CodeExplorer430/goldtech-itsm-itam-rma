using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Root of the internal asset module (SPEC-003). Lists the assets the server scopes to the signed-in user, opens one by list,
/// service tag or scanned QR token, shows its identity and append-only lists read-only, and offers the component-change form only
/// for an asset assigned to the user. The unit of work is the asset and its current ETag: the contract has no repair record or
/// ticket link. Asset loads are cancellable and latest-wins: a late answer for an earlier selection is discarded. It never
/// registers assets, issues tags, transfers custody, assigns technicians, records inspections or holds stock.
/// </summary>
public sealed partial class AssetRepairViewModel : ObservableObject, IModuleReset
{
    public const int AssetPageSize = 50;

    private readonly IAssetRepairApi _api;
    private readonly SessionState? _session;
    private CancellationTokenSource? _loadCts;
    private long _loadSequence;
    private long _listSequence;
    private InternalAssetId? _requested;
    private Guid? _nextCursor;
    private bool _forbidden;

    public AssetRepairViewModel(IAssetRepairApi api, SessionState? session = null)
    {
        _api = api;
        _session = session;
    }

    public ObservableCollection<AssetListItem> Assets { get; } = [];

    public ObservableCollection<InstalledComponent> Components { get; } = [];

    public ObservableCollection<ComponentChangeRecord> ComponentChanges { get; } = [];

    public ObservableCollection<AssetHistoryEntry> AssetHistory { get; } = [];

    public ObservableCollection<InspectionEntry> Inspections { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAsset))]
    [NotifyCanExecuteChangedFor(nameof(RefreshAssetCommand))]
    private InternalAsset? asset;

    [ObservableProperty]
    private string serviceTagQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChange))]
    private ComponentChangeViewModel? change;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelLoadCommand))]
    private bool isLoading;

    [ObservableProperty]
    private bool isListLoading;

    [ObservableProperty]
    private bool hasMoreAssets;

    /// <summary>True once a list read succeeded, so an empty list can say so instead of looking unloaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList))]
    private bool assetsLoaded;

    [ObservableProperty]
    private bool listsTruncated;

    [ObservableProperty]
    private bool isReadOnly;

    [ObservableProperty]
    private string? readOnlyReason;

    [ObservableProperty]
    private string? errorMessage;

    public bool HasAsset => Asset is not null;

    public bool HasChange => Change is not null;

    public bool ShowEmptyList => AssetsLoaded && Assets.Count == 0;

    [RelayCommand]
    private async Task LoadAssetsAsync()
    {
        var sequence = ++_listSequence;
        IsListLoading = true;
        try
        {
            var result = await _api.ListAssetsAsync(null, AssetPageSize, default).ConfigureAwait(true);
            if (sequence != _listSequence)
            {
                return; // reset or a newer load happened meanwhile
            }

            if (!result.IsSuccess)
            {
                Report(result.Error!);
                return;
            }

            ErrorMessage = null;
            Replace(Assets, [.. result.Value!.Items.Select(ToItem)]);
            _nextCursor = result.Value.NextCursor;
            HasMoreAssets = _nextCursor is not null;
            AssetsLoaded = true;
            OnPropertyChanged(nameof(ShowEmptyList));
        }
        finally
        {
            if (sequence == _listSequence)
            {
                IsListLoading = false;
            }
        }
    }

    [RelayCommand]
    private async Task LoadMoreAssetsAsync()
    {
        if (_nextCursor is not { } cursor || IsListLoading)
        {
            return;
        }

        var sequence = ++_listSequence;
        IsListLoading = true;
        try
        {
            var result = await _api.ListAssetsAsync(cursor, AssetPageSize, default).ConfigureAwait(true);
            if (sequence != _listSequence)
            {
                return;
            }

            if (!result.IsSuccess)
            {
                Report(result.Error!);
                return;
            }

            ErrorMessage = null;
            foreach (var item in result.Value!.Items.Where(i => Assets.All(a => a.Asset.Id != i.Id)))
            {
                Assets.Add(ToItem(item));
            }

            _nextCursor = result.Value.NextCursor;
            HasMoreAssets = _nextCursor is not null;
        }
        finally
        {
            if (sequence == _listSequence)
            {
                IsListLoading = false;
            }
        }
    }

    /// <summary>
    /// Opens an asset from the scoped list. The asset is read afresh so the ETag comes from the server. Selection commands allow
    /// concurrent runs: a newer selection supersedes an in-flight one (latest wins) instead of being blocked by it.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task OpenAssetAsync(AssetListItem? item) =>
        item is null ? Task.CompletedTask : LoadAsync(ct => _api.GetAssetAsync(item.Asset.Id, ct), reset: true);

    /// <summary>
    /// Lookup by service tag (typed or keyboard-wedge scanned) or by a scanned QR token (64 hex characters). The server decides what
    /// the input denotes and who may see it; the token is cleared from the box and never appears in any message.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task LookUpAsync()
    {
        var query = ServiceTagQuery.Trim();
        if (query.Length == 0)
        {
            ErrorMessage = "Enter or scan a service tag.";
            return Task.CompletedTask;
        }

        if (HttpAssetRepairApi.IsQrToken(query))
        {
            ServiceTagQuery = string.Empty;
            return LoadAsync(ct => _api.FindByQrTokenAsync(query, ct), reset: true);
        }

        return LoadAsync(ct => AssetLookup.FindByTagAsync(_api, query, ct), reset: true);
    }

    [RelayCommand(CanExecute = nameof(HasAsset), AllowConcurrentExecutions = true)]
    private Task RefreshAssetAsync() =>
        Asset is { } open ? LoadAsync(ct => _api.GetAssetAsync(open.Id, ct), reset: false) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(IsLoading))]
    private void CancelLoad() => _loadCts?.Cancel();

    /// <summary>Drops every record and unsaved input and cancels in-flight loads (sign-out, or a different user signs in).</summary>
    public void Reset()
    {
        _loadCts?.Cancel();
        _loadSequence++;
        _listSequence++;
        _requested = null;
        _nextCursor = null;
        _forbidden = false;
        ClearAsset();
        Change = null;
        Assets.Clear();
        HasMoreAssets = false;
        AssetsLoaded = false;
        IsLoading = false;
        IsListLoading = false;
        ServiceTagQuery = string.Empty;
        ErrorMessage = null;
        IsReadOnly = false;
        ReadOnlyReason = null;
        OnPropertyChanged(nameof(ShowEmptyList));
    }

    /// <summary>Re-reads the asset only if it is still the one the user asked for (used after a write and by the form's reload).</summary>
    private Task RefreshAsync(InternalAssetId id) =>
        _requested == id ? LoadAsync(ct => _api.GetAssetAsync(id, ct), reset: false) : Task.CompletedTask;

    private async Task LoadAsync(Func<CancellationToken, Task<ApiResult<InternalAsset>>> resolve, bool reset)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var sequence = ++_loadSequence;
        if (reset)
        {
            // Selecting another asset discards the previous form and everything read for the previous asset.
            _requested = null;
            _forbidden = false;
            Change = null;
            IsReadOnly = false;
            ReadOnlyReason = null;
            ClearAsset();
        }

        IsLoading = true;
        try
        {
            var head = await resolve(cts.Token).ConfigureAwait(true);
            if (sequence != _loadSequence)
            {
                return; // latest wins: never let a late answer overwrite a newer selection
            }

            if (cts.IsCancellationRequested)
            {
                ErrorMessage = "Cancelled.";
                return;
            }

            if (!head.IsSuccess)
            {
                Report(head.Error!); // keep what is shown; a failed refresh never invents or clears data silently
                return;
            }

            var opened = head.Value!;
            _requested = opened.Id;
            var records = await _api.GetRecordsAsync(opened.Id, cts.Token).ConfigureAwait(true);
            if (sequence != _loadSequence)
            {
                return;
            }

            if (cts.IsCancellationRequested)
            {
                ErrorMessage = "Cancelled.";
                return;
            }

            if (!records.IsSuccess)
            {
                Report(records.Error!); // never show an asset beside lists that failed to load: they would look empty
                return;
            }

            ErrorMessage = null;
            Apply(opened, records.Value!);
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

    private void Apply(InternalAsset opened, AssetRecords records)
    {
        Asset = opened;
        Replace(Components, [.. records.Components.OrderBy(c => c.Slot, StringComparer.Ordinal).ThenBy(c => c.InstallationId)]);
        Replace(ComponentChanges, [.. records.Changes.OrderByDescending(c => c.Id)]);
        Replace(AssetHistory, [.. records.History.OrderByDescending(h => h.Id)]);
        Replace(Inspections, [.. records.Inspections.OrderByDescending(i => i.Id)]);
        ListsTruncated = records.Truncated;
        UpdateWriteAccess(opened);
    }

    /// <summary>
    /// A UI hint decided from the server's own assignment field: only the assigned technician sees the form. The server still
    /// authorizes every write and its refusal (403) wins.
    /// </summary>
    private void UpdateWriteAccess(InternalAsset opened)
    {
        var assigned = _session?.User is { IsTechnician: true } user && opened.TechnicianId == user.Id;
        if (_forbidden || !assigned)
        {
            ReadOnlyReason = _forbidden
                ? "the server refused component changes for your account on this asset."
                : "this asset is not assigned to you as technician. Only the assigned technician can record component changes.";
            IsReadOnly = true;
            Change?.MarkReadOnly(ReadOnlyReason);
            return;
        }

        IsReadOnly = false;
        ReadOnlyReason = null;
        if (Change is null || Change.Asset.Id != opened.Id)
        {
            Change = new ComponentChangeViewModel(_api, opened, [.. Components], OnChildError, () => RefreshAsync(opened.Id));
        }
        else
        {
            Change.Update(opened, [.. Components]);
        }
    }

    private void ClearAsset()
    {
        Asset = null;
        Components.Clear();
        ComponentChanges.Clear();
        AssetHistory.Clear();
        Inspections.Clear();
        ListsTruncated = false;
    }

    private AssetListItem ToItem(InternalAsset item) =>
        new(item, _session?.User is { IsTechnician: true } user && item.TechnicianId == user.Id);

    private void OnChildError(ApiError error)
    {
        if (error.Kind == ApiErrorKind.Unauthorized)
        {
            _session?.ReportExpired();
        }
        else if (error.Kind == ApiErrorKind.Forbidden)
        {
            _forbidden = true;
            ReadOnlyReason = "the server refused component changes for your account on this asset.";
            IsReadOnly = true;
            Change?.MarkReadOnly(ReadOnlyReason);
        }
    }

    private void Report(ApiError error)
    {
        ErrorMessage = AssetRepairMessages.For(error);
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
