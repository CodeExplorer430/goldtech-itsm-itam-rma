using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Ticket workspace hosting the AI editor, against demo adapters (synthetic). Not backend or model evidence.
[Trait("Kind", "Mock")]
public class TicketDetailAiEditorTests
{
    private const string Note = "replaced psu fan, not tested after boot, 2 screws left";

    private readonly DemoTicketApi _tickets = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private async Task<TicketDetailViewModel> OpenAsync(Guid id, AiDraftServices? ai, ITicketApi? api = null)
    {
        var vm = new TicketDetailViewModel(api ?? _tickets, _session, ai);
        await vm.LoadCommand.ExecuteAsync(id);
        return vm;
    }

    [Fact]
    public async Task Host_without_ai_services_offers_no_editor()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, null);
        vm.NewWorkLog = Note;

        Assert.False(vm.OffersAiEditor);
        Assert.False(vm.OpenAiEditorCommand.CanExecute(null));
    }

    [Fact]
    public async Task Editor_needs_a_documentable_ticket_and_a_note()
    {
        var vm = await OpenAsync(DemoTicketApi.AssignedTicketId, AiDraftServices.Create(demo: true));
        vm.NewWorkLog = Note;
        Assert.False(vm.OpenAiEditorCommand.CanExecute(null)); // Assigned, not InProgress

        var inProgress = await OpenAsync(DemoTicketApi.InProgressTicketId, AiDraftServices.Create(demo: true));
        Assert.False(inProgress.OpenAiEditorCommand.CanExecute(null)); // empty note
        inProgress.NewWorkLog = Note;
        Assert.True(inProgress.OpenAiEditorCommand.CanExecute(null));
    }

    [Fact]
    public async Task Accepting_a_suggestion_saves_one_work_log_through_the_normal_ticket_write_and_closes_the_editor()
    {
        var recording = new RecordingApi(_tickets);
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, AiDraftServices.Create(demo: true), recording);
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        var editor = vm.AiEditor!;

        await editor.RequestSuggestionCommand.ExecuteAsync(null);
        Assert.Equal(Note, editor.OriginalText);
        Assert.Equal(0, _tickets.WriteCount); // generating a suggestion wrote nothing
        editor.FactsConfirmed = true;
        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.Equal(1, _tickets.WriteCount);
        Assert.Single(recording.Keys);
        Assert.Contains(vm.WorkLogs, w => w.Text == DemoAiDraftApi.Tidy(Note));
        Assert.Null(vm.AiEditor);
        Assert.Equal(string.Empty, vm.NewWorkLog);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Discarding_saves_nothing_and_keeps_the_typed_note()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, AiDraftServices.Create(demo: true));
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        await vm.AiEditor!.RequestSuggestionCommand.ExecuteAsync(null);

        vm.AiEditor.DiscardCommand.Execute(null);

        Assert.Equal(0, _tickets.WriteCount);
        Assert.Null(vm.AiEditor);
        Assert.Equal(Note, vm.NewWorkLog);
    }

    [Fact]
    public async Task Stale_version_on_accept_keeps_the_editor_open_with_the_text_and_flags_the_conflict()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, AiDraftServices.Create(demo: true));
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        var editor = vm.AiEditor!;
        await editor.RequestSuggestionCommand.ExecuteAsync(null);
        _tickets.BumpVersion(DemoTicketApi.InProgressTicketId);
        editor.FactsConfirmed = true;

        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.Same(editor, vm.AiEditor);
        Assert.False(editor.IsFinished);
        Assert.True(vm.HasConflict);
        Assert.Equal(0, _tickets.WriteCount);
        Assert.NotNull(editor.SaveErrorMessage);
    }

    [Fact]
    public async Task Opening_another_ticket_closes_the_editor_and_cannot_save_into_the_new_ticket()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, AiDraftServices.Create(demo: true));
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);

        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.AssignedTicketId);

        Assert.Null(vm.AiEditor);
        Assert.Equal(0, _tickets.WriteCount);
    }

    [Fact]
    public async Task Unavailable_capability_opens_a_manual_only_editor_that_calls_no_ai_port()
    {
        var ai = AiDraftServices.Create(demo: false);
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, ai);
        vm.NewWorkLog = Note;
        Assert.Equal(AiDraftServices.UnavailableReason, vm.AiNotice);

        vm.OpenAiEditorCommand.Execute(null);

        Assert.False(vm.AiEditor!.IsAiAvailable);
        Assert.False(vm.AiEditor.RequestSuggestionCommand.CanExecute(null));
        Assert.Equal(CapabilityState.Unavailable, ai.Capability.State);
    }
}
