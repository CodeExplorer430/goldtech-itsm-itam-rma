using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Run against the DEMO RMA adapter (synthetic fixtures for the PROPOSED issue-9 contract). Not backend evidence.
[Trait("Kind", "Mock")]
public class RmaAssessmentViewModelTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    [Fact]
    public async Task Load_shows_the_registered_customer_product_and_an_empty_open_draft()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);

        Assert.True(vm.HasCase);
        Assert.Equal("SYN-MSE-000001", vm.Product!.SerialNumber);
        Assert.Equal("Left button registers double clicks intermittently.", vm.Product.ReportedDefect);
        Assert.Empty(vm.FindingRows);
        Assert.True(vm.CanEdit);
        Assert.False(vm.IsDraftDirty);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.Single(vm.Current!.History);
    }

    [Fact]
    public async Task Missing_case_sets_a_safe_message_without_throwing()
    {
        var vm = await OpenAsync(_demo, Guid.NewGuid());

        Assert.False(vm.HasCase);
        Assert.Contains("not found", vm.ErrorMessage);
    }

    [Fact]
    public async Task Required_fields_are_validated_before_any_request_is_sent()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        vm.AddFindingRowCommand.Execute(null);

        Assert.True(vm.IsDraftDirty);
        Assert.NotNull(vm.DraftProblem);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));

        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Equal(0, _demo.WriteCount);

        vm.FindingRows[0].Area = "Housing";
        vm.FindingRows[0].Observation = "No cracks";
        Assert.Null(vm.DraftProblem);
        Assert.True(vm.SaveDraftCommand.CanExecute(null));

        vm.RecommendationNotes = new string('x', AssessmentDraft.MaxNotesLength + 1);
        Assert.Contains("500", vm.DraftProblem);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
    }

    [Fact]
    public async Task Saving_a_draft_records_findings_and_recommendation_with_server_attribution()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        FillDraft(vm);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(1, _demo.WriteCount);
        Assert.False(vm.IsDraftDirty);
        Assert.Equal(RecommendedDisposition.Repair, vm.Current!.Recommendation!.Disposition);
        Assert.Equal(DemoTicketApi.TechnicianId, vm.Current.Recommendation.RecommendedBy);
        Assert.Equal(DemoTicketApi.TechnicianId, vm.Current.History[^1].Actor);
        Assert.Equal("\"2\"", vm.Current.ETag);
        Assert.False(vm.IsCompleted);
    }

    [Fact]
    public async Task Duplicate_submits_while_a_write_is_in_flight_send_one_request()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        FillDraft(vm);
        var gate = new TaskCompletionSource();
        _demo.WriteGate = gate.Task;

        var first = vm.SaveDraftCommand.ExecuteAsync(null);
        var second = vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        Assert.False(vm.CanEdit);
        gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, _demo.WriteCount);
    }

    [Fact]
    public async Task Identical_retry_reuses_the_idempotency_key_and_changed_input_gets_a_new_one()
    {
        var api = new RecordingRmaApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.OpenCaseId);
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
        Assert.All(api.Writes, w => Assert.Equal("\"1\"", w.ETag)); // If-Match carries the loaded version
        Assert.Equal(1, _demo.WriteCount);
    }

    [Fact]
    public async Task Stale_version_keeps_input_and_reload_keeps_it_until_saved()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        FillDraft(vm, "Keep me.");
        _demo.BumpVersion(DemoRmaAssessmentApi.OpenCaseId);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(vm.HasConflict);
        Assert.Contains("changed by someone else", vm.ErrorMessage);
        Assert.Equal("Keep me.", vm.RecommendationNotes);
        Assert.Single(vm.FindingRows);

        await vm.ReloadLatestCommand.ExecuteAsync(null);

        Assert.False(vm.HasConflict);
        Assert.Equal("\"2\"", vm.Current!.ETag);
        Assert.Equal("Keep me.", vm.RecommendationNotes);
        Assert.Equal("Worn micro switch (synthetic).", vm.DiagnosisText);

        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal("Keep me.", vm.Current.Recommendation!.Notes);
    }

    [Fact]
    public async Task Forbidden_write_makes_the_workspace_read_only()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OtherTechnicianCaseId);
        FillDraft(vm);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.False(vm.CanEdit);
        Assert.False(vm.AddFindingRowCommand.CanExecute(null));
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));
        Assert.Contains("permission", vm.ErrorMessage);
    }

    [Theory]
    [InlineData("parts_reservation_required", "parts_reservation_required")]
    [InlineData("assessment_incomplete", "findings, a diagnosis")]
    [InlineData("<b>Bad</b>", "current stage")]
    public async Task Rule_rejections_show_safe_messages_with_correlation_id(string code, string expected)
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        FillDraft(vm);
        _demo.NextError = new ApiError(ApiErrorKind.Rejected, "corr-rma-1", code);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Contains(expected, vm.ErrorMessage);
        Assert.Contains("ref corr-rma-1", vm.ErrorMessage);
        Assert.DoesNotContain("<b>", vm.ErrorMessage);
        Assert.DoesNotContain("SYN-MSE", vm.ErrorMessage); // never record content
        Assert.True(vm.IsDraftDirty);
    }

    [Fact]
    public async Task Completion_requires_a_saved_complete_draft_then_locks_the_record()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        Assert.Contains("at least one finding", vm.CompleteBlockedReason);

        FillDraft(vm);
        Assert.Contains("Save the assessment draft first", vm.CompleteBlockedReason);
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));

        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.CompleteBlockedReason);

        await vm.CompleteEvaluationCommand.ExecuteAsync(null);

        Assert.True(vm.IsCompleted);
        Assert.False(vm.CanEdit);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));
        Assert.False(vm.Report!.IsDraft);
    }

    [Fact]
    public async Task Completed_case_opens_read_only()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.CompletedCaseId);

        Assert.True(vm.IsCompleted);
        Assert.False(vm.CanEdit);
        Assert.Contains("read-only", vm.CompleteBlockedReason);
        Assert.Single(vm.FindingRows);
    }

    [Fact]
    public async Task Repair_actions_are_appended_attributed_and_keep_unsaved_draft_edits()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId);
        vm.DiagnosisText = "Unsaved diagnosis.";
        vm.RepairDescription = "Replaced left micro switch";
        vm.RepairMinutesText = "abc";
        Assert.Contains("whole number", vm.RepairProblem);
        Assert.False(vm.AddRepairActionCommand.CanExecute(null));

        vm.RepairMinutesText = "25";
        vm.RepairParts = "Synthetic switch kit";
        await vm.AddRepairActionCommand.ExecuteAsync(null);
        vm.RepairDescription = "Retested with switch tester";
        await vm.AddRepairActionCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.Current!.RepairActions.Count);
        Assert.Equal(25, vm.Current.RepairActions[0].MinutesSpent);
        Assert.Null(vm.Current.RepairActions[1].MinutesSpent);
        Assert.All(vm.Current.RepairActions, a => Assert.Equal(DemoTicketApi.TechnicianId, a.Actor));
        Assert.Equal(string.Empty, vm.RepairDescription);
        Assert.Equal("Unsaved diagnosis.", vm.DiagnosisText);
        Assert.True(vm.IsDraftDirty);
    }

    [Fact]
    public async Task Latest_load_wins_when_an_older_load_finishes_later()
    {
        // The slow server ignores cancellation, so the stale response really arrives after the newer one.
        var slow = new TaskCompletionSource();
        var vm = new RmaAssessmentViewModel(new IgnoresCancellationApi(_demo, DemoRmaAssessmentApi.OpenCaseId, slow.Task));

        var older = vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.OpenCaseId);
        await vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.CompletedCaseId);
        slow.SetResult();
        await older;

        Assert.Equal(DemoRmaAssessmentApi.CompletedCaseId, vm.Current!.CaseId);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Load_can_be_cancelled()
    {
        _demo.ReadGates[DemoRmaAssessmentApi.OpenCaseId] = new TaskCompletionSource().Task;
        var vm = new RmaAssessmentViewModel(_demo);

        var load = vm.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.OpenCaseId);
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
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.OpenCaseId, session);
        FillDraft(vm);
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(session.IsExpired);
        Assert.True(vm.IsDraftDirty);
    }
}
