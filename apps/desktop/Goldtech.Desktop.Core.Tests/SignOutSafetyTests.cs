using Goldtech.Desktop.Core.Api;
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
}
