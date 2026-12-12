using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// A ticket write that got no answer is repeated as the same request until the record shows it, and never after. Demo adapter.
[Trait("Kind", "Mock")]
public class TicketUnansweredWriteTests
{
    private const string Note = "replaced psu fan";

    private readonly DemoTicketApi _demo = new();
    private readonly GatedTicketApi _api;
    private readonly TicketDetailViewModel _detail;

    public TicketUnansweredWriteTests()
    {
        _api = new GatedTicketApi(_demo);
        _detail = new TicketDetailViewModel(_api, TestSupport.SignedInTechnician(), AiDraftServices.Create(true, null));
    }

    /// <summary>Fills the input of one write and returns how to send it.</summary>
    private async Task<Func<Task>> PrepareAsync(string write)
    {
        await _detail.LoadCommand.ExecuteAsync(write == "start" ? DemoTicketApi.AssignedTicketId : DemoTicketApi.InProgressTicketId);
        switch (write)
        {
            case "start":
                return () => _detail.StartCommand.ExecuteAsync(null);
            case "findings":
                _detail.Findings = "Dust in the heatsink";
                return () => _detail.SaveFindingsCommand.ExecuteAsync(null);
            case "worklog":
                _detail.NewWorkLog = Note;
                return () => _detail.AddWorkLogCommand.ExecuteAsync(null);
            case "diagnosis":
                TypeDiagnosis();
                return () => _detail.SaveDiagnosisCommand.ExecuteAsync(null);
            case "resolve":
                TypeDiagnosis();
                await _detail.SaveDiagnosisCommand.ExecuteAsync(null);
                _detail.ResolutionText = "Replaced the fan";
                return () => _detail.ResolveCommand.ExecuteAsync(null);
            default:
                _detail.NewWorkLog = "replaced psu fan, not tested after boot";
                _detail.OpenAiEditorCommand.Execute(null);
                var editor = _detail.AiEditor!;
                await editor.RequestSuggestionCommand.ExecuteAsync(null);
                editor.FactsConfirmed = true;
                return () => editor.AcceptCommand.ExecuteAsync(null);
        }
    }

    private void TypeDiagnosis()
    {
        _detail.CauseStatus = TicketPresentation.ConfirmedCause;
        _detail.OutcomeStatus = TicketPresentation.VerifiedResolved;
        _detail.DiagnosisText = "Failed fan";
        _detail.EvidenceText = "No rotation under load";
    }

    [Theory]
    [InlineData("start")]
    [InlineData("findings")]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("resolve")]
    [InlineData("ai-draft")]
    public async Task A_reload_that_shows_the_write_landed_clears_its_input_and_says_so(string write)
    {
        var send = await PrepareAsync(write);
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        var written = _demo.WriteCount;

        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Contains("Recorded", _detail.StatusMessage);
        Assert.False(_detail.HasUnsavedInput);
        Assert.Null(_detail.AiEditor);
        Assert.Null(_detail.ErrorMessage);
        Assert.Equal(written, _demo.WriteCount);
    }

    [Fact]
    public async Task Findings_replaced_by_someone_else_after_ours_landed_are_not_offered_for_overwriting()
    {
        var send = await PrepareAsync("findings");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        var ct = TestContext.Current.CancellationToken;
        var current = (await _demo.GetDetailAsync(DemoTicketApi.InProgressTicketId, ct)).Value!.Ticket;
        Assert.True((await _demo.SaveFindingsAsync(current.Id, "their findings", current.ETag, "other", ct)).IsSuccess);

        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal("their findings", _detail.Findings);
        Assert.Contains("Recorded", _detail.StatusMessage);
    }

    [Fact]
    public async Task The_same_work_done_again_after_seeing_it_recorded_is_recorded_again()
    {
        var send = await PrepareAsync("worklog");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        _detail.NewWorkLog = Note;
        await send();

        Assert.Equal(2, _detail.WorkLogs.Count(w => w.Text == Note));
        Assert.NotEqual(_api.Keys[0], _api.Keys[^1]);
    }

    [Fact]
    public async Task A_diagnosis_verified_again_after_new_findings_is_really_sent()
    {
        var send = await PrepareAsync("diagnosis");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        _detail.Findings = "Also dust in the heatsink";
        await _detail.SaveFindingsCommand.ExecuteAsync(null); // clears the verification

        TypeDiagnosis();
        await send();

        Assert.NotNull(_detail.VerifiedDiagnosis);
    }

    [Fact]
    public async Task Start_and_resolve_after_a_reopen_are_new_requests()
    {
        var start = await PrepareAsync("start");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await start();
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        TypeDiagnosis();
        await _detail.SaveDiagnosisCommand.ExecuteAsync(null);
        _detail.ResolutionText = "Replaced the fan";
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await _detail.ResolveCommand.ExecuteAsync(null);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        _demo.Reopen(DemoTicketApi.AssignedTicketId);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        await start();
        Assert.True(_detail.CanDocument);
        TypeDiagnosis();
        await _detail.SaveDiagnosisCommand.ExecuteAsync(null);
        _detail.ResolutionText = "Replaced the fan";
        await _detail.ResolveCommand.ExecuteAsync(null);

        Assert.Equal("Resolved", _detail.StatusText);
        Assert.Null(_detail.ErrorMessage);
    }

    [Theory]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("resolve")]
    [InlineData("ai-draft")]
    public async Task A_write_that_never_landed_is_refused_as_stale_and_then_sent_afresh(string write)
    {
        var send = await PrepareAsync(write);
        var written = _demo.WriteCount;
        _demo.NextError = new ApiError(ApiErrorKind.Timeout);
        await send();
        _demo.BumpVersion(DemoTicketApi.InProgressTicketId);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        Assert.Null(_detail.StatusMessage);
        Assert.True(_detail.HasUnsavedInput);

        await send(); // the first request again: the server knows nothing of it and its version is old
        Assert.Equal(_api.Keys[^2], _api.Keys[^1]);
        Assert.Equal(written, _demo.WriteCount);
        Assert.True(_detail.HasConflict);

        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        await send();

        Assert.NotEqual(_api.Keys[^2], _api.Keys[^1]);
        Assert.Equal(written + 1, _demo.WriteCount);
    }

    [Fact]
    public async Task An_older_identical_note_is_never_taken_for_one_sent_while_the_history_was_out_of_date()
    {
        var send = await PrepareAsync("worklog");
        var refresh = new TaskCompletionSource<ApiResult<TicketDetail>>();
        refresh.SetResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Network)));
        _api.HeldDetail = refresh;
        await send(); // recorded, but the read that would show it failed
        _detail.NewWorkLog = Note; // the same work done again
        _demo.NextError = new ApiError(ApiErrorKind.Network); // and this one never reaches the server
        await send();

        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal(Note, _detail.NewWorkLog);
        Assert.DoesNotContain("Recorded", _detail.StatusMessage ?? string.Empty);
    }

    [Fact]
    public async Task Another_save_in_between_does_not_forget_a_write_the_record_does_not_show()
    {
        var send = await PrepareAsync("worklog");
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await send();
        TypeDiagnosis();
        await _detail.SaveDiagnosisCommand.ExecuteAsync(null);

        await send();

        Assert.Equal(_api.Keys[0], _api.Keys[^1]);
        Assert.True(_detail.HasConflict);
    }

    [Fact]
    public async Task A_refusal_of_changed_text_does_not_forget_the_unanswered_one()
    {
        var send = await PrepareAsync("worklog");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        _detail.NewWorkLog = "a different note";
        await send(); // 412: the first one moved the version
        _detail.NewWorkLog = Note;
        var written = _demo.WriteCount;

        await send();

        Assert.Equal(_api.Keys[0], _api.Keys[^1]);
        Assert.Equal(written, _demo.WriteCount);
        Assert.Contains("only once", _detail.StatusMessage); // a replayed answer is never presented as a second record
    }

    [Fact]
    public async Task Discarding_typed_input_forgets_the_unanswered_requests()
    {
        var send = await PrepareAsync("worklog");
        _demo.NextError = new ApiError(ApiErrorKind.Timeout);
        await send();
        var ct = TestContext.Current.CancellationToken;
        var current = (await _demo.GetDetailAsync(DemoTicketApi.InProgressTicketId, ct)).Value!.Ticket;
        Assert.True((await _demo.SaveDiagnosisAsync(current.Id, "fan seized", "does not spin", current.ETag, "d", ct)).IsSuccess);
        current = (await _demo.GetDetailAsync(current.Id, ct)).Value!.Ticket;
        Assert.True((await _demo.ResolveAsync(current.Id, "done by someone else", current.ETag, "r", ct)).IsSuccess);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        _detail.DiscardInputCommand.Execute(null);
        _demo.Reopen(current.Id);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        await _detail.StartCommand.ExecuteAsync(null);

        _detail.NewWorkLog = Note;
        await send();

        Assert.NotEqual(_api.Keys[0], _api.Keys[^1]);
        Assert.Contains(_detail.WorkLogs, w => w.Text == Note);
    }

    [Fact]
    public async Task Changed_text_is_a_new_request_against_the_latest_version()
    {
        var send = await PrepareAsync("worklog");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        var written = _demo.WriteCount;
        _detail.NewWorkLog = "a different note";

        await send();

        Assert.Equal(written + 1, _demo.WriteCount);
        Assert.NotEqual(_api.Keys[^2], _api.Keys[^1]);
    }

    /// <summary>The box holding a write's text, so a test can empty it and type the same thing again.</summary>
    private (Func<string> Read, Action<string> Type) Box(string write) => write switch
    {
        "findings" => (() => _detail.Findings, v => _detail.Findings = v),
        "diagnosis" => (() => _detail.EvidenceText, v => _detail.EvidenceText = v),
        "resolve" => (() => _detail.ResolutionText, v => _detail.ResolutionText = v),
        _ => (() => _detail.NewWorkLog, v => _detail.NewWorkLog = v),
    };

    [Theory]
    [InlineData("findings")]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("resolve")]
    public async Task A_retry_with_the_box_untouched_or_edited_without_emptying_is_the_same_request(string write)
    {
        var send = await PrepareAsync(write);
        var (read, type) = Box(write);
        var text = read();
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        var written = _demo.WriteCount;
        var (key, etag) = (_api.Keys[^1], _api.ETags[^1]);

        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        Assert.Equal((key, etag), (_api.Keys[^1], _api.ETags[^1]));
        type(text + " more");
        type(text);
        await send();

        Assert.Equal((key, etag), (_api.Keys[^1], _api.ETags[^1]));
        Assert.Equal(written, _demo.WriteCount);
    }

    [Theory]
    [InlineData("findings")]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("resolve")]
    public async Task Text_typed_again_into_an_emptied_box_is_new_work_and_the_first_attempt_is_still_reported(string write)
    {
        var send = await PrepareAsync(write);
        var (read, type) = Box(write);
        var text = read();
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        var written = _demo.WriteCount;

        type(string.Empty);
        type(text);
        await send();

        Assert.NotEqual(_api.Keys[^2], _api.Keys[^1]);
        Assert.Equal(_api.ETags[^2], _api.ETags[^1]); // so the server refuses it as stale instead of recording it twice
        Assert.Equal(written, _demo.WriteCount);
        Assert.True(_detail.HasConflict);

        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Contains("Recorded", _detail.StatusMessage);
        Assert.Equal(text, read());
    }

    [Theory]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("resolve")]
    public async Task An_attempt_that_never_arrived_is_not_mistaken_for_the_same_text_typed_again(string write)
    {
        var send = await PrepareAsync(write);
        var (read, type) = Box(write);
        var text = read();
        var written = _demo.WriteCount;
        _demo.NextError = new ApiError(ApiErrorKind.Timeout);
        await send();

        type(string.Empty);
        type(text);
        await send();

        Assert.Equal(written + 1, _demo.WriteCount);
        Assert.Null(_detail.StatusMessage);
        Assert.Null(_detail.ErrorMessage);
    }

    [Fact]
    public async Task An_attempt_the_version_has_moved_past_is_dropped_so_a_later_identical_note_is_not_reported_as_it()
    {
        var send = await PrepareAsync("worklog");
        _demo.NextError = new ApiError(ApiErrorKind.Timeout);
        await send();
        _detail.NewWorkLog = string.Empty;
        _demo.BumpVersion(DemoTicketApi.InProgressTicketId);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        _detail.NewWorkLog = Note;
        await send();

        Assert.Single(_detail.WorkLogs, w => w.Text == Note);
        Assert.Null(_detail.StatusMessage);
    }

    [Fact]
    public async Task An_attempt_already_behind_the_version_when_its_box_is_emptied_is_not_looked_for()
    {
        var send = await PrepareAsync("worklog");
        _demo.NextError = new ApiError(ApiErrorKind.Timeout);
        await send();
        TypeDiagnosis();
        await _detail.SaveDiagnosisCommand.ExecuteAsync(null); // uses up the version the lost note was sent on

        _detail.NewWorkLog = string.Empty;
        _detail.NewWorkLog = Note;
        await send();

        Assert.Single(_detail.WorkLogs, w => w.Text == Note);
        Assert.Null(_detail.StatusMessage);
    }

    [Fact]
    public async Task An_accepted_draft_after_the_note_was_emptied_is_a_new_request()
    {
        var accept = await PrepareAsync("ai-draft");
        var note = _detail.NewWorkLog;
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await accept();
        _detail.AiEditor!.DiscardCommand.Execute(null);

        _detail.NewWorkLog = string.Empty;
        _detail.NewWorkLog = note;
        _detail.OpenAiEditorCommand.Execute(null);
        var editor = _detail.AiEditor!;
        await editor.RequestSuggestionCommand.ExecuteAsync(null);
        editor.FactsConfirmed = true;
        await editor.AcceptCommand.ExecuteAsync(null);

        Assert.NotEqual(_api.Keys[0], _api.Keys[^1]);
    }

    [Fact]
    public async Task A_stale_version_refusal_repeats_until_the_reload_and_then_goes_through()
    {
        var send = await PrepareAsync("worklog");
        var written = _demo.WriteCount;
        _demo.BumpVersion(DemoTicketApi.InProgressTicketId);
        await send();
        await send();
        Assert.Equal((_api.Keys[0], _api.ETags[0]), (_api.Keys[1], _api.ETags[1]));
        Assert.Equal(written, _demo.WriteCount);

        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        await send();

        Assert.NotEqual(_api.Keys[0], _api.Keys[^1]);
        Assert.NotEqual(_api.ETags[0], _api.ETags[^1]);
        Assert.Equal(written + 1, _demo.WriteCount);
    }

    [Fact]
    public async Task Two_identical_work_logs_saved_one_after_the_other_are_both_recorded()
    {
        var send = await PrepareAsync("worklog");
        await send();
        _detail.NewWorkLog = Note;
        await send();

        Assert.NotEqual(_api.Keys[0], _api.Keys[1]);
        Assert.Equal(2, _detail.WorkLogs.Count(w => w.Text == Note));
    }
}
