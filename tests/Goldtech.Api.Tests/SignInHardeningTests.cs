using System.Net;
using System.Text.Json;
using Goldtech.Api.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class TicketTests
{
    private sealed class RequestWithBody : IHttpRequestBodyDetectionFeature { public bool CanHaveBody => true; }

    // Distinct peers keep a burst under the per-address window, as a distributed guesser would.
    private static async Task<int> SignInFrom(WebApplicationFactory<Program> app, string username, string password, int peer, string? bearer = null)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new { username, password });
        return (await app.Server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = new IPAddress([192, 0, 2, (byte)peer]);
            c.Request.Scheme = "https";
            c.Request.Host = new HostString("localhost");
            c.Request.Method = "POST";
            c.Request.Path = "/api/v1/auth/login";
            c.Request.ContentType = "application/json";
            c.Request.ContentLength = body.Length;
            c.Request.Body = new MemoryStream(body);
            // SendAsync otherwise reports a bodyless request and the JSON is never bound.
            c.Features.Set<IHttpRequestBodyDetectionFeature>(new RequestWithBody());
            if (bearer is not null) c.Request.Headers.Authorization = "Bearer " + bearer;
        })).Response.StatusCode;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelGuessesAllCountAndCannotOutrunLockout(bool carryingLiveSession)
    {
        var victim = await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        var other = await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        using var app = f.WithWebHostBuilder(_ => { });
        _ = app.Server;
        var bearer = carryingLiveSession ? victim.Token : null;
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        Task<int>[] wrong;
        Task<int> correct;
        int blockedBackends;
        // Holding the victim's row keeps every attempt in flight at once.
        await using (var hold = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\" = {victim.Id} FOR NO KEY UPDATE");
            wrong = Enumerable.Range(1, 20).Select(peer => SignInFrom(app, victim.Name, "Synthetic!WrongPassword", peer, bearer)).ToArray();
            await Task.Delay(TimeSpan.FromSeconds(2));
            correct = SignInFrom(app, victim.Name, PilotFixture.Password, 21, bearer);
            await Task.Delay(TimeSpan.FromSeconds(1));
            Assert.Equal(200, await SignInFrom(app, other.Name, PilotFixture.Password, 22).WaitAsync(TimeSpan.FromSeconds(10)));
            blockedBackends = await db.Database.SqlQueryRaw<int>(
                "SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync();
            await hold.RollbackAsync();
        }
        Assert.All(await Task.WhenAll(wrong), status => Assert.Equal(401, status));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByIdAsync(victim.Id.ToString()))!), "20 simultaneous failures must lock the account");
        Assert.Equal(401, await correct);
        // Queued attempts hold no database connection, so one account cannot drain the pool.
        Assert.Equal(1, blockedBackends);
    }

    private sealed class CountingHasher : PasswordHasher<User>
    {
        public int Verifications;
        public override PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref Verifications);
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    [Theory]
    [InlineData("wrong password")]
    [InlineData("unknown")]
    [InlineData("disabled")]
    [InlineData("locked")]
    public async Task EveryRejectedSignInCostsOnePasswordVerification(string state)
    {
        var account = await NewSession(DateTimeOffset.UtcNow.AddHours(1));
        var name = state == "unknown" ? $"nobody-{Guid.NewGuid():N}" : account.Name;
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(account.Id.ToString()))!;
        if (state == "disabled") { user.Enabled = false; Assert.True((await users.UpdateAsync(user)).Succeeded); }
        if (state == "locked") Assert.True((await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(5))).Succeeded);
        var hasher = new CountingHasher();
        using var app = f.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IPasswordHasher<User>>(hasher)));
        Assert.Equal(401, await SignInFrom(app, name, state == "wrong password" ? "Synthetic!WrongPassword" : PilotFixture.Password, 1));
        Assert.Equal(1, hasher.Verifications);
        if (state == "unknown") Assert.Null(await users.FindByNameAsync(name));
    }
}
