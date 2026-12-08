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
}
