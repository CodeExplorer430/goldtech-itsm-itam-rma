using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>Root view model: wires queue selection to the detail view and exposes session/data-source state.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly SessionState _session;

    public ShellViewModel(WorkQueueViewModel queue, TicketDetailViewModel detail, SessionState session, string dataSourceNotice)
    {
        Queue = queue;
        Detail = detail;
        _session = session;
        DataSourceNotice = dataSourceNotice;
        queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WorkQueueViewModel.SelectedTicket) && queue.SelectedTicket is { } ticket)
            {
                _ = Detail.LoadCommand.ExecuteAsync(ticket.Id);
            }
        };
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionState.IsExpired))
            {
                OnPropertyChanged(nameof(IsSessionExpired));
            }
        };
    }

    public WorkQueueViewModel Queue { get; }

    public TicketDetailViewModel Detail { get; }

    /// <summary>Non-empty while data comes from the in-memory MOCK rather than the real API.</summary>
    public string DataSourceNotice { get; }

    public bool IsSessionExpired => _session.IsExpired;

    /// <summary>Clears the expired flag and retries. Real re-authentication arrives with the auth contract.</summary>
    [RelayCommand]
    private async Task RetryAfterSessionAsync()
    {
        _session.Reset();
        await Queue.RefreshAsync().ConfigureAwait(true);
    }
}
