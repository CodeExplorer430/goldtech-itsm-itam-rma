using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class PracticalWorkflowTests(PilotFixture f)
{
    private static async Task<JsonElement> Body(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? etag = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-Match", etag);
        return client.SendAsync(request);
    }

    private async Task<(Guid Id, string Username, HttpClient Client)> CreateAccount(
        string[] roles,
        string? displayName = null)
    {
        using var scope = f.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                Assert.True((await roleManager.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);
        }
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var username = $"wf-{Guid.NewGuid():N}";
        var user = new User { Id = Guid.NewGuid(), UserName = username, DisplayName = displayName, Enabled = true };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        Assert.True((await users.AddToRolesAsync(user, roles)).Succeeded);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        db.Sessions.Add(new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SecurityStamp = user.SecurityStamp!,
            TokenHash = SessionAuth.Hash(token),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync();

        var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (user.Id, username, client);
    }

    [Fact]
    public async Task UnassignedQueueIsMinimizedAndClaimIsAtomicWithSingleWinner()
    {
        var (_, _, techA) = await CreateAccount(["Technician"], "Tech Alpha");
        var (techBId, _, techB) = await CreateAccount(["Technician"], "Tech Beta");
        using var _a = techA;
        using var _b = techB;
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var assetAdmin = f.Client(f.AssetAdminId);

        Assert.Equal(HttpStatusCode.Forbidden, (await requester.GetAsync("/api/v1/tickets/unassigned")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await assetAdmin.GetAsync("/api/v1/tickets/unassigned")).StatusCode);

        var secretNarrative = $"Private employee details {Guid.NewGuid():N}";
        var create = await Post(requester, "/api/v1/tickets", new
        {
            title = "Receipt printer offline",
            description = secretNarrative,
            equipmentReference = "EPSON-TM-09",
            location = "Counter 3",
            department = "Sales"
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var ticketId = (await Body(create)).GetProperty("id").GetGuid();
        var openEtag = create.Headers.ETag!.ToString();

        Assert.Equal(HttpStatusCode.NotFound, (await techA.GetAsync($"/api/v1/tickets/{ticketId}")).StatusCode);

        var queueResp = await techA.GetAsync("/api/v1/tickets/unassigned?limit=100");
        Assert.Equal(HttpStatusCode.OK, queueResp.StatusCode);
        var queueBody = await queueResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secretNarrative, queueBody);
        var queueJson = JsonDocument.Parse(queueBody).RootElement;
        var summary = Assert.Single(queueJson.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetGuid() == ticketId);
        var allowedKeys = new[] { "createdAt", "department", "equipmentReference", "id", "location", "sourceChannel", "status", "title", "version" };
        Assert.Equal(allowedKeys, summary.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
        Assert.Equal("EPSON-TM-09", summary.GetProperty("equipmentReference").GetString());
        Assert.Equal("Counter 3", summary.GetProperty("location").GetString());
        Assert.Equal("Sales", summary.GetProperty("department").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, $"/api/v1/tickets/{ticketId}/claim", new { }, openEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(assetAdmin, $"/api/v1/tickets/{ticketId}/claim", new { }, openEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(supervisor, $"/api/v1/tickets/{ticketId}/claim", new { }, openEtag)).StatusCode);

        Assert.Equal((HttpStatusCode)428, (await Post(techA, $"/api/v1/tickets/{ticketId}/claim", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Post(techA, $"/api/v1/tickets/{ticketId}/claim", new { }, "\"999\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(techA, $"/api/v1/tickets/{Guid.NewGuid()}/claim", new { }, "\"1\"")).StatusCode);

        var claimKeyA = Guid.NewGuid().ToString();
        var claimKeyB = Guid.NewGuid().ToString();
        var race = await Task.WhenAll(
            Post(techA, $"/api/v1/tickets/{ticketId}/claim", new { note = "Internal claim note A" }, openEtag, claimKeyA),
            Post(techB, $"/api/v1/tickets/{ticketId}/claim", new { note = "Internal claim note B" }, openEtag, claimKeyB));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.OK);
        var winnerIndex = race[0].StatusCode == HttpStatusCode.OK ? 0 : 1;
        var winnerClient = winnerIndex == 0 ? techA : techB;
        var loserClient = winnerIndex == 0 ? techB : techA;
        var winnerKey = winnerIndex == 0 ? claimKeyA : claimKeyB;
        var loserResp = race[1 - winnerIndex];
        Assert.Contains(loserResp.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.PreconditionFailed });
        Assert.DoesNotContain(secretNarrative, await loserResp.Content.ReadAsStringAsync());

        var winnerTicket = await Body(race[winnerIndex]);
        var assignedEtag = race[winnerIndex].Headers.ETag!.ToString();
        Assert.Equal("Assigned", winnerTicket.GetProperty("status").GetString());
        Assert.Equal(secretNarrative, winnerTicket.GetProperty("description").GetString());

        var afterQueue = await Body(await supervisor.GetAsync("/api/v1/tickets/unassigned?limit=100"));
        Assert.DoesNotContain(afterQueue.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetGuid() == ticketId);

        var takeover = await Post(loserClient, $"/api/v1/tickets/{ticketId}/claim", new { }, assignedEtag);
        Assert.Equal(HttpStatusCode.NotFound, takeover.StatusCode);
        var takeoverText = await takeover.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secretNarrative, takeoverText);
        Assert.Equal("not_found", JsonDocument.Parse(takeoverText).RootElement.GetProperty("code").GetString());

        var versionProbe = await Post(loserClient, $"/api/v1/tickets/{ticketId}/claim", new { }, "\"999\"");
        Assert.Equal(HttpStatusCode.NotFound, versionProbe.StatusCode);
        Assert.Equal("not_found", JsonDocument.Parse(await versionProbe.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());

        var reqHistory = (await Body(await requester.GetAsync($"/api/v1/tickets/{ticketId}/history"))).GetProperty("items").EnumerateArray().ToList();
        var claimEvent = Assert.Single(reqHistory, e => e.GetProperty("action").GetString() == "claim");
        Assert.Equal(JsonValueKind.Null, claimEvent.GetProperty("text").ValueKind);

        var winnerNote = winnerIndex == 0 ? "Internal claim note A" : "Internal claim note B";
        var replayOk = await Post(winnerClient, $"/api/v1/tickets/{ticketId}/claim", new { note = winnerNote }, openEtag, winnerKey);
        Assert.Equal(HttpStatusCode.OK, replayOk.StatusCode);

        var otherTechId = winnerIndex == 0 ? techBId : f.TechnicianId;
        var reassigned = await Post(supervisor, $"/api/v1/tickets/{ticketId}/assign", new { technicianId = otherTechId, text = "Reassign away" }, assignedEtag);
        Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
        var replayDenied = await Post(winnerClient, $"/api/v1/tickets/{ticketId}/claim", new { note = winnerNote }, openEtag, winnerKey);
        Assert.Equal(HttpStatusCode.NotFound, replayDenied.StatusCode);
    }

    [Fact]
    public async Task DiagnosisSupportsHonestRoutineResolutionAndBlocksUnresolved()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);

        async Task<(Guid Id, string Etag)> CreateStartedTicket(string title)
        {
            var created = await Post(requester, "/api/v1/tickets", new { title, description = "Synthetic routine service fixture." });
            var id = (await Body(created)).GetProperty("id").GetGuid();
            var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, created.Headers.ETag!.ToString());
            var started = await Post(tech, $"/api/v1/tickets/{id}/start", new { }, assigned.Headers.ETag!.ToString());
            Assert.Equal(HttpStatusCode.OK, started.StatusCode);
            return (id, started.Headers.ETag!.ToString());
        }

        var (id1, etag1) = await CreateStartedTicket("Printer stopped responding");
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id1}/diagnosis", new
        {
            diagnosis = "Restarted printer",
            evidence = "Test page printed OK",
            causeStatus = "MadeUpStatus",
            outcomeStatus = "VerifiedResolved"
        }, etag1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id1}/diagnosis", new
        {
            diagnosis = "Restarted printer",
            evidence = "",
            causeStatus = "CauseUnconfirmed",
            outcomeStatus = "VerifiedResolved"
        }, etag1)).StatusCode);

        var unresolvedDiag = await Post(tech, $"/api/v1/tickets/{id1}/diagnosis", new
        {
            diagnosis = "Spooler restarted once, issue still recurs intermittently",
            evidence = "Second test print stalled after 2 pages",
            causeStatus = "CauseUnconfirmed",
            outcomeStatus = "Unresolved"
        }, etag1);
        Assert.Equal(HttpStatusCode.OK, unresolvedDiag.StatusCode);
        etag1 = unresolvedDiag.Headers.ETag!.ToString();
        var diagView = await Body(await tech.GetAsync($"/api/v1/tickets/{id1}/diagnosis"));
        Assert.Equal("CauseUnconfirmed", diagView.GetProperty("causeStatus").GetString());
        Assert.Equal("Unresolved", diagView.GetProperty("outcomeStatus").GetString());

        var blocked = await Post(tech, $"/api/v1/tickets/{id1}/resolve", new { text = "Cannot resolve yet" }, etag1);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("diagnosis_required", (await Body(blocked)).GetProperty("code").GetString());

        var verifiedDiag = await Post(tech, $"/api/v1/tickets/{id1}/diagnosis", new
        {
            diagnosis = "Printer power-cycled and print queue cleared; root cause not confirmed",
            evidence = "Printed 3 test pages consecutively with no stall",
            causeStatus = "CauseUnconfirmed",
            outcomeStatus = "VerifiedResolved"
        }, etag1);
        Assert.Equal(HttpStatusCode.OK, verifiedDiag.StatusCode);
        var resolved1 = await Post(tech, $"/api/v1/tickets/{id1}/resolve", new { text = "Printer back online after restart and test print check." }, verifiedDiag.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, resolved1.StatusCode);
        Assert.Equal("Resolved", (await Body(resolved1)).GetProperty("status").GetString());

        var (id2, etag2) = await CreateStartedTicket("New hire monitor setup");
        var setupDiag = await Post(tech, $"/api/v1/tickets/{id2}/diagnosis", new
        {
            diagnosis = "Standard workstation monitor and HDMI setup",
            evidence = "Dual display detected at 1080p, employee confirmed display OK",
            causeStatus = "NotApplicable",
            outcomeStatus = "VerifiedResolved"
        }, etag2);
        Assert.Equal(HttpStatusCode.OK, setupDiag.StatusCode);
        var setupResolved = await Post(tech, $"/api/v1/tickets/{id2}/resolve", new { text = "Workstation monitor setup verified." }, setupDiag.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, setupResolved.StatusCode);

        var (id3, etag3) = await CreateStartedTicket("Legacy 2-field diagnosis compatibility");
        var legacyDiag = await Post(tech, $"/api/v1/tickets/{id3}/diagnosis", new
        {
            diagnosis = "Replaced faulty patch cord",
            evidence = "Link light solid green and ping test passed"
        }, etag3);
        Assert.Equal(HttpStatusCode.BadRequest, legacyDiag.StatusCode);
        Assert.Equal("verification_status_required", (await Body(legacyDiag)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task PendingMetadataRedactsTechnicianNoteForRequesterAndAutoClearsOnResolve()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);

        var created = await Post(requester, "/api/v1/tickets", new { title = "Laptop battery swollen", description = "Battery case lifting slightly." });
        var id = (await Body(created)).GetProperty("id").GetGuid();
        var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, created.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech, $"/api/v1/tickets/{id}/pending", new { pendingReason = "WaitingForParts" }, assigned.Headers.ETag!.ToString())).StatusCode);

        var started = await Post(tech, $"/api/v1/tickets/{id}/start", new { }, assigned.Headers.ETag!.ToString());
        var etag = started.Headers.ETag!.ToString();

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id}/pending", new { pendingReason = "InvalidReason" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id}/pending", new { pendingReason = "WaitingForParts", pendingNote = new string('x', 1001) }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, $"/api/v1/tickets/{id}/pending", new { pendingReason = "WaitingForParts" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(supervisor, $"/api/v1/tickets/{id}/pending", new { pendingReason = "WaitingForParts" }, etag)).StatusCode);

        var setPending = await Post(tech, $"/api/v1/tickets/{id}/pending", new
        {
            pendingReason = "WaitingForParts",
            pendingNote = "Internal tech note: quoted replacement battery model BTY-L45"
        }, etag);
        Assert.Equal(HttpStatusCode.OK, setPending.StatusCode);
        etag = setPending.Headers.ETag!.ToString();
        var techBody = await Body(setPending);
        Assert.Equal("InProgress", techBody.GetProperty("status").GetString());
        Assert.Equal("WaitingForParts", techBody.GetProperty("pendingReason").GetString());
        Assert.Equal("Internal tech note: quoted replacement battery model BTY-L45", techBody.GetProperty("pendingNote").GetString());

        var reqDetail = await Body(await requester.GetAsync($"/api/v1/tickets/{id}"));
        Assert.Equal("WaitingForParts", reqDetail.GetProperty("pendingReason").GetString());
        Assert.Equal(JsonValueKind.Null, reqDetail.GetProperty("pendingNote").ValueKind);

        var reqList = (await Body(await requester.GetAsync("/api/v1/tickets"))).GetProperty("items");
        var reqListItem = Assert.Single(reqList.EnumerateArray(), x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal(JsonValueKind.Null, reqListItem.GetProperty("pendingNote").ValueKind);

        var reqHistory = (await Body(await requester.GetAsync($"/api/v1/tickets/{id}/history"))).GetProperty("items");
        Assert.DoesNotContain(reqHistory.EnumerateArray(), e => e.GetProperty("action").GetString() == "pending");

        var cleared = await Post(tech, $"/api/v1/tickets/{id}/pending", new { pendingReason = (string?)null, pendingNote = "Must be cleared" }, etag);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        etag = cleared.Headers.ETag!.ToString();
        var clearedBody = await Body(cleared);
        Assert.Equal(JsonValueKind.Null, clearedBody.GetProperty("pendingReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, clearedBody.GetProperty("pendingNote").ValueKind);

        var pendingAgain = await Post(tech, $"/api/v1/tickets/{id}/pending", new { pendingReason = "WaitingForEmployee", pendingNote = "Waiting for pickup" }, etag);
        var diag = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Replaced swollen battery", evidence = "New battery charges to 100%, chassis flush", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, pendingAgain.Headers.ETag!.ToString());
        var resolved = await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Battery replaced and verified." }, diag.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        var resolvedBody = await Body(resolved);
        Assert.Equal("Resolved", resolvedBody.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, resolvedBody.GetProperty("pendingReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, resolvedBody.GetProperty("pendingNote").ValueKind);
    }

    [Fact]
    public async Task SupervisorCanHandoverInProgressTicketClearingActiveVerificationWhilePreservingHistory()
    {
        var (tech1Id, _, tech1) = await CreateAccount(["Technician"], "Handover Tech 1");
        var (tech2Id, _, tech2) = await CreateAccount(["Technician"], "Handover Tech 2");
        using var _1 = tech1;
        using var _2 = tech2;
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);

        var created = await Post(requester, "/api/v1/tickets", new { title = "Accounting workstation BSOD", description = "Crashes on boot." });
        var id = (await Body(created)).GetProperty("id").GetGuid();
        var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = tech1Id }, created.Headers.ETag!.ToString());
        var started = await Post(tech1, $"/api/v1/tickets/{id}/start", new { }, assigned.Headers.ETag!.ToString());
        var diag1 = await Post(tech1, $"/api/v1/tickets/{id}/diagnosis", new
        {
            diagnosis = "Suspected RAM stick",
            evidence = "Memtest showed error on slot B",
            causeStatus = "CauseUnconfirmed",
            outcomeStatus = "Unresolved"
        }, started.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, diag1.StatusCode);
        var firstDiagId = (await Body(diag1)).GetProperty("verifiedDiagnosisId").GetGuid();

        var handover = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new
        {
            technicianId = tech2Id,
            text = "Tech 1 out on field visit; handing over bench repair"
        }, diag1.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, handover.StatusCode);
        var handoverBody = await Body(handover);
        Assert.Equal("Assigned", handoverBody.GetProperty("status").GetString());
        Assert.Equal(tech2Id, handoverBody.GetProperty("technicianId").GetGuid());
        Assert.Equal(JsonValueKind.Null, handoverBody.GetProperty("verifiedDiagnosisId").ValueKind);

        Assert.Equal(HttpStatusCode.NotFound, (await tech1.GetAsync($"/api/v1/tickets/{id}")).StatusCode);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            Assert.True(await db.Diagnoses.AnyAsync(d => d.Id == firstDiagId && d.VerifiedBy == tech1Id));
        }

        var started2 = await Post(tech2, $"/api/v1/tickets/{id}/start", new { }, handover.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, started2.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech2, $"/api/v1/tickets/{id}/resolve", new { text = "Too early" }, started2.Headers.ETag!.ToString())).StatusCode);
        var diag2 = await Post(tech2, $"/api/v1/tickets/{id}/diagnosis", new
        {
            diagnosis = "Replaced defective DDR4 module in slot B",
            evidence = "Passed full memory diagnostic and 3 clean reboots",
            causeStatus = "ConfirmedCause",
            outcomeStatus = "VerifiedResolved"
        }, started2.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, diag2.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(tech2, $"/api/v1/tickets/{id}/resolve", new { text = "RAM replaced and verified." }, diag2.Headers.ETag!.ToString())).StatusCode);
    }

    [Fact]
    public async Task MultiRoleItHeadProvisioningAndComposableWorkflow()
    {
        var username = $"ithead-{Guid.NewGuid():N}";
        var displayName = $"Synthetic IT Head {Guid.NewGuid():N}"[..36];
        var apiDll = typeof(Program).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { apiDll, "--provision" }
        };
        start.Environment["ConnectionStrings__Database"] = Environment.GetEnvironmentVariable("ConnectionStrings__Database")!;
        start.Environment["GOLDTECH_PILOT_USERNAME"] = username;
        start.Environment["GOLDTECH_PILOT_PASSWORD"] = PilotFixture.Password;
        start.Environment["GOLDTECH_PILOT_ROLES"] = "Supervisor,Technician,AssetAdmin";
        start.Environment["GOLDTECH_PILOT_DISPLAY_NAME"] = displayName;

        using var process = Process.Start(start)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await stdoutTask;
        var stderrText = await stderrTask;
        Assert.True(process.ExitCode == 0, $"Provision failed: {stderrText}");

        // Use a fresh host so this sign-in stays outside the shared fixture's 10/min login rate-limit window.
        using var isolatedApp = f.WithWebHostBuilder(_ => { });
        using var itHead = isolatedApp.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        var login = await itHead.PostAsJsonAsync("/api/v1/auth/login", new { username, password = PilotFixture.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await Body(login)).GetProperty("accessToken").GetString()!;
        itHead.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var me = await Body(await itHead.GetAsync("/api/v1/auth/me"));
        var itHeadId = Guid.Parse(me.GetProperty("id").GetString()!);
        var roles = me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).OrderBy(r => r).ToArray();
        Assert.Equal(["AssetAdmin", "Supervisor", "Technician"], roles);

        var dir = await Body(await itHead.GetAsync($"/api/v1/directory/technicians?q={Uri.EscapeDataString(displayName)}"));
        var entry = Assert.Single(dir.GetProperty("items").EnumerateArray());
        Assert.Equal(itHeadId, entry.GetProperty("id").GetGuid());
        Assert.Equal(displayName, entry.GetProperty("displayName").GetString());

        var created = await Post(itHead, "/api/v1/tickets", new
        {
            title = "Server room UPS beep",
            description = "Walk-in report from facilities",
            sourceChannel = "WalkIn",
            requesterId = f.RequesterId
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ticketId = (await Body(created)).GetProperty("id").GetGuid();

        var assigned = await Post(itHead, $"/api/v1/tickets/{ticketId}/assign", new { technicianId = itHeadId, text = "Handling personally" }, created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        var started = await Post(itHead, $"/api/v1/tickets/{ticketId}/start", new { }, assigned.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var diag = await Post(itHead, $"/api/v1/tickets/{ticketId}/diagnosis", new
        {
            diagnosis = "Reset UPS breaker and tested battery load",
            evidence = "UPS green indicator steady at 42% load for 15 minutes",
            causeStatus = "NotApplicable",
            outcomeStatus = "VerifiedResolved"
        }, started.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, diag.StatusCode);
        var resolved = await Post(itHead, $"/api/v1/tickets/{ticketId}/resolve", new { text = "UPS reset and load-tested." }, diag.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
    }

    [Fact]
    public async Task MissingVerificationStatusesCannotSilentlyAssertAConfirmedFix()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var created = await Post(requester, "/api/v1/tickets", new { title = "Synthetic printer", description = "Intermittent paper feed." });
        var id = (await Body(created)).GetProperty("id").GetGuid();
        var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, created.Headers.ETag!.ToString());
        var started = await Post(tech, $"/api/v1/tickets/{id}/start", new { }, assigned.Headers.ETag!.ToString());
        var etag = started.Headers.ETag!.ToString();

        var legacy = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Paper feed checked", evidence = "One page printed." }, etag);
        Assert.Equal(HttpStatusCode.BadRequest, legacy.StatusCode);
        var problem = await Body(legacy);
        Assert.Equal("verification_status_required", problem.GetProperty("code").GetString());
        Assert.Contains("select", problem.GetProperty("detail").GetString()!, StringComparison.OrdinalIgnoreCase);
        var current = await tech.GetAsync($"/api/v1/tickets/{id}");
        Assert.Equal(etag, current.Headers.ETag!.ToString());
        Assert.Equal(JsonValueKind.Null, (await Body(current)).GetProperty("verifiedDiagnosisId").ValueKind);
    }

    [Fact]
    public async Task ClaimDoesNotDiscloseInaccessibleAssignedTickets()
    {
        var (_, _, otherTech) = await CreateAccount(["Technician"]);
        using (otherTech)
        using (var requester = f.Client(f.RequesterId))
        using (var supervisor = f.Client(f.SupervisorId))
        {
            var created = await Post(requester, "/api/v1/tickets", new { title = "Synthetic private ticket", description = "Private request" });
            var id = (await Body(created)).GetProperty("id").GetGuid();
            var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, created.Headers.ETag!.ToString());
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
            var hidden = await Post(otherTech, $"/api/v1/tickets/{id}/claim", new { }, "\"999\"");
            var absent = await Post(otherTech, $"/api/v1/tickets/{Guid.NewGuid()}/claim", new { }, "\"999\"");
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            Assert.Equal(absent.StatusCode, hidden.StatusCode);
            Assert.Equal((await Body(absent)).GetProperty("code").GetString(), (await Body(hidden)).GetProperty("code").GetString());
            Assert.Null(hidden.Headers.ETag);
        }
    }

}
