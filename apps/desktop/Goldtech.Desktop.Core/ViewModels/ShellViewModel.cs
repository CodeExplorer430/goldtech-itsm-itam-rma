using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.ViewModels;

public enum WorkbenchSection { Queue, Workspace, Module }

/// <summary>Root view model: session gate, queue-to-workspace wiring, sign-out.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private const string StillSavingMessage = "The open ticket is still being saved. Wait for the answer before opening another one.";

    private readonly SessionState _session;
    private readonly IAuthApi _auth;
    private readonly string _approvedPortalOriginsValue;
    private Guid? _lastUserId;
    private string _signOutWarning = string.Empty;

    public ShellViewModel(WorkQueueViewModel queue, TicketDetailViewModel detail, LoginViewModel login, SessionState session, IAuthApi auth, string dataSourceNotice, string serverLabel, IReadOnlyList<WorkbenchModule>? modules = null, ServerActivity? activity = null, Uri? manualIntakeUri = null, Uri? forgotPasswordUri = null, Uri? accountSecurityUri = null, IReadOnlyList<string>? approvedPortalOrigins = null, Uri? portalApiBaseAddress = null)
    {
        Activity = activity ?? new ServerActivity();
        Modules = modules ?? [];
        ApprovedPortalOrigins = approvedPortalOrigins is null
            ? []
            : approvedPortalOrigins
                .Where(static origin => !string.IsNullOrWhiteSpace(origin))
                .Select(static origin => origin.Trim())
                .ToArray();
        _approvedPortalOriginsValue = string.Join(';', ApprovedPortalOrigins);
        PortalApiBaseAddress = portalApiBaseAddress;
        ManualIntakeUri = TryValidatePortalLink(manualIntakeUri, PortalLinks.ManualIntakePath, out var validManualIntake)
            ? validManualIntake
            : null;
        ForgotPasswordUri = TryValidatePortalLink(forgotPasswordUri, PortalLinks.ForgotPasswordPath, out var validForgotPassword)
            ? validForgotPassword
            : null;
        AccountSecurityUri = TryValidatePortalLink(accountSecurityUri, PortalLinks.AccountSecurityPath, out var validAccountSecurity)
            ? validAccountSecurity
            : null;
        Queue = queue;
        Detail = detail;
        Login = login;
        DataSourceNotice = dataSourceNotice;
        ServerLabel = serverLabel;
        _session = session;
        _auth = auth;
        queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WorkQueueViewModel.Mode))
            {
                OpenWorkspaceCommand.NotifyCanExecuteChanged();
                return;
            }

            if (e.PropertyName != nameof(WorkQueueViewModel.SelectedTicket))
            {
                return;
            }

            OpenWorkspaceCommand.NotifyCanExecuteChanged();
            if (!_session.IsSignedIn)
            {
                return;
            }

            if (queue.SelectedTicket is { } ticket && ticket.Id != Detail.Current?.Id)
            {
                if (Detail.IsWriting || Detail.HasUnsavedInput)
                {
                    // Opening another ticket clears the workspace: keep unsaved input and the answer to a write, and say why instead.
                    var current = queue.Tickets.FirstOrDefault(t => t.Id == Detail.Current!.Id);
                    queue.ErrorMessage = Detail.IsWriting
                        ? StillSavingMessage
                        : "Save or clear the unsaved input in the open ticket before opening another one.";
                    queue.SelectedTicket = current;
                    return;
                }

                queue.ErrorMessage = null;
                _ = Detail.LoadCommand.ExecuteAsync(ticket.Id);
            }
        };
        queue.TicketClaimed += (_, claimed) =>
        {
            var sessionGen = _session.Generation;
            if (!_session.IsCurrentSession(sessionGen))
            {
                return;
            }

            if (Detail.IsWriting || Detail.HasUnsavedInput)
            {
                queue.StatusMessage = $"Claimed job {claimed.ShortId}. Save or clear the current ticket edits before opening it.";
                return;
            }

            queue.ErrorMessage = null;
            var match = queue.Tickets.FirstOrDefault(t => t.Id == claimed.Id);
            if (match is not null)
            {
                queue.SelectedTicket = match;
            }
            else
            {
                _ = Detail.LoadCommand.ExecuteAsync(claimed.Id);
            }

            if (_session.IsCurrentSession(sessionGen))
            {
                Section = WorkbenchSection.Workspace;
            }
        };
        detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TicketDetailViewModel.IsWriting) && !detail.IsWriting && queue.ErrorMessage == StillSavingMessage)
            {
                queue.ErrorMessage = null;
            }
        };
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SessionState.IsSignedIn) or nameof(SessionState.IsExpired) or nameof(SessionState.IsSigningOut))
            {
                OpenWorkspaceCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(ShowLogin));
                OnPropertyChanged(nameof(CanOpenManualIntake));
                OnPropertyChanged(nameof(CanOpenAccountSecurity));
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

    /// <summary>Navigation entries for areas beyond the ticket workflow. Unavailable ones stay visible and say why.</summary>
    public IReadOnlyList<WorkbenchModule> Modules { get; }

    public TicketDetailViewModel Detail { get; }

    public LoginViewModel Login { get; }

    /// <summary>Non-empty while data comes from the demo adapter rather than the real API.</summary>
    public string DataSourceNotice { get; }

    /// <summary>Where credentials are sent, shown on the sign-in screen so a wrong server is noticed.</summary>
    public string ServerLabel { get; }

    /// <summary>Approved HTTPS portal origins threaded from composition, enforced when validating portal links.</summary>
    public IReadOnlyList<string> ApprovedPortalOrigins { get; }

    /// <summary>Configured API origin threaded from composition, treated as an approved portal origin.</summary>
    public Uri? PortalApiBaseAddress { get; }

    /// <summary>Validated Web Portal manual-intake URL (WFA-05 / ADR-0002), or null if not configured safely.</summary>
    public Uri? ManualIntakeUri { get; }

    public bool CanOpenManualIntake => !ShowLogin && ManualIntakeUri is not null;

    /// <summary>Validated Web Portal password-recovery guidance URL (ACC-13), available while signed out.</summary>
    public Uri? ForgotPasswordUri { get; }

    public bool CanOpenForgotPassword => ForgotPasswordUri is not null;

    /// <summary>Validated Web Portal self-service account security URL (ACC-13), available while signed in.</summary>
    public Uri? AccountSecurityUri { get; }

    public bool CanOpenAccountSecurity => !ShowLogin && AccountSecurityUri is not null;

    /// <summary>
    /// Validates a portal URI against scheme, exact allowlisted path, and approved portal/API origins before shell launch.
    /// </summary>
    public bool TryValidatePortalLink(Uri? candidate, string expectedPath, out Uri? safeUri)
    {
        safeUri = PortalLinks.TryValidatePortalUri(candidate, expectedPath, _approvedPortalOriginsValue, PortalApiBaseAddress);
        return safeUri is not null;
    }

    /// <summary>Requests in flight, for the progress bar and the slow-server notice.</summary>
    public ServerActivity Activity { get; }

    /// <summary>Per process, not per session: signing in again does not repair the window.</summary>
    public HandledErrors Errors { get; } = new();

    [ObservableProperty]
    private WorkbenchSection section = WorkbenchSection.Queue;

    public bool ShowQueue => Section == WorkbenchSection.Queue;

    public bool ShowWorkspace => Section == WorkbenchSection.Workspace;

    public bool ShowModule => Section == WorkbenchSection.Module && ActiveModule is not null;

    [ObservableProperty]
    private WorkbenchModule? activeModule;

    partial void OnSectionChanged(WorkbenchSection value)
    {
        OnPropertyChanged(nameof(ShowQueue));
        OnPropertyChanged(nameof(ShowWorkspace));
        OnPropertyChanged(nameof(ShowModule));
    }

    partial void OnActiveModuleChanged(WorkbenchModule? value) => OnPropertyChanged(nameof(ShowModule));

    [RelayCommand]
    private void OpenModule(WorkbenchModule? module)
    {
        if (ShowLogin || module is null || !Modules.Contains(module))
        {
            return;
        }

        ActiveModule = module;
        Section = WorkbenchSection.Module;
    }

    [RelayCommand]
    private void ShowQueueSection() => Section = ShowLogin ? Section : WorkbenchSection.Queue;

    [RelayCommand(CanExecute = nameof(CanOpenWorkspace))]
    private void OpenWorkspace() => Section = WorkbenchSection.Workspace;

    /// <summary>Ctrl+S and the toolbar button: acts on the ticket only while the ticket workspace is what the user sees.</summary>
    [RelayCommand]
    private Task SaveFindingsShortcut() =>
        ShowWorkspace && Detail.SaveFindingsCommand.CanExecute(null) ? Detail.SaveFindingsCommand.ExecuteAsync(null) : Task.CompletedTask;

    /// <summary>Ctrl+Enter: adds the work log only while the ticket workspace is visible.</summary>
    [RelayCommand]
    private Task AddWorkLogShortcut() =>
        ShowWorkspace && Detail.AddWorkLogCommand.CanExecute(null) ? Detail.AddWorkLogCommand.ExecuteAsync(null) : Task.CompletedTask;

    private void ResetModules()
    {
        foreach (var module in Modules)
        {
            (module.Content as IModuleReset)?.Reset();
        }
    }

    private bool CanOpenWorkspace() => !ShowLogin && Queue.IsAssignedMode && Queue.SelectedTicket is not null;

    /// <summary>
    /// True when closing the window or signing out would discard something the user typed. Read it at that moment; it raises no
    /// change notification.
    /// </summary>
    public bool HasUnsavedInput => Detail.HasUnsavedInput || Modules.Any(m => m.Content is IModuleUnsavedInput { HasUnsavedInput: true });

    public bool ShowLogin => !_session.IsSignedIn;

    public string LoginNotice =>
        _session.IsSigningOut ? "Signing out..."
        : _session.IsExpired ? "Your session expired. Sign in again; unsaved input is kept."
        : _signOutWarning;

    public string UserLabel => _session.User is { } u ? $"{string.Join(", ", u.Roles)} · {u.Id.ToString("N")[..8]}" : "Not signed in";

    /// <summary>True while a token is held that the server may still accept.</summary>
    public bool HasServerSession => _session.AccessToken is not null;

    /// <summary>
    /// For closing the app and Windows log-off: asks the server to end the session within the limit. It changes no state, so it
    /// is safe to run off the UI thread, and it never throws.
    /// </summary>
    public Task EndServerSessionAsync(TimeSpan? limit = null) => HasServerSession ? _auth.TryLogoutAsync(limit) : Task.CompletedTask;

    private void OnSignedIn()
    {
        var sessionGen = _session.Generation;
        if (!_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        var user = _session.User!;
        if (_lastUserId is { } previous && previous != user.Id)
        {
            ClearUserData(); // a different person signed in
        }

        _lastUserId = user.Id;
        _signOutWarning = string.Empty;
        OnPropertyChanged(nameof(LoginNotice));
        if (_session.IsCurrentSession(sessionGen))
        {
            _ = Queue.RefreshCommand.ExecuteAsync(null);
        }
    }

    /// <summary>How long Sign out waits for the server before signing out locally and saying it was not confirmed.</summary>
    public TimeSpan SignOutLimit { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Ends the session on the server, then discards the token and the user's data whatever the answer. The workbench is covered
    /// while waiting; a logout the server did not confirm is reported on the sign-in screen.
    /// </summary>
    [RelayCommand]
    private async Task SignOutAsync()
    {
        _session.IsSigningOut = true;
        try
        {
            ApiResult<bool>? logout = null;
            using var limit = new CancellationTokenSource(SignOutLimit);
            try
            {
                logout = await _auth.LogoutAsync(limit.Token).WaitAsync(limit.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Not confirmed in time: say so below. The server session expires on its own.
            }

            // 401 means the server no longer accepts this session, so there is nothing left to warn about.
            _signOutWarning = logout is not null && (logout.IsSuccess || logout.Error!.Kind == ApiErrorKind.Unauthorized)
                ? string.Empty
                : "Signed out on this computer, but the server did not confirm it. The server session may stay active until it expires.";
            _session.SignOut();
            _lastUserId = null;
            ClearUserData();
            Login.Username = string.Empty;
            Login.ErrorMessage = null;
        }
        finally
        {
            _session.IsSigningOut = false;
        }
    }

    /// <summary>Never carry one user's records, filters, page or unsaved input over to the next.</summary>
    private void ClearUserData()
    {
        Queue.Clear();
        Detail.Clear();
        ResetModules();
        ActiveModule = null;
        Section = WorkbenchSection.Queue;
    }
}
