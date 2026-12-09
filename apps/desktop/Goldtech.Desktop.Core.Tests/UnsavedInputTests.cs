using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// The one question the window asks before closing or signing out. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class UnsavedInputTests
{
    private readonly DemoTicketApi _tickets = new();
    private readonly AssetRepairViewModel _assets;
    private readonly ShellViewModel _shell;

    public UnsavedInputTests()
    {
        var session = TestSupport.SignedInTechnician();
        var auth = new DemoAuthApi();
        _assets = new AssetRepairViewModel(new DemoAssetRepairApi(), session);
        _shell = new ShellViewModel(
            new WorkQueueViewModel(_tickets, session), new TicketDetailViewModel(_tickets, session, AiDraftServices.Create(true, null)),
            new LoginViewModel(auth, session), session, auth, string.Empty, "t",
            [new WorkbenchModule(ModuleKind.Assets, "Assets", ModuleCapability.Demo("test"), _assets)]);
    }

    [Fact]
    public async Task Ticket_fields_and_the_open_ai_editor_count()
    {
        Assert.False(_shell.HasUnsavedInput);
        await _shell.Detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        Assert.False(_shell.HasUnsavedInput);

        foreach (var type in new Action<string>[]
        {
            v => _shell.Detail.Findings = v, v => _shell.Detail.DiagnosisText = v, v => _shell.Detail.EvidenceText = v,
            v => _shell.Detail.ResolutionText = v, v => _shell.Detail.NewWorkLog = v,
        })
        {
            type("typed");
            Assert.True(_shell.HasUnsavedInput);
            type(string.Empty);
            Assert.False(_shell.HasUnsavedInput);
        }

        _shell.Detail.NewWorkLog = "note";
        _shell.Detail.OpenAiEditorCommand.Execute(null);
        _shell.Detail.NewWorkLog = string.Empty; // the editor still holds text of its own
        Assert.True(_shell.HasUnsavedInput);
    }

    [Fact]
    public async Task A_started_component_change_counts_until_sign_out_clears_it()
    {
        _assets.ServiceTagQuery = DemoAssetRepairApi.DesktopTag;
        await _assets.LookUpCommand.ExecuteAsync(null);
        Assert.False(_shell.HasUnsavedInput);

        _assets.Change!.Notes = "half written";
        Assert.True(_shell.HasUnsavedInput);

        await _shell.SignOutCommand.ExecuteAsync(null);
        Assert.False(_shell.HasUnsavedInput);
    }
}
