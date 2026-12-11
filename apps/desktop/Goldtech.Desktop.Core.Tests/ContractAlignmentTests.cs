using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Unit tests aligning WPF desktop core with PR #139 backend contract (LegacyUnknown, audit fallbacks,
// verification_status_required validation code, and privacy-safe 404 / authorized 409 / stale 412 claim flows).
[Trait("Kind", "Mock")]
public class ContractAlignmentTests
{
    private static readonly Guid UserAId = new("aaaaaaaa-0000-4000-8000-000000000011");
    private static readonly Guid UserBId = new("bbbbbbbb-0000-4000-8000-000000000022");
    private static readonly Guid TicketId = new("11111111-0000-4000-8000-000000000099");
    private static readonly Guid UnassignedId = new("22222222-0000-4000-8000-000000000099");

    private static Ticket MakeTicket(Guid id, Guid? techId, TicketStatus status = TicketStatus.InProgress, long version = 2) =>
        new(id, Guid.Empty, Guid.Empty, techId, "Contract alignment ticket", "Reported symptom", "Web", status, version, string.Empty, 1, null, DateTimeOffset.UtcNow, $"\"{version}\"");

    private static UnassignedTicketSummary MakeUnassigned(Guid id, long version = 1) =>
        new(id, "Unassigned bench job", "Web", TicketStatus.Open, DateTimeOffset.UtcNow, version, "EQ-99", "HQ 1F", "IT");

    [Theory]
    [InlineData(TicketPresentation.LegacyUnknown, TicketPresentation.LegacyUnknown)]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(TicketPresentation.ConfirmedCause, TicketPresentation.LegacyUnknown)]
    [InlineData(TicketPresentation.LegacyUnknown, TicketPresentation.VerifiedResolved)]
    public async Task LegacyUnknown_or_incomplete_diagnosis_is_not_labeled_verified_and_blocks_resolve_when_outcome_ineligible(
        string? causeStatus, string? outcomeStatus)
    {
        var ticket = MakeTicket(TicketId, UserAId, TicketStatus.InProgress);
        var diagnosis = new Diagnosis(Guid.NewGuid(), 1, UserAId, "Legacy bench note", "Checked PSU", DateTimeOffset.UtcNow, causeStatus, outcomeStatus);
        var session = TestSupport.SignedInTechnician(UserAId);
        var api = new ScriptedClaimAndDetailApi { Detail = new TicketDetail(ticket, diagnosis, []) };
        var vm = new TicketDetailViewModel(api, session);

        await vm.LoadCommand.ExecuteAsync(TicketId);
        vm.ResolutionText = "Attempted resolve";

        Assert.False(diagnosis.HasExplicitVerification);
        Assert.False(vm.DiagnosisSummary.StartsWith("Verified", StringComparison.Ordinal));
        Assert.StartsWith("Recorded ", vm.DiagnosisSummary, StringComparison.Ordinal);
        Assert.Contains("legacy status unverified", vm.DiagnosisSummary, StringComparison.Ordinal);
        Assert.Contains(TicketPresentation.LegacyUnrecordedLabel, vm.DiagnosisSummary, StringComparison.Ordinal);

        if (!TicketPresentation.IsResolutionEligibleOutcome(outcomeStatus))
        {
            Assert.False(vm.ResolveCommand.CanExecute(null));
            Assert.Equal(
                "Current verification status is not recorded (legacy). Save a fresh verification with a fixed, workaround, or could-not-reproduce outcome before resolving.",
                vm.ResolveBlockedReason);
        }
    }

    [Fact]
    public async Task Explicit_verification_diagnosis_displays_verified_summary_and_unresolved_keeps_unresolved_reason()
    {
        var ticket = MakeTicket(TicketId, UserAId, TicketStatus.InProgress);
        var unresolved = new Diagnosis(
            Guid.NewGuid(), 1, UserAId, "Fault still reproduces", "Ran thermal test", DateTimeOffset.UtcNow,
            TicketPresentation.ConfirmedCause, TicketPresentation.Unresolved);
        var fixedDiag = new Diagnosis(
            Guid.NewGuid(), 1, UserAId, "Replaced defective fan", "Ran 30-min stress test", DateTimeOffset.UtcNow,
            TicketPresentation.ConfirmedCause, TicketPresentation.VerifiedResolved);
        var session = TestSupport.SignedInTechnician(UserAId);
        var api = new ScriptedClaimAndDetailApi { Detail = new TicketDetail(ticket, unresolved, []) };
        var vm = new TicketDetailViewModel(api, session);

        await vm.LoadCommand.ExecuteAsync(TicketId);
        vm.ResolutionText = "Completed";
        Assert.True(unresolved.HasExplicitVerification);
        Assert.StartsWith("Verified ", vm.DiagnosisSummary, StringComparison.Ordinal);
        Assert.False(vm.ResolveCommand.CanExecute(null));
        Assert.Contains("Still unresolved", vm.ResolveBlockedReason, StringComparison.Ordinal);

        api.Detail = new TicketDetail(ticket, fixedDiag, []);
        await vm.LoadCommand.ExecuteAsync(TicketId);
        vm.ResolutionText = "Completed";
        Assert.True(fixedDiag.HasExplicitVerification);
        Assert.StartsWith("Verified ", vm.DiagnosisSummary, StringComparison.Ordinal);
        Assert.Null(vm.ResolveBlockedReason);
        Assert.True(vm.ResolveCommand.CanExecute(null));
    }

    private static readonly IReadOnlyDictionary<string, string?> UnverifiedAuditPayloads = new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["null"] = null,
        ["empty"] = "",
        ["whitespace"] = "   ",
        ["not-json"] = "not-json",
        ["unknown-keys"] = "{\"secret\":\"private-note\"}",
        ["legacy-pascal"] = "{\"Text\":\"legacy\",\"Evidence\":\"ev\",\"CauseStatus\":\"LegacyUnknown\",\"OutcomeStatus\":\"LegacyUnknown\"}",
        ["legacy-camel"] = "{\"text\":\"legacy\",\"evidence\":\"ev\",\"causeStatus\":\"LegacyUnknown\",\"outcomeStatus\":\"LegacyUnknown\"}",
        ["legacy-outcome"] = "{\"CauseStatus\":\"ConfirmedCause\",\"OutcomeStatus\":\"LegacyUnknown\"}",
        ["legacy-cause"] = "{\"CauseStatus\":\"LegacyUnknown\",\"OutcomeStatus\":\"VerifiedResolved\"}",
        ["non-string-fields"] = "{\"causeStatus\":123,\"outcomeStatus\":true}",
    };

    private static readonly IReadOnlyDictionary<string, string> ExplicitAuditPayloads = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["explicit-pascal"] = "{\"Text\":\"secret text\",\"Evidence\":\"ev\",\"CauseStatus\":\"ConfirmedCause\",\"OutcomeStatus\":\"VerifiedResolved\"}",
        ["explicit-camel"] = "{\"causeStatus\":\"CauseUnconfirmed\",\"outcomeStatus\":\"WorkaroundApplied\"}",
    };

    [Theory]
    [InlineData("null")]
    [InlineData("empty")]
    [InlineData("whitespace")]
    [InlineData("not-json")]
    [InlineData("unknown-keys")]
    [InlineData("legacy-pascal")]
    [InlineData("legacy-camel")]
    [InlineData("legacy-outcome")]
    [InlineData("legacy-cause")]
    [InlineData("non-string-fields")]
    public void Diagnosis_audit_entries_with_null_unparseable_or_LegacyUnknown_render_honestly_without_verified_or_crash(string payloadKey)
    {
        var auditText = UnverifiedAuditPayloads[payloadKey];
        var entry = new HistoryEntry(10, UserAId, "diagnosis", auditText, DateTimeOffset.UtcNow);

        var summary = entry.Summary;

        Assert.Contains(TicketPresentation.LegacyUnrecordedLabel, summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Verified", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Verification", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private-note", summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("explicit-pascal", "Confirmed cause", "Problem fixed")]
    [InlineData("explicit-camel", "Cause not confirmed", "Temporary workaround")]
    public void Diagnosis_audit_entries_with_explicit_statuses_render_honest_labels_without_raw_json(
        string payloadKey, string expectedCauseLabel, string expectedOutcomeLabel)
    {
        var auditText = ExplicitAuditPayloads[payloadKey];
        var entry = new HistoryEntry(11, UserAId, "diagnosis", auditText, DateTimeOffset.UtcNow);

        var summary = entry.Summary;

        Assert.StartsWith("Verification recorded", summary, StringComparison.Ordinal);
        Assert.Contains(expectedCauseLabel, summary, StringComparison.Ordinal);
        Assert.Contains(expectedOutcomeLabel, summary, StringComparison.Ordinal);
        Assert.DoesNotContain("secret text", summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unanswered_diagnosis_reconciliation_ignores_null_and_LegacyUnknown_diagnosis_audit_entries_without_throwing()
    {
        var ticket = MakeTicket(TicketId, UserAId, TicketStatus.InProgress, version: 2);
        var api = new ScriptedClaimAndDetailApi
        {
            Detail = new TicketDetail(ticket, null, []),
            NextSaveDiagnosisResult = ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Timeout)),
        };
        var session = TestSupport.SignedInTechnician(UserAId);
        var detail = new TicketDetailViewModel(api, session);
        await detail.LoadCommand.ExecuteAsync(TicketId);

        detail.CauseStatus = TicketPresentation.ConfirmedCause;
        detail.OutcomeStatus = TicketPresentation.VerifiedResolved;
        detail.DiagnosisText = "Replaced faulty SSD";
        detail.EvidenceText = "SMART self-test passed";
        await detail.SaveDiagnosisCommand.ExecuteAsync(null);
        Assert.True(detail.HasConflict);

        // Reload with null-text, unparseable, and LegacyUnknown diagnosis history entries from the same actor:
        // Reconcile() must not throw and must not falsely mark the unanswered explicit write as landed.
        api.Detail = new TicketDetail(
            ticket,
            null,
            [
                new HistoryEntry(100, UserAId, "diagnosis", null, DateTimeOffset.UtcNow),
                new HistoryEntry(101, UserAId, "diagnosis", "not-json", DateTimeOffset.UtcNow),
                new HistoryEntry(102, UserAId, "diagnosis", "{\"Text\":\"Replaced faulty SSD\",\"Evidence\":\"SMART self-test passed\",\"CauseStatus\":\"LegacyUnknown\",\"OutcomeStatus\":\"LegacyUnknown\"}", DateTimeOffset.UtcNow),
            ]);
        await detail.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal("Replaced faulty SSD", detail.DiagnosisText);
        Assert.Equal("SMART self-test passed", detail.EvidenceText);
        Assert.Null(detail.StatusMessage);
        Assert.Equal(3, detail.History.Count);
        Assert.All(detail.History, h =>
        {
            Assert.Contains(TicketPresentation.LegacyUnrecordedLabel, h.Summary, StringComparison.Ordinal);
            Assert.DoesNotContain("Verified", h.Summary, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData(ApiErrorKind.NotFound, "not_found", "not found or is no longer accessible")]
    [InlineData(ApiErrorKind.Rejected, "already_assigned", "already claimed or assigned")]
    [InlineData(ApiErrorKind.StaleVersion, "stale_version", "changed by someone else")]
    public async Task WorkQueue_Claim_refreshes_queue_clears_idempotency_key_and_shows_expected_error(
        ApiErrorKind kind, string code, string expectedMessageFragment)
    {
        var api = new ScriptedClaimAndDetailApi { Unassigned = [MakeUnassigned(UnassignedId, version: 1)] };
        var session = TestSupport.SignedInTechnician(UserAId);
        var queue = new WorkQueueViewModel(api, session);

        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        Assert.Equal(1, api.UnassignedFetchCount);
        queue.SelectedUnassigned = Assert.Single(queue.UnassignedTickets);

        api.ClaimResults.Enqueue(ApiResult<Ticket>.Fail(new ApiError(kind, Code: code)));
        await queue.ClaimSelectedCommand.ExecuteAsync(null);

        Assert.Equal(2, api.UnassignedFetchCount);
        Assert.Contains(expectedMessageFragment, queue.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // Retry on the same ticket + same ETag must send a NEW idempotency key because the previous key was cleared.
        queue.SelectedUnassigned = Assert.Single(queue.UnassignedTickets);
        api.ClaimResults.Enqueue(ApiResult<Ticket>.Fail(new ApiError(kind, Code: code)));
        await queue.ClaimSelectedCommand.ExecuteAsync(null);

        Assert.Equal(2, api.ClaimKeys.Count);
        Assert.NotEqual(api.ClaimKeys[0], api.ClaimKeys[1]);
    }

    [Theory]
    [InlineData(ApiErrorKind.NotFound, "not_found")]
    [InlineData(ApiErrorKind.Rejected, "already_assigned")]
    [InlineData(ApiErrorKind.StaleVersion, "stale_version")]
    public async Task WorkQueue_Claim_delayed_404_409_412_from_old_session_never_leaks_into_new_session(ApiErrorKind kind, string code)
    {
        var api = new ScriptedClaimAndDetailApi { Unassigned = [MakeUnassigned(UnassignedId, version: 1)] };
        var session = TestSupport.SignedInTechnician(UserAId);
        var queue = new WorkQueueViewModel(api, session);

        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        queue.SelectedUnassigned = Assert.Single(queue.UnassignedTickets);
        var gate = new TaskCompletionSource<ApiResult<Ticket>>(TaskCreationOptions.RunContinuationsAsynchronously);
        api.ClaimGates.Enqueue(gate);
        var staleClaim = queue.ClaimSelectedCommand.ExecuteAsync(null);

        session.SignOut();
        queue.Clear();
        session.SignIn(new LoginResult("tok-b", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(UserBId, ["Technician"]));
        var fetchesBefore = api.UnassignedFetchCount;

        gate.SetResult(ApiResult<Ticket>.Fail(new ApiError(kind, Code: code)));
        await staleClaim;

        Assert.Null(queue.ErrorMessage);
        Assert.False(queue.IsClaiming);
        Assert.Equal(fetchesBefore, api.UnassignedFetchCount);
    }

    [Fact]
    public async Task DemoTicketApi_Claim_enforces_privacy_safe_404_and_authorized_409_and_SaveDiagnosis_enforces_verification_status_required()
    {
        var ct = TestContext.Current.CancellationToken;
        var demo = new DemoTicketApi();

        // Missing ticket -> privacy-safe 404
        var missing = await demo.ClaimAsync(Guid.NewGuid(), "\"1\"", "k-missing", null, ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ApiErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("not_found", missing.Error.Code);

        // Assigned to another technician, non-supervisor -> privacy-safe 404
        demo.AssignToOther(DemoTicketApi.UnassignedTicketId);
        var hidden = await demo.ClaimAsync(DemoTicketApi.UnassignedTicketId, "\"1\"", "k-hidden", null, ct);
        Assert.False(hidden.IsSuccess);
        Assert.Equal(ApiErrorKind.NotFound, hidden.Error!.Kind);
        Assert.Equal("not_found", hidden.Error.Code);

        // Same ticket, Supervisor visibility -> authorized 409 already_assigned
        demo.CallerIsSupervisor = true;
        var visibleToSupervisor = await demo.ClaimAsync(DemoTicketApi.UnassignedTicketId, "\"1\"", "k-sup", null, ct);
        Assert.False(visibleToSupervisor.IsSuccess);
        Assert.Equal(ApiErrorKind.Rejected, visibleToSupervisor.Error!.Kind);
        Assert.Equal("already_assigned", visibleToSupervisor.Error.Code);

        // Ticket assigned to caller themselves -> authorized 409 already_assigned even when not supervisor
        demo.CallerIsSupervisor = false;
        var alreadyMine = await demo.ClaimAsync(DemoTicketApi.AssignedTicketId, "\"1\"", "k-mine", null, ct);
        Assert.False(alreadyMine.IsSuccess);
        Assert.Equal(ApiErrorKind.Rejected, alreadyMine.Error!.Kind);
        Assert.Equal("already_assigned", alreadyMine.Error.Code);

        // SaveDiagnosis with missing causeStatus or outcomeStatus -> 400 verification_status_required
        var missingCause = await demo.SaveDiagnosisAsync(DemoTicketApi.InProgressTicketId, "text", "evidence", "\"1\"", "k-d1", ct, "", TicketPresentation.VerifiedResolved);
        Assert.Equal(ApiErrorKind.Validation, missingCause.Error!.Kind);
        Assert.Equal("verification_status_required", missingCause.Error.Code);
        Assert.Equal("Select a cause status and verification outcome, then submit again.", missingCause.Error.UserMessage);

        var missingOutcome = await demo.SaveDiagnosisAsync(DemoTicketApi.InProgressTicketId, "text", "evidence", "\"1\"", "k-d2", ct, TicketPresentation.ConfirmedCause, "   ");
        Assert.Equal(ApiErrorKind.Validation, missingOutcome.Error!.Kind);
        Assert.Equal("verification_status_required", missingOutcome.Error.Code);
    }

    private sealed class ScriptedClaimAndDetailApi : ITicketApi
    {
        public List<UnassignedTicketSummary> Unassigned { get; set; } = [];
        public TicketDetail? Detail { get; set; }
        public ApiResult<Ticket>? NextSaveDiagnosisResult { get; set; }
        public Queue<ApiResult<Ticket>> ClaimResults { get; } = new();
        public Queue<TaskCompletionSource<ApiResult<Ticket>>> ClaimGates { get; } = new();
        public List<string> ClaimKeys { get; } = [];
        public int UnassignedFetchCount { get; private set; }

        public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct) =>
            Task.FromResult(ApiResult<TicketPage>.Ok(new TicketPage([], null)));

        public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct)
        {
            UnassignedFetchCount++;
            return Task.FromResult(ApiResult<UnassignedTicketPage>.Ok(new UnassignedTicketPage([.. Unassigned], null)));
        }

        public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(ApiResult<TicketDetail>.Ok(Detail ?? new TicketDetail(MakeTicket(id, UserAId), null, [])));

        public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string idempotencyKey, string? note, CancellationToken ct)
        {
            ClaimKeys.Add(idempotencyKey);
            if (ClaimGates.TryDequeue(out var gate))
            {
                return gate.Task;
            }

            return Task.FromResult(ClaimResults.Dequeue());
        }

        public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct, DraftOrigin? origin = null) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string idempotencyKey, string? pendingReason, string? pendingNote, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> SaveDiagnosisAsync(Guid id, string diagnosis, string evidence, string etag, string idempotencyKey, CancellationToken ct, string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) =>
            NextSaveDiagnosisResult is { } next ? Task.FromResult(next) : throw new NotSupportedException();
        public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string resolutionText, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
    }
}
