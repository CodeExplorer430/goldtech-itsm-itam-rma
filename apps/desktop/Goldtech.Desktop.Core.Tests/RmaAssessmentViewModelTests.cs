using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Run against the DEMO RMA adapter (synthetic fixtures that mimic the published contract rules). Not backend evidence.
[Trait("Kind", "Mock")]
public class RmaAssessmentViewModelTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    [Fact]
    public async Task Assigned_case_opens_read_only_with_a_start_command_and_server_history_and_report()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);

        Assert.True(vm.HasCase);
        Assert.Equal("SYN-MSE-000001", vm.Product!.SerialNumber);
        Assert.Equal("Left button registers double clicks intermittently.", vm.Current!.ReportedIssue);
        Assert.Equal(CaseStage.Assigned, vm.Stage);
        Assert.False(vm.CanEdit);
        Assert.True(vm.StartAssessmentCommand.CanExecute(null));
        Assert.False(vm.AddFindingRowCommand.CanExecute(null));
        Assert.Contains("Start the assessment", vm.ReadOnlyReason);
        Assert.Single(vm.History);
        Assert.True(vm.HistoryLoaded);
        Assert.True(vm.Report!.IsDraft);
    }

    [Fact]
    public async Task Missing_or_foreign_case_sets_a_safe_message_without_throwing()
    {
        var missing = await OpenAsync(_demo, Guid.NewGuid());
        var foreign = await OpenAsync(_demo, DemoRmaAssessmentApi.OtherTechnicianCaseId);

        Assert.False(missing.HasCase);
        Assert.Contains("not found", missing.ErrorMessage);
        Assert.False(foreign.HasCase);
        Assert.Contains("not assigned to you", foreign.ErrorMessage);
    }

    [Fact]
    public async Task Start_moves_the_case_to_assessing_and_unlocks_editing()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);

        await vm.StartAssessmentCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(CaseStage.Assessing, vm.Stage);
        Assert.True(vm.CanEdit);
        Assert.False(vm.ShowStart);
        Assert.Null(vm.ReadOnlyReason);
        Assert.Equal("\"2\"", vm.Current!.ETag);
        Assert.Equal(["intake", "start"], vm.History.Select(h => h.Action));
    }

    [Fact]
    public async Task Required_fields_are_validated_before_any_request_is_sent()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        var writes = _demo.WriteCount;
        vm.AddFindingRowCommand.Execute(null);

        Assert.True(vm.IsDraftDirty);
        Assert.Contains("area and an observation", vm.DraftProblem);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));

        vm.FindingRows[0].Area = "Housing";
        vm.FindingRows[0].Observation = "No cracks";
        Assert.Contains("recommended disposition", vm.DraftProblem);
        vm.SelectedDisposition = RecommendedDisposition.NoTroubleFound;
        Assert.Contains("repair or diagnostic action", vm.DraftProblem);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Equal(writes, _demo.WriteCount);

        vm.RepairDescription = "Ran a 30 minute burn-in";
        vm.AddRepairActionCommand.Execute(null);
        Assert.Null(vm.DraftProblem);
        Assert.True(vm.SaveDraftCommand.CanExecute(null));

        vm.RecommendationNotes = new string('x', AssessmentTextCodec.MaxNotesLength + 1);
        Assert.Contains(AssessmentTextCodec.MaxNotesLength.ToString(), vm.DraftProblem);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.Equal($"{AssessmentTextCodec.MaxNotesLength + 1} / {AssessmentTextCodec.MaxNotesLength}", vm.NotesCounter);
    }

    [Fact]
    public async Task Saving_writes_all_three_fields_and_the_editor_round_trips_after_reload()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsDraftDirty);
        Assert.Equal(CaseStage.Assessing, vm.Stage);
        Assert.StartsWith(AssessmentTextCodec.FindingsHeader, vm.Current!.Findings);
        Assert.Equal("Recommend repair - Synthetic recommendation note.", vm.Current.Disposition);
        Assert.Equal(AssessmentTextCodec.ActionsHeader + "\n1. Replaced left micro switch; parts: Synthetic switch kit; minutes: 25", vm.Current.Evidence);
        Assert.Equal(["intake", "start", "assessment"], vm.History.Select(h => h.Action));
        Assert.Equal("Recommend repair - Synthetic recommendation note.", vm.History[^1].Summary);

        var reopened = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        var row = Assert.Single(reopened.FindingRows);
        Assert.Equal(("Left switch", "Switch tester shows chatter on 3 of 10 presses", FindingResult.Fail), (row.Area, row.Observation, row.Result));
        Assert.Equal("Worn micro switch (synthetic).", reopened.DiagnosisText);
        Assert.Equal(RecommendedDisposition.Repair, reopened.SelectedDisposition);
        Assert.Equal("Synthetic recommendation note.", reopened.RecommendationNotes);
        Assert.Equal(["Replaced left micro switch; parts: Synthetic switch kit; minutes: 25"], reopened.SavedActions);
        Assert.False(reopened.IsDraftDirty);
    }

    [Fact]
    public async Task Duplicate_submits_while_a_write_is_in_flight_send_one_request()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);
        var writes = _demo.WriteCount;
        var gate = new TaskCompletionSource();
        _demo.WriteGate = gate.Task;

        var first = vm.SaveDraftCommand.ExecuteAsync(null);
        var second = vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        Assert.False(vm.CanEdit);
        gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(writes + 1, _demo.WriteCount);
    }

    [Fact]
    public async Task Identical_retry_reuses_the_idempotency_key_and_changed_input_gets_a_new_one()
    {
        var api = new RecordingRmaApi(_demo);
        var vm = await OpenAssessingAsync(api, DemoRmaAssessmentApi.AssignedCaseId);
        api.Writes.Clear();
        var writes = _demo.WriteCount;
        FillDraft(vm);
        _demo.NextError = new ApiError(ApiErrorKind.Network);

        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.NotNull(vm.ErrorMessage);
        Assert.True(vm.IsDraftDirty); // input kept

        vm.RecommendationNotes = "Changed note.";
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Equal(3, api.Writes.Count);
        Assert.NotEqual(api.Writes[0].Key, api.Writes[1].Key);
        Assert.Equal(api.Writes[1].Key, api.Writes[2].Key);
        Assert.All(api.Writes, w => Assert.Equal("\"2\"", w.ETag)); // If-Match carries the loaded version
        Assert.Equal(writes + 1, _demo.WriteCount);
    }

    [Fact]
    public async Task Stale_version_keeps_input_and_reload_keeps_it_until_saved()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm, "Keep me.");
        _demo.BumpVersion(DemoRmaAssessmentApi.AssignedCaseId);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(vm.HasConflict);
        Assert.Contains("changed by someone else", vm.ErrorMessage);
        Assert.Equal("Keep me.", vm.RecommendationNotes);
        Assert.Single(vm.FindingRows);
        Assert.Single(vm.PendingActions);

        await vm.ReloadLatestCommand.ExecuteAsync(null);

        Assert.False(vm.HasConflict);
        Assert.Equal("\"3\"", vm.Current!.ETag);
        Assert.Equal("Keep me.", vm.RecommendationNotes);
        Assert.Equal("Worn micro switch (synthetic).", vm.DiagnosisText);
        Assert.Single(vm.PendingActions);

        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal("Recommend repair - Keep me.", vm.Current.Disposition);
    }

    [Fact]
    public async Task Forbidden_write_makes_the_workspace_read_only_with_the_assignment_reason()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden, Code: "assigned_technician_required");

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.False(vm.CanEdit);
        Assert.False(vm.AddFindingRowCommand.CanExecute(null));
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));
        Assert.Contains("assigned to this case", vm.ErrorMessage);
        Assert.True(vm.IsDraftDirty); // typed input is not discarded
    }

    [Theory]
    [InlineData(ApiErrorKind.Rejected, "assessment_required", "requires saved findings")]
    [InlineData(ApiErrorKind.Rejected, "invalid_transition", "current stage")]
    [InlineData(ApiErrorKind.Rejected, "idempotency_mismatch", "different content")]
    [InlineData(ApiErrorKind.Rejected, "parts_reservation_required", "parts_reservation_required")]
    [InlineData(ApiErrorKind.Rejected, "<b>Bad</b>", "current stage")]
    [InlineData(ApiErrorKind.Validation, "invalid_assessment", "none blank")]
    [InlineData(ApiErrorKind.Validation, "invalid_command", "longer than the server allows")]
    [InlineData(ApiErrorKind.Server, "precondition_required", "case version")]
    [InlineData(ApiErrorKind.Server, "invalid_response", "may already have been saved")]
    public async Task Rule_rejections_show_safe_messages_with_correlation_id(ApiErrorKind kind, string code, string expected)
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);
        _demo.NextError = new ApiError(kind, "corr-rma-1", code);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Contains(expected, vm.ErrorMessage);
        Assert.Contains("ref corr-rma-1", vm.ErrorMessage);
        Assert.DoesNotContain("<b>", vm.ErrorMessage);
        Assert.DoesNotContain("SYN-MSE", vm.ErrorMessage); // never record content
        Assert.DoesNotContain("Worn micro switch", vm.ErrorMessage);
        Assert.True(vm.IsDraftDirty);
    }

    [Fact]
    public async Task Completion_requires_a_saved_assessment_then_closes_the_record()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        Assert.Contains("Save findings", vm.CompleteBlockedReason);

        FillDraft(vm);
        Assert.Contains("Save the assessment first", vm.CompleteBlockedReason);
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));

        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.CompleteBlockedReason);
        Assert.True(vm.Report!.IsDraft);

        await vm.CompleteEvaluationCommand.ExecuteAsync(null);

        Assert.Equal(CaseStage.Assessed, vm.Stage);
        Assert.False(vm.CanEdit);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));
        Assert.Contains("read-only", vm.CompleteBlockedReason);
        Assert.False(vm.Report!.IsDraft);
        Assert.Equal("complete", vm.History[^1].Action);
    }

    [Theory]
    [InlineData(false, CaseStage.Assessed, "completed")]
    [InlineData(true, CaseStage.Released, "Released by Web staff")]
    public async Task Assessed_and_released_cases_open_read_only_with_their_saved_content(bool released, CaseStage stage, string reason)
    {
        var id = released ? DemoRmaAssessmentApi.ReleasedCaseId : DemoRmaAssessmentApi.AssessedCaseId;

        var vm = await OpenAsync(_demo, id);

        Assert.Equal(stage, vm.Stage);
        Assert.False(vm.CanEdit);
        Assert.False(vm.ShowStart);
        Assert.Contains(reason, vm.ReadOnlyReason);
        Assert.Single(vm.FindingRows);
        Assert.Equal("Panel column driver fault (synthetic).", vm.DiagnosisText);
        Assert.Equal(RecommendedDisposition.Swap, vm.SelectedDisposition);
        Assert.Single(vm.SavedActions);
        Assert.Equal(stage == CaseStage.Released, vm.ReleasedText is not null);
        Assert.False(vm.Report!.IsDraft);
        Assert.False(vm.IsDraftDirty);
    }

    [Fact]
    public async Task Repair_actions_are_queued_removable_until_saved_and_then_append_only()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        vm.DiagnosisText = "Unsaved diagnosis.";
        vm.RepairDescription = "Replaced left micro switch";
        vm.RepairMinutesText = "abc";
        Assert.Contains("whole number", vm.RepairProblem);
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));

        vm.RepairMinutesText = "25";
        vm.RepairParts = "Synthetic switch kit";
        vm.AddRepairActionCommand.Execute(null);
        vm.RepairDescription = "Retested with switch tester\nsecond line";
        vm.AddRepairActionCommand.Execute(null);

        Assert.Equal(["Replaced left micro switch; parts: Synthetic switch kit; minutes: 25", "Retested with switch tester second line"], vm.PendingActions);
        Assert.Equal(string.Empty, vm.RepairDescription);
        Assert.Equal("Unsaved diagnosis.", vm.DiagnosisText);

        vm.RemovePendingActionCommand.Execute(vm.PendingActions[1]);
        Assert.Single(vm.PendingActions);
        Assert.Empty(vm.SavedActions);
    }

    [Fact]
    public async Task Saved_actions_stay_and_new_ones_are_appended_on_the_next_save()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        vm.RepairDescription = "Retested with switch tester";
        vm.AddRepairActionCommand.Execute(null);

        Assert.True(vm.IsDraftDirty);
        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.SavedActions.Count);
        Assert.Empty(vm.PendingActions);
        Assert.Equal("Replaced left micro switch; parts: Synthetic switch kit; minutes: 25", vm.SavedActions[0]);
        Assert.Equal(["intake", "start", "assessment", "assessment"], vm.History.Select(h => h.Action));
    }

    [Fact]
    public async Task Text_written_in_another_format_is_shown_raw_preserved_and_never_rewritten()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.RawTextCaseId);
        var original = vm.Current!;

        Assert.True(vm.FindingsIsRaw && vm.DispositionIsRaw && vm.EvidenceIsRaw);
        Assert.Equal(original.Findings, vm.RawFindings);
        Assert.Equal(original.Disposition, vm.RawDisposition);
        Assert.NotNull(vm.RawNotice);
        Assert.False(vm.IsDraftDirty);
        Assert.False(vm.AddFindingRowCommand.CanExecute(null));

        vm.RepairDescription = "Re-measured the right driver";
        vm.AddRepairActionCommand.Execute(null);
        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(original.Findings, vm.Current!.Findings);
        Assert.Equal(original.Disposition, vm.Current.Disposition);
        Assert.Equal(original.Evidence + "\n- Re-measured the right driver", vm.Current.Evidence);
        Assert.True(vm.EvidenceIsRaw);
    }

    [Fact]
    public async Task Latest_load_wins_when_an_older_load_finishes_later()
    {
        // The slow server ignores cancellation, so the stale response really arrives after the newer one.
        var slow = new TaskCompletionSource();
        var vm = new RmaAssessmentViewModel(new IgnoresCancellationApi(_demo, DemoRmaAssessmentApi.AssignedCaseId, slow.Task));

        var older = vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssignedCaseId);
        await vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessedCaseId);
        slow.SetResult();
        await older;

        Assert.Equal(DemoRmaAssessmentApi.AssessedCaseId, vm.Current!.CaseId);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Load_can_be_cancelled()
    {
        _demo.ReadGates[DemoRmaAssessmentApi.AssignedCaseId] = new TaskCompletionSource().Task;
        var vm = new RmaAssessmentViewModel(_demo);

        var load = vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssignedCaseId);
        Assert.True(vm.IsLoading);
        vm.CancelLoadCommand.Execute(null);
        await load;

        Assert.False(vm.IsLoading);
        Assert.False(vm.HasCase);
        Assert.Contains("cancelled", vm.ErrorMessage);
    }

    [Fact]
    public async Task Unauthorized_marks_the_session_expired_and_keeps_input()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId, session);
        FillDraft(vm);
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(session.IsExpired);
        Assert.True(vm.IsDraftDirty);
    }

    [Fact]
    public async Task History_or_report_failure_is_explicit_and_never_blocks_editing()
    {
        var api = new FailingAuxiliaryApi(_demo);
        var vm = await OpenAssessingAsync(api, DemoRmaAssessmentApi.AssignedCaseId);

        Assert.True(vm.CanEdit);
        Assert.Null(vm.ErrorMessage);
        Assert.Empty(vm.History);
        Assert.False(vm.HistoryLoaded); // a failed read must not look like "no events"
        Assert.Contains("History could not be loaded", vm.HistoryMessage);
        Assert.Null(vm.Report);
        Assert.Contains("report could not be loaded", vm.ReportMessage);
    }

    [Fact]
    public async Task Reset_cancels_work_and_drops_the_case_and_unsaved_input()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);
        _demo.ReadGates[DemoRmaAssessmentApi.AssessedCaseId] = new TaskCompletionSource().Task;
        var pending = vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssessedCaseId);

        vm.Reset();
        await pending;

        Assert.False(vm.HasCase);
        Assert.False(vm.IsLoading);
        Assert.Null(vm.ErrorMessage);
        Assert.Empty(vm.FindingRows);
        Assert.Empty(vm.PendingActions);
        Assert.Equal(string.Empty, vm.DiagnosisText);
        Assert.Null(vm.Report);
        Assert.Empty(vm.History);
        Assert.False(vm.HistoryLoaded);
    }

    private sealed class FailingAuxiliaryApi(DemoRmaAssessmentApi inner) : IRmaAssessmentApi
    {
        public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) => inner.ListCasesAsync(ct);

        public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) => inner.GetCaseAsync(caseId, ct);

        public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) =>
            Task.FromResult(ApiResult<ServiceHistory>.Fail(new ApiError(ApiErrorKind.Server, Code: "http_500")));

        public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) =>
            Task.FromResult(ApiResult<RmaReportData>.Fail(new ApiError(ApiErrorKind.Network)));

        public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => inner.StartAssessmentAsync(caseId, etag, key, ct);

        public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string key, CancellationToken ct) => inner.SaveAssessmentAsync(caseId, assessment, etag, key, ct);

        public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => inner.CompleteAssessmentAsync(caseId, etag, key, ct);
    }
}
