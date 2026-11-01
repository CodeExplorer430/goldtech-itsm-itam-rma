using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Demo adapters and stubs (synthetic). Not backend integration evidence.
[Trait("Kind", "Mock")]
public class SessionAndShellTests
{
    private readonly DemoTicketApi _tickets = new();
    private readonly DemoAuthApi _auth = new();
    private readonly SessionState _session = new();

    private ShellViewModel Shell(IAuthApi? auth = null)
    {
        var a = auth ?? _auth;
        return new ShellViewModel(
            new WorkQueueViewModel(_tickets, _session), new TicketDetailViewModel(_tickets, _session), new LoginViewModel(a, _session), _session, a, "DEMO", "demo");
    }

    [Fact]
    public async Task Sign_in_sets_session_loads_queue_and_hides_login()
    {
        var shell = Shell();
        Assert.True(shell.ShowLogin);
        shell.Login.Username = "technician.demo";

        await shell.Login.SignInCommand.ExecuteAsync("pw");
        await Task.Yield();

        Assert.True(_session.IsSignedIn);
        Assert.Equal("demo-token", _session.AccessToken);
        Assert.False(shell.ShowLogin);
        Assert.Null(shell.Login.ErrorMessage);
    }

    [Fact]
    public async Task Wrong_credentials_show_generic_message_and_leave_session_empty()
    {
        var login = new LoginViewModel(_auth, _session) { Username = "technician.demo" };
        _auth.NextError = null;

        await login.SignInCommand.ExecuteAsync("");
        Assert.Contains("Enter your username and password", login.ErrorMessage);

        login.Username = "someone.else";
        await login.SignInCommand.ExecuteAsync("pw");

        Assert.Equal("Sign-in failed. Check your username and password.", login.ErrorMessage);
        Assert.False(_session.IsSignedIn);
        Assert.Null(_session.AccessToken);
    }

    [Fact]
    public async Task Rate_limit_and_network_errors_are_shown_without_session()
    {
        var login = new LoginViewModel(_auth, _session) { Username = "technician.demo" };

        _auth.NextError = new ApiError(ApiErrorKind.RateLimited);
        await login.SignInCommand.ExecuteAsync("pw");
        Assert.Contains("Too many attempts", login.ErrorMessage);

        _auth.NextError = new ApiError(ApiErrorKind.Network);
        await login.SignInCommand.ExecuteAsync("pw");
        Assert.Contains("cannot be reached", login.ErrorMessage);
        Assert.False(_session.IsSignedIn);
    }

    [Fact]
    public async Task Requester_only_account_is_refused_and_logged_out()
    {
        var auth = new RoleAuth(["Requester"]);
        var login = new LoginViewModel(auth, _session) { Username = "u" };

        await login.SignInCommand.ExecuteAsync("pw");

        Assert.False(_session.IsSignedIn);
        Assert.Null(_session.AccessToken);
        Assert.Equal(1, auth.Logouts);
        Assert.Contains("technicians and supervisors", login.ErrorMessage);
    }

    [Fact]
    public async Task Identity_lookup_failure_discards_the_token()
    {
        var auth = new RoleAuth(null);
        var login = new LoginViewModel(auth, _session) { Username = "u" };

        await login.SignInCommand.ExecuteAsync("pw");

        Assert.Null(_session.AccessToken);
        Assert.False(_session.IsSignedIn);
    }

    [Fact]
    public async Task Selecting_a_ticket_loads_its_workspace()
    {
        var shell = Shell();
        _session.SignIn(new LoginResult("t", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        await shell.Queue.RefreshCommand.ExecuteAsync(null);

        shell.Queue.SelectedTicket = shell.Queue.Tickets.First(t => t.Id == DemoTicketApi.InProgressTicketId);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        Assert.Equal(DemoTicketApi.InProgressTicketId, shell.Detail.Current?.Id);
    }

    [Fact]
    public async Task Opening_workspace_requires_selection_and_sign_out_returns_to_queue()
    {
        var shell = Shell();
        _session.SignIn(new LoginResult("t", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        await shell.Queue.RefreshCommand.ExecuteAsync(null);
        Assert.False(shell.OpenWorkspaceCommand.CanExecute(null));

        shell.Queue.SelectedTicket = shell.Queue.Tickets.First();
        Assert.True(shell.OpenWorkspaceCommand.CanExecute(null));
        shell.OpenWorkspaceCommand.Execute(null);
        Assert.True(shell.ShowWorkspace);

        await shell.SignOutCommand.ExecuteAsync(null);
        Assert.True(shell.ShowQueue);
    }

    [Fact]
    public async Task Expired_session_shows_login_and_keeps_unsaved_input_for_same_user()
    {
        var shell = Shell();
        _session.SignIn(new LoginResult("t", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        await shell.Detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        shell.Detail.NewWorkLog = "unsaved note";

        _tickets.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await shell.Queue.RefreshCommand.ExecuteAsync(null);

        Assert.True(shell.ShowLogin);
        Assert.Contains("expired", shell.LoginNotice);
        Assert.Equal("unsaved note", shell.Detail.NewWorkLog);

        shell.Login.Username = "technician.demo";
        await shell.Login.SignInCommand.ExecuteAsync("pw");

        Assert.False(shell.ShowLogin);
        Assert.Equal("unsaved note", shell.Detail.NewWorkLog);
    }

    [Fact]
    public async Task Different_user_signing_in_never_inherits_previous_edits()
    {
        var shell = Shell(new RoleAuth(["Technician"], Guid.NewGuid()));
        _session.SignIn(new LoginResult("t", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        await shell.Detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        shell.Detail.NewWorkLog = "previous user's note";
        _session.ReportExpired();

        shell.Login.Username = "other";
        await shell.Login.SignInCommand.ExecuteAsync("pw");

        Assert.Equal(string.Empty, shell.Detail.NewWorkLog);
        Assert.False(shell.Detail.HasTicket);
    }

    [Fact]
    public async Task Sign_out_calls_logout_discards_token_and_clears_data()
    {
        var shell = Shell();
        _session.SignIn(new LoginResult("t", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        await shell.Queue.RefreshCommand.ExecuteAsync(null);

        await shell.SignOutCommand.ExecuteAsync(null);

        Assert.Equal(1, _auth.LogoutCount);
        Assert.Null(_session.AccessToken);
        Assert.Empty(shell.Queue.Tickets);
        Assert.True(shell.ShowLogin);
    }

    private sealed class RoleAuth(string[]? roles, Guid? id = null) : IAuthApi
    {
        public int Logouts { get; private set; }

        public Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct) =>
            Task.FromResult(ApiResult<LoginResult>.Ok(new LoginResult("tok", DateTimeOffset.UtcNow.AddHours(8))));

        public Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct) =>
            Task.FromResult(roles is null
                ? ApiResult<CurrentUser>.Fail(new ApiError(ApiErrorKind.Server))
                : ApiResult<CurrentUser>.Ok(new CurrentUser(id ?? Guid.NewGuid(), roles)));

        public Task<ApiResult<bool>> LogoutAsync(CancellationToken ct)
        {
            Logouts++;
            return Task.FromResult(ApiResult<bool>.Ok(true));
        }
    }
}
