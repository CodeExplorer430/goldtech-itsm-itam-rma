using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

[assembly: InternalsVisibleTo("Goldtech.Api.Tests")]

namespace Goldtech.Api.Identity;

public sealed class SessionAuth(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    Database db,
    UserManager<User> users,
    ActiveSessionRateLimitIndex sessionIndex,
    TimeProvider clock) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "PilotSession";
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : Request.Cookies["__Host-Goldtech"];
        if (!string.IsNullOrEmpty(header) && !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.Fail("Invalid authorization");
        if (string.IsNullOrEmpty(token)) return AuthenticateResult.NoResult();
        if (token.Length > 128) return AuthenticateResult.Fail("Invalid session");
        var now = clock.GetUtcNow();
        var hash = Hash(token);
        // Lockout gates sign-in only: anyone who knows a username can trigger it, so it must not end live sessions.
        var session = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now, Context.RequestAborted);
        var user = session is null ? null : await users.FindByIdAsync(session.UserId.ToString());
        if (user is null || !user.IsActiveAt(now) || session!.SecurityStamp != user.SecurityStamp)
        {
            sessionIndex.Remove(hash);
            if (session is not null && user is not null && user.Enabled && !user.PendingActivation && user.IsExpiredAt(now))
            {
                // Atomically delete the expired session row so exactly one access_expired_denied audit event is recorded per session.
                if (await db.Sessions.Where(s => s.Id == session.Id).ExecuteDeleteAsync(Context.RequestAborted) > 0)
                {
                    db.SecurityEvents.Add(new SecurityEvent
                    {
                        ActorId = user.Id, TargetUserId = user.Id, Action = "access_expired_denied", Result = "denied", At = now
                    });
                    await db.SaveChangesAsync(Context.RequestAborted);
                }
            }
            return AuthenticateResult.Fail("Invalid session");
        }
        sessionIndex.Track(hash, session.ExpiresAt);
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()), new("session", session!.Id.ToString()) };
        claims.AddRange((await users.GetRolesAsync(user)).Select(r => new Claim(ClaimTypes.Role, r)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }
}

public record LoginRequest(string Username, string Password, bool UseCookies = false);
public record ReauthenticateRequest(string CurrentPassword);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record RedeemCredentialRequest(string Username, string Code, string NewPassword);
public record AuthProfileResponse(
    string Id,
    string Username,
    string? DisplayName,
    string? Department,
    string? SupportedOrganization,
    string? Site,
    string AccessCategory,
    DateTimeOffset? AccessExpiresAt,
    DateTimeOffset? ReauthenticatedAt,
    IEnumerable<string> Roles);
public record SecurityEventItem(long Id, Guid ActorId, Guid? TargetUserId, string Action, string Result, string? Detail, DateTimeOffset At);

public static class IdentityEndpoints
{
    private static readonly SemaphoreSlim[] SignInGates = Enumerable.Range(0, 4096).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private static string? _decoyHash;

    // Test-only deterministic synchronization hook (null in production) for verifying stale-entity & concurrency invariants.
    internal static Func<Guid, CancellationToken, Task>? OnBeforeChangePasswordTransaction { get; set; }
    internal static Func<Guid, CancellationToken, Task>? OnBeforeLoginTransaction { get; set; }

    private static IResult Problem(int status, string code, string title) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static void MapIdentityEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/auth/csrf", (HttpContext ctx, Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf) =>
            Results.Ok(new { token = csrf.GetAndStoreTokens(ctx).RequestToken })).RequireAuthorization();

        app.MapPost("/api/v1/auth/login", async (LoginRequest input, HttpContext ctx, UserManager<User> users, SignInManager<User> signin, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(input.Username) || input.Username.Length > 256 || string.IsNullOrEmpty(input.Password) || input.Password.Length > 1024 || InputText.HasAnyNul(input.Username, input.Password))
                return Results.Problem(statusCode: 400, title: "Invalid login input");
            if (input.UseCookies && ctx.Request.Headers.Origin != $"{ctx.Request.Scheme}://{ctx.Request.Host}")
                return Results.Problem(statusCode: 403, title: "Same-origin login required");
            var now = clock.GetUtcNow();
            var user = await CheckCredentials(input.Username, input.Password, users, signin, db, now, ctx.RequestAborted);
            if (user is null)
                return Results.Problem(statusCode: 401, title: "Invalid credentials");

            var userId = user.Id;
            var expectedStamp = user.SecurityStamp;
            if (OnBeforeLoginTransaction is { } loginHook) await loginHook(userId, ctx.RequestAborted);

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var tokenHash = SessionAuth.Hash(token);
            var expiry = now.AddHours(8);
            string? revokedPreviousHash = null;

            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted))
            {
                // Canonical lock order: AspNetUsers FOR UPDATE first, re-verifying fresh state before issuing session.
                var fresh = await AccountLifecycleService.LockUserForUpdateAsync(db, userId, ctx.RequestAborted);
                if (fresh is null || !fresh.IsActiveAt(now) || !string.Equals(fresh.SecurityStamp, expectedStamp, StringComparison.Ordinal))
                    return Results.Problem(statusCode: 401, title: "Invalid credentials");

                if (input.UseCookies && ctx.Request.Cookies["__Host-Goldtech"] is { Length: > 0 and <= 128 } previous)
                {
                    var previousHash = SessionAuth.Hash(previous);
                    revokedPreviousHash = await Revoke(db, db.Sessions.Where(x => x.TokenHash == previousHash), now, ctx.RequestAborted);
                }
                db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = fresh.Id, SecurityStamp = fresh.SecurityStamp!, TokenHash = tokenHash, ExpiresAt = expiry, ReauthenticatedAt = now });
                db.SecurityEvents.Add(new SecurityEvent { ActorId = fresh.Id, TargetUserId = fresh.Id, Action = "login", Result = "succeeded", At = now });
                await db.SaveChangesAsync(ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
            }
            if (revokedPreviousHash is not null) sessionIndex.Remove(revokedPreviousHash);
            sessionIndex.Track(tokenHash, expiry);
            ctx.Response.Headers.CacheControl = "no-store";
            if (input.UseCookies)
            {
                ctx.Response.Cookies.Append("__Host-Goldtech", token, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = expiry });
                return Results.Ok(new { expiresAt = expiry });
            }
            return Results.Ok(new { accessToken = token, tokenType = "Bearer", expiresAt = expiry });
        }).RequireRateLimiting("login");

        app.MapGet("/api/v1/auth/me", async (HttpContext ctx, Database db) =>
        {
            var userId = Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var sessionId = Guid.Parse(ctx.User.FindFirstValue("session")!);
            var roles = ctx.User.FindAll(ClaimTypes.Role).Select(x => x.Value).ToArray();
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ctx.RequestAborted);
            if (user is null) return Results.Unauthorized();
            var reauthAt = await db.Sessions.AsNoTracking()
                .Where(s => s.Id == sessionId)
                .Select(s => s.ReauthenticatedAt)
                .SingleOrDefaultAsync(ctx.RequestAborted);
            return Results.Ok(new AuthProfileResponse(
                user.Id.ToString(), user.UserName ?? "", user.DisplayName, user.Department,
                user.SupportedOrganization, user.Site, user.AccessCategory, user.AccessExpiresAt, reauthAt, roles));
        }).RequireAuthorization();

        app.MapPost("/api/v1/auth/logout", async (HttpContext ctx, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            var id = Guid.Parse(ctx.User.FindFirstValue("session")!);
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted);
            var revokedHash = await Revoke(db, db.Sessions.Where(x => x.Id == id), now, ctx.RequestAborted);
            if (revokedHash is null) return Results.NoContent();
            await db.SaveChangesAsync(ctx.RequestAborted);
            await tx.CommitAsync(ctx.RequestAborted);
            sessionIndex.Remove(revokedHash);
            ctx.Response.Cookies.Delete("__Host-Goldtech", new CookieOptions { Secure = true, Path = "/" });
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapPost("/api/v1/auth/logout-all", async (HttpContext ctx, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            var userId = Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var now = clock.GetUtcNow();
            List<string> evicted;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted))
            {
                var user = await AccountLifecycleService.LockUserForUpdateAsync(db, userId, ctx.RequestAborted);
                if (user is null) return Results.Unauthorized();
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                user.ConcurrencyStamp = Guid.NewGuid().ToString();
                user.AccountVersion++;
                evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, userId, now, revokeCredentials: false, ctx.RequestAborted);
                db.SecurityEvents.Add(new SecurityEvent { ActorId = userId, TargetUserId = userId, Action = "logout_all", Result = "succeeded", At = now });
                await db.SaveChangesAsync(ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
            }
            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            ctx.Response.Cookies.Delete("__Host-Goldtech", new CookieOptions { Secure = true, Path = "/" });
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapPost("/api/v1/auth/reauthenticate", async (ReauthenticateRequest input, HttpContext ctx, UserManager<User> users, SignInManager<User> signin, Database db, TimeProvider clock) =>
        {
            if (string.IsNullOrEmpty(input.CurrentPassword) || input.CurrentPassword.Length > 1024 || InputText.HasNul(input.CurrentPassword))
                return Problem(400, "invalid_password", "Current password is required");
            var userId = Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var sessionId = Guid.Parse(ctx.User.FindFirstValue("session")!);
            var now = clock.GetUtcNow();
            var userName = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.UserName).SingleOrDefaultAsync(ctx.RequestAborted);
            if (string.IsNullOrEmpty(userName)) return Results.Unauthorized();
            var verified = await CheckCredentials(userName, input.CurrentPassword, users, signin, db, now, ctx.RequestAborted);
            if (verified is null || verified.Id != userId)
            {
                db.ChangeTracker.Clear();
                db.SecurityEvents.Add(new SecurityEvent { ActorId = userId, TargetUserId = userId, Action = "reauthentication_failed", Result = "failed", At = now });
                await db.SaveChangesAsync(ctx.RequestAborted);
                return Problem(401, "invalid_credentials", "Current password verification failed");
            }

            var expectedStamp = verified.SecurityStamp;
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted);
            var fresh = await AccountLifecycleService.LockUserForUpdateAsync(db, userId, ctx.RequestAborted);
            if (fresh is null || !fresh.IsActiveAt(now) || !string.Equals(fresh.SecurityStamp, expectedStamp, StringComparison.Ordinal))
                return Results.Unauthorized();
            var session = await db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId && s.ExpiresAt > now, ctx.RequestAborted);
            if (session is null || !string.Equals(session.SecurityStamp, fresh.SecurityStamp, StringComparison.Ordinal))
                return Results.Unauthorized();
            session.ReauthenticatedAt = now;
            db.SecurityEvents.Add(new SecurityEvent { ActorId = userId, TargetUserId = userId, Action = "reauthenticated", Result = "succeeded", At = now });
            await db.SaveChangesAsync(ctx.RequestAborted);
            await tx.CommitAsync(ctx.RequestAborted);
            return Results.Ok(new { reauthenticatedAt = now, expiresAt = now.Add(AccountRoles.ReauthWindow) });
        }).RequireAuthorization().RequireRateLimiting("login");

        app.MapPost("/api/v1/auth/change-password", async (ChangePasswordRequest input, HttpContext ctx, UserManager<User> users, SignInManager<User> signin, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (string.IsNullOrEmpty(input.CurrentPassword) || input.CurrentPassword.Length > 1024 ||
                string.IsNullOrEmpty(input.NewPassword) || input.NewPassword.Length > PasswordPolicy.MaxLength ||
                InputText.HasAnyNul(input.CurrentPassword, input.NewPassword))
                return Problem(400, "invalid_password", "Invalid password input");

            var userId = Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var now = clock.GetUtcNow();
            var userName = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.UserName).SingleOrDefaultAsync(ctx.RequestAborted);
            if (string.IsNullOrEmpty(userName)) return Results.Unauthorized();

            var policyError = PasswordPolicy.Validate(input.NewPassword, userName);
            if (policyError is not null)
                return Problem(400, policyError, "New password does not meet the 15-character security policy");
            if (string.Equals(input.CurrentPassword, input.NewPassword, StringComparison.Ordinal))
                return Problem(400, "password_unchanged", "New password must differ from current password");

            var verified = await CheckCredentials(userName, input.CurrentPassword, users, signin, db, now, ctx.RequestAborted);
            if (verified is null || verified.Id != userId)
            {
                db.ChangeTracker.Clear();
                db.SecurityEvents.Add(new SecurityEvent { ActorId = userId, TargetUserId = userId, Action = "password_change_failed", Result = "failed", At = now });
                await db.SaveChangesAsync(ctx.RequestAborted);
                return Problem(401, "invalid_current_password", "Current password is incorrect");
            }

            var expectedStamp = verified.SecurityStamp;
            var expectedVersion = verified.AccountVersion;
            if (OnBeforeChangePasswordTransaction is { } hook) await hook(userId, ctx.RequestAborted);

            List<string> evicted;
            // Clear tracked entity from CheckCredentials so SELECT ... FOR UPDATE hydrates fresh committed DB state.
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted))
            {
                var tracked = await AccountLifecycleService.LockUserForUpdateAsync(db, userId, ctx.RequestAborted);
                if (tracked is null || !tracked.IsActiveAt(now))
                    return Results.Unauthorized();
                if (!string.Equals(tracked.SecurityStamp, expectedStamp, StringComparison.Ordinal) ||
                    tracked.AccountVersion != expectedVersion)
                {
                    return Problem(409, "concurrent_account_change", "Account credentials changed concurrently; sign in again and retry");
                }

                tracked.PasswordHash = users.PasswordHasher.HashPassword(tracked, input.NewPassword);
                tracked.SecurityStamp = Guid.NewGuid().ToString("N");
                tracked.ConcurrencyStamp = Guid.NewGuid().ToString();
                tracked.AccountVersion++;
                evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, userId, now, revokeCredentials: true, ctx.RequestAborted);
                db.SecurityEvents.Add(new SecurityEvent { ActorId = userId, TargetUserId = userId, Action = "password_changed", Result = "succeeded", At = now });
                try
                {
                    await db.SaveChangesAsync(ctx.RequestAborted);
                    await tx.CommitAsync(ctx.RequestAborted);
                }
                catch (DbUpdateConcurrencyException)
                {
                    return Problem(409, "concurrent_account_change", "Account credentials changed concurrently; sign in again and retry");
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected)
                {
                    return Problem(409, "concurrent_account_change", "Account credentials changed concurrently; retry");
                }
            }

            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            ctx.Response.Cookies.Delete("__Host-Goldtech", new CookieOptions { Secure = true, Path = "/" });
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting("login");

        app.MapPost("/api/v1/auth/reset-password", async (RedeemCredentialRequest input, HttpContext ctx, Database db, UserManager<User> users, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var res = await AccountLifecycleService.RedeemCredentialAsync(
                db, users, sessionIndex, clock, input.Username, input.Code, input.NewPassword, AccountRoles.PurposePasswordReset, ctx.RequestAborted);
            return res.Succeeded ? Results.NoContent() : Problem(res.StatusCode, res.ErrorCode!, "Password reset could not be completed");
        }).AllowAnonymous().RequireRateLimiting("login");

        app.MapPost("/api/v1/auth/activate", async (RedeemCredentialRequest input, HttpContext ctx, Database db, UserManager<User> users, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var res = await AccountLifecycleService.RedeemCredentialAsync(
                db, users, sessionIndex, clock, input.Username, input.Code, input.NewPassword, AccountRoles.PurposeActivation, ctx.RequestAborted);
            return res.Succeeded ? Results.NoContent() : Problem(res.StatusCode, res.ErrorCode!, "Account activation could not be completed");
        }).AllowAnonymous().RequireRateLimiting("login");

        app.MapGet("/api/v1/auth/security-events", async (HttpContext ctx, Database db) =>
        {
            var userId = Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var items = await db.SecurityEvents.AsNoTracking()
                .Where(e => e.TargetUserId == userId || (e.TargetUserId == null && e.ActorId == userId))
                .OrderByDescending(e => e.Id)
                .Take(50)
                .Select(e => new SecurityEventItem(e.Id, e.ActorId, e.TargetUserId, e.Action, e.Result, e.Detail, e.At))
                .ToListAsync(ctx.RequestAborted);
            return Results.Ok(new { items });
        }).RequireAuthorization();
    }

    internal static async Task<User?> CheckCredentials(string username, string password, UserManager<User> users, SignInManager<User> signin, Database db, DateTimeOffset now, CancellationToken ct)
    {
        var gate = SignInGates[(uint)users.NormalizeName(username).GetHashCode() % (uint)SignInGates.Length];
        await gate.WaitAsync(ct);
        try
        {
            db.ChangeTracker.Clear();
            var user = await users.FindByNameAsync(username);
            if (user is null || !user.IsActiveAt(now) || await users.IsLockedOutAsync(user))
            {
                if (user is not null && user.Enabled && !user.PendingActivation && user.IsExpiredAt(now) && !string.IsNullOrEmpty(user.PasswordHash))
                {
                    if (users.PasswordHasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed)
                    {
                        db.SecurityEvents.Add(new SecurityEvent
                        {
                            ActorId = user.Id, TargetUserId = user.Id, Action = "access_expired_denied", Result = "denied", At = now
                        });
                        await db.SaveChangesAsync(ct);
                    }
                    return null;
                }
                var decoy = new User();
                users.PasswordHasher.VerifyHashedPassword(decoy, _decoyHash ??= users.PasswordHasher.HashPassword(decoy, Guid.NewGuid().ToString()), password);
                return null;
            }
            return (await signin.CheckPasswordSignInAsync(user, password, true)).Succeeded ? user : null;
        }
        finally { gate.Release(); }
    }

    private static async Task<string?> Revoke(Database db, IQueryable<Session> target, DateTimeOffset now, CancellationToken ct)
    {
        var session = await target.Select(x => new { x.UserId, x.TokenHash }).SingleOrDefaultAsync(ct);
        if (session is null || await target.ExecuteDeleteAsync(ct) == 0) return null;
        db.SecurityEvents.Add(new SecurityEvent { ActorId = session.UserId, TargetUserId = session.UserId, Action = "logout", Result = "succeeded", At = now });
        return session.TokenHash;
    }
}
