using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Composition;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop.Core.Tests;

// Pointing the packaged app at a hosted API, and being honest while that API is slow to wake. No network.
[Trait("Kind", "Mock")]
public sealed class CloudReadinessTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("goldtech-settings-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Settings(string json) => File.WriteAllText(Path.Combine(_folder, ApiOptions.SettingsFile), json);

    private WorkbenchBuild Build(string? environment = null) =>
        WorkbenchServices.Build([], name => name == ApiOptions.EnvironmentVariable ? environment : null, _folder,
            "https://staging.example.test;https://override.example.test:8443");

    [Fact]
    public void The_settings_file_beside_the_app_names_the_server()
    {
        Settings("""{ "apiBaseUrl": "https://staging.example.test/" }""");

        using var build = Build();

        Assert.Equal("staging.example.test", build.Shell.ServerLabel);
    }

    [Fact]
    public void The_environment_variable_wins_over_the_settings_file()
    {
        Settings("""{ "apiBaseUrl": "https://staging.example.test/" }""");

        using var build = Build("https://override.example.test:8443/");

        Assert.Equal("override.example.test:8443", build.Shell.ServerLabel);
    }

    [Fact]
    public void Without_a_settings_file_the_local_default_is_used()
    {
        using var build = Build();

        Assert.Equal("localhost:7443", build.Shell.ServerLabel);
    }

    [Theory]
    [InlineData("""{ "apiBaseUrl": "http://staging.example.test/" }""")]
    [InlineData("""{ "apiBaseUrl": "https://user:pw@staging.example.test/" }""")]
    [InlineData("""{ "apiBaseUrl": 5 }""")]
    [InlineData("""{ "apiBaseURL": "https://staging.example.test/" }""")]
    [InlineData("""["https://staging.example.test/"]""")]
    [InlineData("not json")]
    [InlineData("")]
    public void A_wrong_settings_file_stops_the_app_instead_of_being_ignored(string json)
    {
        Settings(json);

        using var build = Build();

        Assert.Null(build.Services);
        Assert.False(build.IsDemo);
        Assert.NotNull(build.Problem);
    }

    [Fact]
    public void The_client_waits_long_enough_for_a_sleeping_server()
    {
        using var build = Build();

        Assert.Equal(TimeSpan.FromSeconds(90), build.Services!.GetRequiredService<HttpClient>().Timeout);
    }

    private sealed class Held : HttpMessageHandler
    {
        public TaskCompletionSource<HttpResponseMessage> Answer { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Answer.Task.WaitAsync(cancellationToken);
    }

    private static (ServerActivity Activity, Held Server, HttpClient Client) Slow(TimeSpan slowAfter)
    {
        var activity = new ServerActivity();
        var server = new Held();
        var client = new HttpClient(new ActivityHandler(activity, slowAfter) { InnerHandler = server }) { BaseAddress = new Uri("https://localhost/") };
        return (activity, server, client);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task A_slow_request_is_said_to_be_slow_until_it_is_answered()
    {
        var (activity, server, client) = Slow(TimeSpan.FromMilliseconds(20));
        using var _ = client;

        var pending = client.GetAsync("x", TestContext.Current.CancellationToken);
        await Until(() => activity.IsSlow);
        Assert.Equal(ServerActivity.SlowMessage, activity.Notice);

        server.Answer.SetResult(new HttpResponseMessage(HttpStatusCode.OK));
        await pending;

        Assert.False(activity.IsSlow);
        Assert.Null(activity.Notice);
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("POST", true)]
    [InlineData("PUT", true)]
    public async Task Only_a_change_shows_the_waiting_bar(string method, bool shows)
    {
        var (activity, server, client) = Slow(TimeSpan.FromMinutes(1));
        using var _ = client;

        var pending = client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "x"), TestContext.Current.CancellationToken);
        Assert.Equal(shows, activity.IsWriting);

        server.Answer.SetResult(new HttpResponseMessage(HttpStatusCode.OK));
        await pending;
        Assert.False(activity.IsWriting);
    }

    [Fact]
    public async Task A_cancelled_slow_change_leaves_no_notice_behind()
    {
        var (activity, _, client) = Slow(TimeSpan.FromMilliseconds(20));
        using var owned = client;
        using var cts = new CancellationTokenSource();

        var pending = client.PostAsync("x", null, cts.Token);
        await Until(() => activity.IsSlow);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(activity.IsSlow);
        Assert.False(activity.IsWriting);
    }

    private static ShellViewModel Shell(ScriptedAuth auth, SessionState session, TimeSpan signOutLimit)
    {
        var tickets = new DemoTicketApi();
        return new ShellViewModel(
            new WorkQueueViewModel(tickets, session), new TicketDetailViewModel(tickets, session), new LoginViewModel(auth, session), session, auth, string.Empty, "t")
        {
            SignOutLimit = signOutLimit,
        };
    }

    [Fact]
    public async Task Sign_out_does_not_wait_for_a_server_that_never_answers()
    {
        var session = TestSupport.SignedInTechnician();
        var auth = new ScriptedAuth { Logout = _ => new TaskCompletionSource<ApiResult<bool>>().Task };
        var shell = Shell(auth, session, TimeSpan.FromMilliseconds(30));

        await shell.SignOutCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(session.IsSignedIn);
        Assert.False(session.IsSigningOut);
        Assert.Contains("did not confirm", shell.LoginNotice);
    }

    [Fact]
    public async Task Cancelling_a_new_sign_in_keeps_the_expired_notice()
    {
        var session = TestSupport.SignedInTechnician();
        var auth = new ScriptedAuth
        {
            Login = async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException("unreachable");
            },
        };
        var shell = Shell(auth, session, TimeSpan.FromSeconds(1));
        session.ReportExpired();
        shell.Login.Username = "technician.demo";

        var pending = shell.Login.SignInCommand.ExecuteAsync("pw");
        shell.Login.SignInCancelCommand.Execute(null);
        await pending;

        Assert.Contains("expired", shell.LoginNotice);
    }
}
