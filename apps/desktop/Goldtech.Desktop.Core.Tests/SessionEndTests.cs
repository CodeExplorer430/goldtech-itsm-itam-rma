using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Leaving a session ends it on the server, and a ticket write is never abandoned unseen. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class SessionEndTests
{
    [Fact]
    public async Task A_login_whose_identity_lookup_fails_ends_the_server_session()
    {
        var session = new SessionState();
        var auth = new ScriptedAuth { Me = _ => Task.FromResult(ApiResult<Models.CurrentUser>.Fail(new ApiError(ApiErrorKind.Network))) };
        string? tokenAtLogout = null;
        auth.Logout = _ =>
        {
            tokenAtLogout = session.AccessToken;
            return Task.FromResult(ApiResult<bool>.Ok(true));
        };
        var login = new LoginViewModel(auth, session) { Username = "someone" };

        await login.SignInCommand.ExecuteAsync("pw");

        Assert.Equal(1, auth.Logouts);
        Assert.Equal("scripted-token", tokenAtLogout); // the logout is sent with the token it ends
        Assert.Null(session.AccessToken);
        Assert.Contains("cannot be reached", login.ErrorMessage);
    }

    [Fact]
    public async Task A_login_cancelled_after_the_token_was_issued_ends_the_server_session()
    {
        var session = new SessionState();
        var auth = new ScriptedAuth { Me = _ => throw new OperationCanceledException() };
        var login = new LoginViewModel(auth, session) { Username = "someone" };

        await login.SignInCommand.ExecuteAsync("pw");

        Assert.Equal(1, auth.Logouts);
        Assert.Null(session.AccessToken);
        Assert.Equal("Sign-in cancelled.", login.ErrorMessage);
    }

    private static ShellViewModel Shell(SessionState session, ScriptedAuth auth)
    {
        var demo = new DemoTicketApi();
        return new ShellViewModel(
            new WorkQueueViewModel(demo, session), new TicketDetailViewModel(demo, session), new LoginViewModel(auth, session), session, auth, string.Empty, "t");
    }

    [Fact]
    public async Task Exit_asks_the_server_to_end_the_session()
    {
        var auth = new ScriptedAuth();
        var shell = Shell(TestSupport.SignedInTechnician(), auth);

        Assert.True(shell.HasServerSession);
        await shell.EndServerSessionAsync();

        Assert.Equal(1, auth.Logouts);
    }

    [Fact]
    public async Task Exit_without_a_token_asks_nothing()
    {
        var auth = new ScriptedAuth();
        var shell = Shell(new SessionState(), auth);

        Assert.False(shell.HasServerSession);
        await shell.EndServerSessionAsync();

        Assert.Equal(0, auth.Logouts);
    }

    [Theory]
    [InlineData("never-answers")]
    [InlineData("throws")]
    public async Task Exit_is_not_held_up_or_broken_by_the_server(string failure)
    {
        var auth = new ScriptedAuth
        {
            Logout = failure == "throws" ? _ => throw new InvalidOperationException("boom") : _ => new TaskCompletionSource<ApiResult<bool>>().Task,
        };
        var shell = Shell(TestSupport.SignedInTechnician(), auth);

        await shell.EndServerSessionAsync(TimeSpan.FromMilliseconds(50)).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(1, auth.Logouts);
    }

    [Fact]
    public async Task Sign_in_is_not_offered_while_signing_out()
    {
        var answer = new TaskCompletionSource<ApiResult<bool>>();
        var shell = Shell(TestSupport.SignedInTechnician(), new ScriptedAuth { Logout = _ => answer.Task });
        var changes = new List<bool>();
        shell.Login.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LoginViewModel.CanSignIn))
            {
                changes.Add(shell.Login.CanSignIn);
            }
        };

        var signOut = shell.SignOutCommand.ExecuteAsync(null);
        Assert.False(shell.Login.CanSignIn);
        answer.SetResult(ApiResult<bool>.Ok(true));
        await signOut;

        Assert.True(shell.Login.CanSignIn);
        Assert.Equal([false, true], changes);
    }

    // The window itself cannot run here: this pins the two lines of wiring the password box depends on.
    [Fact]
    public void The_sign_in_button_follows_CanSignIn_and_the_password_is_taken_only_then()
    {
        var views = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(views.FullName, "Goldtech.Desktop", "Views")))
        {
            views = views.Parent!;
        }

        var xaml = File.ReadAllText(Path.Combine(views.FullName, "Goldtech.Desktop", "Views", "LoginView.xaml"));
        var code = File.ReadAllText(Path.Combine(views.FullName, "Goldtech.Desktop", "Views", "LoginView.xaml.cs"));

        Assert.Contains("IsEnabled=\"{Binding Login.CanSignIn}\"", xaml);
        Assert.True(code.IndexOf("Login.CanSignIn", StringComparison.Ordinal) is >= 0 and var guard && guard < code.IndexOf("PasswordBox.Clear()", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Another_ticket_cannot_be_opened_while_a_start_is_in_flight()
    {
        var demo = new DemoTicketApi();
        var session = TestSupport.SignedInTechnician();
        var auth = new ScriptedAuth();
        var shell = new ShellViewModel(
            new WorkQueueViewModel(demo, session), new TicketDetailViewModel(demo, session), new LoginViewModel(auth, session), session, auth, string.Empty, "t");
        await shell.Queue.RefreshCommand.ExecuteAsync(null);
        var open = shell.Queue.Tickets.First(t => t.Status == Models.TicketStatus.Assigned && t.TechnicianId == DemoTicketApi.TechnicianId);
        var other = shell.Queue.Tickets.First(t => t.Id != open.Id);
        shell.Queue.SelectedTicket = open;
        var answer = new TaskCompletionSource();
        demo.Gate = answer.Task;
        var start = shell.Detail.StartCommand.ExecuteAsync(null); // a write with nothing typed

        shell.Queue.SelectedTicket = other;

        Assert.Equal(open.Id, shell.Queue.SelectedTicket?.Id);
        Assert.Equal(open.Id, shell.Detail.Current?.Id);
        Assert.Contains("still being saved", shell.Queue.ErrorMessage);

        demo.NextError = new ApiError(ApiErrorKind.Timeout);
        answer.SetResult();
        await start;

        Assert.Contains("may already have been saved", shell.Detail.ErrorMessage);
        Assert.Null(shell.Queue.ErrorMessage);
        shell.Queue.SelectedTicket = other;
        Assert.Equal(other.Id, shell.Detail.Current?.Id);
    }
}
