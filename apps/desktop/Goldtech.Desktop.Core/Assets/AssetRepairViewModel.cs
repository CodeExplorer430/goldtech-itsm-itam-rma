using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Root of the internal asset module (SPEC-003). Lists the assets the server scopes to the signed-in user, opens one by list,
/// service tag or scanned QR token, shows its identity and append-only lists read-only, and offers the component-change form only
/// for an asset assigned to the user. The unit of work is the asset and its current ETag: the contract has no repair record or
/// ticket link. Asset loads are cancellable and latest-wins: a late answer for an earlier selection is discarded. A form that holds
/// uncommitted input is never replaced silently: opening or looking up another asset is refused until the user commits or
/// discards it, and a form that is no longer the current one cannot report back to this root. It never
/// registers assets, issues tags, transfers custody, assigns technicians, records inspections or holds stock.
/// </summary>
public sealed partial class AssetRepairViewModel : ObservableObject, IModuleReset, IModuleUnsavedInput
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
        if (session is not null)
        {
            session.PropertyChanged += OnSessionChanged;
        }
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

    public bool HasUnsavedInput => Change is { IsDirty: true };

    public bool ShowEmptyList => AssetsLoaded && Assets.Count == 0;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAssetsAsync()
    {
        var sessionGen = _session?.Generation ?? 0;
        if (!IsCurrentSession(sessionGen))
        {
            return;
        }

        var sequence = ++_listSequence;
        IsListLoading = true;
        try
        {
            var result = await _api.ListAssetsAsync(null, AssetPageSize, default).ConfigureAwait(true);
            if (sequence != _listSequence || !IsCurrentSession(sessionGen))
            {
                return; // reset, a newer load, or the session ended meanwhile
            }

            if (!result.IsSuccess)
            {
                Report(result.Error!, sessionGen);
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
            if (sequence == _listSequence && IsSameGeneration(sessionGen))
            {
                IsListLoading = false;
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadMoreAssetsAsync()
    {
        var sessionGen = _session?.Generation ?? 0;
        if (_nextCursor is not { } cursor || IsListLoading || !IsCurrentSession(sessionGen))
        {
            return;
        }

        var sequence = ++_listSequence;
        IsListLoading = true;
        try
        {
            var result = await _api.ListAssetsAsync(cursor, AssetPageSize, default).ConfigureAwait(true);
            if (sequence != _listSequence || !IsCurrentSession(sessionGen))
            {
                return;
            }

            if (!result.IsSuccess)
            {
                Report(result.Error!, sessionGen);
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
            if (sequence == _listSequence && IsSameGeneration(sessionGen))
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
        item is null || KeepOpenChange() ? Task.CompletedTask : LoadAsync(ct => _api.GetAssetAsync(item.Asset.Id, ct), reset: true);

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

        var isQr = HttpAssetRepairApi.IsQrToken(query);
        if (isQr)
        {
            ServiceTagQuery = string.Empty; // a scanned token never stays in the box, even when the lookup is refused
        }

        if (KeepOpenChange())
        {
            return Task.CompletedTask;
        }

        return isQr
            ? LoadAsync(ct => _api.FindByQrTokenAsync(query, ct), reset: true)
            : LoadAsync(ct => AssetLookup.FindByTagAsync(_api, query, ct), reset: true);
    }

    /// <summary>
    /// True (after saying why) when the open component-change form holds input, so nothing may replace it. This runs before any
    /// request, so a failed lookup cannot clear the form either; only a commit or the form's own discard releases it.
    /// </summary>
    private bool KeepOpenChange()
    {
        if (Change is not { IsDirty: true } form)
        {
            return false;
        }

        form.NoteSwitchBlocked();
        ErrorMessage = AssetRepairMessages.SaveOrDiscardFirst;
        return true;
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
        _loadCts = null;
        _loadSequence++;
        _listSequence++;
        _requested = null;
        _nextCursor = null;
        _forbidden = false;
        ClearAsset();
        SetChange(null); // an in-flight write of the old form can no longer reach this root: it is not the current form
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
        var sessionGen = _session?.Generation ?? 0;
        if (!IsCurrentSession(sessionGen))
        {
            return;
        }

        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var sequence = ++_loadSequence;
        if (reset)
        {
            // Callers refuse to get here while the form holds input, so this only drops a form with nothing in it.
            _requested = null;
            _forbidden = false;
            SetChange(null);
            IsReadOnly = false;
            ReadOnlyReason = null;
            ClearAsset();
        }

        IsLoading = true;
        try
        {
            var head = await resolve(cts.Token).ConfigureAwait(true);
            if (sequence != _loadSequence || !IsCurrentSession(sessionGen))
            {
                return; // latest wins, and a reply that outlived its session is dropped
            }

            if (cts.IsCancellationRequested)
            {
                ErrorMessage = "Cancelled.";
                return;
            }

            if (!head.IsSuccess)
            {
                Report(head.Error!, sessionGen); // keep what is shown; a failed refresh never invents or clears data silently
                return;
            }

            var opened = head.Value!;
            _requested = opened.Id;
            var records = await _api.GetRecordsAsync(opened.Id, cts.Token).ConfigureAwait(true);
            if (sequence != _loadSequence || !IsCurrentSession(sessionGen))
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
                Report(records.Error!, sessionGen); // never show an asset beside lists that failed to load: they would look empty
                return;
            }

            ErrorMessage = null;
            Apply(opened, records.Value!);
        }
        catch (OperationCanceledException)
        {
            if (sequence == _loadSequence && IsCurrentSession(sessionGen))
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (sequence == _loadSequence && IsSameGeneration(sessionGen))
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
            SetChange(CreateForm(opened));
        }
        else
        {
            Change.Update(opened, [.. Components], [.. ComponentChanges]);
        }
    }

    /// <summary>
    /// A form reports errors and asks for a refresh only while it is the current form. After a reset (another user signs in) or a
    /// replacement, a late answer to its write is ignored here: it cannot flag the new user's screen read-only, expire their
    /// session or refresh their asset.
    /// </summary>
    private ComponentChangeViewModel CreateForm(InternalAsset opened)
    {
        ComponentChangeViewModel? form = null;
        form = new ComponentChangeViewModel(
            _api,
            opened,
            [.. Components],
            (error, sessionGen) =>
            {
                if (ReferenceEquals(Change, form))
                {
                    OnChildError(error, sessionGen);
                }
            },
            () => ReferenceEquals(Change, form) ? RefreshAsync(opened.Id) : Task.CompletedTask,
            _session,
            [.. ComponentChanges]);
        return form;
    }

    private void SetChange(ComponentChangeViewModel? form)
    {
        if (Change is { } old)
        {
            old.PropertyChanged -= OnChangePropertyChanged;
            old.ResetTransientActivity();
        }

        Change = form;
        if (form is not null)
        {
            form.PropertyChanged += OnChangePropertyChanged;
        }
    }

    /// <summary>Drops the "save or discard first" message once the form no longer holds input, so it does not outlive its reason.</summary>
    private void OnChangePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComponentChangeViewModel.IsDirty) && sender is ComponentChangeViewModel { IsDirty: false }
            && ErrorMessage == AssetRepairMessages.SaveOrDiscardFirst)
        {
            ErrorMessage = null;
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

    private void OnChildError(ApiError error, long sessionGen)
    {
        if (error.Kind == ApiErrorKind.Unauthorized)
        {
            _session?.ReportExpiredIfCurrent(sessionGen);
        }
        else if (error.Kind == ApiErrorKind.Forbidden)
        {
            _forbidden = true;
            ReadOnlyReason = "the server refused component changes for your account on this asset.";
            IsReadOnly = true;
            Change?.MarkReadOnly(ReadOnlyReason);
        }
    }

    private void Report(ApiError error, long sessionGen)
    {
        if (error.Kind == ApiErrorKind.Unauthorized && _session is not null && !_session.ReportExpiredIfCurrent(sessionGen))
        {
            return;
        }

        ErrorMessage = AssetRepairMessages.For(error);
        if (error.Kind != ApiErrorKind.Unauthorized)
        {
            OnChildError(error, sessionGen);
        }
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
