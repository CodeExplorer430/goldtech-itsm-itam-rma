using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class TicketTests
{
    [Fact]
    public async Task SimultaneousDuplicateCreatesPersistOnlyOneTicketAndAudit()
    {
        using var client = f.Client(f.RequesterId);
        var key = Guid.NewGuid().ToString();
        var payload = new { title = "Concurrent retry", description = "Synthetic duplicate create fixture" };
        var results = await Task.WhenAll(Post(client, "/api/v1/tickets", payload, key: key), Post(client, "/api/v1/tickets", payload, key: key));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(await results[0].Content.ReadAsStringAsync(), await results[1].Content.ReadAsStringAsync());
        var id = (await Body(results[0])).GetProperty("id").GetGuid();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.Equal(1, await db.Tickets.CountAsync(t => t.Id == id));
        Assert.Equal(1, await db.Events.CountAsync(t => t.TicketId == id));
        Assert.Equal(1, await db.Commands.CountAsync(t => t.ActorId == f.RequesterId && t.Key == key));
    }
    [Fact]
    public async Task ExpiredRetryKeyCanExecuteNewCreateWithoutUniqueConstraintFailure()
    {
        using var client = f.Client(f.RequesterId);
        var key = Guid.NewGuid().ToString();
        var payload = new { title = "Expired retry", description = "Synthetic expiration fixture" };
        var original = await Post(client, "/api/v1/tickets", payload, key: key);
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        var firstId = (await Body(original)).GetProperty("id").GetGuid();
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            await db.Commands.Where(x => x.ActorId == f.RequesterId && x.Key == key).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        }
        var retry = await Post(client, "/api/v1/tickets", payload, key: key);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.NotEqual(firstId, (await Body(retry)).GetProperty("id").GetGuid());
        using var verify = f.Services.CreateScope();
        Assert.Equal(1, await verify.ServiceProvider.GetRequiredService<Database>().Commands.CountAsync(x => x.ActorId == f.RequesterId && x.Key == key));
    }
    private async Task<(Guid Id, string Name, string Token)> NewSession(DateTimeOffset expiresAt)
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = new User { Id = Guid.NewGuid(), UserName = $"session-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = SessionAuth.Hash(token), ExpiresAt = expiresAt });
        await db.SaveChangesAsync();
        return (user.Id, user.UserName, token);
    }
    [Fact]
    public async Task ExpiredSessionIsRejectedBeforeAccessingTickets()
    {
        var account = await NewSession(DateTimeOffset.UtcNow.AddSeconds(-1));
        using var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/tickets")).StatusCode);
    }
    [Fact]
    public async Task ConcurrentLogoutCannotFailOrDuplicateSecurityAudit()
    {
        var account = await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        using var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account.Token);
        var results = await Task.WhenAll(client.PostAsJsonAsync("/api/v1/auth/logout", new { }), client.PostAsJsonAsync("/api/v1/auth/logout", new { }));
        Assert.Contains(results, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.All(results, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Unauthorized }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.False(await db.Sessions.AnyAsync(s => s.UserId == account.Id));
        Assert.Equal(1, await db.SecurityEvents.CountAsync(s => s.ActorId == account.Id && s.Action == "logout"));
    }
    [Fact]
    public async Task DeadSessionCookieDoesNotBlockSigningInAgain()
    {
        var account = await NewSession(DateTimeOffset.UtcNow.AddSeconds(-1));
        using var client = f.Client();
        client.DefaultRequestHeaders.Add("Cookie", "__Host-Goldtech=" + account.Token);
        var credentials = new { username = account.Name, password = PilotFixture.Password, useCookies = true };
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/auth/login", credentials)).StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://localhost");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/login", credentials)).StatusCode);
    }
    [Fact]
    public async Task PasswordFailuresLockNewSignInsWithoutRevokingLiveSession()
    {
        var account = await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        using var client = f.Client();
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login", new { username = account.Name, password = "Synthetic!WrongPassword" })).StatusCode);
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByIdAsync(account.Id.ToString()))!));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login", new { username = account.Name, password = PilotFixture.Password })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CookieSignInRevokesOnlyTheSessionItReplacesAfterCredentialsAreVerified(bool sameUser)
    {
        var old = await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        var next = sameUser ? old : await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        // A fresh host keeps these attempts out of the shared fixture's login window.
        using var app = f.WithWebHostBuilder(_ => { });
        HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var holder = Client();
        holder.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", old.Token);
        using var browser = Client();
        browser.DefaultRequestHeaders.Add("Cookie", "__Host-Goldtech=" + old.Token);
        browser.DefaultRequestHeaders.Add("Origin", "https://localhost");
        Task<HttpResponseMessage> SignIn(string password, bool useCookies) =>
            browser.PostAsJsonAsync("/api/v1/auth/login", new { username = next.Name, password, useCookies });

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn("Synthetic!WrongPassword", true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignIn(PilotFixture.Password, false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await holder.GetAsync("/api/v1/auth/me")).StatusCode);

        var login = await SignIn(PilotFixture.Password, true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await holder.GetAsync("/api/v1/auth/me")).StatusCode);
        var replacement = login.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-Goldtech=", StringComparison.Ordinal)).Split(';')[0];
        using var current = Client();
        current.DefaultRequestHeaders.Add("Cookie", replacement);
        Assert.Equal(HttpStatusCode.OK, (await current.GetAsync("/api/v1/auth/me")).StatusCode);
        // The stale cookie is still presented here: signing in again must neither fail nor audit a second revocation.
        Assert.Equal(HttpStatusCode.OK, (await SignIn(PilotFixture.Password, true)).StatusCode);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.Equal(1, await db.SecurityEvents.CountAsync(e => e.ActorId == old.Id && e.Action == "logout"));
        // Bearer and earlier cookie sessions survive, plus the second account's original session.
        Assert.Equal(sameUser ? 3 : 4, await db.Sessions.CountAsync(x => x.UserId == next.Id));
    }
}
