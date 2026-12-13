using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

public sealed record StatusOption(string Label, TicketStatus? Value);

public enum QueueMode { Assigned, Unassigned }

/// <summary>
/// Tickets the server returns for the signed-in user (it enforces visibility), plus the minimized Open unassigned queue
/// for technicians and supervisors. Search and status filtering apply to the tickets loaded so far; "Load more" fetches the next page.
/// </summary>
public sealed partial class WorkQueueViewModel : ObservableObject
{
    private const int PageSize = 50;
    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private readonly IdempotencyKeys _claimKeys = new();
    private readonly List<Ticket> _loaded = [];
    private readonly List<UnassignedTicketSummary> _loadedUnassigned = [];
    private string? _nextCursor;
    private string? _nextUnassignedCursor;
    private CancellationTokenSource? _current;
    private CancellationTokenSource? _claimCts;

    public WorkQueueViewModel(ITicketApi api, SessionState session)
    {
        _api = api;
        _session = session;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SessionState.IsSignedIn) or nameof(SessionState.User))
            {
                if (!session.IsSignedIn)
                {
                    CancelPending();
                }

                OnPropertyChanged(nameof(CanViewUnassigned));
                OnPropertyChanged(nameof(CanClaim));
                RefreshCommand.NotifyCanExecuteChanged();
                LoadMoreCommand.NotifyCanExecuteChanged();
                ShowAssignedCommand.NotifyCanExecuteChanged();
                ShowUnassignedCommand.NotifyCanExecuteChanged();
                ClaimSelectedCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public event EventHandler<Ticket>? TicketClaimed;

    public static IReadOnlyList<StatusOption> StatusOptions { get; } =
        [new("All statuses", null), .. Enum.GetValues<TicketStatus>().Where(s => s != TicketStatus.Unknown).Select(s => new StatusOption(s.Label(), s))];

    public ObservableCollection<Ticket> Tickets { get; } = [];

    public ObservableCollection<UnassignedTicketSummary> UnassignedTickets { get; } = [];

    [ObservableProperty]
    private QueueMode mode = QueueMode.Assigned;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private TicketStatus? statusFilter;

    [ObservableProperty]
    private Ticket? selectedTicket;

    [ObservableProperty]
    private UnassignedTicketSummary? selectedUnassigned;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private bool isClaiming;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? statusMessage;

    [ObservableProperty]
    private bool hasMore;

    [ObservableProperty]
    private string summary = string.Empty;

    public bool IsAssignedMode => Mode == QueueMode.Assigned;

    public bool IsUnassignedMode => Mode == QueueMode.Unassigned;

    public bool CanViewUnassigned => _session.IsSignedIn && _session.User?.CanViewUnassigned == true;

    public bool CanClaim => _session.IsSignedIn && _session.User?.IsTechnician == true && IsUnassignedMode && SelectedUnassigned is not null && !IsClaiming;

    partial void OnModeChanged(QueueMode value)
    {
        OnPropertyChanged(nameof(IsAssignedMode));
        OnPropertyChanged(nameof(IsUnassignedMode));
        OnPropertyChanged(nameof(CanClaim));
        ClaimSelectedCommand.NotifyCanExecuteChanged();
        ApplyFilter();
    }

    partial void OnSelectedUnassignedChanged(UnassignedTicketSummary? value)
    {
        OnPropertyChanged(nameof(CanClaim));
        ClaimSelectedCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsClaimingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanClaim));
        ClaimSelectedCommand.NotifyCanExecuteChanged();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnStatusFilterChanged(TicketStatus? value) => ApplyFilter();

    private bool IsSessionActive() => _session.IsSignedIn;

    private bool CanShowUnassigned() => CanViewUnassigned;

    [RelayCommand(CanExecute = nameof(IsSessionActive), AllowConcurrentExecutions = true)]
    public Task RefreshAsync() => IsUnassignedMode ? LoadUnassignedAsync(reset: true) : LoadAssignedAsync(reset: true);

    [RelayCommand(CanExecute = nameof(IsSessionActive), AllowConcurrentExecutions = true)]
    private Task LoadMoreAsync() => !HasMore ? Task.CompletedTask : IsUnassignedMode ? LoadUnassignedAsync(reset: false) : LoadAssignedAsync(reset: false);

    [RelayCommand(CanExecute = nameof(IsSessionActive), AllowConcurrentExecutions = true)]
    private Task ShowAssignedAsync()
    {
        StatusMessage = null;
        Mode = QueueMode.Assigned;
        return LoadAssignedAsync(reset: true);
    }

    [RelayCommand(CanExecute = nameof(CanShowUnassigned), AllowConcurrentExecutions = true)]
    private Task ShowUnassignedAsync()
    {
        if (!CanViewUnassigned)
        {
            return Task.CompletedTask;
        }

        StatusMessage = null;
        Mode = QueueMode.Unassigned;
        return LoadUnassignedAsync(reset: true);
    }

    [RelayCommand(CanExecute = nameof(CanClaim), AllowConcurrentExecutions = true)]
    private async Task ClaimSelectedAsync()
    {
        if (!CanClaim || SelectedUnassigned is not { } target)
        {
            return;
        }

        var sessionGen = _session.Generation;
        if (!_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        var previousClaim = _claimCts;
        using var claimCts = new CancellationTokenSource();
        _claimCts = claimCts;
        previousClaim?.Cancel();
        var ct = claimCts.Token;
        IsClaiming = true;
        StatusMessage = null;
        try
        {
            var key = _claimKeys.KeyFor($"claim:{target.Id}", target.ETag, string.Empty);
            var result = await _api.ClaimAsync(target.Id, target.ETag, key, null, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || !ReferenceEquals(_claimCts, claimCts) || !_session.IsCurrentSession(sessionGen))
            {
                return;
            }

            if (!result.IsSuccess)
            {
                if (result.Error!.Kind == ApiErrorKind.Unauthorized)
                {
                    if (!_session.ReportExpiredIfCurrent(sessionGen))
                    {
                        return;
                    }
                }

                ErrorMessage = result.Error.UserMessage;
                if (result.Error.Code == "already_assigned"
                    || result.Error.Kind is ApiErrorKind.StaleVersion or ApiErrorKind.NotFound)
                {
                    _claimKeys.Reset();
                    await LoadUnassignedAsync(reset: true, preserveError: true).ConfigureAwait(true);
                }

                return;
            }

            _claimKeys.Reset();
            ErrorMessage = null;
            var claimed = result.Value!;
            _loadedUnassigned.RemoveAll(t => t.Id == target.Id);
            _loaded.RemoveAll(t => t.Id == claimed.Id);
            _loaded.Insert(0, claimed);
            SelectedUnassigned = null;
            StatusMessage = $"Claimed job {claimed.ShortId}.";
            Mode = QueueMode.Assigned;
            TicketClaimed?.Invoke(this, claimed);
        }
        catch (OperationCanceledException)
        {
            // cancelled by sign-out, Clear(), or a superseded request
        }
        finally
        {
            if (ReferenceEquals(_claimCts, claimCts))
            {
                _claimCts = null;
                if (_session.Generation == sessionGen)
                {
                    IsClaiming = false;
                }
            }
        }
    }

    [RelayCommand]
    private void CancelLoad() => _current?.Cancel();

    private void CancelPending()
    {
        var current = _current;
        _current = null;
        current?.Cancel();

        var claim = _claimCts;
        _claimCts = null;
        claim?.Cancel();

        IsLoading = false;
        IsClaiming = false;
    }

    public void Clear()
    {
        CancelPending();
        _claimKeys.Reset();
        _loaded.Clear();
        _loadedUnassigned.Clear();
        Tickets.Clear();
        UnassignedTickets.Clear();
        _nextCursor = null;
        _nextUnassignedCursor = null;
        SelectedTicket = null;
        SelectedUnassigned = null;
        SearchText = string.Empty;
        StatusFilter = null;
        HasMore = false;
        ErrorMessage = null;
        StatusMessage = null;
        Mode = QueueMode.Assigned;
        ApplyFilter();
    }

    /// <summary>Latest request wins; an earlier in-flight request is cancelled and its result discarded.</summary>
    private async Task LoadAssignedAsync(bool reset)
    {
        var sessionGen = _session.Generation;
        if (!_session.IsCurrentSession(sessionGen))
        {
            return; // also covers a direct call: key bindings stay live under the sign-in screen
        }

        var previousLoad = _current;
        using var cts = new CancellationTokenSource();
        _current = cts;
        previousLoad?.Cancel();
        var ct = cts.Token;
        IsLoading = true;
        try
        {
            var result = await _api.ListAsync(reset ? null : _nextCursor, PageSize, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || !ReferenceEquals(_current, cts) || !_session.IsCurrentSession(sessionGen))
            {
                return;
            }

            if (!result.IsSuccess)
            {
                if (result.Error!.Kind == ApiErrorKind.Unauthorized)
                {
                    if (!_session.ReportExpiredIfCurrent(sessionGen))
                    {
                        return;
                    }
                }

                ErrorMessage = result.Error.UserMessage;
                return;
            }

            ErrorMessage = null;
            if (reset)
            {
                _loaded.Clear();
            }

            _loaded.AddRange(result.Value!.Items);
            _nextCursor = result.Value.NextCursor;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            // superseded or cancelled by the user; not an error
        }
        finally
        {
            if (ReferenceEquals(_current, cts))
            {
                _current = null;
                if (_session.Generation == sessionGen)
                {
                    IsLoading = false;
                }
            }
        }
    }

    private async Task LoadUnassignedAsync(bool reset, bool preserveError = false)
    {
        var sessionGen = _session.Generation;
        if (!CanViewUnassigned || !_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        var previousLoad = _current;
        using var cts = new CancellationTokenSource();
        _current = cts;
        previousLoad?.Cancel();
        var ct = cts.Token;
        IsLoading = true;
        try
        {
            var result = await _api.GetUnassignedAsync(reset ? null : _nextUnassignedCursor, PageSize, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || !ReferenceEquals(_current, cts) || !_session.IsCurrentSession(sessionGen))
            {
                return;
            }

            if (!result.IsSuccess)
            {
                if (result.Error!.Kind == ApiErrorKind.Unauthorized)
                {
                    if (!_session.ReportExpiredIfCurrent(sessionGen))
                    {
                        return;
                    }
                }

                ErrorMessage = result.Error.UserMessage;
                return;
            }

            if (!preserveError)
            {
                ErrorMessage = null;
            }

            if (reset)
            {
                _loadedUnassigned.Clear();
            }

            _loadedUnassigned.AddRange(result.Value!.Items);
            _nextUnassignedCursor = result.Value.NextCursor;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            // superseded or cancelled by the user; not an error
        }
        finally
        {
            if (ReferenceEquals(_current, cts))
            {
                _current = null;
                if (_session.Generation == sessionGen)
                {
                    IsLoading = false;
                }
            }
        }
    }

    private void ApplyFilter()
    {
        var term = SearchText.Trim();
        if (IsUnassignedMode)
        {
            var rows = _loadedUnassigned.Where(t =>
                term.Length == 0
                || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.SourceChannel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (t.EquipmentReference?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (t.Location?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (t.Department?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
            var selectedId = SelectedUnassigned?.Id;
            UnassignedTickets.Clear();
            foreach (var row in rows)
            {
                UnassignedTickets.Add(row);
            }

            SelectedUnassigned = UnassignedTickets.FirstOrDefault(t => t.Id == selectedId);
            HasMore = _nextUnassignedCursor is not null;
            Summary = $"{UnassignedTickets.Count} of {_loadedUnassigned.Count} unassigned jobs shown" + (HasMore ? " (more available)" : string.Empty);
            return;
        }

        var assignedRows = _loaded.Where(t =>
            (StatusFilter is null || t.Status == StatusFilter)
            && (term.Length == 0
                || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.SourceChannel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (t.EquipmentReference?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (t.Location?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (t.Department?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))).ToList();
        var selectedTicketId = SelectedTicket?.Id;
        Tickets.Clear();
        foreach (var row in assignedRows)
        {
            Tickets.Add(row);
        }

        SelectedTicket = Tickets.FirstOrDefault(t => t.Id == selectedTicketId);
        HasMore = _nextCursor is not null;
        Summary = $"{Tickets.Count} of {_loaded.Count} loaded jobs shown" + (HasMore ? " (more available)" : string.Empty);
    }
}
