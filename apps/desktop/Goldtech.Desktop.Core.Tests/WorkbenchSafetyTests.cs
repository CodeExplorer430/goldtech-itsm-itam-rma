using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Rma;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Cross-cutting safety rules found by the independent review of the integrated workbench. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class WorkbenchSafetyTests
{
    private const string Note = "replaced psu fan, not tested after boot";

    private readonly DemoTicketApi _tickets = new();
    private readonly DemoAuthApi _auth = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private ShellViewModel Shell(params WorkbenchModule[] modules) =>
        new(new WorkQueueViewModel(_tickets, _session), new TicketDetailViewModel(_tickets, _session, AiDraftServices.Create(demo: true)), new LoginViewModel(_auth, _session), _session, _auth, string.Empty, "t", modules);

    [Fact]
    public async Task Ctrl_Enter_and_Ctrl_S_do_nothing_while_another_section_is_visible()
    {
        var shell = Shell(WorkbenchModule.Unavailable(ModuleKind.Assets, "Assets", "no api"));
        await shell.Detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        shell.Detail.NewWorkLog = Note;
        shell.Detail.Findings = "Synthetic finding";

        await shell.AddWorkLogShortcutCommand.ExecuteAsync(null);
        await shell.SaveFindingsShortcutCommand.ExecuteAsync(null);
        shell.OpenModuleCommand.Execute(shell.Modules[0]);
        await shell.AddWorkLogShortcutCommand.ExecuteAsync(null);
        await shell.SaveFindingsShortcutCommand.ExecuteAsync(null);

        Assert.Equal(0, _tickets.WriteCount); // queue section, then a module page: no hidden ticket write

        shell.OpenWorkspaceCommand.Execute(null);
        shell.ShowQueueSectionCommand.Execute(null);
        Assert.Equal(0, _tickets.WriteCount);
    }

    [Fact]
    public async Task Shortcuts_write_through_the_normal_commands_when_the_workspace_is_visible()
    {
        var shell = Shell();
        shell.Queue.SelectedTicket = null;
        await shell.Detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        shell.Detail.NewWorkLog = Note;
        shell.Section = WorkbenchSection.Workspace;

        await shell.AddWorkLogShortcutCommand.ExecuteAsync(null);

        Assert.Equal(1, _tickets.WriteCount);
        Assert.Contains(shell.Detail.WorkLogs, w => w.Text == Note);
    }

    [Fact]
    public async Task Typed_note_cannot_be_saved_while_the_ai_editor_holds_a_snapshot_of_it()
    {
        var detail = new TicketDetailViewModel(_tickets, _session, AiDraftServices.Create(demo: true));
        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = Note;
        Assert.True(detail.AddWorkLogCommand.CanExecute(null));
        Assert.True(detail.IsWorkLogEditable);

        detail.OpenAiEditorCommand.Execute(null);

        Assert.False(detail.AddWorkLogCommand.CanExecute(null));
        Assert.False(detail.IsWorkLogEditable);
        await detail.AddWorkLogCommand.ExecuteAsync(null);
        Assert.Equal(0, _tickets.WriteCount);

        detail.AiEditor!.DiscardCommand.Execute(null);

        Assert.True(detail.AddWorkLogCommand.CanExecute(null));
        Assert.True(detail.IsWorkLogEditable);
    }

    [Fact]
    public async Task Sign_out_clears_module_records_and_unsaved_input()
    {
        var assets = AssetRepairModule.Create(demo: true);
        var rma = RmaAssessmentModule.Create(demo: true);
        var shell = Shell(assets, rma);
        var assetVm = (AssetRepairViewModel)assets.Content;
        var rmaVm = (RmaWorkbenchViewModel)rma.Content;
        assetVm.ServiceTagQuery = "GT-DEMO-0002";
        await assetVm.LookUpCommand.ExecuteAsync(null);
        rmaVm.Query = "RMA-DEMO-0001";
        await rmaVm.SearchCommand.ExecuteAsync(null);
        await rmaVm.Assessment.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.OpenCaseId);
        RmaTestSupport.FillDraft(rmaVm.Assessment);
        Assert.NotNull(assetVm.Asset);
        Assert.True(rmaVm.Assessment.IsDraftDirty);

        await shell.SignOutCommand.ExecuteAsync(null);

        Assert.Null(assetVm.Asset);
        Assert.Empty(assetVm.ComponentHistory);
        Assert.Equal(string.Empty, assetVm.ServiceTagQuery);
        Assert.Empty(rmaVm.Results);
        Assert.False(rmaVm.Assessment.HasCase);
        Assert.False(rmaVm.Assessment.IsDraftDirty);
        Assert.Equal(string.Empty, rmaVm.Query);
    }

    [Fact]
    public async Task Selecting_another_rma_case_keeps_an_unsaved_draft_and_says_why()
    {
        var vm = new RmaWorkbenchViewModel(new DemoRmaAssessmentApi(), isDemo: true) { Query = "RMA-DEMO" };
        await vm.SearchCommand.ExecuteAsync(null);
        vm.SelectedResult = vm.Results.First(r => r.CaseId == DemoRmaAssessmentApi.OpenCaseId);
        await vm.Assessment.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.OpenCaseId);
        RmaTestSupport.FillDraft(vm.Assessment);

        vm.SelectedResult = vm.Results.First(r => r.CaseId == DemoRmaAssessmentApi.CompletedCaseId);

        Assert.True(vm.Assessment.IsDraftDirty);
        Assert.Equal(DemoRmaAssessmentApi.OpenCaseId, vm.Assessment.Current!.CaseId);
        Assert.Equal(DemoRmaAssessmentApi.OpenCaseId, vm.SelectedResult!.CaseId);
        Assert.Contains("Save or discard", vm.SearchMessage);
    }
}
