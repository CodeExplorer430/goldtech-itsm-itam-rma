using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Run against the DEMO adapter (synthetic, contract-shaped rules). Not backend integration evidence.
[Trait("Kind", "Mock")]
public class TicketDetailViewModelTests
{
    private readonly DemoTicketApi _demo = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private async Task<TicketDetailViewModel> OpenAsync(Guid id, ITicketApi? api = null, SessionState? session = null)
    {
        var vm = new TicketDetailViewModel(api ?? _demo, session ?? _session);
        await vm.LoadCommand.ExecuteAsync(id);
        return vm;
    }

    [Fact]
    public async Task Load_separates_reported_problem_findings_and_diagnosis()
    {
        var vm = await OpenAsync(DemoTicketApi.AssignedTicketId);

        Assert.Equal("Device shows a black screen after the logo.", vm.ReportedProblem);
        Assert.Equal(string.Empty, vm.Findings);
        Assert.Null(vm.VerifiedDiagnosis);
        Assert.Contains("No verified diagnosis", vm.DiagnosisSummary);
        Assert.Single(vm.History);
    }

    [Fact]
    public async Task Missing_ticket_sets_message_without_throwing()
    {
        var vm = await OpenAsync(Guid.NewGuid());

        Assert.False(vm.HasTicket);
        Assert.NotNull(vm.ErrorMessage);
    }

    [Fact]
    public async Task Assigned_ticket_can_be_started_but_not_documented_until_in_progress()
    {
        var vm = await OpenAsync(DemoTicketApi.AssignedTicketId);
        Assert.True(vm.CanStart);
        Assert.False(vm.CanDocument);

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Equal(TicketStatus.InProgress, vm.Current!.Status);
        Assert.True(vm.CanDocument);
        Assert.False(vm.CanStart);
    }

    [Fact]
    public async Task Work_log_alone_never_enables_resolve()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.NewWorkLog = "Replaced toner; still offline";
        await vm.AddWorkLogCommand.ExecuteAsync(null);
        vm.ResolutionText = "done";

        Assert.Single(vm.WorkLogs);
        Assert.Equal(string.Empty, vm.NewWorkLog);
        Assert.False(vm.ResolveCommand.CanExecute(null));
        Assert.Contains("verified diagnosis", vm.ResolveBlockedReason);
    }

    [Fact]
    public async Task Findings_alone_do_not_verify_a_diagnosis()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.Findings = "Network card LED off";
        Assert.True(vm.IsFindingsDirty);
        await vm.SaveFindingsCommand.ExecuteAsync(null);
        vm.ResolutionText = "Replaced NIC";

        Assert.False(vm.IsFindingsDirty);
        Assert.Null(vm.VerifiedDiagnosis);
        Assert.False(vm.ResolveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Resolve_needs_saved_diagnosis_with_evidence_then_summary_then_succeeds()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.CauseStatus = TicketPresentation.ConfirmedCause;
        vm.OutcomeStatus = TicketPresentation.VerifiedResolved;
        vm.DiagnosisText = "Failed network card";
        Assert.False(vm.SaveDiagnosisCommand.CanExecute(null)); // evidence missing
        vm.EvidenceText = "Link LED dead, card not enumerated";
        await vm.SaveDiagnosisCommand.ExecuteAsync(null);

        Assert.NotNull(vm.VerifiedDiagnosis);
        Assert.Contains("Failed network card", vm.DiagnosisSummary);
        Assert.False(vm.ResolveCommand.CanExecute(null)); // summary missing

        vm.ResolutionText = "Replaced NIC, verified print job";
        Assert.True(vm.ResolveCommand.CanExecute(null));
        await vm.ResolveCommand.ExecuteAsync(null);

        Assert.Equal(TicketStatus.Resolved, vm.Current!.Status);
        Assert.Contains(vm.History, h => h.Action == "resolve");
    }

    [Fact]
    public async Task Saving_new_findings_clears_verification_and_blocks_resolve_again()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.CauseStatus = TicketPresentation.ConfirmedCause;
        vm.OutcomeStatus = TicketPresentation.VerifiedResolved;
        vm.DiagnosisText = "Bad NIC";
        vm.EvidenceText = "Not enumerated";
        await vm.SaveDiagnosisCommand.ExecuteAsync(null);
        Assert.NotNull(vm.VerifiedDiagnosis);

        vm.Findings = "New observation: PSU rail unstable";
        await vm.SaveFindingsCommand.ExecuteAsync(null);
        vm.ResolutionText = "done";

        Assert.Null(vm.VerifiedDiagnosis);
        Assert.False(vm.ResolveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Unsaved_diagnosis_edits_block_resolve()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.CauseStatus = TicketPresentation.ConfirmedCause;
        vm.OutcomeStatus = TicketPresentation.VerifiedResolved;
        vm.DiagnosisText = "Bad NIC";
        vm.EvidenceText = "Not enumerated";
        await vm.SaveDiagnosisCommand.ExecuteAsync(null);
        vm.ResolutionText = "done";
        Assert.True(vm.ResolveCommand.CanExecute(null));

        vm.DiagnosisText = "A different unsaved idea";

        Assert.False(vm.ResolveCommand.CanExecute(null));
        Assert.Contains("unsaved", vm.ResolveBlockedReason);
    }

    [Fact]
    public async Task Duplicate_submission_sends_single_write()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.NewWorkLog = "Reseated RAM";
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;

        var first = vm.AddWorkLogCommand.ExecuteAsync(null);
        var second = vm.AddWorkLogCommand.ExecuteAsync(null); // while first is in flight
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Single(vm.WorkLogs);
    }

    [Fact]
    public async Task Retry_after_network_failure_reuses_key_and_keeps_input()
    {
        var recorder = new RecordingApi(_demo);
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, recorder);
        vm.NewWorkLog = "Swapped cable";
        _demo.NextError = new ApiError(ApiErrorKind.Network);

        await vm.AddWorkLogCommand.ExecuteAsync(null);
        Assert.Equal("Swapped cable", vm.NewWorkLog);
        Assert.Empty(vm.WorkLogs);

        await vm.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Equal(2, recorder.Keys.Count);
        Assert.Equal(recorder.Keys[0], recorder.Keys[1]);
        Assert.Single(vm.WorkLogs);
        Assert.Equal(string.Empty, vm.NewWorkLog);
    }

    [Fact]
    public async Task Stale_version_keeps_input_and_reload_then_retry_uses_a_new_key()
    {
        var recorder = new RecordingApi(_demo);
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, recorder);
        vm.Findings = "Loose RAM seat";
        _demo.BumpVersion(DemoTicketApi.InProgressTicketId);

        await vm.SaveFindingsCommand.ExecuteAsync(null);

        Assert.True(vm.HasConflict);
        Assert.Equal("Loose RAM seat", vm.Findings);
        Assert.True(vm.IsFindingsDirty);

        await vm.ReloadLatestCommand.ExecuteAsync(null);
        Assert.False(vm.HasConflict);
        Assert.Equal("Loose RAM seat", vm.Findings);

        await vm.SaveFindingsCommand.ExecuteAsync(null);
        Assert.False(vm.IsFindingsDirty);
        Assert.NotEqual(recorder.Keys[0], recorder.Keys[1]);
    }

    [Fact]
    public async Task Forbidden_makes_view_read_only_and_keeps_input()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.NewWorkLog = "note";
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden);

        await vm.AddWorkLogCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.False(vm.CanDocument);
        Assert.False(vm.AddWorkLogCommand.CanExecute(null));
        Assert.Equal("note", vm.NewWorkLog);
    }

    [Fact]
    public async Task Unauthorized_flags_session_and_retains_input()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.Findings = "draft finding";
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.SaveFindingsCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.Equal("draft finding", vm.Findings);
    }

    [Fact]
    public async Task Server_rejection_is_not_treated_as_a_stale_conflict()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.NewWorkLog = "x";
        _demo.NextError = new ApiError(ApiErrorKind.Rejected, Code: "invalid_transition");

        await vm.AddWorkLogCommand.ExecuteAsync(null);

        Assert.False(vm.HasConflict);
        Assert.Contains("not allowed", vm.ErrorMessage);
        Assert.Equal("x", vm.NewWorkLog);
    }

    [Fact]
    public async Task User_who_is_not_the_assigned_technician_cannot_act()
    {
        var other = TestSupport.SignedInTechnician(Guid.NewGuid());
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, session: other);

        Assert.False(vm.IsAssignedTechnician);
        Assert.False(vm.CanDocument);
        Assert.Contains("assigned technician", vm.ResolveBlockedReason);
    }

    [Fact]
    public async Task Supervisor_role_alone_cannot_act_as_technician()
    {
        var supervisor = TestSupport.SignedInTechnician(DemoTicketApi.TechnicianId, "Supervisor");

        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId, session: supervisor);

        Assert.False(vm.CanDocument);
    }

    [Fact]
    public async Task Opening_another_ticket_clears_previous_edits()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.NewWorkLog = "typed";
        vm.Findings = "typed";

        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.AssignedTicketId);

        Assert.Equal(string.Empty, vm.NewWorkLog);
        Assert.Equal(string.Empty, vm.Findings);
    }

    [Fact]
    public async Task Late_write_result_never_overwrites_the_ticket_opened_meanwhile()
    {
        var vm = await OpenAsync(DemoTicketApi.InProgressTicketId);
        vm.NewWorkLog = "Reseated RAM";
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;
        var write = vm.AddWorkLogCommand.ExecuteAsync(null); // in flight

        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.AssignedTicketId); // user opens another ticket
        release.SetResult();
        await write;

        Assert.Equal(DemoTicketApi.AssignedTicketId, vm.Current?.Id);
        Assert.Empty(vm.WorkLogs);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Cancelled_load_does_not_throw()
    {
        var vm = new TicketDetailViewModel(_demo, _session);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await vm.LoadAsync(DemoTicketApi.AssignedTicketId, cts.Token);

        Assert.Equal("Cancelled.", vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }
}
