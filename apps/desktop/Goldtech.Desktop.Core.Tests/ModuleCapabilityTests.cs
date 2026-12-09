using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Composition;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop.Core.Tests;

// Capability reporting: real mode wires the HTTP adapters, --demo is labelled Demo, nothing ever falls back. Synthetic, no network.
[Trait("Kind", "Mock")]
public class ModuleCapabilityTests
{
    private static string? NoEnv(string _) => null;

    [Theory]
    [InlineData(ModuleKind.Assets)]
    [InlineData(ModuleKind.Rma)]
    [InlineData(ModuleKind.AiDraft)]
    public void Real_composition_reports_every_published_module_available_with_a_real_adapter(ModuleKind kind)
    {
        using var build = WorkbenchServices.Build([], NoEnv);

        var capability = build.Services!.GetRequiredService<CapabilityCatalog>().Get(kind);

        // Available means "an HTTP adapter against the published contract is wired", never "the server will authorize this user".
        Assert.Equal(CapabilityState.Available, capability.State);
        Assert.True(capability.IsUsable);
    }

    [Fact]
    public void Demo_flag_makes_modules_usable_only_as_labelled_demo_never_available()
    {
        using var build = WorkbenchServices.Build(["--demo"], NoEnv);
        var catalog = build.Services!.GetRequiredService<CapabilityCatalog>();

        Assert.All(build.Shell.Modules, m => Assert.Equal(CapabilityState.Demo, m.Capability.State));
        Assert.Equal(CapabilityState.Demo, catalog.Get(ModuleKind.AiDraft).State);
        Assert.StartsWith("DEMO", catalog.Get(ModuleKind.Assets).Reason);
    }

    [Fact]
    public void Real_composition_never_exposes_demo_content_or_the_demo_adapters()
    {
        using var build = WorkbenchServices.Build([], NoEnv);

        Assert.All(build.Shell.Modules, m => Assert.Equal(CapabilityState.Available, m.Capability.State));
        Assert.All(build.Shell.Modules, m => Assert.DoesNotContain("Demo", m.Content.GetType().Name));
        var ai = build.Services!.GetRequiredService<Goldtech.Desktop.Core.AiDraft.AiDraftServices>();
        Assert.IsType<Goldtech.Desktop.Core.AiDraft.HttpAiDraftApi>(ai.Api);
        Assert.True(build.Shell.Detail.IsAiUsable);
        Assert.IsType<HttpTicketApi>(build.Services!.GetRequiredService<ITicketApi>());
    }

    [Fact]
    public void Unregistered_module_is_unavailable_by_default()
    {
        Assert.Equal(CapabilityState.Unavailable, new CapabilityCatalog().Get(ModuleKind.Assets).State);
    }

    [Fact]
    public void A_usable_module_must_have_content_and_an_unavailable_one_never_exposes_it()
    {
        Assert.Throws<ArgumentException>(() => new WorkbenchModule(ModuleKind.Rma, "RMA", ModuleCapability.Demo("synthetic"), null));

        var module = new WorkbenchModule(ModuleKind.Rma, "RMA", ModuleCapability.Unavailable("no api"), new object());

        var content = Assert.IsType<UnavailableModuleViewModel>(module.Content);
        Assert.Equal("no api", content.Reason);
    }

    [Fact]
    public async Task Opening_an_unavailable_module_shows_the_reason_and_no_data_then_sign_out_resets()
    {
        var session = TestSupport.SignedInTechnician();
        var tickets = new DemoTicketApi();
        var auth = new DemoAuthApi();
        var assets = WorkbenchModule.Unavailable(ModuleKind.Assets, "Assets", "no api yet");
        var shell = new ShellViewModel(new WorkQueueViewModel(tickets, session), new TicketDetailViewModel(tickets, session), new LoginViewModel(auth, session), session, auth, string.Empty, "t", [assets]);

        shell.OpenModuleCommand.Execute(assets);

        Assert.True(shell.ShowModule);
        Assert.False(shell.ShowQueue);
        Assert.False(shell.ShowWorkspace);
        Assert.Equal("no api yet", Assert.IsType<UnavailableModuleViewModel>(shell.ActiveModule!.Content).Reason);

        await shell.SignOutCommand.ExecuteAsync(null);

        Assert.Null(shell.ActiveModule);
        Assert.False(shell.ShowModule);
        Assert.True(shell.ShowQueue);
    }

    [Fact]
    public void Opening_a_module_the_shell_does_not_own_is_ignored()
    {
        using var build = WorkbenchServices.Build([], NoEnv);
        var shell = build.Shell;

        shell.OpenModuleCommand.Execute(WorkbenchModule.Unavailable(ModuleKind.Assets, "foreign", "x"));
        shell.OpenModuleCommand.Execute(null);

        Assert.False(shell.ShowModule);
        Assert.True(shell.ShowQueue);
    }

    [Fact]
    public void Shell_built_without_modules_keeps_the_ticket_workflow_unchanged()
    {
        var session = new SessionState();
        var tickets = new DemoTicketApi();
        var auth = new DemoAuthApi();
        var shell = new ShellViewModel(new WorkQueueViewModel(tickets, session), new TicketDetailViewModel(tickets, session), new LoginViewModel(auth, session), session, auth, string.Empty, "t");

        Assert.Empty(shell.Modules);
        Assert.True(shell.ShowQueue);
        Assert.False(shell.ShowModule);
    }
}
