using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class AccountConcurrencyAndSecurityTests(PilotFixture fixture)
{
    private const string StrongPassA = "GoldtechStrong!Alpha2026";
    private const string StrongPassB = "GoldtechStrong!Bravo2026";
    private const string StrongPassC = "GoldtechStrong!Charlie26";

    private static HttpRequestMessage WithIfMatch(HttpMethod method, string url, string etag, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("If-Match", etag);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private async Task<(Guid UserId, string Username, HttpClient Client)> ProvisionAndLoginAsync(string prefix, string[] roles, bool isProtected = false)
    {
        var username = $"{prefix}-{Guid.NewGuid():N}@goldtech.example";
        using (var scope = fixture.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var roleMgr = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            foreach (var r in AccountRoles.AllRoles)
                if (!await roleMgr.RoleExistsAsync(r))
                    Assert.True((await roleMgr.CreateAsync(new IdentityRole<Guid>(r))).Succeeded);
            var u = new User
            {
                Id = Guid.NewGuid(),
                UserName = username,
                DisplayName = prefix,
                AccessCategory = "Employee",
                IsProtected = isProtected,
                PendingActivation = false,
                AccountVersion = 1
            };
            Assert.True((await users.CreateAsync(u, StrongPassA)).Succeeded);
            Assert.True((await users.AddToRolesAsync(u, roles)).Succeeded);
        }

        var client = fixture.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new { username, password = StrongPassA });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var loginBody = await loginRes.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginBody.GetProperty("accessToken").GetString()!);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        return (Guid.Parse(me.GetProperty("id").GetString()!), username, client);
    }

    private static async Task<string> GetEtagAsync(HttpClient admin, Guid userId)
    {
        var res = await admin.GetAsync($"/api/v1/accounts/{userId}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return res.Headers.ETag!.Tag;
    }

    [Fact]
    public async Task ChangePassword_BarrierRace_WithResetAndDisable_NeverUsesStaleEntityOrThrows500()
    {
        var (_, _, admin) = await ProvisionAndLoginAsync("acc-race-adm", ["AccountAdmin"], isProtected: true);

        // --- Interleaving 1: change-password pauses AFTER CheckCredentials, concurrent reset-password commits StrongPassB ---
        var (u1Id, u1Name, u1Client) = await ProvisionAndLoginAsync("acc-stale-rst", ["Requester"]);
        var etag1 = await GetEtagAsync(admin, u1Id);
        var issueRes = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{u1Id}/password-reset", etag1,
            new { verificationConfirmed = true, verificationChannel = "WalkIn", reason = "Stale entity barrier test" }));
        Assert.Equal(HttpStatusCode.Created, issueRes.StatusCode);
        var resetCode = (await issueRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var enteredHook = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHook = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IdentityEndpoints.OnBeforeChangePasswordTransaction = async (uid, ct) =>
        {
            if (uid == u1Id)
            {
                enteredHook.TrySetResult();
                await releaseHook.Task.WaitAsync(ct);
            }
        };

        try
        {
            var changeTask = u1Client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = StrongPassA, newPassword = StrongPassC });
            await enteredHook.Task.WaitAsync(TimeSpan.FromSeconds(10));

            using var anon = fixture.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            var resetRes = await anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = u1Name, code = resetCode, newPassword = StrongPassB });
            Assert.Equal(HttpStatusCode.NoContent, resetRes.StatusCode);

            releaseHook.TrySetResult();
            var changeRes = await changeTask;
            Assert.Equal(HttpStatusCode.Conflict, changeRes.StatusCode);

            // Persisted password MUST remain StrongPassB (reset winner), NOT overwritten by StrongPassC!
            Assert.Equal(HttpStatusCode.OK, (await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = u1Name, password = StrongPassB })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = u1Name, password = StrongPassC })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await u1Client.GetAsync("/api/v1/auth/me")).StatusCode);
        }
        finally
        {
            IdentityEndpoints.OnBeforeChangePasswordTransaction = null;
        }

        // --- Interleaving 2: change-password pauses AFTER CheckCredentials, concurrent disable commits ---
        var (u2Id, u2Name, u2Client) = await ProvisionAndLoginAsync("acc-stale-dis", ["Requester"]);
        var etag2 = await GetEtagAsync(admin, u2Id);
        var entered2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IdentityEndpoints.OnBeforeChangePasswordTransaction = async (uid, ct) =>
        {
            if (uid == u2Id)
            {
                entered2.TrySetResult();
                await release2.Task.WaitAsync(ct);
            }
        };

        try
        {
            var changeTask = u2Client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = StrongPassA, newPassword = StrongPassC });
            await entered2.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var disableRes = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{u2Id}/disable", etag2, new { reason = "Concurrent offboarding" }));
            Assert.Equal(HttpStatusCode.OK, disableRes.StatusCode);

            release2.TrySetResult();
            var changeRes = await changeTask;
            Assert.Equal(HttpStatusCode.Unauthorized, changeRes.StatusCode);

            using var anon = fixture.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = u2Name, password = StrongPassC })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = u2Name, password = StrongPassA })).StatusCode);
        }
        finally
        {
            IdentityEndpoints.OnBeforeChangePasswordTransaction = null;
        }
    }

    [Fact]
    public async Task CanonicalLockOrder_AllNineConcurrencyPairs_ZeroDeadlocksOr500s()
    {
        var (_, _, admin) = await ProvisionAndLoginAsync("acc-lock-adm", ["AccountAdmin"], isProtected: true);
        using var anon = fixture.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        // 1. Reset vs password change (parallel)
        {
            var (uid, uname, uClient) = await ProvisionAndLoginAsync("acc-p1", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var code = (await (await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "Phone" }))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var t1 = anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code, newPassword = StrongPassB });
            var t2 = uClient.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = StrongPassA, newPassword = StrongPassC });
            var r = await Task.WhenAll(t1, t2);
            Assert.All(r, x => Assert.NotEqual(HttpStatusCode.InternalServerError, x.StatusCode));
            Assert.Equal(1, r.Count(x => x.StatusCode == HttpStatusCode.NoContent));
        }

        // 2. Reset vs disablement
        {
            var (uid, uname, _) = await ProvisionAndLoginAsync("acc-p2", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var issue = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "WalkIn" }));
            var code = (await issue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var etag2 = issue.Headers.ETag!.Tag;
            var t1 = anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code, newPassword = StrongPassB });
            var t2 = admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/disable", etag2, new { reason = "race" }));
            var r = await Task.WhenAll(t1, t2);
            Assert.All(r, x => Assert.NotEqual(HttpStatusCode.InternalServerError, x.StatusCode));
        }

        // 3. Reset vs reactivation
        {
            var (uid, uname, _) = await ProvisionAndLoginAsync("acc-p3", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var issue = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "VoIP" }));
            var code = (await issue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var etag2 = issue.Headers.ETag!.Tag;
            var t1 = anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code, newPassword = StrongPassB });
            var t2 = admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/reactivate", etag2, new { reason = "race" }));
            var r = await Task.WhenAll(t1, t2);
            Assert.All(r, x => Assert.NotEqual(HttpStatusCode.InternalServerError, x.StatusCode));
        }

        // 4. Reset issuance vs redemption
        {
            var (uid, uname, _) = await ProvisionAndLoginAsync("acc-p4", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var issue = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "Viber" }));
            var code1 = (await issue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var etag2 = issue.Headers.ETag!.Tag;
            var t1 = anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code = code1, newPassword = StrongPassB });
            var t2 = admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag2,
                new { verificationConfirmed = true, verificationChannel = "Viber" }));
            var r = await Task.WhenAll(t1, t2);
            Assert.All(r, x => Assert.NotEqual(HttpStatusCode.InternalServerError, x.StatusCode));
        }

        // 5. Two simultaneous reset redemptions (strictly 1 winner)
        {
            var (uid, uname, _) = await ProvisionAndLoginAsync("acc-p5", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var code = (await (await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "WalkIn" }))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var r = await Task.WhenAll(
                anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code, newPassword = StrongPassB }),
                anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code, newPassword = StrongPassC }));
            Assert.Equal(1, r.Count(x => x.StatusCode == HttpStatusCode.NoContent));
            Assert.Equal(1, r.Count(x => x.StatusCode == HttpStatusCode.BadRequest));
        }

        // 6. Activation vs disablement
        {
            var newName = $"acc-p6-{Guid.NewGuid():N}@goldtech.example";
            var createRes = await admin.PostAsJsonAsync("/api/v1/accounts", new { username = newName, displayName = "P6", roles = new[] { "Requester" } });
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            var created = await createRes.Content.ReadFromJsonAsync<JsonElement>();
            var uid = created.GetProperty("account").GetProperty("id").GetGuid();
            var actCode = created.GetProperty("activationCode").GetString()!;
            var etag = createRes.Headers.ETag!.Tag;
            var r = await Task.WhenAll(
                anon.PostAsJsonAsync("/api/v1/auth/activate", new { username = newName, code = actCode, newPassword = StrongPassB }),
                admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/disable", etag, new { reason = "race" })));
            Assert.All(r, x => Assert.NotEqual(HttpStatusCode.InternalServerError, x.StatusCode));
        }

        // 7. Pure role ADDITION revokes active sessions AND revokes outstanding reset credentials!
        {
            var (uid, uname, uClient) = await ProvisionAndLoginAsync("acc-p7-role", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var issue = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "WalkIn" }));
            var oldResetCode = (await issue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var etag2 = issue.Headers.ETag!.Tag;

            var roleRes = await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"/api/v1/accounts/{uid}/roles", etag2,
                new { roles = new[] { "Requester", "Technician" } }));
            Assert.Equal(HttpStatusCode.OK, roleRes.StatusCode);

            // Existing session must be revoked (no silent permission gain without fresh sign-in), and old reset code must fail!
            Assert.Equal(HttpStatusCode.Unauthorized, (await uClient.GetAsync("/api/v1/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/api/v1/auth/reset-password",
                new { username = uname, code = oldResetCode, newPassword = StrongPassB })).StatusCode);
        }

        // 8. Logout-all vs login (deterministic hook: login paused before tx -> logout-all rotates stamp -> login returns 401!)
        {
            var (uid, uname, uClient) = await ProvisionAndLoginAsync("acc-p8-lga", ["Requester"]);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            IdentityEndpoints.OnBeforeLoginTransaction = async (id, ct) =>
            {
                if (id == uid) { entered.TrySetResult(); await release.Task.WaitAsync(ct); }
            };
            try
            {
                var loginTask = anon.PostAsJsonAsync("/api/v1/auth/login", new { username = uname, password = StrongPassA });
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(HttpStatusCode.NoContent, (await uClient.PostAsync("/api/v1/auth/logout-all", null)).StatusCode);
                release.TrySetResult();
                var loginRes = await loginTask;
                Assert.Equal(HttpStatusCode.Unauthorized, loginRes.StatusCode);
            }
            finally
            {
                IdentityEndpoints.OnBeforeLoginTransaction = null;
            }
        }

        // 9. Retention cleanup (FOR UPDATE SKIP LOCKED) vs active redemption
        {
            var (uid, uname, _) = await ProvisionAndLoginAsync("acc-p9-ret", ["Requester"]);
            var etag = await GetEtagAsync(admin, uid);
            var code = (await (await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uid}/password-reset", etag,
                new { verificationConfirmed = true, verificationChannel = "Phone" }))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
            var runner = fixture.Services.GetRequiredService<ExpiredRecordCleanupRunner>();
            var tCleanup = runner.RunSweepAsync(CancellationToken.None);
            var tRedeem = anon.PostAsJsonAsync("/api/v1/auth/reset-password", new { username = uname, code, newPassword = StrongPassB });
            await Task.WhenAll(tCleanup, tRedeem);
            var redeemRes = await tRedeem;
            Assert.Equal(HttpStatusCode.NoContent, redeemRes.StatusCode);
        }
    }

    [Fact]
    public async Task OperatorAccountCommands_PromotionInvalidatesCredentials_LastAdminGuarded_AndEmergencyRecoveryWorks()
    {
        var (_, _, admin) = await ProvisionAndLoginAsync("acc-op-adm", ["AccountAdmin"], isProtected: true);
        var (uId, uName, uClient) = await ProvisionAndLoginAsync("acc-op-target", ["Requester"]);
        var etag = await GetEtagAsync(admin, uId);
        var issue = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uId}/password-reset", etag,
            new { verificationConfirmed = true, verificationChannel = "WalkIn" }));
        var prePromotionResetCode = (await issue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var um = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var rm = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            await OperatorAccountCommands.ExecuteAsync(db, um, rm, clock, "promote-account-admin", uName);
        }

        // Prior session & pre-promotion ordinary reset credential must both be invalidated!
        Assert.Equal(HttpStatusCode.Unauthorized, (await uClient.GetAsync("/api/v1/auth/me")).StatusCode);
        using var anon = fixture.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { username = uName, code = prePromotionResetCode, newPassword = StrongPassB })).StatusCode);

        // Ordinary AccountAdmin HTTP endpoint can no longer mutate the promoted user (403 protected_account) + records protected_account_denied!
        var promotedEtag = await GetEtagAsync(admin, uId);
        var blockedDisable = await admin.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/accounts/{uId}/disable", promotedEtag, new { reason = "attempt" }));
        Assert.Equal(HttpStatusCode.Forbidden, blockedDisable.StatusCode);

        // Emergency operator reset + disable + enable recovery path works cleanly.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var um = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var rm = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            await OperatorAccountCommands.ExecuteAsync(db, um, rm, clock, "disable", uName);
            await OperatorAccountCommands.ExecuteAsync(db, um, rm, clock, "enable", uName);
            await OperatorAccountCommands.ExecuteAsync(db, um, rm, clock, "reset-password", uName, newPassword: StrongPassB);
            await OperatorAccountCommands.ExecuteAsync(db, um, rm, clock, "demote-account-admin", uName, protectedFlag: false);

            var opEvents = await db.SecurityEvents.AsNoTracking()
                .Where(e => e.TargetUserId == uId && e.Action.StartsWith("operator_"))
                .ToListAsync();
            Assert.NotEmpty(opEvents);
            Assert.All(opEvents, e => Assert.StartsWith(OperatorAccountCommands.OperatorOriginPrefix, e.Detail ?? ""));
        }

        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = uName, password = StrongPassB })).StatusCode);
    }

    [Fact]
    public async Task OperatorAccountCommands_ConcurrentDisableOfLastTwoUsableAdmins_PreservesAtLeastOne()
    {
        // Isolate active AccountAdmin count by temporarily disabling any other existing AccountAdmin users in the test DB.
        List<Guid> disabledOthers = [];
        var (a1Id, a1Name, _) = await ProvisionAndLoginAsync("acc-last-a1", ["AccountAdmin"], isProtected: true);
        var (a2Id, a2Name, _) = await ProvisionAndLoginAsync("acc-last-a2", ["AccountAdmin"], isProtected: true);
        var (lockedId, _, _) = await ProvisionAndLoginAsync("acc-last-locked", ["AccountAdmin"], isProtected: true);

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var aaRoleId = await db.Roles.Where(r => r.NormalizedName == "ACCOUNTADMIN").Select(r => r.Id).SingleAsync();
            var otherIds = await db.UserRoles.Where(ur => ur.RoleId == aaRoleId && ur.UserId != a1Id && ur.UserId != a2Id && ur.UserId != lockedId)
                .Select(ur => ur.UserId).ToListAsync();
            foreach (var u in await db.Users.Where(u => otherIds.Contains(u.Id) && u.Enabled).ToListAsync())
            {
                u.Enabled = false;
                disabledOthers.Add(u.Id);
            }
            var lockedUser = await db.Users.SingleAsync(u => u.Id == lockedId);
            lockedUser.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
            await db.SaveChangesAsync();
        }

        try
        {
            // Simultaneous disable of the ONLY two usable AccountAdmins (the 3rd is locked out and MUST NOT count as usable!):
            // Transaction advisory lock guarantees strictly ONE succeeds and the second throws InvalidOperationException!
            async Task<bool> TryDisableAsync(string username)
            {
                using var scope = fixture.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Database>();
                var um = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
                var rm = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
                var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
                try
                {
                    await OperatorAccountCommands.ExecuteAsync(db, um, rm, clock, "disable", username);
                    return true;
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("last usable AccountAdmin"))
                {
                    return false;
                }
            }

            // Deterministic barrier: hold advisory lock inside first disable until second call is launched & queued on pg_advisory_xact_lock!
            var firstAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            OperatorAccountCommands.OnAfterAdminLockAcquired = async (tid, ct) =>
            {
                if (tid == a1Id)
                {
                    firstAcquired.TrySetResult();
                    await releaseFirst.Task.WaitAsync(ct);
                }
            };

            try
            {
                var t1 = TryDisableAsync(a1Name);
                await firstAcquired.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var t2 = TryDisableAsync(a2Name);
                await Task.Delay(150);
                releaseFirst.TrySetResult();

                var outcomes = await Task.WhenAll(t1, t2);
                Assert.True(outcomes[0]);
                Assert.False(outcomes[1]);
            }
            finally
            {
                OperatorAccountCommands.OnAfterAdminLockAcquired = null;
            }
        }
        finally
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            foreach (var u in await db.Users.Where(u => disabledOthers.Contains(u.Id)).ToListAsync())
                u.Enabled = true;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task SecurityEvents_RecordExpiredAccessDenial_AndFailureEvents_WithoutSecrets()
    {
        var (uId, uName, uClient) = await ProvisionAndLoginAsync("acc-ev-audit", ["Requester"]);

        // Wrong current password records password_change_failed & reauthentication_failed without leaking password.
        var badChange = await uClient.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = "WrongSecretPassword!99", newPassword = StrongPassB });
        Assert.Equal(HttpStatusCode.Unauthorized, badChange.StatusCode);
        var badReauth = await uClient.PostAsJsonAsync("/api/v1/auth/reauthenticate", new { currentPassword = "WrongSecretPassword!99" });
        Assert.Equal(HttpStatusCode.Unauthorized, badReauth.StatusCode);

        // Expire user directly in DB while session exists -> first request emits access_expired_denied once!
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var u = await db.Users.SingleAsync(x => x.Id == uId);
            u.AccessExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await uClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await uClient.GetAsync("/api/v1/auth/me")).StatusCode);

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var events = await db.SecurityEvents.AsNoTracking().Where(e => e.TargetUserId == uId).ToListAsync();
            Assert.Contains(events, e => e.Action == "password_change_failed" && e.Result == "failed");
            Assert.Contains(events, e => e.Action == "reauthentication_failed" && e.Result == "failed");
            Assert.Equal(1, events.Count(e => e.Action == "access_expired_denied" && e.Result == "denied"));
            Assert.DoesNotContain(events, e => (e.Detail ?? "").Contains("WrongSecretPassword"));
        }
    }
}
