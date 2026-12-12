using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// REAL backend integration (opt-in). Skipped unless GOLDTECH_API_URL, GOLDTECH_IT_PASSWORD and GOLDTECH_IT_TLS_CERT are set.
/// Uses synthetic accounts only. See apps/desktop/docs/evidence.md for the recorded run.
/// </summary>
[Trait("Kind", "Integration")]
public class IntegrationTests(BackendFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(fx.Enabled, "Set GOLDTECH_API_URL, GOLDTECH_IT_PASSWORD and GOLDTECH_IT_TLS_CERT to run against a real backend.");

    private static string Key() => Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Login_identity_wrong_password_and_logout_revocation()
    {
        Require();
        var account = await fx.SignInAsync("it-technician", fx.Password);
        Assert.True(account.User.IsTechnician);

        var wrong = await new HttpAuthApi(fx.NewClient(new SessionState())).LoginAsync("it-technician", "definitely-wrong-password", Ct);
        Assert.Equal(ApiErrorKind.Unauthorized, wrong.Error!.Kind);

        Assert.True((await account.Tickets.ListAsync(null, 10, Ct)).IsSuccess);
        Assert.True((await account.Auth.LogoutAsync(Ct)).IsSuccess);
        var afterLogout = await account.Tickets.ListAsync(null, 10, Ct);
        Assert.Equal(ApiErrorKind.Unauthorized, afterLogout.Error!.Kind);
    }

    [Fact]
    public async Task Technician_queue_lists_only_assigned_tickets_with_paging()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync();

        var page = await fx.Technician.Tickets.ListAsync(null, 100, Ct);

        Assert.True(page.IsSuccess);
        var mine = page.Value!.Items.Single(t => t.Id == id);
        Assert.Equal(fx.Technician.User.Id, mine.TechnicianId);
        Assert.Equal(TicketStatus.Assigned, mine.Status);
        Assert.All(page.Value.Items, t => Assert.Equal(fx.Technician.User.Id, t.TechnicianId));
        var tiny = await fx.Technician.Tickets.ListAsync(null, 1, Ct);
        Assert.Single(tiny.Value!.Items);
    }

    [Fact]
    public async Task Full_workflow_through_the_real_view_models_and_adapter()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync("IT synthetic: full workflow");

        // Sign in through the real LoginViewModel against the real API.
        var session = new SessionState();
        var http = fx.NewClient(session);
        var auth = new HttpAuthApi(http);
        var tickets = new HttpTicketApi(http);
        var login = new LoginViewModel(auth, session) { Username = "it-technician" };
        await login.SignInCommand.ExecuteAsync(fx.Password);
        Assert.True(session.IsSignedIn, login.ErrorMessage);

        var queue = new WorkQueueViewModel(tickets, session);
        var detail = new TicketDetailViewModel(tickets, session);
        await queue.RefreshCommand.ExecuteAsync(null);
        var row = Assert.Single(queue.Tickets, t => t.Id == id);

        await detail.LoadCommand.ExecuteAsync(row.Id);
        Assert.Contains("black screen", detail.ReportedProblem);
        Assert.True(detail.CanStart);

        await detail.StartCommand.ExecuteAsync(null);
        Assert.Null(detail.ErrorMessage);
        Assert.Equal(TicketStatus.InProgress, detail.Current!.Status);

        // Resolve is blocked client-side before any diagnosis exists.
        detail.ResolutionText = "Replaced RAM";
        Assert.False(detail.ResolveCommand.CanExecute(null));

        detail.Findings = "POST code points at memory.";
        await detail.SaveFindingsCommand.ExecuteAsync(null);
        detail.NewWorkLog = "Reseated DIMM slot 1; booted once.";
        await detail.AddWorkLogCommand.ExecuteAsync(null);
        Assert.Null(detail.ErrorMessage);
        Assert.Single(detail.WorkLogs);

        detail.CauseStatus = TicketPresentation.ConfirmedCause;
        detail.OutcomeStatus = TicketPresentation.VerifiedResolved;
        detail.DiagnosisText = "Faulty DIMM in slot 2.";
        detail.EvidenceText = "MemTest86 fails slot 2; slot 1 passes four loops.";
        await detail.SaveDiagnosisCommand.ExecuteAsync(null);
        Assert.NotNull(detail.VerifiedDiagnosis);

        detail.ResolutionText = "Replaced DIMM; verified boot and 4 MemTest loops.";
        Assert.True(detail.ResolveCommand.CanExecute(null));
        await detail.ResolveCommand.ExecuteAsync(null);

        Assert.Null(detail.ErrorMessage);
        Assert.Equal(TicketStatus.Resolved, detail.Current!.Status);
        var actions = detail.History.Select(h => h.Action).ToList();
        Assert.Equal(["create", "assign", "start", "findings", "worklogs", "diagnosis", "resolve"], actions);

        // Server truth, read independently as the technician.
        var truth = await fx.Technician.Tickets.GetDetailAsync(id, Ct);
        Assert.Equal(TicketStatus.Resolved, truth.Value!.Ticket.Status);
        await auth.LogoutAsync(Ct);
    }

    [Fact]
    public async Task Stale_etag_is_rejected_with_stale_version_and_does_not_apply()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync();
        var first = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket;
        Assert.True((await fx.Technician.Tickets.StartAsync(id, first.ETag, Key(), Ct)).IsSuccess);

        var stale = await fx.Technician.Tickets.AddWorkLogAsync(id, "should not be written", first.ETag, Key(), Ct);

        Assert.Equal(ApiErrorKind.StaleVersion, stale.Error!.Kind);
        var history = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.History;
        Assert.DoesNotContain(history, h => h.Text == "should not be written");
    }

    [Fact]
    public async Task Repeated_idempotency_key_replays_instead_of_writing_twice()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync();
        var ticket = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket;
        var start = Key();
        Assert.True((await fx.Technician.Tickets.StartAsync(id, ticket.ETag, start, Ct)).IsSuccess);
        var inProgress = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket;
        var key = Key();

        var one = await fx.Technician.Tickets.AddWorkLogAsync(id, "single entry", inProgress.ETag, key, Ct);
        var two = await fx.Technician.Tickets.AddWorkLogAsync(id, "single entry", inProgress.ETag, key, Ct);

        Assert.True(one.IsSuccess);
        Assert.True(two.IsSuccess, two.Error?.Code);
        Assert.Equal(one.Value!.Version, two.Value!.Version);
        var logs = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.History.Where(h => h.IsWorkLog).ToList();
        Assert.Single(logs);
    }

    [Fact]
    public async Task Resolve_without_a_saved_diagnosis_is_rejected_by_the_server()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync();
        var t = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket;
        await fx.Technician.Tickets.StartAsync(id, t.ETag, Key(), Ct);
        var started = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket;

        var result = await fx.Technician.Tickets.ResolveAsync(id, "claimed fixed", started.ETag, Key(), Ct);

        Assert.Equal(ApiErrorKind.Rejected, result.Error!.Kind);
        Assert.Equal("diagnosis_required", result.Error.Code);
    }

    [Fact]
    public async Task Supervisor_and_requester_cannot_perform_technician_actions()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync();
        var ticket = (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket;

        var asSupervisor = await fx.Supervisor.Tickets.StartAsync(id, ticket.ETag, Key(), Ct);
        var asRequester = await fx.Requester.Tickets.StartAsync(id, ticket.ETag, Key(), Ct);

        Assert.Equal(ApiErrorKind.Forbidden, asSupervisor.Error!.Kind);
        Assert.Equal(ApiErrorKind.Forbidden, asRequester.Error!.Kind);
        Assert.Equal(TicketStatus.Assigned, (await fx.Technician.Tickets.GetDetailAsync(id, Ct)).Value!.Ticket.Status);
    }

    [Fact]
    public async Task Revoked_session_marks_the_shell_expired_and_keeps_unsaved_input()
    {
        Require();
        var id = await fx.CreateAssignedTicketAsync();
        var account = await fx.SignInAsync("it-technician", fx.Password);
        var queue = new WorkQueueViewModel(account.Tickets, account.Session);
        var detail = new TicketDetailViewModel(account.Tickets, account.Session);
        var shell = new ShellViewModel(queue, detail, new LoginViewModel(account.Auth, account.Session), account.Session, account.Auth, string.Empty, "test");
        await detail.LoadCommand.ExecuteAsync(id);
        detail.Findings = "typed before the session died";

        await account.Auth.LogoutAsync(Ct); // revokes the token server-side
        await queue.RefreshCommand.ExecuteAsync(null);

        Assert.True(account.Session.IsExpired);
        Assert.True(shell.ShowLogin);
        Assert.Equal("typed before the session died", detail.Findings);
    }

    [Fact]
    public async Task Disconnected_backend_is_reported_as_a_network_error()
    {
        Require();
        var session = new SessionState();
        using var http = fx.NewClient(session, new Uri("https://127.0.0.1:1/"));

        var result = await new HttpTicketApi(http).ListAsync(null, 10, Ct);

        Assert.Equal(ApiErrorKind.Network, result.Error!.Kind);
    }
}
