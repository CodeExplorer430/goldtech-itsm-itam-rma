using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaSetup;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// REAL composed-backend tests for the RMA technical assessment (opt-in, GOLDTECH_IT_COMPOSED=1). They drive the real adapter and
/// the real view models with the fixture technician; ServiceStaff and Supervisor calls (intake, assignment, release) are
/// test-only setup. Synthetic data only. See apps/desktop/docs/evidence.md.
/// </summary>
[Trait("Kind", "Integration")]
public class RmaIntegrationTests(BackendFixture fx)
{
    private void Require() => Assert.SkipUnless(fx.Composed, "Set GOLDTECH_IT_COMPOSED=1 with the composed backend (tools/composed-backend.sh) to run these checks.");

    private static HttpRmaAssessmentApi Api(Account who) => new(who.Http);

    private static RmaWorkbenchViewModel Workbench(Account who)
    {
        var module = RmaAssessmentModule.Create(demo: false, who.Session, who.Http);
        Assert.Equal(CapabilityState.Available, module.Capability.State);
        return Assert.IsType<RmaWorkbenchViewModel>(module.Content);
    }

    [Fact]
    public async Task Technician_finds_starts_saves_reloads_appends_and_completes_through_the_real_adapter_and_view_models()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-flow");
        var workbench = Workbench(fx.Technician);

        // lists (assigned cases only) and finds by serial or reference
        await workbench.RefreshCommand.ExecuteAsync(null);
        Assert.All((await Api(fx.Technician).ListCasesAsync(Ct)).Value!.Items, c => Assert.Equal(fx.Technician.User.Id, c.TechnicianId));
        workbench.Query = seeded.Serial;
        var hit = Assert.Single(workbench.Results);
        Assert.Equal((seeded.Reference, CaseStage.Assigned), (hit.Reference, hit.Stage));
        workbench.Query = seeded.Reference;
        Assert.Single(workbench.Results);

        // opens it: read-only until started; server history and report are loaded
        var vm = workbench.Assessment;
        await workbench.OpenCaseCommand.ExecuteAsync(hit);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal((CaseStage.Assigned, seeded.Serial), (vm.Stage, vm.Product!.SerialNumber));
        Assert.True(vm.ShowStart && !vm.CanEdit);
        Assert.Equal(["intake", "assign"], vm.History.Select(h => h.Action));
        Assert.True(vm.Report!.IsDraft);
        Assert.All(vm.Report.Signatures, s => Assert.True(s.Name.Length == 0 && s.Signature.Length == 0 && s.Date.Length == 0));

        // start, then save a draft whose text the server accepts
        await vm.StartAssessmentCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
        Assert.True(vm.CanEdit);
        Assert.Equal(CaseStage.Assessing, workbench.Results.Single().Stage);
        FillDraft(vm);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsDraftDirty);

        // server truth: plain readable text, valid against the pinned contract
        var truth = (await GetJsonAsync(fx.Technician, $"{CasesPath}/{seeded.Id}")).GetProperty("case");
        Assert.Equal(vm.Current!.Findings, truth.GetProperty("findings").GetString());
        Assert.StartsWith("BENCH FINDINGS\n1. [FAIL] Left switch | ", truth.GetProperty("findings").GetString());
        Assert.Equal("Recommend repair - Synthetic recommendation note.", truth.GetProperty("disposition").GetString());
        Assert.StartsWith("REPAIR AND DIAGNOSTIC ACTIONS\n1. Replaced left micro switch", truth.GetProperty("evidence").GetString());

        // a fresh view model reloads the structured rows from the server text
        var fresh = new RmaAssessmentViewModel(Api(fx.Technician));
        await fresh.LoadCommand.ExecuteAsync(seeded.Id);
        var row = Assert.Single(fresh.FindingRows);
        Assert.Equal(("Left switch", "Switch tester shows chatter on 3 of 10 presses", FindingResult.Fail), (row.Area, row.Observation, row.Result));
        Assert.Equal("Worn micro switch (synthetic).", fresh.DiagnosisText);
        Assert.Equal((RecommendedDisposition.Repair, "Synthetic recommendation note."), (fresh.SelectedDisposition, fresh.RecommendationNotes));
        Assert.Equal(["Replaced left micro switch; parts: Synthetic switch kit; minutes: 25"], fresh.SavedActions);
        Assert.False(fresh.IsDraftDirty);

        // append a repair action: earlier lines stay, a second revision is recorded
        vm.RepairDescription = "Retested with switch tester";
        vm.AddRepairActionCommand.Execute(null);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal(2, vm.SavedActions.Count);
        Assert.Equal("Replaced left micro switch; parts: Synthetic switch kit; minutes: 25", vm.SavedActions[0]);
        Assert.Equal(["intake", "assign", "start", "assessment", "assessment"], vm.History.Select(h => h.Action));
        Assert.All(vm.History.Where(h => h.Action == "assessment"), h => Assert.Equal("Recommend repair - Synthetic recommendation note.", h.Summary));

        // complete: closed, read-only, report no longer a draft but signature fields stay blank
        await vm.CompleteEvaluationCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal(CaseStage.Assessed, vm.Stage);
        Assert.False(vm.CanEdit);
        Assert.False(vm.SaveDraftCommand.CanExecute(null));
        Assert.Equal("complete", vm.History[^1].Action);
        Assert.False(vm.Report!.IsDraft);
        Assert.All(vm.Report.Signatures, s => Assert.True(s.Name.Length == 0 && s.Signature.Length == 0 && s.Date.Length == 0));
        Assert.Equal(CaseStage.Assessed, workbench.Results.Single().Stage);
    }

    [Fact]
    public async Task Completing_before_saving_is_refused_by_the_server_with_assessment_required_in_clear_text()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-complete-early");
        var api = Api(fx.Technician);
        var started = await api.StartAssessmentAsync(seeded.Id, (await api.GetCaseAsync(seeded.Id, Ct)).Value!.ETag, Key(), Ct);

        var early = await api.CompleteAssessmentAsync(seeded.Id, started.Value!.ETag, Key(), Ct);

        Assert.Equal(ApiErrorKind.Rejected, early.Error!.Kind);
        Assert.Equal("assessment_required", early.Error.Code);
        Assert.Contains("requires saved findings, a disposition and evidence", RmaErrorText.For(early.Error));
        var vm = await OpenAsync(api, seeded.Id, fx.Technician.Session);
        Assert.Contains("Save findings", vm.CompleteBlockedReason); // the view model does not even offer the call
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_stale_etag_is_refused_with_412_and_writes_nothing()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-stale");
        var api = Api(fx.Technician);
        var started = (await api.StartAssessmentAsync(seeded.Id, (await api.GetCaseAsync(seeded.Id, Ct)).Value!.ETag, Key(), Ct)).Value!;
        var first = new AssessmentText("First findings", "Recommend repair", "First evidence");
        var saved = await api.SaveAssessmentAsync(seeded.Id, first, started.ETag, Key(), Ct);
        Assert.True(saved.IsSuccess);

        var stale = await api.SaveAssessmentAsync(seeded.Id, new AssessmentText("Should not be written", "Swap", "Nope"), started.ETag, Key(), Ct);

        Assert.Equal(ApiErrorKind.StaleVersion, stale.Error!.Kind);
        Assert.Contains("changed by someone else", RmaErrorText.For(stale.Error));
        var truth = (await api.GetCaseAsync(seeded.Id, Ct)).Value!;
        Assert.Equal(first, truth.SavedText);
        Assert.Equal(saved.Value!.Version, truth.Version);
        var revisions = (await api.GetHistoryAsync(seeded.Id, Ct)).Value!.Entries.Count(e => e.Action == "assessment");
        Assert.Equal(1, revisions);
    }

    [Fact]
    public async Task An_identical_retry_replays_and_the_same_key_with_other_content_is_refused()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-replay");
        var api = Api(fx.Technician);
        var started = (await api.StartAssessmentAsync(seeded.Id, (await api.GetCaseAsync(seeded.Id, Ct)).Value!.ETag, Key(), Ct)).Value!;
        var key = Key();
        var text = new AssessmentText("Findings once", "Recommend repair", "Evidence once");

        var one = await api.SaveAssessmentAsync(seeded.Id, text, started.ETag, key, Ct);
        var two = await api.SaveAssessmentAsync(seeded.Id, text, started.ETag, key, Ct);
        var other = await api.SaveAssessmentAsync(seeded.Id, text with { Findings = "Different findings" }, started.ETag, key, Ct);

        Assert.True(one.IsSuccess);
        Assert.True(two.IsSuccess, two.Error?.Code);
        Assert.Equal((one.Value!.Version, one.Value.ETag), (two.Value!.Version, two.Value.ETag));
        Assert.Equal(ApiErrorKind.Rejected, other.Error!.Kind);
        Assert.Equal("idempotency_mismatch", other.Error.Code);
        Assert.Equal(1, (await api.GetHistoryAsync(seeded.Id, Ct)).Value!.Entries.Count(e => e.Action == "assessment"));
        Assert.Equal(text, (await api.GetCaseAsync(seeded.Id, Ct)).Value!.SavedText);
    }

    [Fact]
    public async Task The_report_has_blank_signature_fields_and_the_draft_flag_follows_the_assessment()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-report");
        var api = Api(fx.Technician);
        await api.StartAssessmentAsync(seeded.Id, (await api.GetCaseAsync(seeded.Id, Ct)).Value!.ETag, Key(), Ct);

        var draft = await GetJsonAsync(fx.Technician, $"{CasesPath}/{seeded.Id}/report");
        Assert.Equal(string.Empty, draft.GetProperty("physicalSignature").GetString());
        Assert.Equal(string.Empty, draft.GetProperty("approvalSignature").GetString());
        Assert.True(draft.GetProperty("isDraft").GetBoolean());
        var draftReport = ServiceReportBuilder.Build((await api.GetReportAsync(seeded.Id, Ct)).Value!);
        Assert.True(draftReport.IsDraft);
        Assert.Contains(ServiceReportBuilder.DraftWatermark, draftReport.ToPlainText());

        await AssessedCaseAsync(api, seeded.Id);
        var final = await GetJsonAsync(fx.Technician, $"{CasesPath}/{seeded.Id}/report");
        Assert.False(final.GetProperty("isDraft").GetBoolean());
        Assert.Equal(string.Empty, final.GetProperty("physicalSignature").GetString());
        var finalReport = ServiceReportBuilder.Build((await api.GetReportAsync(seeded.Id, Ct)).Value!);
        Assert.False(finalReport.IsDraft);
        Assert.All(finalReport.Signatures, s => Assert.True(s.Name.Length == 0 && s.Signature.Length == 0 && s.Date.Length == 0));
        Assert.Contains("Controller fault (synthetic).", finalReport.ToPlainText());
    }

    [Fact]
    public async Task Another_technician_gets_404_and_never_sees_the_case()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-foreign");
        var other = fx.OtherTechnician!;

        var list = await Api(other).ListCasesAsync(Ct);
        var read = await Api(other).GetCaseAsync(seeded.Id, Ct);
        var start = await Api(other).StartAssessmentAsync(seeded.Id, seeded.ETag, Key(), Ct);
        var vm = await OpenAsync(Api(other), seeded.Id, other.Session);

        Assert.DoesNotContain(list.Value!.Items, c => c.CaseId == seeded.Id);
        Assert.Equal(ApiErrorKind.NotFound, read.Error!.Kind);
        Assert.Equal(ApiErrorKind.NotFound, start.Error!.Kind);
        Assert.False(vm.HasCase);
        Assert.Contains("not assigned to you", vm.ErrorMessage);
    }

    [Fact]
    public async Task Supervisor_and_service_staff_cannot_start_or_save_an_assessment()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-other-roles");
        var etag = (await Api(fx.Technician).GetCaseAsync(seeded.Id, Ct)).Value!.ETag;

        foreach (var who in new[] { fx.Supervisor, fx.ServiceStaff! })
        {
            var start = await Api(who).StartAssessmentAsync(seeded.Id, etag, Key(), Ct);
            Assert.Equal(ApiErrorKind.Forbidden, start.Error!.Kind);
            Assert.Equal("assigned_technician_required", start.Error.Code);

            // the view model does not even offer the write to a role that is not the assigned technician
            var vm = await OpenAsync(Api(who), seeded.Id, who.Session);
            Assert.True(vm.HasCase);
            Assert.Equal(CaseStage.Assigned, vm.Stage);
            Assert.False(vm.IsAssignedTechnician);
            Assert.False(vm.ShowStart || vm.CanStart || vm.CanEdit);
            Assert.False(vm.StartAssessmentCommand.CanExecute(null));
            Assert.Equal(RmaAssessmentViewModel.NotAssignedToYouReason, vm.ReadOnlyReason);
            Assert.Null(vm.ErrorMessage);
        }

        Assert.Equal(CaseStage.Assigned, (await Api(fx.Technician).GetCaseAsync(seeded.Id, Ct)).Value!.Stage);
    }

    [Fact]
    public async Task The_technician_cannot_release_and_a_staff_release_turns_the_case_read_only_in_the_view_model()
    {
        Require();
        var seeded = await AssignedCaseAsync(fx, "wpf-release");
        var api = Api(fx.Technician);
        var assessed = await AssessedCaseAsync(api, seeded.Id);

        // the port has no release (see RmaBoundaryTests); a raw attempt with the technician's token is refused by the server
        var refused = await RefusedPostAsync(
            fx.Technician,
            $"{CasesPath}/{seeded.Id}/release",
            new { recipientReference = "synthetic-recipient-01", externalApprovalReference = "synthetic-paper-reference-01" },
            assessed.ETag);
        Assert.Equal((HttpStatusCode.Forbidden, "service_staff_required"), refused);
        Assert.Equal(CaseStage.Assessed, (await api.GetCaseAsync(seeded.Id, Ct)).Value!.Stage);

        await ReleaseAsync(fx.ServiceStaff!, seeded.Id, assessed.ETag); // test-only: what Web staff do

        var workbench = Workbench(fx.Technician);
        await workbench.RefreshCommand.ExecuteAsync(null);
        workbench.Query = seeded.Serial;
        await workbench.OpenCaseCommand.ExecuteAsync(Assert.Single(workbench.Results));
        var vm = workbench.Assessment;
        Assert.Equal(CaseStage.Released, vm.Stage);
        Assert.NotNull(vm.ReleasedText);
        Assert.False(vm.CanEdit || vm.ShowStart);
        Assert.False(vm.SaveDraftCommand.CanExecute(null) || vm.CompleteEvaluationCommand.CanExecute(null) || vm.StartAssessmentCommand.CanExecute(null));
        Assert.Contains("Released by Web staff", vm.ReadOnlyReason);
        Assert.False(vm.Report!.IsDraft);
        Assert.Equal(["intake", "assign", "start", "assessment", "complete", "release"], vm.History.Select(h => h.Action));

        // and the server itself refuses further technical writes
        var late = await api.SaveAssessmentAsync(seeded.Id, new AssessmentText("late", "late", "late"), vm.Current!.ETag, Key(), Ct);
        Assert.Equal((ApiErrorKind.Rejected, "invalid_transition"), (late.Error!.Kind, late.Error.Code));
    }
}
