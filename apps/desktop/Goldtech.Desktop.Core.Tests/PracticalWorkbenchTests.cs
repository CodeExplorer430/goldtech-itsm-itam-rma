using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Composition;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Practical bench workflow unit tests (unassigned claim, honest cause/outcome verification, pending handover, safe portal links).
// Uses demo/stub adapters — not backend integration evidence.
[Trait("Kind", "Mock")]
public class PracticalWorkbenchTests
{
    private static readonly Guid SampleId = new("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Unassigned_queue_loads_and_claim_switches_to_claimed_ticket_in_workspace()
    {
        var demo = new DemoTicketApi();
        var auth = new DemoAuthApi();
        var session = TestSupport.SignedInTechnician();
        var queue = new WorkQueueViewModel(demo, session);
        var detail = new TicketDetailViewModel(demo, session);
        var shell = new ShellViewModel(queue, detail, new LoginViewModel(auth, session), session, auth, "DEMO", "demo");

        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        Assert.True(queue.IsUnassignedMode);
        var unassigned = Assert.Single(queue.UnassignedTickets);
        Assert.Equal(DemoTicketApi.UnassignedTicketId, unassigned.Id);
        Assert.Equal("SCN-008", unassigned.EquipmentReference);
        Assert.Equal("Branch 1", unassigned.Location);
        Assert.False(shell.OpenWorkspaceCommand.CanExecute(null));

        queue.SelectedUnassigned = unassigned;
        Assert.True(queue.CanClaim);

        await queue.ClaimSelectedCommand.ExecuteAsync(null);
        if (detail.LoadCommand.ExecutionTask is { } load)
        {
            await load;
        }

        Assert.True(queue.IsAssignedMode);
        Assert.True(shell.ShowWorkspace);
        Assert.Equal(DemoTicketApi.UnassignedTicketId, detail.Current?.Id);
        Assert.Equal(TicketStatus.Assigned, detail.Current?.Status);
        Assert.Null(queue.ErrorMessage);
    }

    [Fact]
    public async Task Supervisor_can_view_unassigned_queue_but_cannot_claim()
    {
        var demo = new DemoTicketApi();
        var session = TestSupport.SignedInTechnician(DemoTicketApi.TechnicianId, "Supervisor");
        var queue = new WorkQueueViewModel(demo, session);

        Assert.True(queue.CanViewUnassigned);
        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        queue.SelectedUnassigned = Assert.Single(queue.UnassignedTickets);

        Assert.False(queue.CanClaim);
        Assert.False(queue.ClaimSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Claim_conflict_409_already_assigned_reloads_unassigned_queue_cleanly()
    {
        var demo = new DemoTicketApi();
        var session = TestSupport.SignedInTechnician();
        var queue = new WorkQueueViewModel(demo, session);

        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        var target = Assert.Single(queue.UnassignedTickets);
        queue.SelectedUnassigned = target;

        demo.AssignToSelf(target.Id);
        await queue.ClaimSelectedCommand.ExecuteAsync(null);

        Assert.True(queue.IsUnassignedMode);
        Assert.Empty(queue.UnassignedTickets);
        Assert.Contains("already claimed", queue.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Claim_conflict_privacy_safe_404_when_claimed_by_other_technician_reloads_unassigned_queue_cleanly()
    {
        var demo = new DemoTicketApi();
        var session = TestSupport.SignedInTechnician();
        var queue = new WorkQueueViewModel(demo, session);

        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        var target = Assert.Single(queue.UnassignedTickets);
        queue.SelectedUnassigned = target;

        demo.AssignToOther(target.Id);
        await queue.ClaimSelectedCommand.ExecuteAsync(null);

        Assert.True(queue.IsUnassignedMode);
        Assert.Empty(queue.UnassignedTickets);
        Assert.Contains("not found or is no longer accessible", queue.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("already claimed", queue.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Claim_stale_412_reloads_unassigned_queue_and_surfaces_conflict()
    {
        var demo = new DemoTicketApi();
        var session = TestSupport.SignedInTechnician();
        var queue = new WorkQueueViewModel(demo, session);

        await queue.ShowUnassignedCommand.ExecuteAsync(null);
        var target = Assert.Single(queue.UnassignedTickets);
        queue.SelectedUnassigned = target;

        demo.BumpVersion(target.Id);
        await queue.ClaimSelectedCommand.ExecuteAsync(null);

        Assert.True(queue.IsUnassignedMode);
        var refreshed = Assert.Single(queue.UnassignedTickets);
        Assert.Equal(2, refreshed.Version);
        Assert.Contains("changed by someone else", queue.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Honest_verification_allows_resolve_with_unconfirmed_cause_and_blocks_unresolved_outcome()
    {
        var demo = new DemoTicketApi();
        var session = TestSupport.SignedInTechnician();
        var vm = new TicketDetailViewModel(demo, session);
        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);

        // Save with OutcomeStatus = Unresolved -> must block Resolve
        vm.CauseStatus = TicketPresentation.CauseUnconfirmed;
        vm.OutcomeStatus = TicketPresentation.Unresolved;
        vm.DiagnosisText = "Intermittent network drop observed, still troubleshooting";
        vm.EvidenceText = "Ping test showed 30% packet loss after reboot";
        await vm.SaveDiagnosisCommand.ExecuteAsync(null);

        Assert.NotNull(vm.VerifiedDiagnosis);
        Assert.Equal(TicketPresentation.CauseUnconfirmed, vm.VerifiedDiagnosis!.CauseStatus);
        Assert.Equal(TicketPresentation.Unresolved, vm.VerifiedDiagnosis.OutcomeStatus);
        vm.ResolutionText = "Attempted fix";
        Assert.False(vm.ResolveCommand.CanExecute(null));
        Assert.Contains("Still unresolved", vm.ResolveBlockedReason, StringComparison.OrdinalIgnoreCase);

        // Save with CauseUnconfirmed + VerifiedResolved -> must unlock Resolve
        vm.CauseStatus = TicketPresentation.CauseUnconfirmed;
        vm.OutcomeStatus = TicketPresentation.VerifiedResolved;
        vm.DiagnosisText = "Printer came back online after print spooler and network reset";
        vm.EvidenceText = "Printed 3 test pages from 2nd floor workstation with no errors";
        await vm.SaveDiagnosisCommand.ExecuteAsync(null);

        Assert.Equal(TicketPresentation.CauseUnconfirmed, vm.VerifiedDiagnosis!.CauseStatus);
        Assert.Equal(TicketPresentation.VerifiedResolved, vm.VerifiedDiagnosis.OutcomeStatus);
        Assert.Contains("Cause not confirmed", vm.DiagnosisSummary);
        Assert.Contains("Problem fixed", vm.DiagnosisSummary);
        Assert.Null(vm.ResolveBlockedReason);
        Assert.True(vm.ResolveCommand.CanExecute(null));

        await vm.ResolveCommand.ExecuteAsync(null);
        Assert.Equal(TicketStatus.Resolved, vm.Current!.Status);
    }

    [Fact]
    public async Task Set_pending_and_clear_pending_send_if_match_and_idempotency_key_and_update_state()
    {
        var demo = new DemoTicketApi();
        var recorder = new RecordingApi(demo);
        var session = TestSupport.SignedInTechnician();
        var vm = new TicketDetailViewModel(recorder, session);
        await vm.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);

        Assert.False(vm.HasPendingStatus);
        Assert.False(vm.SavePendingCommand.CanExecute(null));

        vm.PendingReason = TicketPresentation.WaitingForParts;
        vm.PendingNote = "Ordered replacement fuser kit from supplier";
        Assert.True(vm.IsPendingDirty);
        Assert.True(vm.SavePendingCommand.CanExecute(null));
        await vm.SavePendingCommand.ExecuteAsync(null);

        Assert.True(vm.HasPendingStatus);
        Assert.Equal(TicketPresentation.WaitingForParts, vm.Current!.PendingReason);
        Assert.Equal("Ordered replacement fuser kit from supplier", vm.Current.PendingNote);
        Assert.Contains("Waiting for parts", vm.PendingSummary);
        Assert.False(vm.IsPendingDirty);
        Assert.Single(recorder.Keys);

        // Clear pending status
        vm.PendingReason = null;
        Assert.Equal(string.Empty, vm.PendingNote);
        Assert.True(vm.SavePendingCommand.CanExecute(null));
        await vm.SavePendingCommand.ExecuteAsync(null);

        Assert.False(vm.HasPendingStatus);
        Assert.Null(vm.Current.PendingReason);
        Assert.Null(vm.Current.PendingNote);
        Assert.Equal(2, recorder.Keys.Count);
        Assert.NotEqual(recorder.Keys[0], recorder.Keys[1]);
    }

    [Fact]
    public async Task HttpTicketApi_sends_unassigned_claim_pending_and_honest_diagnosis_requests()
    {
        var ticketJson = $$"""
            {"id":"{{SampleId}}","requesterId":"{{SampleId}}","reportedBy":"{{SampleId}}","technicianId":"{{SampleId}}","title":"Printer jam","description":"Paper stuck","sourceChannel":"WalkIn",
             "status":"InProgress","version":4,"findings":"","workCycle":1,"verifiedDiagnosisId":null,"createdAt":"2026-11-01T10:00:00+00:00",
             "equipmentReference":"PRN-01","location":"HQ 2F","department":"Ops","pendingReason":"WaitingForParts","pendingNote":"Need roller"}
            """;
        var unassignedJson = $$"""
            {"items":[{"id":"{{SampleId}}","title":"Scanner issue","sourceChannel":"Phone","status":"Open","createdAt":"2026-11-01T09:00:00+00:00","version":1,"equipmentReference":"SCN-2","location":"Branch 2","department":"Front Desk"}],"nextCursor":"c1"}
            """;
        var handler = new StubHandler(r => r.RequestUri!.AbsolutePath.EndsWith("/unassigned", StringComparison.Ordinal)
            ? StubHandler.Json(unassignedJson)
            : StubHandler.Json(ticketJson, etag: "\"4\""));
        var api = new HttpTicketApi(StubHandler.Client(handler));
        var ct = TestContext.Current.CancellationToken;

        var unassigned = await api.GetUnassignedAsync("cur", 20, ct);
        Assert.True(unassigned.IsSuccess);
        Assert.Equal("/api/v1/tickets/unassigned?limit=20&cursor=cur", handler.Requests[0].PathAndQuery);
        var item = Assert.Single(unassigned.Value!.Items);
        Assert.Equal("SCN-2", item.EquipmentReference);
        Assert.Equal("Branch 2", item.Location);
        Assert.Equal("Front Desk", item.Department);

        var claimed = await api.ClaimAsync(SampleId, "\"1\"", "k-claim", "Taking bench job", ct);
        Assert.True(claimed.IsSuccess);
        Assert.Equal($"/api/v1/tickets/{SampleId}/claim", handler.Requests[1].PathAndQuery);
        Assert.Equal("\"1\"", handler.Requests[1].Headers["If-Match"]);
        Assert.Equal("k-claim", handler.Requests[1].Headers["Idempotency-Key"]);
        Assert.Contains("\"note\":\"Taking bench job\"", handler.Requests[1].Body);

        var pending = await api.SetPendingAsync(SampleId, "\"2\"", "k-pend", TicketPresentation.WaitingForParts, "Need roller", ct);
        Assert.True(pending.IsSuccess);
        Assert.Equal($"/api/v1/tickets/{SampleId}/pending", handler.Requests[2].PathAndQuery);
        Assert.Equal("\"2\"", handler.Requests[2].Headers["If-Match"]);
        Assert.Equal("k-pend", handler.Requests[2].Headers["Idempotency-Key"]);
        Assert.Contains("\"pendingReason\":\"WaitingForParts\"", handler.Requests[2].Body);
        Assert.Contains("\"pendingNote\":\"Need roller\"", handler.Requests[2].Body);
        Assert.Equal("PRN-01", pending.Value!.EquipmentReference);
        Assert.Equal("WaitingForParts", pending.Value.PendingReason);

        var diag = await api.SaveDiagnosisAsync(SampleId, "Reset device", "Tested OK", "\"3\"", "k-diag", ct, TicketPresentation.CauseUnconfirmed, TicketPresentation.WorkaroundApplied);
        Assert.True(diag.IsSuccess);
        Assert.Equal($"/api/v1/tickets/{SampleId}/diagnosis", handler.Requests[3].PathAndQuery);
        Assert.Contains("\"causeStatus\":\"CauseUnconfirmed\"", handler.Requests[3].Body);
        Assert.Contains("\"outcomeStatus\":\"WorkaroundApplied\"", handler.Requests[3].Body);
    }

    [Theory]
    [InlineData("https://portal.goldtech.example/", "https://portal.goldtech.example/manual-intake")]
    [InlineData("https://portal.goldtech.example:8443", "https://portal.goldtech.example:8443/manual-intake")]
    [InlineData("http://localhost:5173/", "http://localhost:5173/manual-intake")]
    [InlineData("http://127.0.0.1:8080", "http://127.0.0.1:8080/manual-intake")]
    public void Portal_manual_intake_url_builder_accepts_https_and_loopback_http(string configured, string expected)
    {
        var uri = PortalLinks.TryBuildManualIntakeUri(configured);

        Assert.NotNull(uri);
        Assert.Equal(expected, uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://portal.goldtech.example/")]
    [InlineData("https://portal.goldtech.example/other")]
    [InlineData("https://portal.goldtech.example/?x=1")]
    [InlineData("https://user:pass@portal.goldtech.example/")]
    [InlineData("not a uri")]
    public void Portal_manual_intake_url_builder_rejects_unsafe_or_malformed_uris(string? configured)
    {
        Assert.Null(PortalLinks.TryBuildManualIntakeUri(configured));
    }

    [Fact]
    public void WorkbenchServices_wires_safe_manual_intake_uri_from_api_or_portal_env()
    {
        using var fromApi = WorkbenchServices.Build([], name => name == ApiOptions.EnvironmentVariable ? "https://localhost:7443/" : null);
        Assert.Equal("https://localhost:7443/manual-intake", fromApi.Shell.ManualIntakeUri?.AbsoluteUri);

        using var fromPortal = WorkbenchServices.Build([], name => name switch
        {
            ApiOptions.EnvironmentVariable => "https://localhost:7443/",
            PortalLinks.EnvironmentVariable => "http://localhost:5173/",
            _ => null,
        });
        Assert.Equal("http://localhost:5173/manual-intake", fromPortal.Shell.ManualIntakeUri?.AbsoluteUri);

        using var badPortal = WorkbenchServices.Build([], name => name switch
        {
            ApiOptions.EnvironmentVariable => "https://localhost:7443/",
            PortalLinks.EnvironmentVariable => "javascript:alert(1)",
            _ => null,
        });
        Assert.Null(badPortal.Shell.ManualIntakeUri);
    }
}
