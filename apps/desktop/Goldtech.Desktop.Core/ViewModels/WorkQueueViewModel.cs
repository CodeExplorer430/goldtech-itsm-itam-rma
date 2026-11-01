using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

public sealed record FilterOption<T>(string Label, T? Value)
    where T : struct;

public sealed partial class WorkQueueViewModel : ObservableObject
{
    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private CancellationTokenSource? _current;

    public WorkQueueViewModel(ITicketApi api, SessionState session)
    {
        _api = api;
        _session = session;
    }

    public static IReadOnlyList<FilterOption<TicketStatus>> StatusOptions { get; } =
        [new("All statuses", null), .. Enum.GetValues<TicketStatus>().Select(s => new FilterOption<TicketStatus>(s.Label(), s))];

    public static IReadOnlyList<FilterOption<TicketPriority>> PriorityOptions { get; } =
        [new("All priorities", null), .. Enum.GetValues<TicketPriority>().Select(p => new FilterOption<TicketPriority>(p.ToString(), p))];

    public ObservableCollection<TicketSummary> Tickets { get; } = [];

    public TimeSpan SearchDebounce { get; set; } = TimeSpan.FromMilliseconds(250);

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private TicketStatus? statusFilter;

    [ObservableProperty]
    private TicketPriority? priorityFilter;

    [ObservableProperty]
    private TicketSummary? selectedTicket;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private string? errorMessage;

    partial void OnSearchTextChanged(string value) => _ = ReloadAsync(SearchDebounce);

    partial void OnStatusFilterChanged(TicketStatus? value) => _ = ReloadAsync(TimeSpan.Zero);

    partial void OnPriorityFilterChanged(TicketPriority? value) => _ = ReloadAsync(TimeSpan.Zero);

    [RelayCommand]
    public Task RefreshAsync() => ReloadAsync(TimeSpan.Zero);

    /// <summary>Latest request wins; any earlier in-flight request is cancelled and its result discarded.</summary>
    private async Task ReloadAsync(TimeSpan delay)
    {
        _current?.Cancel();
        var cts = _current = new CancellationTokenSource();
        var ct = cts.Token;
        IsLoading = true;
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, ct).ConfigureAwait(true);
            }

            var result = await _api.ListAsync(new TicketQuery(SearchText, StatusFilter, PriorityFilter), ct).ConfigureAwait(true);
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
            var selectedId = SelectedTicket?.Id;
            Tickets.Clear();
            foreach (var row in result.Value!)
            {
                Tickets.Add(row);
            }

            SelectedTicket = Tickets.FirstOrDefault(t => t.Id == selectedId);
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

    [RelayCommand]
    private void CancelLoad() => _current?.Cancel();
}
