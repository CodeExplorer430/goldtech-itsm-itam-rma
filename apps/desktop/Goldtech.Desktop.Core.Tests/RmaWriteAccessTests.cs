using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Who may change a case, and what a reset does to work still in flight. The server decides every rule; these tests pin the UI
// hints (no write command for anyone but the assigned technician) and the handling of results that arrive after a user switch.
[Trait("Kind", "Mock")]
public class RmaWriteAccessTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    private static SessionState Supervisor() => TestSupport.SignedInTechnician(Guid.NewGuid(), "Supervisor");

    [Fact]
    public async Task A_supervisor_reads_an_assigned_case_but_is_offered_no_start()
    {
        var writes = _demo.WriteCount;
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId, Supervisor());

        Assert.True(vm.HasCase);
        Assert.Equal(CaseStage.Assigned, vm.Stage);
        Assert.False(vm.IsAssignedTechnician);
        Assert.False(vm.ShowStart || vm.CanStart || vm.CanEdit);
        Assert.False(vm.StartAssessmentCommand.CanExecute(null));
        Assert.Equal(RmaAssessmentViewModel.NotAssignedToYouReason, vm.ReadOnlyReason);
        Assert.StartsWith("Only the technician assigned to this case can change it", vm.ReadOnlyReason);

        await vm.StartAssessmentCommand.ExecuteAsync(null);

        Assert.Equal(writes, _demo.WriteCount);
        Assert.Equal(CaseStage.Assigned, vm.Stage);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task A_supervisor_cannot_edit_save_or_complete_a_case_in_progress()
    {
        var writes = _demo.WriteCount;
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId, Supervisor());

        Assert.Equal(CaseStage.Assessing, vm.Stage);
        Assert.False(vm.CanEdit);
        Assert.False(vm.AddFindingRowCommand.CanExecute(null));
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));
        Assert.Equal(RmaAssessmentViewModel.NotAssignedToYouReason, vm.ReadOnlyReason);
        Assert.Equal(RmaAssessmentViewModel.NotAssignedToYouReason, vm.CompleteBlockedReason);

        vm.RepairDescription = "Replaced left micro switch";
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.CompleteEvaluationCommand.ExecuteAsync(null);

        Assert.Equal(writes, _demo.WriteCount);
    }

    [Fact]
    public async Task A_technician_who_is_not_the_assignee_gets_the_same_read_only_view()
    {
        var other = TestSupport.SignedInTechnician(Guid.NewGuid()); // role Technician, but another person
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId, other);

        Assert.False(vm.IsAssignedTechnician);
        Assert.False(vm.CanEdit);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.Equal(RmaAssessmentViewModel.NotAssignedToYouReason, vm.ReadOnlyReason);
        Assert.Single(vm.History); // the case content is still readable
        Assert.NotNull(vm.Report);
    }

    [Fact]
    public async Task The_assignee_id_is_not_enough_without_the_technician_role()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId, TestSupport.SignedInTechnician(DemoTicketApi.TechnicianId, "Supervisor"));

        Assert.False(vm.IsAssignedTechnician);
        Assert.False(vm.ShowStart);
    }

    [Fact]
    public async Task Without_a_session_nothing_is_writable()
    {
        var vm = new RmaAssessmentViewModel(_demo);
        await vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessingCaseId);

        Assert.True(vm.HasCase);
        Assert.False(vm.CanEdit);
        Assert.False(vm.ShowStart);
        Assert.Equal(RmaAssessmentViewModel.NotAssignedToYouReason, vm.ReadOnlyReason);
    }

    [Fact]
    public async Task The_assigned_technician_keeps_start_edit_save_and_complete()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId, TestSupport.SignedInTechnician());

        Assert.True(vm.IsAssignedTechnician);
        Assert.True(vm.ShowStart && vm.CanStart);
        Assert.True(vm.StartAssessmentCommand.CanExecute(null));
        Assert.Contains("Start the assessment", vm.ReadOnlyReason);

        await vm.StartAssessmentCommand.ExecuteAsync(null);
        FillDraft(vm);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.CompleteEvaluationCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(CaseStage.Assessed, vm.Stage);
    }

    [Fact]
    public async Task A_closed_case_gives_the_stage_reason_to_everyone_and_an_unassigned_case_says_so()
    {
        var closed = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessedCaseId, Supervisor());
        Assert.Contains("completed", closed.ReadOnlyReason);

        var received = new RmaAssessmentViewModel(new FixedCaseApi(SampleCase(CaseStage.Received) with { TechnicianId = null }), Supervisor());
        await received.LoadCommand.ExecuteAsync(SampleCase().CaseId);
        Assert.Contains("Not assigned to a technician yet", received.ReadOnlyReason);
        Assert.False(received.ShowStart || received.CanEdit);
    }

    [Fact]
    public async Task Signing_out_or_switching_user_takes_the_write_commands_away_at_once()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId, session);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(vm.CanEdit);
        Assert.True(vm.AddFindingRowCommand.CanExecute(null));

        session.SignOut();

        Assert.Contains(nameof(RmaAssessmentViewModel.CanEdit), changed);
        Assert.False(vm.CanEdit);
        Assert.False(vm.AddFindingRowCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(ApiErrorKind.StaleVersion)]
    [InlineData(ApiErrorKind.Unauthorized)]
    [InlineData(ApiErrorKind.Forbidden)]
    public async Task A_failure_that_arrives_after_a_reset_changes_nothing_for_the_next_user(ApiErrorKind late)
    {
        var session = TestSupport.SignedInTechnician();
        var api = new ManualWritesApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.AssessingCaseId, session);
        FillDraft(vm);
        var inFlight = vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);

        vm.Reset();
        Assert.False(vm.IsBusy); // the abandoned call no longer blocks anyone
        await vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessingCaseId); // the next user opens the same case
        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(late, "corr-late", "assigned_technician_required")));
        await inFlight;

        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.HasConflict);
        Assert.False(vm.IsReadOnly);
        Assert.False(session.IsExpired);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanEdit);
    }

    [Fact]
    public async Task An_abandoned_write_neither_blocks_nor_releases_the_next_users_write()
    {
        var api = new ManualWritesApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(vm);
        var abandoned = vm.SaveDraftCommand.ExecuteAsync(null);
        vm.Reset();
        await vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(vm, "Second user's note.");

        var next = vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        Assert.Equal(2, api.Pending.Count);

        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.Network)));
        await abandoned;
        Assert.True(vm.IsBusy); // the late result of the first call must not clear the flag of the second
        Assert.Null(vm.ErrorMessage);

        var draft = vm.BuildDraft();
        var saved = vm.Current! with { Findings = draft.Findings, Disposition = draft.Disposition, Evidence = draft.Evidence, Version = 9, ETag = "\"9\"" };
        api.Pending[1].SetResult(ApiResult<RmaCase>.Ok(saved));
        await next;

        Assert.False(vm.IsBusy);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsDraftDirty);
        Assert.Equal("\"9\"", vm.Current!.ETag);
    }

    /// <summary>Every write waits for the test to complete it by hand; reads go to the demo adapter.</summary>
    internal sealed class ManualWritesApi(DemoRmaAssessmentApi inner) : IRmaAssessmentApi
    {
        public List<TaskCompletionSource<ApiResult<RmaCase>>> Pending { get; } = [];

        public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) => inner.ListCasesAsync(ct);

        public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) => inner.GetCaseAsync(caseId, ct);

        public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) => inner.GetHistoryAsync(caseId, ct);

        public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) => inner.GetReportAsync(caseId, ct);

        public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => Hold();

        public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string key, CancellationToken ct) => Hold();

        public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => Hold();

        private Task<ApiResult<RmaCase>> Hold()
        {
            var source = new TaskCompletionSource<ApiResult<RmaCase>>();
            Pending.Add(source);
            return source.Task;
        }
    }

    /// <summary>Serves one fixed case for any id.</summary>
    private sealed class FixedCaseApi(RmaCase fixedCase) : IRmaAssessmentApi
    {
        public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) => Task.FromResult(ApiResult<RmaCaseList>.Ok(new RmaCaseList([fixedCase], false)));

        public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) => Task.FromResult(ApiResult<RmaCase>.Ok(fixedCase));

        public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) => Task.FromResult(ApiResult<ServiceHistory>.Ok(new ServiceHistory([], false)));

        public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) => Task.FromResult(ApiResult<RmaReportData>.Ok(new RmaReportData(fixedCase, true)));

        public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => Task.FromResult(ApiResult<RmaCase>.Ok(fixedCase));

        public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string key, CancellationToken ct) => Task.FromResult(ApiResult<RmaCase>.Ok(fixedCase));

        public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => Task.FromResult(ApiResult<RmaCase>.Ok(fixedCase));
    }
}
