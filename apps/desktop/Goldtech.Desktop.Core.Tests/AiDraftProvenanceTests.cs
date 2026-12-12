using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using static Goldtech.Desktop.Core.Tests.AiDraftTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Editor behaviour added with the published contract: request parameters, the server-echoed draft origin, record-version
// handling and AI-specific messages. Scripted draft port and recorded save delegate; synthetic text; no backend evidence.
[Trait("Kind", "Mock")]
public class AiDraftProvenanceTests
{
    private const string Note = "Hindi pa tested ang PC-004. Possible cable fault; 2 cables observed";
    private const string Echo = "Hindi pa tested ang PC-004. Possible cable fault; 2 cables observed";

    private readonly ScriptedAiDraftApi _api = new();
    private readonly SaveRecorder _save = new();

    private AiDraftEditorViewModel NewEditor(long? version = 7) =>
        new(_api, DemoCapability, AiDraftContext.Worklog(RecordId, Note, version), _save.SaveAsync);

    private async Task Request(AiDraftEditorViewModel vm, ApiResult<AiDraftResult> answer)
    {
        var run = vm.RequestSuggestionCommand.ExecuteAsync(null);
        _api.Pending[^1].SetResult(answer);
        await run;
    }

    private async Task AcceptAsync(AiDraftEditorViewModel vm)
    {
        vm.FactsConfirmed = true;
        await vm.AcceptCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task A_request_carries_the_chosen_language_and_the_record_version_current_at_that_moment()
    {
        var vm = NewEditor(version: 7);
        vm.Language = "taglish";
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion one."));

        vm.UpdateSourceVersion(9); // the host reloaded the ticket in between
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion two."));

        Assert.Equal(2, _api.Requests.Count);
        Assert.Equal((7L, "taglish"), (_api.Requests[0].SourceVersion, _api.Requests[0].Language));
        Assert.Equal((9L, "taglish"), (_api.Requests[1].SourceVersion, _api.Requests[1].Language));
        Assert.Equal(Note, _api.Requests[1].SourceText); // always the unchanged original
    }

    [Fact]
    public void English_is_the_default_language_and_an_unknown_one_falls_back()
    {
        var vm = NewEditor();
        Assert.Equal("en", vm.Language);
        Assert.Equal(["en", "fil", "taglish"], vm.Languages.Select(l => l.Code));

        vm.Language = "fil";
        vm.Language = "klingon";

        Assert.Equal("en", vm.Language);
    }

    [Fact]
    public async Task Accepting_a_suggestion_saves_the_edited_text_with_the_server_echoed_original_as_origin()
    {
        var vm = NewEditor();
        await Request(vm, ScriptedAiDraftApi.SuggestFrom("Echoed original from the server", "Hindi pa tested ang PC-004."));
        vm.WorkingText = "Hindi pa tested ang PC-004. Possible cable fault.";

        await AcceptAsync(vm);

        Assert.Equal(["Hindi pa tested ang PC-004. Possible cable fault."], _save.Saved);
        Assert.Equal([new DraftOrigin("Echoed original from the server", ReviewAccepted: true)], _save.Origins);
        Assert.Equal(Note, vm.OriginalText);
    }

    [Fact]
    public async Task Review_accepted_is_true_only_through_the_facts_confirmed_box()
    {
        var vm = NewEditor();
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion."));

        await vm.AcceptCommand.ExecuteAsync(null); // not confirmed: nothing is sent at all
        Assert.Empty(_save.Saved);

        vm.FactsConfirmed = true;
        await vm.AcceptCommand.ExecuteAsync(null);

        Assert.True(Assert.Single(_save.Origins)!.ReviewAccepted);
    }

    [Fact]
    public async Task A_manual_save_after_an_ai_failure_carries_no_origin()
    {
        var vm = NewEditor();
        await Request(vm, ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Server, Code: "ai_unavailable")));
        Assert.Equal(AiDraftEditorState.Failed, vm.State);
        vm.WorkingText = "Reseated the cable; not yet tested.";

        await AcceptAsync(vm);

        Assert.Equal(["Reseated the cable; not yet tested."], _save.Saved);
        Assert.Equal([null], _save.Origins);
    }

    [Fact]
    public async Task A_save_after_needs_clarification_carries_no_origin()
    {
        var vm = NewEditor();
        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.NeedsClarification, null, ["fidelity_review_required"], true, Echo, 7)));
        Assert.Equal(AiDraftEditorState.NeedsClarification, vm.State);

        await AcceptAsync(vm);

        Assert.Equal([Note], _save.Saved);
        Assert.Equal([null], _save.Origins);
    }

    [Fact]
    public async Task Restoring_the_users_own_wording_drops_the_origin_and_reverting_to_the_proposal_brings_it_back()
    {
        var vm = NewEditor();
        vm.WorkingText = "my own wording before asking";
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion."));

        vm.RestoreManualTextCommand.Execute(null);
        await AcceptAsync(vm);
        Assert.Equal([null], _save.Origins);
    }

    [Fact]
    public async Task Reverting_to_the_proposal_after_restoring_own_wording_restores_the_origin()
    {
        var vm = NewEditor();
        vm.WorkingText = "my own wording before asking";
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion."));
        vm.RestoreManualTextCommand.Execute(null);

        vm.RevertToProposalCommand.Execute(null);
        await AcceptAsync(vm);

        Assert.Equal([new DraftOrigin(Echo, true)], _save.Origins);
    }

    [Fact]
    public async Task A_response_without_the_server_echo_yields_no_origin()
    {
        var vm = NewEditor();
        await Request(vm, ScriptedAiDraftApi.Suggest("Suggestion."));

        await AcceptAsync(vm);

        Assert.Equal([null], _save.Origins);
    }

    [Fact]
    public async Task A_stale_source_version_asks_for_a_reload_and_never_retries_by_itself()
    {
        var vm = NewEditor(version: 7);
        await Request(vm, ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.StaleVersion, "corr-3", "stale_source_version")));

        Assert.Equal(AiDraftEditorState.Failed, vm.State);
        Assert.True(vm.NeedsRecordReload);
        Assert.Equal(AiDraftMessages.TicketChanged + " (ref corr-3)", vm.AiMessage);
        Assert.Contains("Reload the ticket", vm.AiMessage);
        Assert.Contains("request a suggestion again", vm.AiMessage);
        Assert.Single(_api.Requests);
        Assert.Equal(Note, vm.WorkingText); // the manual text is untouched
        Assert.Empty(_save.Saved);

        // Requesting again without a reload would send the same stale version: only the host's reload moves it.
        vm.UpdateSourceVersion(7);
        Assert.True(vm.NeedsRecordReload);

        vm.UpdateSourceVersion(8);
        Assert.False(vm.NeedsRecordReload);
        Assert.Equal(AiDraftMessages.TicketReloaded, vm.AiMessage);
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion."));
        Assert.Equal(8, _api.Requests[1].SourceVersion);
        Assert.Equal(AiDraftEditorState.Suggested, vm.State);
    }

    [Fact]
    public async Task Manual_saving_still_works_after_a_stale_source_version()
    {
        var vm = NewEditor();
        await Request(vm, ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_source_version")));

        await AcceptAsync(vm);

        Assert.Equal([Note], _save.Saved);
        Assert.Equal([null], _save.Origins);
        Assert.Equal(AiDraftEditorState.Accepted, vm.State);
    }

    [Theory]
    [InlineData("fidelity_review_required", "may have changed facts or wording the checker protects")]
    [InlineData("remove_sensitive_input", "password, key or token")]
    [InlineData("instruction_like_source", "instructions to the assistant")]
    public async Task Documented_warning_codes_are_shown_with_fixed_plain_wording(string code, string expected)
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.NeedsClarification, null, [code], true, Echo, 7)));

        var shown = Assert.Single(vm.Warnings);
        Assert.Contains(expected, shown, StringComparison.Ordinal);
        Assert.DoesNotContain(code, shown, StringComparison.Ordinal);
        Assert.Equal(AiDraftMessages.NeedsClarification, vm.AiMessage);
        Assert.Null(vm.ProposalText);
    }

    [Fact]
    public async Task An_unknown_warning_is_shown_as_the_server_sent_it()
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", ["some_new_server_notice"], true, Echo, 7)));

        Assert.Equal(["some_new_server_notice"], vm.Warnings);
    }

    [Theory]
    [InlineData(true, "external AI service")]
    [InlineData(false, "local AI service")]
    [InlineData(null, null)]
    public async Task The_user_is_told_only_whether_processing_was_local_or_external(bool? external, string? expected)
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, external)));

        if (expected is null)
        {
            Assert.Null(vm.ProcessingNotice);
        }
        else
        {
            Assert.Contains(expected, vm.ProcessingNotice, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true, "unqualified", "external AI service", "experimental and not qualified")]
    [InlineData(null, "unqualified", null, "experimental and not qualified")]
    [InlineData(false, "something-new", "local AI service", "experimental and not qualified")]
    [InlineData(false, "", "local AI service", "experimental and not qualified")]
    [InlineData(false, "Qualified", "local AI service", "experimental and not qualified")]
    [InlineData(true, "qualified", "external AI service", "passed the documented qualification")]
    public async Task Only_the_exact_word_qualified_is_said_to_be_qualified(bool? external, string qualification, string? where, string expected)
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, external, qualification)));

        Assert.Contains(expected, vm.ProcessingNotice, StringComparison.Ordinal);
        Assert.Equal(qualification == "qualified", vm.ProcessingNotice!.Contains("passed the documented", StringComparison.Ordinal));
        Assert.Equal(qualification != "qualified", vm.ProcessingNotice.Contains("experimental and not qualified", StringComparison.Ordinal));
        Assert.Contains("check", vm.ProcessingNotice, StringComparison.OrdinalIgnoreCase);
        if (where is not null)
        {
            Assert.Contains(where, vm.ProcessingNotice, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_qualified_notice_never_calls_the_answer_verified_or_correct()
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, false, "qualified", "bounded-v7")));

        foreach (var claim in new[] { "verified", "correct", "accurate", "safe", "approved", "certified" })
        {
            Assert.DoesNotContain(claim, vm.ProcessingNotice, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task No_qualification_word_means_no_claim_either_way()
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, false)));

        Assert.DoesNotContain("qualif", vm.ProcessingNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("bounded-v7", true)]
    [InlineData("punctuation-v1", false)]
    [InlineData("bounded-v6", false)]
    [InlineData("bounded-v5", false)]
    [InlineData("bounded-v4", false)]
    [InlineData("bounded-v3", false)]
    [InlineData("bounded-v2", false)]
    [InlineData("bounded-v1", false)]
    [InlineData("Bounded-v7", false)]
    [InlineData(null, false)]
    public async Task The_bounded_edit_policy_is_stated_plainly_and_only_when_exactly_bounded(string? policy, bool stated)
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, true, "unqualified", policy)));

        Assert.Equal(stated, vm.ProcessingNotice!.Contains("The AI may reword, shorten or reorder the text. Check every fact.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_edit_policy_alone_never_makes_a_model_qualified()
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, false, "unqualified", "bounded-v7")));

        Assert.DoesNotContain("passed the documented", vm.ProcessingNotice, StringComparison.Ordinal);
        Assert.Contains("experimental and not qualified", vm.ProcessingNotice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"external":true,"qualification":"unqualified","editPolicy":"bounded-v7"}""", "unqualified", "bounded-v7")]
    [InlineData("""{"external":true,"qualification":"qualified","editPolicy":"punctuation-v1"}""", "qualified", "punctuation-v1")]
    [InlineData("""{"external":true,"qualification":"qualified","editPolicy":null}""", "qualified", null)]
    [InlineData("""{"external":true,"qualification":"future-word","editPolicy":"future-v9","extra":1}""", "future-word", "future-v9")]
    [InlineData("""{"external":true}""", null, null)]
    [InlineData("null", null, null)]
    public async Task The_adapter_reads_the_servers_qualification_word_and_edit_policy(string provenance, string? qualification, string? policy)
    {
        var body = $$"""{"status":"suggested","suggestion":"S.","warnings":[],"requiresUserReview":true,"sourceText":"note","sourceVersion":7,"provenance":{{provenance}}}""";
        using var http = new HttpClient(new FixedReply(body)) { BaseAddress = new Uri("https://localhost/") };

        var result = await new HttpAiDraftApi(http).DraftAsync(new AiDraftRequest(AiDraftTask.RefineWorklog, RecordId, "note", "en", 7), TestContext.Current.CancellationToken);

        Assert.Equal(qualification, result.Value!.Qualification);
        Assert.Equal(policy, result.Value.EditPolicy);
    }

    private sealed class FixedReply(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }

    [Fact]
    public async Task The_processing_notice_of_an_earlier_suggestion_is_cleared_by_the_next_request()
    {
        var vm = NewEditor();
        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [], true, Echo, 7, true)));

        await Request(vm, ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Server, Code: "ai_unavailable")));

        Assert.Null(vm.ProcessingNotice);
    }

    [Fact]
    public async Task An_oversized_unknown_warning_is_cut_short()
    {
        var vm = NewEditor();

        await Request(vm, ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, "Suggestion.", [new string('x', 5000)], true, Echo, 7)));

        Assert.Equal(201, Assert.Single(vm.Warnings).Length);
    }

    [Fact]
    public async Task A_busy_host_save_is_reported_without_losing_the_text()
    {
        var vm = NewEditor();
        await Request(vm, ScriptedAiDraftApi.SuggestFrom(Echo, "Suggestion."));
        _save.NextError = new ApiError(ApiErrorKind.Rejected, Code: "busy");

        await AcceptAsync(vm);

        Assert.Equal(AiDraftMessages.SaveBusy, vm.SaveErrorMessage);
        Assert.Equal("Suggestion.", vm.WorkingText);
        Assert.NotEqual(AiDraftEditorState.Accepted, vm.State);
    }

    [Fact]
    public async Task Abandoning_the_editor_drops_a_late_answer()
    {
        var vm = NewEditor();
        var run = vm.RequestSuggestionCommand.ExecuteAsync(null);

        vm.Abandon();
        _api.Pending[0].SetResult(ScriptedAiDraftApi.SuggestFrom(Echo, "Late suggestion."));
        await run;

        Assert.Null(vm.ProposalText);
        Assert.Empty(_save.Saved);
    }

    [Theory]
    [InlineData(ApiErrorKind.Timeout, null, "timed out")]
    [InlineData(ApiErrorKind.Server, "ai_timeout", "timed out")]
    [InlineData(ApiErrorKind.Server, "ai_unavailable", "unavailable")]
    [InlineData(ApiErrorKind.Server, "ai_configuration", "unavailable")]
    [InlineData(ApiErrorKind.Server, "ai_disabled", "turned off")]
    [InlineData(ApiErrorKind.Server, "ai_circuit_open", "paused")]
    [InlineData(ApiErrorKind.Server, "ai_invalid_output", "could not use")]
    [InlineData(ApiErrorKind.Server, "ai_context_too_large", "too long")]
    [InlineData(ApiErrorKind.Server, "source_version_required", "ticket version")]
    [InlineData(ApiErrorKind.Validation, "ai_invalid_input", "must not be blank")]
    [InlineData(ApiErrorKind.Validation, "task_not_supported", "not available")]
    [InlineData(ApiErrorKind.RateLimited, "ai_busy", "busy")]
    [InlineData(ApiErrorKind.NotFound, "not_found", "assigned technician")]
    [InlineData(ApiErrorKind.Forbidden, "ai_context_required", "not permitted")]
    [InlineData(ApiErrorKind.Unauthorized, "http_401", "valid session")]
    [InlineData(ApiErrorKind.StaleVersion, "stale_source_version", "Reload the ticket")]
    public void Every_failure_has_its_own_fixed_wording_that_keeps_the_manual_path_open(ApiErrorKind kind, string? code, string expected)
    {
        var message = AiDraftMessages.For(new ApiError(kind, "corr-5", code));

        Assert.Contains(expected, message, StringComparison.Ordinal);
        Assert.Contains(AiDraftMessages.ManualStillWorks, message, StringComparison.Ordinal);
        Assert.EndsWith("(ref corr-5)", message, StringComparison.Ordinal);
    }
}
