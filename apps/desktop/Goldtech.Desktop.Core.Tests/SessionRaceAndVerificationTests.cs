using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Rma;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Deterministic TaskCompletionSource tests for session-generation isolation and explicit verification rules (no sleeps, no network).
[Trait("Kind", "Mock")]
public partial class SessionRaceAndVerificationTests
{
    private static readonly Guid UserAId = new("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid UserBId = new("bbbbbbbb-0000-4000-8000-000000000002");
    private static readonly Guid TicketAId = new("11111111-0000-4000-8000-000000000001");
    private static readonly Guid TicketBId = new("22222222-0000-4000-8000-000000000002");
    private static readonly Guid UnassignedAId = new("33333333-0000-4000-8000-000000000003");
    private static readonly Guid UnassignedBId = new("44444444-0000-4000-8000-000000000004");

    private static Ticket MakeTicket(Guid id, Guid? techId, string title, TicketStatus status = TicketStatus.Assigned, long version = 2) =>
        new(id, Guid.Empty, Guid.Empty, techId, title, "Problem description", "Web", status, version, string.Empty, 1, null, DateTimeOffset.UtcNow, $"\"{version}\"");

    private static UnassignedTicketSummary MakeUnassigned(Guid id, string title, long version = 1) =>
        new(id, title, "Web", TicketStatus.Open, DateTimeOffset.UtcNow, version, "EQ-1", "HQ", "IT");

    private static void SignIn(SessionState session, Guid userId, string token) =>
        session.SignIn(new LoginResult(token, DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(userId, ["Technician"]));

    private static TaskCompletionSource<ApiResult<T>> Gate<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task<(TaskClaim Claim, TaskCompletionSource<ApiResult<Ticket>> Gate)> StartInFlightClaimAsync(
        ControlledTicketApi api, WorkQueueViewModel queue, Guid? unassignedId = null)
    {
        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        queue.SelectedUnassigned = unassignedId is { } id
            ? queue.UnassignedTickets.First(t => t.Id == id)
            : Assert.Single(queue.UnassignedTickets);
        var gate = Gate<Ticket>();
        api.ClaimGates.Enqueue(gate);
        var task = queue.ClaimSelectedCommand.ExecuteAsync(null);
        return (new TaskClaim(task), gate);
    }

    private sealed record TaskClaim(Task Task);

    [Fact]
    public void SessionState_generation_increments_on_every_boundary_and_ReportExpiredIfCurrent_is_atomic()
    {
        var session = new SessionState();
        var g0 = session.Generation;
        Assert.False(session.IsCurrentSession(g0));

        session.SetPendingToken("pending");
        var g1 = session.Generation;
        Assert.True(g1 > g0);

        SignIn(session, UserAId, "tok-a1");
        var g2 = session.Generation;
        Assert.True(g2 > g1);
        Assert.True(session.IsCurrentSession(g2));
        Assert.False(session.IsCurrentSession(g1));

        session.SignOut();
        var g3 = session.Generation;
        Assert.True(g3 > g2);
        Assert.False(session.IsCurrentSession(g2));

        SignIn(session, UserAId, "tok-a2");
        var g4 = session.Generation;
        Assert.True(g4 > g3);
        Assert.True(session.IsCurrentSession(g4));
        Assert.False(session.IsCurrentSession(g2));

        Assert.False(session.ReportExpiredIfCurrent(g2));
        Assert.False(session.IsExpired);
        Assert.True(session.IsSignedIn);
        Assert.Equal(g4, session.Generation);

        Assert.True(session.ReportExpiredIfCurrent(g4));
        var g5 = session.Generation;
        Assert.True(g5 > g4);
        Assert.True(session.IsExpired);
        Assert.False(session.IsSignedIn);
        Assert.False(session.ReportExpiredIfCurrent(g4));
        Assert.Equal(g5, session.Generation);
    }

    [Fact]
    public async Task Scenario1_User_A_logout_during_in_flight_claim_discards_delayed_success_and_keeps_queue_empty()
    {
        var api = new ControlledTicketApi { Unassigned = [MakeUnassigned(UnassignedAId, "Scanner issue")] };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var claimedEvents = 0;
        queue.TicketClaimed += (_, _) => claimedEvents++;

        var (claim, gate) = await StartInFlightClaimAsync(api, queue);
        Assert.True(queue.IsClaiming);

        session.SignOut();
        queue.Clear();

        Assert.True(api.ClaimTokens.Single().IsCancellationRequested);
        Assert.False(queue.IsClaiming);

        gate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "Scanner issue")));
        await claim.Task;

        Assert.Empty(queue.Tickets);
        Assert.Empty(queue.UnassignedTickets);
        Assert.Null(queue.SelectedTicket);
        Assert.Null(queue.StatusMessage);
        Assert.Null(queue.ErrorMessage);
        Assert.Equal(0, claimedEvents);
        Assert.False(queue.IsClaiming);
    }

    [Fact]
    public async Task Scenario2_User_B_login_before_User_A_delayed_claim_leaves_User_B_queue_selection_and_workspace_untouched()
    {
        var api = new ControlledTicketApi
        {
            Unassigned = [MakeUnassigned(UnassignedAId, "User A claiming job")],
            Assigned = [MakeTicket(TicketBId, UserBId, "User B assigned job")],
        };
        var auth = new DemoAuthApi();
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var detail = new TicketDetailViewModel(api, session);
        var shell = new ShellViewModel(queue, detail, new LoginViewModel(auth, session), session, auth, "DEMO", "demo");

        var (claimA, gate) = await StartInFlightClaimAsync(api, queue);

        await shell.SignOutCommand.ExecuteAsync(null);
        SignIn(session, UserBId, "tok-b");
        await queue.RefreshCommand.ExecuteAsync(null);
        queue.SelectedTicket = Assert.Single(queue.Tickets);
        if (detail.LoadCommand.ExecutionTask is { } loadB)
        {
            await loadB;
        }

        gate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "User A claiming job")));
        await claimA.Task;

        Assert.True(shell.ShowQueue);
        Assert.Equal([TicketBId], queue.Tickets.Select(t => t.Id));
        Assert.Equal(TicketBId, queue.SelectedTicket?.Id);
        Assert.Equal(TicketBId, detail.Current?.Id);
        Assert.Null(queue.StatusMessage);
        Assert.Null(queue.ErrorMessage);
    }

    [Fact]
    public async Task Scenario3_Same_user_logout_and_relogin_rejects_stale_claim_by_distinct_generation()
    {
        var api = new ControlledTicketApi
        {
            Unassigned = [MakeUnassigned(UnassignedAId, "Old session claim")],
            Assigned = [MakeTicket(TicketAId, UserAId, "Fresh session ticket")],
        };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a-1");
        var gen1 = session.Generation;
        var queue = new WorkQueueViewModel(api, session);
        var claimedEvents = 0;
        queue.TicketClaimed += (_, _) => claimedEvents++;

        var (staleClaim, gate) = await StartInFlightClaimAsync(api, queue);

        session.SignOut();
        queue.Clear();
        SignIn(session, UserAId, "tok-a-1");
        Assert.NotEqual(gen1, session.Generation);
        await queue.RefreshCommand.ExecuteAsync(null);

        gate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "Old session claim")));
        await staleClaim.Task;

        Assert.Equal(0, claimedEvents);
        Assert.Equal([TicketAId], queue.Tickets.Select(t => t.Id));
        Assert.Null(queue.StatusMessage);
    }

    [Fact]
    public async Task Scenario4_Delayed_claim_200_OK_fires_no_TicketClaimed_event_no_navigation_and_no_leaked_ticket()
    {
        var api = new ControlledTicketApi { Unassigned = [MakeUnassigned(UnassignedAId, "Leaked ticket candidate")] };
        var auth = new DemoAuthApi();
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var detail = new TicketDetailViewModel(api, session);
        var shell = new ShellViewModel(queue, detail, new LoginViewModel(auth, session), session, auth, "DEMO", "demo");
        var claimedCount = 0;
        queue.TicketClaimed += (_, _) => claimedCount++;

        var (claim, gate) = await StartInFlightClaimAsync(api, queue);

        await shell.SignOutCommand.ExecuteAsync(null);
        SignIn(session, UserBId, "tok-b");
        await queue.RefreshCommand.ExecuteAsync(null);

        gate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "Leaked ticket candidate")));
        await claim.Task;

        Assert.Equal(0, claimedCount);
        Assert.True(shell.ShowQueue);
        Assert.False(shell.ShowWorkspace);
        Assert.Empty(queue.Tickets);
        Assert.Null(detail.Current);
    }

    [Fact]
    public async Task Scenario5_Delayed_401_from_Session_A_never_expires_Session_B_across_all_viewmodels()
    {
        var api = new ControlledTicketApi { Unassigned = [MakeUnassigned(UnassignedAId, "Job A")] };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var detail = new TicketDetailViewModel(api, session);

        var (claim, claim401) = await StartInFlightClaimAsync(api, queue);
        var detail401 = Gate<TicketDetail>();
        api.DetailGates.Enqueue(detail401);
        var detailTask = detail.LoadCommand.ExecuteAsync(TicketAId);

        session.SignOut();
        queue.Clear();
        detail.Clear();
        SignIn(session, UserBId, "tok-b");
        var genB = session.Generation;

        claim401.SetResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Unauthorized, "c-401-claim")));
        detail401.SetResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Unauthorized, "c-401-detail")));
        await Task.WhenAll(claim.Task, detailTask);

        Assert.True(session.IsSignedIn);
        Assert.False(session.IsExpired);
        Assert.Equal(genB, session.Generation);
        Assert.Equal(UserBId, session.User?.Id);
        Assert.Null(queue.ErrorMessage);
        Assert.Null(detail.ErrorMessage);
    }

    [Fact]
    public async Task Scenario6_Delayed_500_and_network_errors_from_Session_A_never_surface_in_Session_B()
    {
        var api = new ControlledTicketApi { Unassigned = [MakeUnassigned(UnassignedAId, "Job A")] };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var detail = new TicketDetailViewModel(api, session);

        var (claim, claim500) = await StartInFlightClaimAsync(api, queue);
        var detailNet = Gate<TicketDetail>();
        api.DetailGates.Enqueue(detailNet);
        var detailTask = detail.LoadCommand.ExecuteAsync(TicketAId);

        session.SignOut();
        queue.Clear();
        detail.Clear();
        SignIn(session, UserBId, "tok-b");

        claim500.SetResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Server, "c-500")));
        detailNet.SetResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Network, "c-net")));
        await Task.WhenAll(claim.Task, detailTask);

        Assert.Null(queue.ErrorMessage);
        Assert.Null(detail.ErrorMessage);
        Assert.False(detail.HasConflict);
    }

    [Fact]
    public async Task Scenario7_Stale_finally_from_Session_A_never_clears_Session_B_active_IsClaiming_or_IsLoading()
    {
        var api = new ControlledTicketApi { Unassigned = [MakeUnassigned(UnassignedAId, "Job A"), MakeUnassigned(UnassignedBId, "Job B")] };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var detail = new TicketDetailViewModel(api, session);

        var (claimA, claimAGate) = await StartInFlightClaimAsync(api, queue, UnassignedAId);
        var loadAGate = Gate<TicketDetail>();
        api.DetailGates.Enqueue(loadAGate);
        var loadATask = detail.LoadCommand.ExecuteAsync(TicketAId);
        Assert.True(queue.IsClaiming);
        Assert.True(detail.IsLoading);

        session.SignOut();
        queue.Clear();
        detail.Clear();
        SignIn(session, UserBId, "tok-b");

        var (claimB, claimBGate) = await StartInFlightClaimAsync(api, queue, UnassignedBId);
        var loadBGate = Gate<TicketDetail>();
        api.DetailGates.Enqueue(loadBGate);
        var loadBTask = detail.LoadCommand.ExecuteAsync(TicketBId);
        Assert.True(queue.IsClaiming);
        Assert.True(detail.IsLoading);

        claimAGate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "Job A")));
        loadAGate.SetResult(ApiResult<TicketDetail>.Ok(new TicketDetail(MakeTicket(TicketAId, UserAId, "Ticket A"), null, [])));
        await Task.WhenAll(claimA.Task, loadATask);

        Assert.True(queue.IsClaiming);
        Assert.True(detail.IsLoading);

        claimBGate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedBId, UserBId, "Job B")));
        loadBGate.SetResult(ApiResult<TicketDetail>.Ok(new TicketDetail(MakeTicket(TicketBId, UserBId, "Ticket B"), null, [])));
        await Task.WhenAll(claimB.Task, loadBTask);

        Assert.False(queue.IsClaiming);
        Assert.False(detail.IsLoading);
        Assert.Equal([UnassignedBId], queue.Tickets.Select(t => t.Id));
        Assert.Equal(TicketBId, detail.Current?.Id);
    }

    [Fact]
    public async Task Scenario8_Cancellation_race_where_ClaimAsync_returns_result_concurrently_with_Clear_and_SignOut()
    {
        var api = new ControlledTicketApi { Unassigned = [MakeUnassigned(UnassignedAId, "Race job")] };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var queue = new WorkQueueViewModel(api, session);
        var claimed = 0;
        queue.TicketClaimed += (_, _) => claimed++;

        var (claim, gate) = await StartInFlightClaimAsync(api, queue);
        var claimToken = Assert.Single(api.ClaimTokens);
        using var reg = claimToken.Register(() => gate.TrySetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "Race job"))));

        queue.Clear();
        session.SignOut();
        await claim.Task;

        Assert.True(claimToken.IsCancellationRequested);
        Assert.Equal(0, claimed);
        Assert.Empty(queue.Tickets);
        Assert.Empty(queue.UnassignedTickets);
        Assert.Null(queue.StatusMessage);
        Assert.False(queue.IsClaiming);
    }

    [Fact]
    public async Task Scenario9_Session_revocation_ReportExpired_then_relogin_discards_prior_in_flight_responses()
    {
        var api = new ControlledTicketApi
        {
            Unassigned = [MakeUnassigned(UnassignedAId, "Revoked claim")],
            Assigned = [MakeTicket(TicketAId, UserAId, "Post-relogin ticket")],
        };
        var session = new SessionState();
        SignIn(session, UserAId, "tok-old");
        var queue = new WorkQueueViewModel(api, session);
        var claimed = 0;
        queue.TicketClaimed += (_, _) => claimed++;

        var (claim, gate) = await StartInFlightClaimAsync(api, queue);

        session.ReportExpired();
        SignIn(session, UserAId, "tok-new");
        await queue.ShowAssignedCommand.ExecuteAsync(null);

        gate.SetResult(ApiResult<Ticket>.Ok(MakeTicket(UnassignedAId, UserAId, "Revoked claim")));
        await claim.Task;

        Assert.Equal(0, claimed);
        Assert.Equal([TicketAId], queue.Tickets.Select(t => t.Id));
        Assert.True(session.IsSignedIn);
        Assert.Null(queue.StatusMessage);
    }

    [Fact]
    public async Task Scenario10a_Explicit_diagnosis_selection_starts_null_blocks_save_until_both_selected_and_resets_after_save()
    {
        var vm = new TicketDetailViewModel(new DemoTicketApi(), TestSupport.SignedInTechnician());
        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);

        Assert.Null(vm.CauseStatus);
        Assert.Null(vm.OutcomeStatus);
        Assert.Null(TicketDetailViewModel.CauseStatusOptions[0].Value);
        Assert.Null(TicketDetailViewModel.OutcomeStatusOptions[0].Value);

        vm.DiagnosisText = "Replaced swollen capacitor on board";
        vm.EvidenceText = "Voltage rail stabilized at 12.02V under load";
        Assert.False(vm.SaveDiagnosisCommand.CanExecute(null));

        vm.CauseStatus = TicketPresentation.ConfirmedCause;
        Assert.False(vm.SaveDiagnosisCommand.CanExecute(null));

        vm.CauseStatus = null;
        vm.OutcomeStatus = TicketPresentation.VerifiedResolved;
        Assert.False(vm.SaveDiagnosisCommand.CanExecute(null));

        vm.CauseStatus = "LegacyUnknown";
        Assert.False(vm.SaveDiagnosisCommand.CanExecute(null));

        vm.CauseStatus = TicketPresentation.ConfirmedCause;
        vm.OutcomeStatus = TicketPresentation.VerifiedResolved;
        Assert.True(vm.SaveDiagnosisCommand.CanExecute(null));

        await vm.SaveDiagnosisCommand.ExecuteAsync(null);
        Assert.NotNull(vm.VerifiedDiagnosis);
        Assert.Null(vm.CauseStatus);
        Assert.Null(vm.OutcomeStatus);
        Assert.False(vm.SaveDiagnosisCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("LegacyUnknown")]
    [InlineData("Unknown")]
    [InlineData("Unspecified")]
    [InlineData("Unresolved")]
    public async Task Scenario10b_Legacy_or_unknown_server_outcome_blocks_Resolve_and_displays_honestly(string? serverOutcome)
    {
        Assert.False(TicketPresentation.IsResolutionEligibleOutcome(serverOutcome));
        var legacyCause = serverOutcome == TicketPresentation.Unresolved ? TicketPresentation.ConfirmedCause : serverOutcome;
        var ticket = MakeTicket(TicketAId, UserAId, "Legacy ticket", TicketStatus.InProgress);
        var diagnosis = new Diagnosis(Guid.NewGuid(), 1, UserAId, "Older note", "Checked PSU", DateTimeOffset.UtcNow, legacyCause, serverOutcome);
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");
        var vm = new TicketDetailViewModel(new ControlledTicketApi { FixedDetail = new TicketDetail(ticket, diagnosis, []) }, session);

        await vm.LoadCommand.ExecuteAsync(TicketAId);
        vm.ResolutionText = "Attempted resolve";

        Assert.False(vm.ResolveCommand.CanExecute(null));
        Assert.NotNull(vm.ResolveBlockedReason);
        if (serverOutcome != TicketPresentation.Unresolved)
        {
            Assert.Equal(TicketPresentation.LegacyUnrecordedLabel, diagnosis.CauseStatusLabel);
            Assert.Equal(TicketPresentation.LegacyUnrecordedLabel, diagnosis.OutcomeStatusLabel);
            Assert.Contains(TicketPresentation.LegacyUnrecordedLabel, vm.DiagnosisSummary);
            Assert.DoesNotContain("Confirmed cause", vm.DiagnosisSummary);
            Assert.DoesNotContain("Problem fixed", vm.DiagnosisSummary);
        }
    }

    [Theory]
    [InlineData(TicketPresentation.VerifiedResolved)]
    [InlineData(TicketPresentation.WorkaroundApplied)]
    [InlineData(TicketPresentation.NotReproduced)]
    public void Allowlist_accepts_only_the_three_resolution_eligible_outcomes(string eligibleOutcome) =>
        Assert.True(TicketPresentation.IsResolutionEligibleOutcome(eligibleOutcome));

    [Fact]
    public async Task Delayed_401_in_Asset_and_RMA_viewmodels_never_expires_a_newer_session()
    {
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a");

        var assetGate = Gate<AssetListPage>();
        var assetVm = new AssetRepairViewModel(new GatedAssetListApi(assetGate), session);
        var assetLoad = assetVm.LoadAssetsCommand.ExecuteAsync(null);

        var rmaGate = Gate<RmaCaseList>();
        var rmaVm = new RmaWorkbenchViewModel(new GatedRmaListApi(rmaGate), isDemo: false, session);
        var rmaLoad = rmaVm.RefreshCommand.ExecuteAsync(null);

        session.SignOut();
        SignIn(session, UserBId, "tok-b");
        var genB = session.Generation;

        assetGate.SetResult(ApiResult<AssetListPage>.Fail(new ApiError(ApiErrorKind.Unauthorized)));
        rmaGate.SetResult(ApiResult<RmaCaseList>.Fail(new ApiError(ApiErrorKind.Unauthorized)));
        await Task.WhenAll(assetLoad, rmaLoad);

        Assert.True(session.IsSignedIn);
        Assert.False(session.IsExpired);
        Assert.Equal(genB, session.Generation);
        Assert.Null(assetVm.ErrorMessage);
        Assert.Null(rmaVm.ListMessage);
    }
}
