using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Sign-out, user switch and the sign-in overlay. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class SignOutSafetyTests
{
    private readonly DemoTicketApi _tickets = new();
    private readonly DemoAuthApi _auth = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private ShellViewModel Shell(IAuthApi? auth = null, params WorkbenchModule[] modules)
    {
        var a = auth ?? _auth;
        return new ShellViewModel(
            new WorkQueueViewModel(_tickets, _session), new TicketDetailViewModel(_tickets, _session), new LoginViewModel(a, _session), _session, a, string.Empty, "t", modules);
    }

    private static async Task LeaveQueueStateAsync(ShellViewModel shell)
    {
        await shell.Queue.RefreshCommand.ExecuteAsync(null);
        shell.Queue.SearchText = "printer";
        shell.Queue.StatusFilter = TicketStatus.InProgress;
        shell.Queue.HasMore = true;
        shell.Queue.ErrorMessage = "left over";
        shell.Login.Username = "first.user";
    }

    private static void AssertQueueIsFresh(ShellViewModel shell)
    {
        Assert.Equal(string.Empty, shell.Queue.SearchText);
        Assert.Null(shell.Queue.StatusFilter);
        Assert.False(shell.Queue.HasMore);
        Assert.DoesNotContain("more available", shell.Queue.Summary);
    }

    [Fact]
    public async Task Sign_out_leaves_no_queue_state_or_username_for_the_next_user()
    {
        var shell = Shell();
        await LeaveQueueStateAsync(shell);

        await shell.SignOutCommand.ExecuteAsync(null);

        AssertQueueIsFresh(shell);
        Assert.Null(shell.Queue.ErrorMessage);
        Assert.Equal(string.Empty, shell.Login.Username);
        Assert.Null(shell.Login.ErrorMessage);
    }

    [Fact]
    public async Task Another_user_signing_in_after_expiry_gets_a_fresh_queue_on_the_queue_page()
    {
        var shell = Shell(modules: WorkbenchModule.Unavailable(ModuleKind.Assets, "Assets", "no api"));
        _session.SignOut();
        _session.SignIn(new LoginResult("a", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        await LeaveQueueStateAsync(shell);
        shell.OpenModuleCommand.Execute(shell.Modules[0]);
        _session.ReportExpired();

        _session.SignIn(new LoginResult("b", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(Guid.NewGuid(), ["Technician"]));

        AssertQueueIsFresh(shell);
        Assert.True(shell.ShowQueue);
        Assert.Null(shell.ActiveModule);
    }

    /// <summary>Opens a ticket and a component change, both ready to be submitted.</summary>
    private async Task<(ShellViewModel Shell, ComponentChangeViewModel Change, DemoAssetRepairApi Assets)> ReadyToWriteAsync(IAuthApi? auth = null)
    {
        var assets = new DemoAssetRepairApi();
        var root = new AssetRepairViewModel(assets, _session);
        var shell = Shell(auth, new WorkbenchModule(ModuleKind.Assets, "Assets", ModuleCapability.Demo("test"), root));
        await shell.Detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        shell.Detail.Findings = "Synthetic finding";
        shell.Detail.NewWorkLog = "Synthetic note";
        shell.Section = WorkbenchSection.Workspace;
        root.ServiceTagQuery = DemoAssetRepairApi.DesktopTag;
        await root.LookUpCommand.ExecuteAsync(null);
        var change = root.Change!;
        change.InstalledCategory = "SSD";
        change.Slot = "spare-9";
        Assert.True(change.SubmitCommand.CanExecute(null));
        Assert.True(shell.Detail.AddWorkLogCommand.CanExecute(null));
        Assert.True(shell.Queue.RefreshCommand.CanExecute(null));
        return (shell, change, assets);
    }

    private async Task AssertInertAsync(ShellViewModel shell, ComponentChangeViewModel change, DemoAssetRepairApi assets)
    {
        Assert.True(shell.ShowLogin);
        Assert.False(shell.Queue.RefreshCommand.CanExecute(null));
        Assert.False(shell.Detail.SaveFindingsCommand.CanExecute(null));
        Assert.False(shell.Detail.AddWorkLogCommand.CanExecute(null));
        Assert.False(change.SubmitCommand.CanExecute(null));
        Assert.False(shell.OpenWorkspaceCommand.CanExecute(null));

        _tickets.NextError = new ApiError(ApiErrorKind.Server); // taken only if a request is really sent
        await shell.Queue.RefreshCommand.ExecuteAsync(null);
        await shell.Detail.ReloadLatestCommand.ExecuteAsync(null);
        await shell.SaveFindingsShortcutCommand.ExecuteAsync(null);
        await shell.AddWorkLogShortcutCommand.ExecuteAsync(null);
        await change.SubmitCommand.ExecuteAsync(null);
        shell.ShowQueueSectionCommand.Execute(null);
        shell.OpenModuleCommand.Execute(shell.Modules[0]);

        Assert.NotNull(_tickets.NextError);
        _tickets.NextError = null;
        Assert.Equal(0, _tickets.WriteCount);
        Assert.Equal(0, assets.WriteCount);
        Assert.True(shell.ShowWorkspace);
    }

    [Fact]
    public async Task Commands_are_inert_while_the_expired_session_overlay_shows_and_return_after_sign_in()
    {
        var (shell, change, assets) = await ReadyToWriteAsync();
        var notified = 0;
        change.SubmitCommand.CanExecuteChanged += (_, _) => notified++;

        _session.ReportExpired();

        Assert.True(notified > 0);
        await AssertInertAsync(shell, change, assets);

        _session.SignIn(new LoginResult("again", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        Assert.True(shell.Detail.AddWorkLogCommand.CanExecute(null));
        Assert.True(change.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_accepted_ai_draft_is_not_saved_after_the_session_expires()
    {
        var detail = new TicketDetailViewModel(_tickets, _session, AiDraft.AiDraftServices.Create(true, null));
        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "replaced psu fan, not tested after boot";
        detail.OpenAiEditorCommand.Execute(null);
        detail.AiEditor!.FactsConfirmed = true;

        _session.ReportExpired();
        await detail.AiEditor.AcceptCommand.ExecuteAsync(null);

        Assert.Equal(0, _tickets.WriteCount);
        Assert.NotNull(detail.AiEditor);
    }

    [Fact]
    public async Task Writes_and_sign_in_are_refused_while_sign_out_waits_for_the_server()
    {
        var auth = new HeldLogoutAuth();
        var (shell, change, assets) = await ReadyToWriteAsync(auth);

        var signOut = shell.SignOutCommand.ExecuteAsync(null);

        await AssertInertAsync(shell, change, assets);
        Assert.Contains("Signing out", shell.LoginNotice);
        shell.Login.Username = "next.user";
        await shell.Login.SignInCommand.ExecuteAsync("pw");
        Assert.Equal(0, auth.Logins);

        auth.Logout.SetResult(ApiResult<bool>.Ok(true));
        await signOut;
        Assert.Null(_session.AccessToken);
        Assert.False(_session.IsSigningOut);
        Assert.Equal(string.Empty, shell.LoginNotice);
    }

    [Theory]
    [InlineData(ApiErrorKind.Network, true)]
    [InlineData(ApiErrorKind.Timeout, true)]
    [InlineData(ApiErrorKind.Server, true)]
    [InlineData(ApiErrorKind.Unauthorized, false)] // the server no longer knows the session
    public async Task A_failed_logout_is_reported_until_someone_signs_in(ApiErrorKind kind, bool warns)
    {
        var auth = new HeldLogoutAuth();
        auth.Logout.SetResult(ApiResult<bool>.Fail(new ApiError(kind)));
        var shell = Shell(auth);

        await shell.SignOutCommand.ExecuteAsync(null);

        Assert.True(shell.ShowLogin);
        Assert.Null(_session.AccessToken);
        Assert.Equal(warns, shell.LoginNotice.Contains("may stay active until it expires", StringComparison.Ordinal));

        _session.SignIn(new LoginResult("n", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));
        Assert.Equal(string.Empty, shell.LoginNotice);
    }

    private sealed class HeldLogoutAuth : IAuthApi
    {
        public TaskCompletionSource<ApiResult<bool>> Logout { get; } = new();

        public int Logins { get; private set; }

        public Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct)
        {
            Logins++;
            return Task.FromResult(ApiResult<LoginResult>.Fail(new ApiError(ApiErrorKind.Unauthorized)));
        }

        public Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<bool>> LogoutAsync(CancellationToken ct) => Logout.Task;
    }
}
