using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

public sealed record StatusOption(string Label, TicketStatus? Value);

/// <summary>
/// Tickets the server returns for the signed-in user (it enforces visibility). The contract has no search or status
/// parameters, so search and status filtering apply only to the tickets loaded so far; "Load more" fetches the next page.
/// </summary>
public sealed partial class WorkQueueViewModel : ObservableObject
{
    private const int PageSize = 50;
    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private readonly List<Ticket> _loaded = [];
    private string? _nextCursor;
    private CancellationTokenSource? _current;

    public WorkQueueViewModel(ITicketApi api, SessionState session)
    {
        _api = api;
        _session = session;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionState.IsSignedIn))
            {
                RefreshCommand.NotifyCanExecuteChanged();
                LoadMoreCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public static IReadOnlyList<StatusOption> StatusOptions { get; } =
        [new("All statuses", null), .. Enum.GetValues<TicketStatus>().Where(s => s != TicketStatus.Unknown).Select(s => new StatusOption(s.Label(), s))];

    public ObservableCollection<Ticket> Tickets { get; } = [];

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private TicketStatus? statusFilter;

    [ObservableProperty]
    private Ticket? selectedTicket;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private bool hasMore;

    [ObservableProperty]
    private string summary = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnStatusFilterChanged(TicketStatus? value) => ApplyFilter();

    private bool IsSessionActive() => _session.IsSignedIn;

    [RelayCommand(CanExecute = nameof(IsSessionActive))]
    public Task RefreshAsync() => LoadAsync(reset: true);

    [RelayCommand(CanExecute = nameof(IsSessionActive))]
    private Task LoadMoreAsync() => HasMore ? LoadAsync(reset: false) : Task.CompletedTask;

    [RelayCommand]
    private void CancelLoad() => _current?.Cancel();

    public void Clear()
    {
        _current?.Cancel();
        _loaded.Clear();
        _nextCursor = null;
        SelectedTicket = null;
        SearchText = string.Empty;
        StatusFilter = null;
        HasMore = false;
        ErrorMessage = null;
        ApplyFilter();
    }

    /// <summary>Latest request wins; an earlier in-flight request is cancelled and its result discarded.</summary>
    private async Task LoadAsync(bool reset)
    {
        if (!IsSessionActive())
        {
            return; // also covers a direct call: key bindings stay live under the sign-in screen
        }

        _current?.Cancel();
        var cts = _current = new CancellationTokenSource();
        var ct = cts.Token;
        IsLoading = true;
        try
        {
            var result = await _api.ListAsync(reset ? null : _nextCursor, PageSize, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (!result.IsSuccess)
            {
                if (result.Error!.Kind == ApiErrorKind.Unauthorized)
                {
                    _session.ReportExpired();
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
            HasMore = _nextCursor is not null;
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
                IsLoading = false;
            }
        }
    }

    private void ApplyFilter()
    {
        var term = SearchText.Trim();
        var rows = _loaded.Where(t =>
            (StatusFilter is null || t.Status == StatusFilter)
            && (term.Length == 0
                || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.SourceChannel.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
        var selectedId = SelectedTicket?.Id;
        Tickets.Clear();
        foreach (var row in rows)
        {
            Tickets.Add(row);
        }

        SelectedTicket = Tickets.FirstOrDefault(t => t.Id == selectedId);
        Summary = $"{Tickets.Count} of {_loaded.Count} loaded tickets shown" + (HasMore ? " (more available)" : string.Empty);
    }
}
