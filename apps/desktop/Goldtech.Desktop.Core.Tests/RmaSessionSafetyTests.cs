using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Typed RMA input is never dropped silently, nothing is written behind the sign-in screen, and a late answer for one case
// never marks another.
[Trait("Kind", "Mock")]
public class RmaSessionSafetyTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    [Fact]
    public async Task A_typed_repair_action_that_was_not_added_yet_counts_as_unsaved_input()
    {
        var workbench = new RmaWorkbenchViewModel(_demo, isDemo: true, TestSupport.SignedInTechnician());
        await workbench.Assessment.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessingCaseId);
        Assert.False(workbench.HasUnsavedInput);

        workbench.Assessment.RepairDescription = "Replaced left micro switch";

        Assert.True(workbench.HasUnsavedInput);
    }

    [Fact]
    public async Task Nothing_is_written_while_the_expired_session_screen_shows_and_the_draft_is_kept()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId, session);
        FillDraft(vm);
        var writes = _demo.WriteCount;
        var draft = vm.BuildDraft();

        session.ReportExpired();

        Assert.False(vm.CanEdit);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.ReloadLatestCommand.ExecuteAsync(null);
        Assert.Equal(writes, _demo.WriteCount);
        Assert.Equal(draft, vm.BuildDraft());
    }

    [Fact]
    public async Task A_late_refusal_for_one_case_does_not_mark_the_case_opened_meanwhile()
    {
        var api = new RmaWriteAccessTests.ManualWritesApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(vm);
        var inFlight = vm.SaveDraftCommand.ExecuteAsync(null);

        await vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessedCaseId);
        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.Forbidden, "corr", "assigned_technician_required")));
        await inFlight;

        Assert.False(vm.IsReadOnly);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Recommendation_notes_typed_before_a_disposition_is_chosen_count_as_unsaved_input()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId);
        Assert.Null(vm.SelectedDisposition);
        Assert.False(vm.HasUnsavedInput);

        vm.RecommendationNotes = "Replace the whole unit";

        Assert.True(vm.HasUnsavedInput);
    }

    [Theory]
    [InlineData(ApiErrorKind.Timeout, null)]
    [InlineData(ApiErrorKind.Network, null)]
    [InlineData(ApiErrorKind.Server, "invalid_response")]
    public async Task An_unanswered_save_says_it_may_be_saved_and_offers_reload(ApiErrorKind kind, string? code)
    {
        var api = new RmaWriteAccessTests.ManualWritesApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(vm);
        var inFlight = vm.SaveDraftCommand.ExecuteAsync(null);

        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(kind, "ref-1", code)));
        await inFlight;

        Assert.Contains("may already have been saved", vm.ErrorMessage);
        Assert.Contains("ref-1", vm.ErrorMessage);
        Assert.True(vm.HasConflict);
        Assert.True(vm.HasUnsavedInput);
    }

    [Fact]
    public async Task Another_case_cannot_be_opened_while_a_write_is_in_flight()
    {
        var api = new RmaWriteAccessTests.ManualWritesApi(_demo);
        var workbench = new RmaWorkbenchViewModel(api, isDemo: true, TestSupport.SignedInTechnician());
        await workbench.RefreshCommand.ExecuteAsync(null);
        var open = workbench.Results.Single(r => r.CaseId == DemoRmaAssessmentApi.AssignedCaseId);
        var other = workbench.Results.First(r => r.CaseId != open.CaseId);
        workbench.SelectedResult = open;
        var inFlight = workbench.Assessment.StartAssessmentCommand.ExecuteAsync(null); // a write with nothing typed
        Assert.Single(api.Pending);

        workbench.SelectedResult = other;

        Assert.Equal(open, workbench.SelectedResult);
        Assert.Equal(open.CaseId, workbench.Assessment.Current?.CaseId);
        Assert.Contains("still being saved", workbench.ListMessage);

        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.Timeout)));
        await inFlight;
        Assert.False(workbench.Assessment.IsWriting);
        Assert.DoesNotContain("still being saved", workbench.ListMessage ?? string.Empty);
        workbench.SelectedResult = other;
        Assert.Equal(other.CaseId, workbench.Assessment.Current?.CaseId);
    }

    [Fact]
    public async Task Reloading_after_a_save_that_did_land_does_not_keep_the_repair_actions_as_still_to_be_added()
    {
        var api = new RmaWriteAccessTests.ManualWritesApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(vm);
        var draft = vm.BuildDraft();
        var inFlight = vm.SaveDraftCommand.ExecuteAsync(null);
        var ct = TestContext.Current.CancellationToken;
        Assert.True((await _demo.SaveAssessmentAsync(vm.Current!.CaseId, draft, vm.Current.ETag, "k", ct)).IsSuccess);
        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.Timeout)));
        await inFlight;

        await vm.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Empty(vm.PendingActions);
        Assert.Equal(draft.Evidence, vm.BuildDraft().Evidence);
        Assert.False(vm.IsDraftDirty);
    }
}
