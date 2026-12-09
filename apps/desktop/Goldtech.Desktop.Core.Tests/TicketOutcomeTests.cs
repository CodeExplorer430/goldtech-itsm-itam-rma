using System.Net;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// What the technician is told when a save's outcome is unknown, or the server's ticket moved on. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class TicketOutcomeTests
{
    private const string Note = "replaced psu fan, not tested after boot";

    private readonly DemoTicketApi _demo = new();
    private readonly GatedTicketApi _api;
    private readonly TicketDetailViewModel _detail;

    public TicketOutcomeTests()
    {
        _api = new GatedTicketApi(_demo);
        _detail = new TicketDetailViewModel(_api, TestSupport.SignedInTechnician(), AiDraftServices.Create(true, null));
    }

    private async Task<TicketDetailViewModel> OpenAsync()
    {
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        return _detail;
    }

    /// <summary>Another editor saves findings, so the workspace's version is stale.</summary>
    private async Task OtherEditorSavesFindingsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var current = (await _demo.GetDetailAsync(DemoTicketApi.InProgressTicketId, ct)).Value!.Ticket;
        Assert.True((await _demo.SaveFindingsAsync(current.Id, "their findings", current.ETag, "other", ct)).IsSuccess);
    }

    [Theory]
    [InlineData(ApiErrorKind.Timeout, null)]
    [InlineData(ApiErrorKind.Network, null)]
    [InlineData(ApiErrorKind.Server, "invalid_response")] // a 2xx the client could not read
    public async Task An_unanswered_save_says_it_may_be_saved_and_an_immediate_retry_reuses_the_key(ApiErrorKind kind, string? code)
    {
        var detail = await OpenAsync();
        detail.NewWorkLog = Note;
        _api.LoseNextAnswer = new ApiError(kind, "ref-1", code);

        await detail.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Contains("may already have been saved", detail.ErrorMessage);
        Assert.Contains("check the history", detail.ErrorMessage);
        Assert.Contains("not recorded twice, even after a reload", detail.ErrorMessage);
        Assert.Contains("ref-1", detail.ErrorMessage);
        Assert.True(detail.HasConflict); // offers Reload
        Assert.Equal(Note, detail.NewWorkLog);

        await detail.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Equal(_api.Keys[0], _api.Keys[1]);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Null(detail.ErrorMessage);
        Assert.Contains("only once", detail.StatusMessage);
    }

    [Fact]
    public async Task Reloading_after_an_unanswered_save_that_landed_says_so_and_clears_it()
    {
        var detail = await OpenAsync();
        detail.NewWorkLog = Note;
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await detail.AddWorkLogCommand.ExecuteAsync(null);

        await detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Contains(detail.WorkLogs, w => w.Text == Note);
        Assert.Contains("in the history", detail.StatusMessage);
        Assert.Empty(detail.NewWorkLog);
    }

    [Fact]
    public async Task An_accepted_ai_draft_with_no_answer_gets_the_same_warning()
    {
        var detail = await OpenAsync();
        detail.NewWorkLog = Note;
        detail.OpenAiEditorCommand.Execute(null);
        var editor = detail.AiEditor!;
        editor.FactsConfirmed = true;
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Network);

        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.Contains("may already have been saved", editor.SaveErrorMessage);
    }

    [Fact]
    public async Task Reload_after_a_conflict_warns_that_saving_replaces_newer_findings()
    {
        var detail = await OpenAsync();
        detail.Findings = "my findings";
        await OtherEditorSavesFindingsAsync();
        await detail.SaveFindingsCommand.ExecuteAsync(null);
        Assert.True(detail.HasConflict);

        await detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal("my findings", detail.Findings);
        Assert.Contains("findings were changed", detail.ErrorMessage);
        Assert.Contains("replace", detail.ErrorMessage);
        Assert.DoesNotContain("their findings", detail.ErrorMessage); // fixed text, never server content
        Assert.False(detail.HasConflict);
    }

    [Fact]
    public async Task Reload_with_nothing_typed_stays_quiet()
    {
        var detail = await OpenAsync();
        await OtherEditorSavesFindingsAsync();

        await detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal("their findings", detail.Findings);
        Assert.Null(detail.ErrorMessage);
    }

    [Fact]
    public async Task Saving_something_else_keeps_unsaved_findings()
    {
        var detail = await OpenAsync();
        detail.Findings = "typed but not saved";
        detail.NewWorkLog = Note;

        await detail.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Equal("typed but not saved", detail.Findings);
        Assert.True(detail.IsFindingsDirty);
    }

    [Theory]
    [InlineData("""{"code":"precondition_required"}""")]
    [InlineData("")]
    public async Task A_missing_precondition_says_nothing_was_saved_and_offers_reload(string body)
    {
        var client = StubHandler.Client(new StubHandler(_ => StubHandler.Json(body, (HttpStatusCode)428)));
        var error = (await new HttpTicketApi(client).AddWorkLogAsync(DemoTicketApi.InProgressTicketId, Note, "\"1\"", "k", TestContext.Current.CancellationToken)).Error!;
        var detail = await OpenAsync();
        detail.NewWorkLog = Note;
        _demo.NextError = error;

        await detail.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Contains("Nothing was saved", detail.ErrorMessage);
        Assert.Contains("Reload", detail.ErrorMessage);
        Assert.DoesNotContain("Retry later", detail.ErrorMessage);
        Assert.True(detail.HasConflict);
        Assert.Equal(Note, detail.NewWorkLog);
    }

    [Theory]
    [InlineData(ApiErrorKind.Timeout, null)]
    [InlineData(ApiErrorKind.Network, null)]
    [InlineData(ApiErrorKind.Server, "invalid_response")]
    public void An_unanswered_component_change_says_the_same_content_stays_safe_to_resubmit(ApiErrorKind kind, string? code)
    {
        var message = Assets.AssetRepairMessages.For(new ApiError(kind, Code: code), write: true);

        Assert.Contains("may or may not be recorded", message);
        Assert.Contains("not recorded twice, even after a reload", message);
        Assert.Contains("Check the change history", message);
    }

    [Fact]
    public async Task Input_left_over_on_a_ticket_resolved_meanwhile_can_still_be_read_and_discarded()
    {
        var detail = await OpenAsync();
        detail.ResolutionText = "Replaced the fan";
        var ct = TestContext.Current.CancellationToken;
        var current = (await _demo.GetDetailAsync(DemoTicketApi.InProgressTicketId, ct)).Value!.Ticket;
        Assert.True((await _demo.SaveDiagnosisAsync(current.Id, "fan seized", "does not spin", current.ETag, "d", ct)).IsSuccess);
        current = (await _demo.GetDetailAsync(current.Id, ct)).Value!.Ticket;
        Assert.True((await _demo.ResolveAsync(current.Id, "done by someone else", current.ETag, "r", ct)).IsSuccess);

        await detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.False(detail.CanDocument);
        Assert.True(detail.CanEditInput);
        Assert.True(detail.DiscardInputCommand.CanExecute(null));

        detail.DiscardInputCommand.Execute(null);

        Assert.False(detail.HasUnsavedInput);
        Assert.False(detail.CanEditInput);
        Assert.False(detail.DiscardInputCommand.CanExecute(null));
    }

    [Fact]
    public async Task Input_on_a_ticket_that_turned_read_only_can_still_be_discarded()
    {
        var detail = await OpenAsync();
        detail.NewWorkLog = Note;
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Forbidden);

        await detail.AddWorkLogCommand.ExecuteAsync(null);

        Assert.False(detail.CanDocument);
        Assert.True(detail.CanEditInput);
        detail.DiscardInputCommand.Execute(null);
        Assert.False(detail.HasUnsavedInput);
    }
}
