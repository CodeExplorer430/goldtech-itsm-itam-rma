using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Goldtech.Api.Data;

namespace Goldtech.Api.Identity;

public sealed class SessionAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, Database db, UserManager<User> users) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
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
        if (user is null || !user.Enabled || session!.SecurityStamp != user.SecurityStamp) return AuthenticateResult.Fail("Invalid session");
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()), new("session", session!.Id.ToString()) };
        claims.AddRange((await users.GetRolesAsync(user)).Select(r => new Claim(ClaimTypes.Role, r)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }
}
public record LoginRequest(string Username, string Password, bool UseCookies = false);
public static class IdentityEndpoints
{
    public static void MapIdentityEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/auth/csrf", (HttpContext ctx, Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf) =>
            Results.Ok(new { token = csrf.GetAndStoreTokens(ctx).RequestToken })).RequireAuthorization();
        app.MapPost("/api/v1/auth/login", async (LoginRequest input, HttpContext ctx, UserManager<User> users, SignInManager<User> signin, Database db) =>
        {
            if (string.IsNullOrWhiteSpace(input.Username) || input.Username.Length > 256 || string.IsNullOrEmpty(input.Password) || input.Password.Length > 1024)
                return Results.Problem(statusCode: 400, title: "Invalid login input");
            // Login CSRF: browsers must send the configured same-origin Origin header.
            if (input.UseCookies && ctx.Request.Headers.Origin != $"{ctx.Request.Scheme}://{ctx.Request.Host}")
                return Results.Problem(statusCode: 403, title: "Same-origin login required");
            var user = await users.FindByNameAsync(input.Username);
            if (user is null || !user.Enabled || !(await signin.CheckPasswordSignInAsync(user, input.Password, true)).Succeeded)
                return Results.Problem(statusCode: 401, title: "Invalid credentials");
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var expiry = DateTimeOffset.UtcNow.AddHours(8);
            await using var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted);
            // A replaced cookie would otherwise stay valid until expiry with nobody able to sign it out.
            if (input.UseCookies && ctx.Request.Cookies["__Host-Goldtech"] is { Length: > 0 and <= 128 } previous)
            {
                var previousHash = SessionAuth.Hash(previous);
                await Revoke(db, db.Sessions.Where(x => x.TokenHash == previousHash), ctx.RequestAborted);
            }
            db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = SessionAuth.Hash(token), ExpiresAt = expiry });
            db.SecurityEvents.Add(new SecurityEvent { ActorId = user.Id, Action = "login", At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ctx.RequestAborted);
            await tx.CommitAsync(ctx.RequestAborted);
            ctx.Response.Headers.CacheControl = "no-store";
            if (input.UseCookies)
            {
                ctx.Response.Cookies.Append("__Host-Goldtech", token, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = expiry });
                return Results.Ok(new { expiresAt = expiry });
            }
            return Results.Ok(new { accessToken = token, tokenType = "Bearer", expiresAt = expiry });
        }).RequireRateLimiting("login");
        app.MapGet("/api/v1/auth/me", (ClaimsPrincipal user) => Results.Ok(new { id = user.FindFirstValue(ClaimTypes.NameIdentifier), roles = user.FindAll(ClaimTypes.Role).Select(x => x.Value) })).RequireAuthorization();
        app.MapPost("/api/v1/auth/logout", async (HttpContext ctx, Database db) =>
        {
            var id = Guid.Parse(ctx.User.FindFirstValue("session")!);
            await using var tx = await db.Database.BeginTransactionAsync(ctx.RequestAborted);
            if (!await Revoke(db, db.Sessions.Where(x => x.Id == id), ctx.RequestAborted)) return Results.NoContent();
            await db.SaveChangesAsync(ctx.RequestAborted);
            await tx.CommitAsync(ctx.RequestAborted);
            ctx.Response.Cookies.Delete("__Host-Goldtech", new CookieOptions { Secure = true, Path = "/" });
            return Results.NoContent();
        }).RequireAuthorization();
    }
    // The delete row-locks: of concurrent revocations only one removes the row, so only one is audited.
    private static async Task<bool> Revoke(Database db, IQueryable<Session> target, CancellationToken ct)
    {
        var actor = await target.Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(ct);
        if (actor is null || await target.ExecuteDeleteAsync(ct) == 0) return false;
        db.SecurityEvents.Add(new SecurityEvent { ActorId = actor.Value, Action = "logout", At = DateTimeOffset.UtcNow });
        return true;
    }
}
