using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class AccountAdministrationTests(PilotFixture f)
{
    private const string StrongPasswordA = "Goldtech!Meadow2026#Pine";
    private const string StrongPasswordB = "Goldtech!Harbor2026#Cedar";
    private const string StrongPasswordC = "Goldtech!Summit2026#River";

    private async Task<(Guid UserId, string Username, HttpClient Client)> CreateAuthenticatedAccountAsync(
        string[] roles, bool isProtected = false, DateTimeOffset? reauthAt = null, DateTimeOffset? expiresAt = null)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roleMgr = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var r in AccountRoles.AllRoles)
            if (!await roleMgr.RoleExistsAsync(r))
                Assert.True((await roleMgr.CreateAsync(new IdentityRole<Guid>(r))).Succeeded);

        var username = $"acc-{Guid.NewGuid():N}@goldtech.example";
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = username,
            DisplayName = "Synthetic Account User",
            Department = "Operations",
            AccessCategory = "Employee",
            AccessExpiresAt = expiresAt,
            IsProtected = isProtected,
            PendingActivation = false,
            AccountVersion = 1
        };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        Assert.True((await users.AddToRolesAsync(user, roles)).Succeeded);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.Sessions.Add(new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SecurityStamp = user.SecurityStamp!,
            TokenHash = SessionAuth.Hash(token),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(4),
            ReauthenticatedAt = reauthAt ?? DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (user.Id, username, client);
    }

    private static HttpRequestMessage WithIfMatch(HttpMethod method, string path, string etag, object? body = null)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.TryAddWithoutValidation("If-Match", etag);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    [Fact]
    public void EfModelSnapshotHasNoPendingModelChanges()
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task EndToEndAccountLifecycle_ProvisionActivateChangePasswordRecoverAndOffboard()
    {
        var (adminId, _, adminClient) = await CreateAuthenticatedAccountAsync([AccountRoles.AccountAdminRole]);
        var newUsername = $"emp-{Guid.NewGuid():N}@goldtech.example";

        // 1. Provision fictional employee -> PendingActivation = true, returns single-use activation code (no-store).
        var createRes = await adminClient.PostAsJsonAsync("/api/v1/accounts", new
        {
            username = newUsername,
            displayName = "Fictional Employee",
            department = "Accounting",
            supportedOrganization = "Goldtech",
            site = "Main Office",
            accessCategory = "Employee",
            roles = new[] { "Requester" }
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        Assert.Equal("no-store", createRes.Headers.CacheControl?.ToString());
        var created = await ReadJsonAsync(createRes);
        var empId = created.GetProperty("account").GetProperty("id").GetGuid();
        var activationCode = created.GetProperty("activationCode").GetString()!;
        Assert.True(created.GetProperty("account").GetProperty("pendingActivation").GetBoolean());
        Assert.True(activationCode.Length >= 40);

        // Verify activation secret was NEVER stored in Commands table or SecurityEvents.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            Assert.False(await db.Commands.AnyAsync(c => c.Response.Contains(activationCode)));
            Assert.False(await db.SecurityEvents.AnyAsync(e => e.Detail != null && e.Detail.Contains(activationCode)));
        }

        // 2. Ordinary login fails while PendingActivation = true; wrong-purpose reset endpoint rejects activation code.
        using var anon = f.Client();
        var earlyLogin = await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = newUsername, password = StrongPasswordA });
        Assert.Equal(HttpStatusCode.Unauthorized, earlyLogin.StatusCode);
        var wrongPurpose = await anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = newUsername, code = activationCode, newPassword = StrongPasswordA });
        Assert.Equal(HttpStatusCode.BadRequest, wrongPurpose.StatusCode);

        // 3. Employee activates on /api/v1/auth/activate (short/weak password rejected; valid 15+ char succeeds).
        var weakActivate = await anon.PostAsJsonAsync("/api/v1/auth/activate", new { username = newUsername, code = activationCode, newPassword = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, weakActivate.StatusCode);
        var okActivate = await anon.PostAsJsonAsync("/api/v1/auth/activate", new { username = newUsername, code = activationCode, newPassword = StrongPasswordA });
        Assert.Equal(HttpStatusCode.NoContent, okActivate.StatusCode);
        // Replay fails closed.
        var replayActivate = await anon.PostAsJsonAsync("/api/v1/auth/activate", new { username = newUsername, code = activationCode, newPassword = StrongPasswordB });
        Assert.Equal(HttpStatusCode.BadRequest, replayActivate.StatusCode);

        // 4. Employee signs in (two sessions), checks enriched /auth/me, creates support ticket.
        var login1 = await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = newUsername, password = StrongPasswordA });
        Assert.Equal(HttpStatusCode.OK, login1.StatusCode);
        var tok1 = (await ReadJsonAsync(login1)).GetProperty("accessToken").GetString()!;
        var login2 = await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = newUsername, password = StrongPasswordA });
        var tok2 = (await ReadJsonAsync(login2)).GetProperty("accessToken").GetString()!;

        using var emp1 = f.Client();
        emp1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok1);
        using var emp2 = f.Client();
        emp2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok2);

        var me = await ReadJsonAsync(await emp1.GetAsync("/api/v1/auth/me"));
        Assert.Equal(newUsername, me.GetProperty("username").GetString());
        Assert.Equal("Fictional Employee", me.GetProperty("displayName").GetString());

        var ticketReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tickets")
        {
            Content = JsonContent.Create(new { title = "Printer paper jam", description = "Accounting printer tray 2", sourceChannel = "Web" })
        };
        ticketReq.Headers.TryAddWithoutValidation("Idempotency-Key", $"acc-t-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, (await emp1.SendAsync(ticketReq)).StatusCode);

        // 5. Self-service password change: wrong current password 401, weak/common 400, valid 204 revoking ALL sessions.
        Assert.Equal(HttpStatusCode.Unauthorized, (await emp1.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = "Wrong!CurrentPassword99", newPassword = StrongPasswordB })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await emp1.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = StrongPasswordA, newPassword = "password12345678" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await emp1.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = StrongPasswordA, newPassword = StrongPasswordB })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await emp1.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await emp2.GetAsync("/api/v1/auth/me")).StatusCode);

        // 6. Assisted password reset: admin fetches ETag, issues reset code, concurrent redemptions allow strictly 1 winner.
        var detailRes = await adminClient.GetAsync($"/api/v1/accounts/{empId}");
        var etag = detailRes.Headers.ETag!.ToString();
        // Password reset without explicit external verification confirmation fails closed (400 verification_required).
        var unverifiedReset = await adminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{empId}/password-reset", etag, new { verificationConfirmed = false }));
        Assert.Equal(HttpStatusCode.BadRequest, unverifiedReset.StatusCode);

        var resetIssueRes = await adminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{empId}/password-reset", etag,
            new { verificationConfirmed = true, verificationChannel = "WalkIn", reason = "Employee verified at IT desk" }));
        Assert.Equal(HttpStatusCode.Created, resetIssueRes.StatusCode);
        var resetCode = (await ReadJsonAsync(resetIssueRes)).GetProperty("code").GetString()!;

        // Cross-user redemption & wrong-purpose activation endpoint both fail generically.
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = f.LoginName, code = resetCode, newPassword = StrongPasswordC })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/api/v1/auth/activate", new { username = newUsername, code = resetCode, newPassword = StrongPasswordC })).StatusCode);

        // Concurrent dual redemption -> strictly one 204, one 400!
        using var cA = f.Client();
        using var cB = f.Client();
        var tasks = await Task.WhenAll(
            cA.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = newUsername, code = resetCode, newPassword = StrongPasswordC }),
            cB.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = newUsername, code = resetCode, newPassword = StrongPasswordC }));
        Assert.Equal(1, tasks.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(1, tasks.Count(r => r.StatusCode == HttpStatusCode.BadRequest));

        // Login with new password succeeds.
        var finalLogin = await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = newUsername, password = StrongPasswordC });
        Assert.Equal(HttpStatusCode.OK, finalLogin.StatusCode);

        // 7. Audit history records admin as ActorId and employee as TargetUserId.
        var eventsJson = await ReadJsonAsync(await adminClient.GetAsync($"/api/v1/accounts/{empId}/security-events"));
        var actions = eventsJson.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("actorId").GetGuid(), e.GetProperty("targetUserId").GetGuid(), e.GetProperty("action").GetString())).ToList();
        Assert.Contains((adminId, empId, "account_created"), actions);
        Assert.Contains((adminId, empId, "password_reset_issued"), actions);
        Assert.Contains((empId, empId, "password_reset_completed"), actions);
        Assert.Contains((empId, empId, "password_changed"), actions);
    }

    [Fact]
    public async Task AuthorizationBoundaries_PrivilegeEscalationProtectedUsersAndReauthEnforced()
    {
        var (adminId, _, adminClient) = await CreateAuthenticatedAccountAsync([AccountRoles.AccountAdminRole]);
        var (otherAdminId, _, _) = await CreateAuthenticatedAccountAsync([AccountRoles.AccountAdminRole], isProtected: true);
        var (protectedUserId, _, _) = await CreateAuthenticatedAccountAsync(["Requester"], isProtected: true);
        var (ordinaryUserId, _, _) = await CreateAuthenticatedAccountAsync(["Requester"]);
        var (_, _, staleAdminClient) = await CreateAuthenticatedAccountAsync([AccountRoles.AccountAdminRole], reauthAt: DateTimeOffset.UtcNow.AddMinutes(-30));

        // 1. Ordinary Technician cannot access /api/v1/accounts; AccountAdmin alone cannot access ticket/asset/RMA admin endpoints.
        using var techClient = f.Client(f.TechnicianId);
        Assert.Equal(HttpStatusCode.Forbidden, (await techClient.GetAsync("/api/v1/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/v1/directory/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/v1/tickets/unassigned")).StatusCode);

        // 2. AccountAdmin cannot create or promote any user to AccountAdmin.
        var badCreate = await adminClient.PostAsJsonAsync("/api/v1/accounts", new
        {
            username = $"esc-{Guid.NewGuid():N}@goldtech.example",
            roles = new[] { "Requester", AccountRoles.AccountAdminRole }
        });
        Assert.Equal(HttpStatusCode.Forbidden, badCreate.StatusCode);

        var ordEtag = (await adminClient.GetAsync($"/api/v1/accounts/{ordinaryUserId}")).Headers.ETag!.ToString();
        var badPromote = await adminClient.SendAsync(WithIfMatch(HttpMethod.Put, $"/api/v1/accounts/{ordinaryUserId}/roles", ordEtag, new { roles = new[] { "Requester", AccountRoles.AccountAdminRole } }));
        Assert.Equal(HttpStatusCode.Forbidden, badPromote.StatusCode);

        // 3. Self-targeting, other AccountAdmin, and IsProtected targets are all blocked with 403.
        foreach (var blockedId in new[] { adminId, otherAdminId, protectedUserId })
        {
            var e = (await adminClient.GetAsync($"/api/v1/accounts/{blockedId}")).Headers.ETag!.ToString();
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{blockedId}/disable", e, new { reason = "blocked" }))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{blockedId}/password-reset", e, new { verificationConfirmed = true, verificationChannel = "Phone" }))).StatusCode);
        }

        // 4. Stale reauthentication (>15m) rejected with 403 reauthentication_required; reauthenticate restores access.
        var staleRes = await staleAdminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{ordinaryUserId}/unlock", ordEtag));
        Assert.Equal(HttpStatusCode.Forbidden, staleRes.StatusCode);
        Assert.Equal("reauthentication_required", (await ReadJsonAsync(staleRes)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.OK, (await staleAdminClient.PostAsJsonAsync("/api/v1/auth/reauthenticate", new { currentPassword = PilotFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staleAdminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{ordinaryUserId}/unlock", ordEtag))).StatusCode);

        // 5. AssetAdmin allowed on /directory/requesters (ACC-10), forbidden on /directory/technicians.
        using var assetAdminClient = f.Client(f.AssetAdminId);
        Assert.Equal(HttpStatusCode.OK, (await assetAdminClient.GetAsync("/api/v1/directory/requesters")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await assetAdminClient.GetAsync("/api/v1/directory/technicians")).StatusCode);
    }

    [Fact]
    public async Task InternExpiryDisablementLogoutAllAndRetentionCleanupWorkAtomically()
    {
        var (_, _, adminClient) = await CreateAuthenticatedAccountAsync([AccountRoles.AccountAdminRole]);
        var (internId, internName, internClient) = await CreateAuthenticatedAccountAsync(["Technician"]);
        using var supClient = f.Client(f.SupervisorId);

        // Create and assign a ticket to the intern so offboarding responsibilities show activeTickets = 1.
        var createTicket = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tickets")
        {
            Content = JsonContent.Create(new { requesterId = f.RequesterId, title = "Intern handover test", description = "Verify offboarding counts", sourceChannel = "Phone" })
        };
        createTicket.Headers.TryAddWithoutValidation("Idempotency-Key", $"int-t-{Guid.NewGuid():N}");
        var createdTicketRes = await supClient.SendAsync(createTicket);
        Assert.Equal(HttpStatusCode.Created, createdTicketRes.StatusCode);
        var ticketId = (await ReadJsonAsync(createdTicketRes)).GetProperty("id").GetGuid();
        var assignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tickets/{ticketId}/assign")
        {
            Content = JsonContent.Create(new { technicianId = internId })
        };
        assignReq.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        assignReq.Headers.TryAddWithoutValidation("Idempotency-Key", $"int-a-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, (await supClient.SendAsync(assignReq)).StatusCode);

        // Responsibilities show activeTickets >= 1 and activeSessions >= 1.
        var respJson = await ReadJsonAsync(await adminClient.GetAsync($"/api/v1/accounts/{internId}/responsibilities"));
        Assert.True(respJson.GetProperty("activeTickets").GetInt32() >= 1);
        Assert.True(respJson.GetProperty("activeSessions").GetInt32() >= 1);

        // Issue reset code, then disable intern -> urgent disable succeeds, sessions + reset code invalidated immediately.
        var internEtag = (await adminClient.GetAsync($"/api/v1/accounts/{internId}")).Headers.ETag!.ToString();
        var resetRes = await adminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{internId}/password-reset", internEtag, new { verificationConfirmed = true, verificationChannel = "Viber" }));
        var resetCode = (await ReadJsonAsync(resetRes)).GetProperty("code").GetString()!;
        var etag2 = resetRes.Headers.ETag!.ToString();

        var disableRes = await adminClient.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{internId}/disable", etag2, new { reason = "Internship ended" }));
        Assert.Equal(HttpStatusCode.OK, disableRes.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await internClient.GetAsync("/api/v1/auth/me")).StatusCode);
        using var anon = f.Client();
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = internName, code = resetCode, newPassword = StrongPasswordA })).StatusCode);

        // Supervisor can still hand over the disabled intern's ticket to an active technician.
        var handoverReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tickets/{ticketId}/assign")
        {
            Content = JsonContent.Create(new { technicianId = f.TechnicianId })
        };
        handoverReq.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
        handoverReq.Headers.TryAddWithoutValidation("Idempotency-Key", $"int-h-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, (await supClient.SendAsync(handoverReq)).StatusCode);

        // AccessExpiresAt in the past immediately fails authentication and login.
        var (_, expName, expClient) = await CreateAuthenticatedAccountAsync(["Requester"], expiresAt: DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.Equal(HttpStatusCode.Unauthorized, (await expClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = expName, password = PilotFixture.Password })).StatusCode);

        // Self-service logout-all revokes multiple sessions.
        var (_, multiName, multi1) = await CreateAuthenticatedAccountAsync(["Requester"]);
        var multi2Login = await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = multiName, password = PilotFixture.Password });
        using var multi2 = f.Client();
        multi2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await ReadJsonAsync(multi2Login)).GetProperty("accessToken").GetString()!);
        Assert.Equal(HttpStatusCode.NoContent, (await multi1.PostAsync("/api/v1/auth/logout-all", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await multi1.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await multi2.GetAsync("/api/v1/auth/me")).StatusCode);

        // Expired AccountCredentials are purged by retention runner while active unexpired credentials survive.
        Guid expiredCredId = Guid.NewGuid(), activeCredId = Guid.NewGuid();
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var now = DateTimeOffset.UtcNow;
            db.AccountCredentials.AddRange(
                new AccountCredential { Id = expiredCredId, TargetUserId = internId, IssuedByUserId = internId, Purpose = AccountRoles.PurposePasswordReset, SecretHash = SessionAuth.Hash($"exp-{expiredCredId:N}"), TargetSecurityStamp = "s", IssuedAt = now.AddHours(-2), ExpiresAt = now.AddMinutes(-1) },
                new AccountCredential { Id = activeCredId, TargetUserId = internId, IssuedByUserId = internId, Purpose = AccountRoles.PurposePasswordReset, SecretHash = SessionAuth.Hash($"act-{activeCredId:N}"), TargetSecurityStamp = "s", IssuedAt = now, ExpiresAt = now.AddMinutes(20) });
            await db.SaveChangesAsync();
            var runner = scope.ServiceProvider.GetRequiredService<ExpiredRecordCleanupRunner>();
            var sweep = await runner.RunSweepAsync(CancellationToken.None);
            Assert.True(sweep.DeletedAccountCredentials >= 1);
            Assert.False(await db.AccountCredentials.AnyAsync(c => c.Id == expiredCredId));
            Assert.True(await db.AccountCredentials.AnyAsync(c => c.Id == activeCredId));
        }
    }

    [Fact]
    public async Task PublicRecoveryEndpointsAreRateLimitedAndBlockedUnderMaintenanceBarrier()
    {
        // 1. Verify default 10/min rate limit enforces 429 on /api/v1/auth/reset-password.
        using var rateLimitedApp = f.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimits:LoginPerMinute"] = "3" })));
        using var rlClient = rateLimitedApp.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await rlClient.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = "nobody@goldtech.example", code = "bad-code", newPassword = StrongPasswordA })).StatusCode);
        var throttled = await rlClient.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = "nobody@goldtech.example", code = "bad-code", newPassword = StrongPasswordA });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);

        // 2. Verify active closed maintenance barrier blocks /reset-password, /activate, and /accounts with 503 maintenance_barrier.
        using var barrierApp = f.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MaintenanceBarrier:Mode"] = "closed",
                ["MaintenanceBarrier:ExpiresAt"] = DateTimeOffset.UtcNow.AddMinutes(30).ToString("O")
            })));
        using var bClient = barrierApp.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        foreach (var path in new[] { "/api/v1/auth/reset-password", "/api/v1/auth/activate" })
        {
            var r = await bClient.PostAsJsonAsync(path, new { username = "u", code = "c", newPassword = StrongPasswordA });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            Assert.Equal("maintenance_barrier", (await ReadJsonAsync(r)).GetProperty("code").GetString());
        }
        var accRes = await bClient.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, accRes.StatusCode);
    }
}
