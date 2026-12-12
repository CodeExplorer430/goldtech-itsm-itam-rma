using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Goldtech.Api.Data;
using Goldtech.Api.Security;

namespace Goldtech.Api.Identity;

public sealed class SessionAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, Database db, UserManager<User> users, ActiveSessionRateLimitIndex sessionIndex) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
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
        var hash = Hash(token);
        // Lockout gates sign-in only: anyone who knows a username can trigger it, so it must not end live sessions.
        var session = await db.Sessions.SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > DateTimeOffset.UtcNow, Context.RequestAborted);
        var user = session is null ? null : await users.FindByIdAsync(session.UserId.ToString());
        if (user is null || !user.Enabled || session!.SecurityStamp != user.SecurityStamp)
        {
            sessionIndex.Remove(hash);
            return AuthenticateResult.Fail("Invalid session");
        }
        sessionIndex.Track(hash, session.ExpiresAt);
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()), new("session", session!.Id.ToString()) };
        claims.AddRange((await users.GetRolesAsync(user)).Select(r => new Claim(ClaimTypes.Role, r)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }
}
public record LoginRequest(string Username, string Password, bool UseCookies = false);
public static class IdentityEndpoints
{
    // Identity drops a failed-attempt count that collides with another write, so checks run one at a time per username.
    // Waiting happens here, before any database connection is taken. A fixed set of stripes bounds memory for any input.
    // shortcut: serialises one API instance only; add a pg_advisory_xact_lock inside the gate before running more than one.
    private static readonly SemaphoreSlim[] SignInGates = Enumerable.Range(0, 4096).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private static string? _decoyHash;
    public static void MapIdentityEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/auth/csrf", (HttpContext ctx, Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf) =>
            Results.Ok(new { token = csrf.GetAndStoreTokens(ctx).RequestToken })).RequireAuthorization();
        app.MapPost("/api/v1/auth/login", async (LoginRequest input, HttpContext ctx, UserManager<User> users, SignInManager<User> signin, Database db, ActiveSessionRateLimitIndex sessionIndex) =>
        {
            if (string.IsNullOrWhiteSpace(input.Username) || input.Username.Length > 256 || string.IsNullOrEmpty(input.Password) || input.Password.Length > 1024 || InputText.HasAnyNul(input.Username, input.Password))
                return Results.Problem(statusCode: 400, title: "Invalid login input");
            // Login CSRF: browsers must send the configured same-origin Origin header.
            if (input.UseCookies && ctx.Request.Headers.Origin != $"{ctx.Request.Scheme}://{ctx.Request.Host}")
                return Results.Problem(statusCode: 403, title: "Same-origin login required");
            var user = await CheckCredentials(input, users, signin, db, ctx.RequestAborted);
            if (user is null)
                return Results.Problem(statusCode: 401, title: "Invalid credentials");
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var tokenHash = SessionAuth.Hash(token);
            var expiry = DateTimeOffset.UtcNow.AddHours(8);
            string? revokedPreviousHash = null;
            await using var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted);
            // A replaced cookie would otherwise stay valid until expiry with nobody able to sign it out.
            if (input.UseCookies && ctx.Request.Cookies["__Host-Goldtech"] is { Length: > 0 and <= 128 } previous)
            {
                var previousHash = SessionAuth.Hash(previous);
                revokedPreviousHash = await Revoke(db, db.Sessions.Where(x => x.TokenHash == previousHash), ctx.RequestAborted);
            }
            db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = tokenHash, ExpiresAt = expiry });
            db.SecurityEvents.Add(new SecurityEvent { ActorId = user.Id, Action = "login", At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ctx.RequestAborted);
            await tx.CommitAsync(ctx.RequestAborted);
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
        app.MapGet("/api/v1/auth/me", (ClaimsPrincipal user) => Results.Ok(new { id = user.FindFirstValue(ClaimTypes.NameIdentifier), roles = user.FindAll(ClaimTypes.Role).Select(x => x.Value) })).RequireAuthorization();
        app.MapPost("/api/v1/auth/logout", async (HttpContext ctx, Database db, ActiveSessionRateLimitIndex sessionIndex) =>
        {
            var id = Guid.Parse(ctx.User.FindFirstValue("session")!);
            await using var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted);
            var revokedHash = await Revoke(db, db.Sessions.Where(x => x.Id == id), ctx.RequestAborted);
            if (revokedHash is null) return Results.NoContent();
            await db.SaveChangesAsync(ctx.RequestAborted);
            await tx.CommitAsync(ctx.RequestAborted);
            sessionIndex.Remove(revokedHash);
            ctx.Response.Cookies.Delete("__Host-Goldtech", new CookieOptions { Secure = true, Path = "/" });
            return Results.NoContent();
        }).RequireAuthorization();
    }
    private static async Task<User?> CheckCredentials(LoginRequest input, UserManager<User> users, SignInManager<User> signin, Database db, CancellationToken ct)
    {
        var gate = SignInGates[(uint)users.NormalizeName(input.Username).GetHashCode() % (uint)SignInGates.Length];
        await gate.WaitAsync(ct);
        try
        {
            // A live cookie or token already loaded its user; a stale copy would lose the count or miss the lockout.
            db.ChangeTracker.Clear();
            var user = await users.FindByNameAsync(input.Username);
            if (user is null || !user.Enabled || await users.IsLockedOutAsync(user))
            {
                // Identity would not hash for these; do the same work so timing does not reveal which usernames exist.
                var decoy = new User();
                users.PasswordHasher.VerifyHashedPassword(decoy, _decoyHash ??= users.PasswordHasher.HashPassword(decoy, Guid.NewGuid().ToString()), input.Password);
                return null;
            }
            return (await signin.CheckPasswordSignInAsync(user, input.Password, true)).Succeeded ? user : null;
        }
        finally { gate.Release(); }
    }
    // The delete row-locks: of concurrent revocations only one removes the row, so only one is audited.
    private static async Task<string?> Revoke(Database db, IQueryable<Session> target, CancellationToken ct)
    {
        var session = await target.Select(x => new { x.UserId, x.TokenHash }).SingleOrDefaultAsync(ct);
        if (session is null || await target.ExecuteDeleteAsync(ct) == 0) return null;
        db.SecurityEvents.Add(new SecurityEvent { ActorId = session.UserId, Action = "logout", At = DateTimeOffset.UtcNow });
        return session.TokenHash;
    }
}
