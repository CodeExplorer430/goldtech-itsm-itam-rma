using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[CollectionDefinition("PostgreSQL", DisableParallelization = true)]
public sealed class DatabaseCollection : ICollectionFixture<PilotFixture> { }

public sealed class PilotFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Synthetic!Pilot042";
    public Guid RequesterId { get; private set; }
    public Guid TechnicianId { get; private set; }
    public Guid OtherId { get; private set; }
    public Guid SupervisorId { get; private set; }
    public Guid AssetAdminId { get; private set; }
    public string LoginName { get; private set; } = "";
    private readonly Dictionary<Guid, string> _tokens = [];
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Database")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Database to an isolated PostgreSQL database ending _test.");
        if (!new NpgsqlConnectionStringBuilder(connection).Database!.EndsWith("_test", StringComparison.Ordinal))
            throw new InvalidOperationException("Integration database must end _test; no shared application database is allowed.");
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = connection,
            ["OpenApi:Enabled"] = "true",
            // Prevent the live background retention timer from racing against explicit retention tests on the shared test database.
            ["Retention:Enabled"] = "false",
            // Shared fixture executes hundreds of tests under the same synthetic accounts; dedicated rate-limit suites construct isolated factories with production defaults.
            ["RateLimits:AnonymousPerMinute"] = "10000",
            ["RateLimits:LoginPerMinute"] = "10000",
            ["RateLimits:AuthenticatedUserPerMinute"] = "10000",
            ["RateLimits:GlobalAuthenticatedPerMinute"] = "10000",
            ["RateLimits:AiPerUserPerMinute"] = "10000",
            ["RateLimits:ReportsPerUserPerMinute"] = "10000"
        }));
    }
    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        await db.Database.MigrateAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in new[] { "Requester", "Technician", "Supervisor", "AssetAdmin" })
            if (!await roles.RoleExistsAsync(role)) Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);
        RequesterId = await AddUser(scope.ServiceProvider, "Requester");
        TechnicianId = await AddUser(scope.ServiceProvider, "Technician");
        OtherId = await AddUser(scope.ServiceProvider, "Requester");
        SupervisorId = await AddUser(scope.ServiceProvider, "Supervisor");
        AssetAdminId = await AddUser(scope.ServiceProvider, "AssetAdmin");
        LoginName = (await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByIdAsync(OtherId.ToString()))!.UserName!;
    }
    private async Task<Guid> AddUser(IServiceProvider services, string role)
    {
        var users = services.GetRequiredService<UserManager<User>>();
        var user = new User { Id = Guid.NewGuid(), UserName = $"test-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _tokens[user.Id] = token;
        var db = services.GetRequiredService<Database>();
        db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = SessionAuth.Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();
        return user.Id;
    }
    public HttpClient Client(Guid? user = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        if (user.HasValue) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens[user.Value]);
        return client;
    }
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();
}

[Collection("PostgreSQL")]
public sealed partial class TicketTests(PilotFixture f)
{
    private static async Task<JsonElement> Body(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? etag = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-Match", etag);
        return client.SendAsync(request);
    }
    private async Task<(Guid Id, string Etag)> Create(HttpClient client)
    {
        var response = await Post(client, "/api/v1/tickets", new { title = "Synthetic printer issue", description = "Printing not tested; possible cable fault." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await Body(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.ToString());
    }
    [Fact]
    public async Task CompleteLifecyclePreservesNarrativeAndAudit()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await Create(requester);
        var steps = new (HttpClient Client, string Op, object Body, string Status)[]
        {
            (supervisor, "assign", new { technicianId = f.TechnicianId, text = "Internal assignment note" }, "Assigned"),
            (tech, "start", new { text = "Internal start note" }, "InProgress"),
            (tech, "worklogs", new { text = "Cable inspected; not replaced." }, "InProgress"),
            (tech, "findings", new { text = "Loose test cable found." }, "InProgress"),
            (tech, "diagnosis", new { diagnosis = "Loose connection", evidence = "Synthetic cable continuity result", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, "InProgress"),
            (tech, "resolve", new { text = "Synthetic test outcome recorded by technician." }, "Resolved"),
            (requester, "reopen", new { }, "Assigned"),
            (tech, "start", new { }, "InProgress"),
            (tech, "diagnosis", new { diagnosis = "Connection restored", evidence = "Second synthetic continuity check", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, "InProgress"),
            (tech, "resolve", new { text = "Second synthetic outcome." }, "Resolved"),
            (requester, "close", new { }, "Closed")
        };
        foreach (var step in steps)
        {
            var response = await Post(step.Client, $"/api/v1/tickets/{id}/{step.Op}", step.Body, etag);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await Body(response);
            Assert.Equal(step.Status, body.GetProperty("status").GetString());
            if (step.Client == requester) Assert.Equal("", body.GetProperty("findings").GetString());
            etag = response.Headers.ETag!.ToString();
        }
        var ticket = await Body(await requester.GetAsync($"/api/v1/tickets/{id}"));
        Assert.Equal("Printing not tested; possible cable fault.", ticket.GetProperty("description").GetString());
        Assert.Equal("", ticket.GetProperty("findings").GetString());
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("verifiedDiagnosisId").ValueKind);
        var ownTickets = (await Body(await requester.GetAsync("/api/v1/tickets"))).GetProperty("items");
        var ownTicket = Assert.Single(ownTickets.EnumerateArray(), t => t.GetProperty("id").GetGuid() == id);
        Assert.Equal("", ownTicket.GetProperty("findings").GetString());
        Assert.Equal(JsonValueKind.Null, ownTicket.GetProperty("verifiedDiagnosisId").ValueKind);
        var historyPath = $"/api/v1/tickets/{id}/history";
        var firstPage = await Body(await requester.GetAsync(historyPath + "?limit=3"));
        Assert.Equal(new[] { "create", "assign", "start" }, firstPage.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("action").GetString()));
        Assert.All(firstPage.GetProperty("items").EnumerateArray().Skip(1), e => Assert.Equal(JsonValueKind.Null, e.GetProperty("text").ValueKind));
        var cursor = firstPage.GetProperty("nextCursor").GetInt64();
        var secondPage = await Body(await requester.GetAsync($"{historyPath}?after={cursor}&limit=5"));
        Assert.Equal(new[] { "resolve", "reopen", "start", "resolve", "close" }, secondPage.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("action").GetString()));
        Assert.Equal("Synthetic test outcome recorded by technician.", secondPage.GetProperty("items")[0].GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Null, secondPage.GetProperty("nextCursor").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.GetAsync($"/api/v1/tickets/{id}/diagnosis")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/v1/tickets/{id}/diagnosis")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync($"/api/v1/tickets/{id}/diagnosis")).StatusCode);
        var history = (await Body(await tech.GetAsync(historyPath))).GetProperty("items");
        Assert.Equal(12, history.GetArrayLength());
        Assert.Equal(f.RequesterId, history[0].GetProperty("actorId").GetGuid());
        Assert.Contains(history.EnumerateArray(), e => e.GetProperty("text").GetString() == "Cable inspected; not replaced.");
        var assignment = history.EnumerateArray().Single(e => e.GetProperty("action").GetString() == "assign");
        using var assignmentData = JsonDocument.Parse(assignment.GetProperty("text").GetString()!);
        Assert.Equal("Internal assignment note", assignmentData.RootElement.GetProperty("note").GetString());
        Assert.Equal(f.TechnicianId, assignmentData.RootElement.GetProperty("technicianId").GetGuid());
        Assert.Equal(JsonValueKind.Null, assignmentData.RootElement.GetProperty("previousTechnicianId").ValueKind);
    }
    [Fact]
    public async Task ObjectAccessAndAssignmentAreResourceScoped()
    {
        using var requester = f.Client(f.RequesterId);
        using var other = f.Client(f.OtherId);
        using var tech = f.Client(f.TechnicianId);
        using var anonymous = f.Client();
        var (id, etag) = await Create(requester);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync($"/api/v1/tickets/{id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, "/api/v1/tickets", new { title = "Manual", description = "Synthetic", requesterId = f.OtherId, sourceChannel = "Phone" })).StatusCode);
    }
    [Fact]
    public async Task PreconditionsAndFailedTransitionsDoNotWriteHistory()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        var (id, etag) = await Create(requester);
        var path = $"/api/v1/tickets/{id}/assign";
        Assert.Equal((HttpStatusCode)428, (await Post(supervisor, path, new { technicianId = f.TechnicianId })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Post(supervisor, path, new { technicianId = f.TechnicianId }, "\"0\"")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(requester, $"/api/v1/tickets/{id}/close", new { }, etag)).StatusCode);
        var ticket = await Body(await requester.GetAsync($"/api/v1/tickets/{id}"));
        Assert.Equal(1, ticket.GetProperty("version").GetInt64());
        Assert.Single((await Body(await requester.GetAsync($"/api/v1/tickets/{id}/history"))).GetProperty("items").EnumerateArray());
    }
    [Fact]
    public async Task IdempotencyReplaysOnceAndRejectsChangedPayload()
    {
        using var client = f.Client(f.RequesterId);
        var key = Guid.NewGuid().ToString();
        var input = new { title = "Retry", description = "Synthetic retry fixture" };
        var first = await Post(client, "/api/v1/tickets", input, key: key);
        var second = await Post(client, "/api/v1/tickets", input, key: key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(client, "/api/v1/tickets", new { title = "Changed", description = "Synthetic retry fixture" }, key: key)).StatusCode);
        var id = (await Body(first)).GetProperty("id").GetGuid();
        Assert.Single((await Body(await client.GetAsync($"/api/v1/tickets/{id}/history"))).GetProperty("items").EnumerateArray());
    }
    [Fact]
    public async Task ValidationAndPaginationAreBounded()
    {
        using var client = f.Client(f.RequesterId);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "/api/v1/tickets", new { title = "", description = "Synthetic" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "/api/v1/tickets", new { title = "Synthetic", description = "Synthetic", sourceChannel = "Unknown" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/tickets?limit=101")).StatusCode);
        await Create(client); await Create(client);
        var page = await Body(await client.GetAsync("/api/v1/tickets?limit=1"));
        Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.False(string.IsNullOrWhiteSpace(page.GetProperty("nextCursor").GetString()));
        var cursor = page.GetProperty("nextCursor").GetString();
        var next = await Body(await client.GetAsync("/api/v1/tickets?limit=1&cursor=" + Uri.EscapeDataString(cursor!)));
        Assert.NotEqual(page.GetProperty("items")[0].GetProperty("id").GetGuid(), next.GetProperty("items")[0].GetProperty("id").GetGuid());
        var cursorParts = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor!)).Split('|');
        var offsetTime = DateTimeOffset.ParseExact(cursorParts[0], "O", System.Globalization.CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(8));
        var offsetCursor = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{offsetTime:O}|{cursorParts[1]}"));
        var offsetResponse = await client.GetAsync("/api/v1/tickets?limit=1&cursor=" + Uri.EscapeDataString(offsetCursor));
        Assert.Equal(HttpStatusCode.OK, offsetResponse.StatusCode);
        var offsetPage = await Body(offsetResponse);
        Assert.Equal(next.GetProperty("items")[0].GetProperty("id").GetGuid(), offsetPage.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/tickets?cursor=not-base64")).StatusCode);
        var (id, etag) = await Create(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, $"/api/v1/tickets/{id}/worklogs", new { text = new string('x', 10001) }, etag)).StatusCode);
    }
    [Fact]
    public async Task LoginIssuesOpaqueSessionAndLogoutRevokesIt()
    {
        using var client = f.Client();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = f.LoginName, password = PilotFixture.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await Body(login)).GetProperty("accessToken").GetString();
        Assert.Equal(64, token!.Length);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }
    [Fact]
    public async Task DisabledAccountCannotUseExistingSession()
    {
        // Use a fresh account so this negative case cannot invalidate another test's shared account.
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var user = new User { Id = Guid.NewGuid(), UserName = $"disabled-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = SessionAuth.Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();
        using var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        user.Enabled = false;
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }
    [Fact]
    public async Task CookieMutationsRequireAntiforgeryToken()
    {
        using var client = f.Client();
        client.DefaultRequestHeaders.Add("Origin", "https://localhost");
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = f.LoginName, password = PilotFixture.Password, useCookies = true });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-Goldtech=", StringComparison.Ordinal)).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        // A non-Bearer header must never fall back to the cookie while bypassing CSRF checks.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", "malformed");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "/api/v1/tickets", new { title = "CSRF", description = "Synthetic" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "/api/v1/tickets", new { title = "CSRF", description = "Synthetic" })).StatusCode);
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        var antiforgeryCookie = csrf.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", cookie + "; " + antiforgeryCookie);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (await Body(csrf)).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Created, (await Post(client, "/api/v1/tickets", new { title = "CSRF", description = "Synthetic authorized write" })).StatusCode);
    }

    [Fact]
    public async Task ConcurrentCommandsHaveSingleWinnerAndSingleAudit()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        var (id, etag) = await Create(requester);
        var responses = await Task.WhenAll(
            Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, etag),
            Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, etag));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.PreconditionFailed);
        var history = await Body(await requester.GetAsync($"/api/v1/tickets/{id}/history"));
        Assert.Equal(2, history.GetProperty("items").GetArrayLength());
    }
    [Fact]
    public async Task SecurityStampChangeInvalidatesExistingSession()
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var user = new User { Id = Guid.NewGuid(), UserName = $"stamp-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = SessionAuth.Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();
        using var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.True((await users.UpdateSecurityStampAsync(user)).Succeeded);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task IdempotentReplayRechecksCurrentRecordAccess()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (own, ownVersion) = await StartTicket(supervisor, supervisor, tech);
        var findings = await Post(tech, $"/api/v1/tickets/{own}/findings", new { text = "Internal finding" }, ownVersion);
        Assert.Equal(HttpStatusCode.OK, findings.StatusCode);
        var diagnosis = await Post(tech, $"/api/v1/tickets/{own}/diagnosis", new { diagnosis = "Internal diagnosis", evidence = "Internal test result", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, findings.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, diagnosis.StatusCode);
        var resolved = await Post(tech, $"/api/v1/tickets/{own}/resolve", new { text = "Public resolution" }, diagnosis.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        var closeVersion = resolved.Headers.ETag!.ToString();
        var closeKey = Guid.NewGuid().ToString();
        var closePath = $"/api/v1/tickets/{own}/close";
        var closed = await Post(supervisor, closePath, new { }, closeVersion, closeKey);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal("Internal finding", (await Body(closed)).GetProperty("findings").GetString());

        var (id, etag) = await Create(requester);
        var key = Guid.NewGuid().ToString();
        var path = $"/api/v1/tickets/{id}/assign";
        Assert.Equal(HttpStatusCode.OK, (await Post(supervisor, path, new { technicianId = f.TechnicianId }, etag, key)).StatusCode);
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(f.SupervisorId.ToString()))!;
        Assert.True((await users.RemoveFromRoleAsync(user, "Supervisor")).Succeeded);
        try
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Post(supervisor, path, new { technicianId = f.TechnicianId }, etag, key)).StatusCode);
            var replay = await Post(supervisor, closePath, new { }, closeVersion, closeKey);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(closed.Headers.ETag, replay.Headers.ETag);
            var body = await Body(replay);
            Assert.Equal("Closed", body.GetProperty("status").GetString());
            Assert.Equal("", body.GetProperty("findings").GetString());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("verifiedDiagnosisId").ValueKind);
        }
        finally { Assert.True((await users.AddToRoleAsync(user, "Supervisor")).Succeeded); }
    }

    [Fact]
    public async Task PublishedOpenApiMatchesRunningBackend()
    {
        using var client = f.Client();
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var runtime = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync());
        var published = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "openapi-v1.json")));
        var matches = System.Text.Json.Nodes.JsonNode.DeepEquals(published, runtime);
        if (!matches) await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "runtime-openapi.json"), runtime!.ToJsonString());
        Assert.True(matches, "Published OpenAPI differs from the running backend contract; see runtime-openapi.json in test output.");
    }
    [Fact]
    public async Task HealthChecksVerifyProcessAndMigratedDatabase()
    {
        using var client = f.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }
    [Fact]
    public async Task DatabaseRejectsAuditMutationEvenThroughDirectSql()
    {
        using var client = f.Client(f.RequesterId);
        var (id, _) = await Create(client);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Events\" SET \"Action\" = 'tampered' WHERE \"TicketId\" = {id}"));
        Assert.Equal("P0001", error.SqlState);
        var history = await Body(await client.GetAsync($"/api/v1/tickets/{id}/history"));
        Assert.Equal("create", history.GetProperty("items")[0].GetProperty("action").GetString());
    }

}

public sealed class UnavailableDatabaseFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = "Host=127.0.0.1;Port=1;Database=unavailable_test;Username=synthetic;Password=synthetic;Timeout=1"
        }));
    }
}

[Collection("PostgreSQL")]
public sealed class FailureBoundaryTests
{
    [Fact]
    public async Task DatabaseOutageFailsReadinessWhileProcessRemainsLive()
    {
        await using var factory = new UnavailableDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }
    [Fact]
    public async Task HttpApiIsRejectedWithCorrelatedProblemDetails()
    {
        await using var factory = new UnavailableDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });
        var response = await client.GetAsync("/api/v1/tickets");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("https_required", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("correlationId").GetString()));
        Assert.Equal(problem.GetProperty("correlationId").GetString(), response.Headers.GetValues("X-Correlation-ID").Single());
    }
    [Fact]
    public async Task UnauthenticatedApiIsRejectedWithCorrelatedProblemDetails()
    {
        await using var factory = new UnavailableDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var response = await client.GetAsync("/api/v1/tickets");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("http_401", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("correlationId").GetString()));
        Assert.Equal(problem.GetProperty("correlationId").GetString(), response.Headers.GetValues("X-Correlation-ID").Single());
    }
}
