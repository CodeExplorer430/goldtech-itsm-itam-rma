using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.ViewModels;

public enum WorkbenchSection { Queue, Workspace }

/// <summary>Root view model: session gate, queue-to-workspace wiring, sign-out.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly SessionState _session;
    private readonly IAuthApi _auth;
    private Guid? _lastUserId;

    public ShellViewModel(WorkQueueViewModel queue, TicketDetailViewModel detail, LoginViewModel login, SessionState session, IAuthApi auth, string dataSourceNotice, string serverLabel)
    {
        Queue = queue;
        Detail = detail;
        Login = login;
        DataSourceNotice = dataSourceNotice;
        ServerLabel = serverLabel;
        _session = session;
        _auth = auth;
        queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(WorkQueueViewModel.SelectedTicket))
            {
                return;
            }

            OpenWorkspaceCommand.NotifyCanExecuteChanged();
            if (queue.SelectedTicket is { } ticket && ticket.Id != Detail.Current?.Id)
            {
                _ = Detail.LoadCommand.ExecuteAsync(ticket.Id);
            }
        };
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SessionState.IsSignedIn) or nameof(SessionState.IsExpired))
            {
                OnPropertyChanged(nameof(ShowLogin));
                OnPropertyChanged(nameof(LoginNotice));
                OnPropertyChanged(nameof(UserLabel));
            }

            if (e.PropertyName == nameof(SessionState.IsSignedIn) && session.IsSignedIn)
            {
                OnSignedIn();
            }
        };
    }

    public WorkQueueViewModel Queue { get; }

    public TicketDetailViewModel Detail { get; }

    public LoginViewModel Login { get; }

    /// <summary>Non-empty while data comes from the demo adapter rather than the real API.</summary>
    public string DataSourceNotice { get; }

    /// <summary>Where credentials are sent, shown on the sign-in screen so a wrong server is noticed.</summary>
    public string ServerLabel { get; }

    [ObservableProperty]
    private WorkbenchSection section = WorkbenchSection.Queue;

    public bool ShowQueue => Section == WorkbenchSection.Queue;

    public bool ShowWorkspace => Section == WorkbenchSection.Workspace;

    partial void OnSectionChanged(WorkbenchSection value)
    {
        OnPropertyChanged(nameof(ShowQueue));
        OnPropertyChanged(nameof(ShowWorkspace));
    }

    [RelayCommand]
    private void ShowQueueSection() => Section = WorkbenchSection.Queue;

    [RelayCommand(CanExecute = nameof(CanOpenWorkspace))]
    private void OpenWorkspace() => Section = WorkbenchSection.Workspace;

    private bool CanOpenWorkspace() => Queue.SelectedTicket is not null;

    public bool ShowLogin => !_session.IsSignedIn;

    public string LoginNotice => _session.IsExpired ? "Your session expired. Sign in again; unsaved input is kept." : string.Empty;

    public string UserLabel => _session.User is { } u ? $"{string.Join(", ", u.Roles)} · {u.Id.ToString("N")[..8]}" : "Not signed in";

    private void OnSignedIn()
    {
        var user = _session.User!;
        if (_lastUserId is { } previous && previous != user.Id)
        {
            // A different person signed in: never carry over the previous user's tickets or unsaved input.
            Queue.Clear();
            Detail.Clear();
        }

        _lastUserId = user.Id;
        _ = Queue.RefreshCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        await _auth.LogoutAsync(CancellationToken.None).ConfigureAwait(true);
        _session.SignOut();
        _lastUserId = null;
        Queue.Clear();
        Detail.Clear();
        Section = WorkbenchSection.Queue;
    }
}
