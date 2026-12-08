using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// The case list and its local filter (SPEC-004 FR-001). The API has no search route, so the list is the cases the server shows
// this user (bounded paging) and typing filters the loaded cases. Synthetic demo fixtures.
[Trait("Kind", "Mock")]
public class RmaLookupTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    private RmaWorkbenchViewModel Workbench(SessionState? session = null) => new(_demo, isDemo: true, session ?? TestSupport.SignedInTechnician());

    [Fact]
    public async Task Refresh_lists_only_visible_cases_with_open_work_first()
    {
        var vm = Workbench();
        Assert.True(vm.NeedsInitialLoad);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(vm.NeedsInitialLoad);
        Assert.Equal(
            [DemoRmaAssessmentApi.AssessingCaseId, DemoRmaAssessmentApi.RawTextCaseId, DemoRmaAssessmentApi.AssignedCaseId, DemoRmaAssessmentApi.AssessedCaseId, DemoRmaAssessmentApi.ReleasedCaseId],
            vm.Results.Select(r => r.CaseId));
        Assert.DoesNotContain(vm.Results, r => r.CaseId == DemoRmaAssessmentApi.OtherTechnicianCaseId);
        Assert.Null(vm.ListMessage);
    }

    [Theory]
    [InlineData("syn-mon", "GT-RMA-000003")]
    [InlineData("GT-RMA-000001", "GT-RMA-000001")]
    [InlineData("keyboard", "GT-RMA-000002")]
    public async Task Typing_filters_the_loaded_cases_by_serial_reference_or_model_and_selecting_opens_the_case(string query, string reference)
    {
        var vm = Workbench();
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.Query = query;
        var hit = Assert.Single(vm.Results);
        Assert.Equal(reference, hit.Reference);
        vm.SelectedResult = hit; // selecting a row opens the case

        Assert.Equal(hit.CaseId, vm.Assessment.Current!.CaseId);
        Assert.Equal(hit, vm.SelectedResult);
    }

    [Fact]
    public async Task No_match_and_empty_list_messages_are_explicit()
    {
        var vm = Workbench();
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.Query = "NOPE-404";
        Assert.Empty(vm.Results);
        Assert.Contains("No loaded service case matches", vm.ListMessage);

        vm.Query = string.Empty;
        Assert.Equal(5, vm.Results.Count);
        Assert.Null(vm.ListMessage);
    }

    [Fact]
    public async Task A_failed_refresh_shows_a_safe_message_clears_stale_results_and_expires_the_session_on_401()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = Workbench(session);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(5, vm.Results.Count);

        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized, "corr-rma-2");
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Empty(vm.Results);
        Assert.Contains("ref corr-rma-2", vm.ListMessage);
        Assert.True(session.IsExpired);
    }

    [Fact]
    public async Task Forbidden_list_reads_as_no_access_not_as_an_empty_list()
    {
        var vm = Workbench();
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden, Code: "forbidden");

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Empty(vm.Results);
        Assert.Contains("do not have permission", vm.ListMessage);
    }

    [Fact]
    public async Task Selection_snaps_back_while_the_open_case_has_unsaved_changes()
    {
        var vm = Workbench();
        await vm.RefreshCommand.ExecuteAsync(null);
        var first = vm.Results.Single(r => r.CaseId == DemoRmaAssessmentApi.AssignedCaseId);
        vm.SelectedResult = first;
        await Task.Yield();
        await vm.Assessment.StartAssessmentCommand.ExecuteAsync(null);
        FillDraft(vm.Assessment);

        vm.SelectedResult = vm.Results.Single(r => r.CaseId == DemoRmaAssessmentApi.AssessedCaseId);

        Assert.Equal(first.CaseId, vm.SelectedResult!.CaseId);
        Assert.Equal(DemoRmaAssessmentApi.AssignedCaseId, vm.Assessment.Current!.CaseId);
        Assert.Contains("unsaved changes", vm.ListMessage);
        Assert.True(vm.Assessment.IsDraftDirty);
    }

    [Fact]
    public async Task The_list_row_follows_the_server_record_after_a_start()
    {
        var vm = Workbench();
        await vm.RefreshCommand.ExecuteAsync(null);
        await vm.OpenCaseCommand.ExecuteAsync(vm.Results.Single(r => r.CaseId == DemoRmaAssessmentApi.AssignedCaseId));

        await vm.Assessment.StartAssessmentCommand.ExecuteAsync(null);

        Assert.Equal(CaseStage.Assessing, vm.Results.Single(r => r.CaseId == DemoRmaAssessmentApi.AssignedCaseId).Stage);
    }

    [Fact]
    public async Task Reset_drops_cases_the_open_case_and_the_filter_for_the_next_user()
    {
        var vm = Workbench();
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.Query = "SYN";
        await vm.OpenCaseCommand.ExecuteAsync(vm.Results[0]);
        Assert.True(vm.Assessment.HasCase);

        ((IModuleReset)vm).Reset();

        Assert.Empty(vm.Results);
        Assert.Equal(string.Empty, vm.Query);
        Assert.False(vm.Assessment.HasCase);
        Assert.Null(vm.SelectedResult);
        Assert.True(vm.NeedsInitialLoad);
    }

    [Fact]
    public void Real_mode_has_no_demo_notice()
    {
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: false);

        Assert.Equal(string.Empty, vm.Notice);
        Assert.Contains("DEMO", new RmaWorkbenchViewModel(_demo, isDemo: true).Notice);
    }
}
