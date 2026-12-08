using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop.Core.Tests;

// The AI editor hosted by the ticket workspace: accept is the ordinary guarded work-log write with the draft origin attached.
// Demo ticket adapter (synthetic, contract-shaped rules) and a scripted draft port: not backend evidence.
[Trait("Kind", "Mock")]
public class TicketDetailAiEditorTests
{
    private const string Note = "replaced toner. printer still offline, not yet tested with print job 2";
    private static readonly Guid InProgress = DemoTicketApi.InProgressTicketId;

    private readonly DemoTicketApi _tickets = new();
    private readonly RecordingApi _recording;
    private readonly ScriptedAiDraftApi _draft = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    public TicketDetailAiEditorTests() => _recording = new RecordingApi(_tickets);

    private AiDraftServices Scripted => new(_draft, ModuleCapability.Available());

    private async Task<TicketDetailViewModel> OpenAsync(Guid? id = null, AiDraftServices? ai = null)
    {
        var vm = new TicketDetailViewModel(_recording, _session, ai ?? Scripted);
        await vm.LoadCommand.ExecuteAsync(id ?? InProgress);
        return vm;
    }

    private async Task<AiDraftEditorViewModel> SuggestAsync(TicketDetailViewModel vm, string suggestion, string? echo = null, string note = Note)
    {
        vm.NewWorkLog = note;
        vm.OpenAiEditorCommand.Execute(null);
        var editor = vm.AiEditor!;
        var run = editor.RequestSuggestionCommand.ExecuteAsync(null);
        _draft.Pending[^1].SetResult(ScriptedAiDraftApi.SuggestFrom(echo ?? note, suggestion, vm.Current!.Version));
        await run;
        return editor;
    }

    [Fact]
    public async Task The_entry_point_needs_an_in_progress_ticket_a_note_and_usable_ai()
    {
        var assigned = await OpenAsync(DemoTicketApi.AssignedTicketId);
        assigned.NewWorkLog = Note;
        Assert.False(assigned.OpenAiEditorCommand.CanExecute(null));

        var vm = await OpenAsync();
        Assert.False(vm.OpenAiEditorCommand.CanExecute(null)); // no note yet
        vm.NewWorkLog = "   ";
        Assert.False(vm.OpenAiEditorCommand.CanExecute(null));
        vm.NewWorkLog = Note;
        Assert.True(vm.OpenAiEditorCommand.CanExecute(null));
        Assert.Null(vm.AiUnavailableReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_a_usable_ai_capability_the_entry_point_is_off_and_the_reason_is_shown(bool configuredAsMissingClient)
    {
        var ai = configuredAsMissingClient ? AiDraftServices.Create(demo: false, http: null) : null;
        var vm = new TicketDetailViewModel(_recording, _session, ai);
        await vm.LoadCommand.ExecuteAsync(InProgress);
        vm.NewWorkLog = Note;

        Assert.False(vm.IsAiUsable);
        Assert.False(vm.OpenAiEditorCommand.CanExecute(null));
        Assert.Equal("API client not configured", vm.AiUnavailableReason);

        vm.OpenAiEditorCommand.Execute(null); // forced: still nothing opens
        Assert.Null(vm.AiEditor);
        Assert.True(vm.AddWorkLogCommand.CanExecute(null)); // the manual path is untouched
    }

    [Fact]
    public async Task Dependency_injection_hands_the_registered_ai_services_to_the_workspace_and_defaults_to_unavailable()
    {
        var withAi = new ServiceCollection()
            .AddSingleton(_session)
            .AddSingleton<ITicketApi>(_recording)
            .AddSingleton(AiDraftServices.Create(demo: true, http: null))
            .AddSingleton<TicketDetailViewModel>()
            .BuildServiceProvider();
        var withoutAi = new ServiceCollection()
            .AddSingleton(_session)
            .AddSingleton<ITicketApi>(_recording)
            .AddSingleton<TicketDetailViewModel>()
            .BuildServiceProvider();

        var ready = withAi.GetRequiredService<TicketDetailViewModel>();
        var bare = withoutAi.GetRequiredService<TicketDetailViewModel>();
        await ready.LoadCommand.ExecuteAsync(InProgress);
        ready.NewWorkLog = Note;

        Assert.True(ready.IsAiUsable);
        Assert.True(ready.OpenAiEditorCommand.CanExecute(null));
        Assert.False(bare.IsAiUsable);
        Assert.Equal(AiDraftServices.NotConfiguredReason, bare.AiUnavailableReason);
    }

    [Fact]
    public async Task Opening_the_editor_sends_nothing_locks_other_writes_and_discard_restores_them_without_saving()
    {
        var vm = await OpenAsync();
        vm.NewWorkLog = Note;

        vm.OpenAiEditorCommand.Execute(null);

        Assert.True(vm.IsAiEditorOpen);
        Assert.Empty(_draft.Requests);
        Assert.Equal(Note, vm.AiEditor!.OriginalText);
        Assert.Equal(Note, vm.NewWorkLog);
        Assert.False(vm.CanDocument);
        Assert.False(vm.AddWorkLogCommand.CanExecute(null));
        Assert.False(vm.OpenAiEditorCommand.CanExecute(null));

        vm.AiEditor.DiscardCommand.Execute(null);

        Assert.Null(vm.AiEditor);
        Assert.True(vm.CanDocument);
        Assert.Equal(Note, vm.NewWorkLog); // the note is still there for a manual save
        Assert.Equal(0, _tickets.WriteCount);
        Assert.Empty(_tickets.Origins);
    }

    [Fact]
    public async Task Accepting_a_suggestion_is_one_ordinary_work_log_write_that_carries_the_server_echoed_origin()
    {
        var vm = await OpenAsync();
        var version = vm.Current!.Version;
        var editor = await SuggestAsync(vm, "Replaced toner. Printer still offline; not yet tested with print job 2.", echo: Note);

        var request = Assert.Single(_draft.Requests);
        Assert.Equal((AiDraftTask.RefineWorklog, InProgress, Note, version), (request.Task, request.RecordId, request.SourceText, request.SourceVersion));
        Assert.Equal(0, _tickets.WriteCount); // generation writes nothing
        editor.FactsConfirmed = true;

        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.Equal(1, _tickets.WriteCount);
        Assert.Equal([new DraftOrigin(Note, true)], _recording.Origins);
        var kept = Assert.Single(_tickets.Origins);
        Assert.Equal((InProgress, Note, "Replaced toner. Printer still offline; not yet tested with print job 2.", version + 1),
            (kept.TicketId, kept.SourceText, kept.AcceptedText, kept.AcceptedTicketVersion));
        Assert.Equal("Replaced toner. Printer still offline; not yet tested with print job 2.", Assert.Single(vm.WorkLogs).Text);
        Assert.Null(vm.AiEditor);
        Assert.Equal(string.Empty, vm.NewWorkLog);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal(version + 1, vm.Current!.Version);
    }

    [Fact]
    public async Task A_manual_work_log_sends_no_origin()
    {
        var vm = await OpenAsync();
        vm.NewWorkLog = Note;

        await vm.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Equal([null], _recording.Origins);
        Assert.Empty(_tickets.Origins);
        Assert.Equal(Note, Assert.Single(vm.WorkLogs).Text);
    }

    [Fact]
    public async Task A_manual_save_from_the_open_editor_after_an_ai_failure_also_carries_no_origin()
    {
        var vm = await OpenAsync();
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        var run = vm.AiEditor!.RequestSuggestionCommand.ExecuteAsync(null);
        _draft.Pending[0].SetResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Server, Code: "ai_unavailable")));
        await run;
        vm.AiEditor.WorkingText = "Replaced toner; printer still offline.";
        vm.AiEditor.FactsConfirmed = true;

        await vm.AiEditor.AcceptCommand.ExecuteAsync(null);

        Assert.Equal([null], _recording.Origins);
        Assert.Equal("Replaced toner; printer still offline.", Assert.Single(vm.WorkLogs).Text);
        Assert.Null(vm.AiEditor);
    }

    [Fact]
    public async Task The_same_text_with_a_different_origin_is_a_different_submission_and_an_identical_retry_reuses_the_key()
    {
        const string text = "Reseated the cable; not yet tested.";
        var vm = await OpenAsync();
        vm.NewWorkLog = text;
        _tickets.NextError = new ApiError(ApiErrorKind.Network);
        await vm.AddWorkLogCommand.ExecuteAsync(null); // manual attempt fails; the note stays

        var editor = await SuggestAsync(vm, text, echo: text, note: text); // the model returned the note unchanged
        editor.FactsConfirmed = true;
        _tickets.NextError = new ApiError(ApiErrorKind.Network);
        await editor.AcceptCommand.ExecuteAsync(null);
        Assert.NotNull(editor.SaveErrorMessage);
        Assert.NotNull(vm.AiEditor); // failed save keeps the editor and the text
        Assert.Equal(text, editor.WorkingText);

        await editor.AcceptCommand.ExecuteAsync(null); // identical retry

        Assert.Equal(3, _recording.Keys.Count);
        Assert.NotEqual(_recording.Keys[0], _recording.Keys[1]); // manual vs draft origin
        Assert.Equal(_recording.Keys[1], _recording.Keys[2]);    // same draft, same key: the server replays instead of duplicating
        Assert.Equal([null, new DraftOrigin(text, true), new DraftOrigin(text, true)], _recording.Origins);
        Assert.Equal(1, _tickets.WriteCount);
        Assert.Null(vm.AiEditor);
    }

    [Fact]
    public async Task A_double_accept_writes_once()
    {
        var vm = await OpenAsync();
        var editor = await SuggestAsync(vm, "Replaced toner.");
        editor.FactsConfirmed = true;
        var gate = new TaskCompletionSource();
        _tickets.Gate = gate.Task;

        var first = editor.AcceptCommand.ExecuteAsync(null);
        var second = editor.AcceptCommand.ExecuteAsync(null);
        gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, _tickets.WriteCount);
        Assert.Single(_recording.Keys);
    }

    [Fact]
    public async Task A_ticket_that_changed_before_accept_is_a_conflict_keeps_the_draft_and_retries_with_a_new_key_after_reload()
    {
        var vm = await OpenAsync();
        var editor = await SuggestAsync(vm, "Replaced toner.");
        editor.FactsConfirmed = true;
        _tickets.BumpVersion(InProgress); // another editor wrote in between

        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.True(vm.HasConflict);
        Assert.Equal(0, _tickets.WriteCount);
        Assert.Contains("changed by someone else", editor.SaveErrorMessage);
        Assert.Same(editor, vm.AiEditor);
        Assert.Equal("Replaced toner.", editor.WorkingText);

        await vm.ReloadLatestCommand.ExecuteAsync(null);
        Assert.False(vm.HasConflict);
        Assert.Equal(vm.Current!.Version, editor.SourceVersion);
        Assert.Equal(Note, vm.NewWorkLog);
        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.Equal(1, _tickets.WriteCount);
        Assert.NotEqual(_recording.Keys[0], _recording.Keys[1]);
        Assert.Equal("Replaced toner.", Assert.Single(vm.WorkLogs).Text);
        Assert.Equal(Note, Assert.Single(_tickets.Origins).SourceText);
    }

    [Fact]
    public async Task A_stale_source_version_on_generation_shows_the_reload_button_and_waits_for_the_user()
    {
        var vm = await OpenAsync();
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        var editor = vm.AiEditor!;
        _tickets.BumpVersion(InProgress);
        var run = editor.RequestSuggestionCommand.ExecuteAsync(null);
        _draft.Pending[0].SetResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.StaleVersion, "corr-4", "stale_source_version")));
        await run;

        Assert.True(vm.HasConflict);
        Assert.Equal(AiDraftMessages.TicketChanged, vm.ErrorMessage);
        Assert.Equal(AiDraftEditorState.Failed, editor.State);
        Assert.Single(_draft.Requests); // never retried silently
        Assert.Equal(0, _tickets.WriteCount);

        await vm.ReloadLatestCommand.ExecuteAsync(null);
        Assert.False(vm.HasConflict);
        Assert.False(editor.NeedsRecordReload);
        Assert.Equal(AiDraftMessages.TicketReloaded, editor.AiMessage);

        var again = editor.RequestSuggestionCommand.ExecuteAsync(null);
        _draft.Pending[1].SetResult(ScriptedAiDraftApi.SuggestFrom(Note, "Replaced toner."));
        await again;
        Assert.Equal(vm.Current!.Version, _draft.Requests[1].SourceVersion);
        Assert.NotEqual(_draft.Requests[0].SourceVersion, _draft.Requests[1].SourceVersion);
        Assert.Equal(AiDraftEditorState.Suggested, editor.State);
    }

    [Fact]
    public async Task Forbidden_and_expired_sessions_on_accept_use_the_workspace_rules_and_keep_the_text()
    {
        var vm = await OpenAsync();
        var editor = await SuggestAsync(vm, "Replaced toner.");
        editor.FactsConfirmed = true;
        _tickets.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.Equal("Replaced toner.", editor.WorkingText);
        Assert.Same(editor, vm.AiEditor);

        _session.SignIn(new Models.LoginResult("again", DateTimeOffset.UtcNow.AddHours(1)), _session.User!);
        _tickets.NextError = new ApiError(ApiErrorKind.Forbidden);
        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.NotNull(editor.SaveErrorMessage);
        Assert.Equal(0, _tickets.WriteCount);
    }

    [Fact]
    public async Task Opening_another_ticket_closes_the_editor_and_drops_a_late_suggestion()
    {
        var vm = await OpenAsync();
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        var editor = vm.AiEditor!;
        var run = editor.RequestSuggestionCommand.ExecuteAsync(null);

        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.AssignedTicketId);
        _draft.Pending[0].SetResult(ScriptedAiDraftApi.SuggestFrom(Note, "Late suggestion."));
        await run;

        Assert.Null(vm.AiEditor);
        Assert.Null(editor.ProposalText);
        Assert.Equal(0, _tickets.WriteCount);
        Assert.Equal(string.Empty, vm.NewWorkLog);
    }

    [Fact]
    public async Task Signing_out_clears_the_editor()
    {
        var vm = await OpenAsync();
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);

        vm.Clear();

        Assert.Null(vm.AiEditor);
        Assert.False(vm.IsAiEditorOpen);
    }

    [Fact]
    public async Task Demo_composition_works_end_to_end_and_is_labelled()
    {
        var vm = await OpenAsync(ai: AiDraftServices.Create(demo: true, http: null));
        vm.NewWorkLog = Note;
        vm.OpenAiEditorCommand.Execute(null);
        var editor = vm.AiEditor!;
        Assert.True(editor.IsDemo);

        await editor.RequestSuggestionCommand.ExecuteAsync(null);
        editor.FactsConfirmed = true;
        await editor.AcceptCommand.ExecuteAsync(null);

        var kept = Assert.Single(_tickets.Origins);
        Assert.Equal(Note, kept.SourceText);
        Assert.Equal(DemoAiDraftApi.Tidy(Note), kept.AcceptedText);
    }
}
