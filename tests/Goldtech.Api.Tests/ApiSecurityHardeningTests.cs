using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Ai;
using Goldtech.Api.Assets;
using Goldtech.Api.Data;
using Goldtech.Api.ProductService;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class ApiSecurityHardeningTests(PilotFixture f)
{
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? etag = null, string? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (etag is not null) req.Headers.TryAddWithoutValidation("If-Match", etag);
        return client.SendAsync(req);
    }

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    // F-19: Non-RenderIngress hides /openapi/v1.json in Staging/Production, emits security headers, and configures Kestrel caps.
    [Theory]
    [InlineData("Staging", HttpStatusCode.NotFound)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    [InlineData("Development", HttpStatusCode.OK)]
    public async Task NonRenderIngressGatesOpenApiEmitsSecurityHeadersAndConfiguresKestrelLimits(string environment, HttpStatusCode expectedOpenApi)
    {
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = Environment.GetEnvironmentVariable("ConnectionStrings__Database")
            }));
        });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });

        using var openApi = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(expectedOpenApi, openApi.StatusCode);

        using var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("nosniff", live.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", live.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal(RenderIngress.PermissionsPolicy, live.Headers.GetValues("Permissions-Policy").Single());
        Assert.Equal("no-store", live.Headers.CacheControl?.ToString());

        var kestrel = app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;
        Assert.False(kestrel.AddServerHeader);
        Assert.Equal(1024 * 1024, kestrel.Limits.MaxRequestBodySize);
    }

    // F-37: Unknown asset returns 404 not_found (never 404 technician_required); visible non-assigned asset returns 403 technician_required.
    [Theory]
    [InlineData("inspections")]
    [InlineData("component-changes")]
    public async Task AssetTechnicalErrorsNeverLeakExistence(string endpoint)
    {
        using var admin = f.Client(f.AssetAdminId);
        using var supervisor = f.Client(f.SupervisorId);
        using var other = f.Client(f.OtherId);

        var created = await Post(admin, "/api/v1/assets", new { description = "F37 host", specifications = "RAM16", condition = "Good", location = "Bench" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assetId = (await ReadJson(created)).GetProperty("id").GetGuid();
        var etag = created.Headers.ETag!.ToString();

        object payload = endpoint == "inspections"
            ? new { observation = "Synthetic observation", conditionObserved = "Good" }
            : new { newComponent = new { category = "Memory", serialNumber = "S1" }, slot = "DIMM1", notes = "Synthetic change" };

        // Unknown / invisible asset -> 404 not_found (NOT technician_required).
        var invisible = await Post(other, $"/api/v1/assets/{assetId}/{endpoint}", payload, etag);
        Assert.Equal(HttpStatusCode.NotFound, invisible.StatusCode);
        Assert.Equal("not_found", (await ReadJson(invisible)).GetProperty("code").GetString());

        var unknown = await Post(supervisor, $"/api/v1/assets/{Guid.NewGuid()}/{endpoint}", payload, etag);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("not_found", (await ReadJson(unknown)).GetProperty("code").GetString());

        // Visible asset where caller is not assigned Technician -> 403 technician_required.
        var forbidden = await Post(supervisor, $"/api/v1/assets/{assetId}/{endpoint}", payload, etag);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("technician_required", (await ReadJson(forbidden)).GetProperty("code").GetString());
    }

    // F-37: Replaying a stored inspection or component-change idempotency key after losing assignment or Technician role is rejected inside the tx.
    [Fact]
    public async Task AssetTechnicalIdempotencyReplayRechecksAssignmentAndRoleInsideTransaction()
    {
        using var admin = f.Client(f.AssetAdminId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);

        var created = await Post(admin, "/api/v1/assets", new { description = "F37 replay host", specifications = "RAM16", condition = "Good", location = "Bench" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assetId = (await ReadJson(created)).GetProperty("id").GetGuid();
        var path = $"/api/v1/assets/{assetId}";

        // Make technician BOTH custodian (so asset stays Visible after unassignment) AND assigned technician.
        var custody = await Post(admin, path + "/custody", new { userId = f.TechnicianId }, created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, custody.StatusCode);
        var assigned = await Post(supervisor, path + "/technician-assignment", new { technicianId = f.TechnicianId }, custody.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        var etag1 = assigned.Headers.ETag!.ToString();

        var inspKey = Guid.NewGuid().ToString();
        var inspPayload = new { observation = "Initial inspection", conditionObserved = "Good" };
        var inspFirst = await Post(tech, path + "/inspections", inspPayload, etag1, inspKey);
        Assert.Equal(HttpStatusCode.OK, inspFirst.StatusCode);
        var etag2 = inspFirst.Headers.ETag!.ToString();

        var compKey = Guid.NewGuid().ToString();
        var compPayload = new { newComponent = new { category = "Storage", serialNumber = "SSD-F37" }, slot = "M2-1", notes = "Initial install" };
        var compFirst = await Post(tech, path + "/component-changes", compPayload, etag2, compKey);
        Assert.Equal(HttpStatusCode.OK, compFirst.StatusCode);
        var etag3 = compFirst.Headers.ETag!.ToString();

        // Unassign technician while keeping technician as custodian (asset remains Visible -> must return 403 technician_required on replay).
        var unassigned = await Post(supervisor, path + "/technician-assignment", new { technicianId = (Guid?)null }, etag3);
        Assert.Equal(HttpStatusCode.OK, unassigned.StatusCode);

        var inspReplay = await Post(tech, path + "/inspections", inspPayload, etag1, inspKey);
        Assert.Equal(HttpStatusCode.Forbidden, inspReplay.StatusCode);
        Assert.Equal("technician_required", (await ReadJson(inspReplay)).GetProperty("code").GetString());

        var compReplay = await Post(tech, path + "/component-changes", compPayload, etag2, compKey);
        Assert.Equal(HttpStatusCode.Forbidden, compReplay.StatusCode);
        Assert.Equal("technician_required", (await ReadJson(compReplay)).GetProperty("code").GetString());

        // Also remove custody so asset is no longer Visible -> replay must return 404 not_found.
        var noCustody = await Post(admin, path + "/custody", new { userId = (Guid?)null }, unassigned.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, noCustody.StatusCode);

        var hiddenReplay = await Post(tech, path + "/inspections", inspPayload, etag1, inspKey);
        Assert.Equal(HttpStatusCode.NotFound, hiddenReplay.StatusCode);
        Assert.Equal("not_found", (await ReadJson(hiddenReplay)).GetProperty("code").GetString());

        // Re-assign and verify role loss also rejects replay with 403 technician_required.
        var reassigned = await Post(supervisor, path + "/technician-assignment", new { technicianId = f.TechnicianId }, noCustody.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
        var custodyBack = await Post(admin, path + "/custody", new { userId = f.TechnicianId }, reassigned.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, custodyBack.StatusCode);

        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var techUser = (await users.FindByIdAsync(f.TechnicianId.ToString()))!;
        Assert.True((await users.RemoveFromRoleAsync(techUser, "Technician")).Succeeded);
        try
        {
            var roleLostReplay = await Post(tech, path + "/inspections", inspPayload, etag1, inspKey);
            Assert.Equal(HttpStatusCode.Forbidden, roleLostReplay.StatusCode);
            Assert.Equal("technician_required", (await ReadJson(roleLostReplay)).GetProperty("code").GetString());
        }
        finally
        {
            Assert.True((await users.AddToRoleAsync(techUser, "Technician")).Succeeded);
        }
    }

    // F-38: Embedded NUL (\0) characters rejected with HTTP 400 across endpoints without DB writes or HTTP 500.
    [Fact]
    public async Task EmbeddedNulCharactersAreRejectedWith400WithoutDatabaseWrites()
    {
        using var loginHost = f.WithWebHostBuilder(_ => { });
        using var loginClient = loginHost.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        using var admin = f.Client(f.AssetAdminId);

        // Login and directory search
        Assert.Equal(HttpStatusCode.BadRequest, (await loginClient.PostAsJsonAsync("/api/v1/auth/login", new { username = "bad\0user", password = PilotFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await loginClient.PostAsJsonAsync("/api/v1/auth/login", new { username = f.LoginName, password = "bad\0password" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.GetAsync("/api/v1/directory/requesters?q=test%00query")).StatusCode);

        // Ticket creation + workflow commands
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var ticketsBefore = await db.Tickets.CountAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(requester, "/api/v1/tickets", new { title = "Bad\0title", description = "Clean" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(requester, "/api/v1/tickets", new { title = "Clean", description = "Bad\0desc" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(requester, "/api/v1/tickets", new { title = "Clean", description = "Clean", equipmentReference = "EQ\01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(requester, "/api/v1/tickets", new { title = "Clean", description = "Clean", draftOrigin = new { sourceText = "Src\0text", reviewAccepted = true } })).StatusCode);
        Assert.Equal(ticketsBefore, await db.Tickets.CountAsync());

        // Create clean ticket, assign & start, then reject NUL on worklog, findings, pending, diagnosis
        var created = await Post(requester, "/api/v1/tickets", new { title = "Clean ticket", description = "Clean description" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ticketId = (await ReadJson(created)).GetProperty("id").GetGuid();
        var etag = created.Headers.ETag!.ToString();
        var assigned = await Post(supervisor, $"/api/v1/tickets/{ticketId}/assign", new { technicianId = f.TechnicianId }, etag);
        var started = await Post(tech, $"/api/v1/tickets/{ticketId}/start", new { }, assigned.Headers.ETag!.ToString());
        var activeEtag = started.Headers.ETag!.ToString();
        var eventsBefore = await db.Events.CountAsync(e => e.TicketId == ticketId);

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{ticketId}/worklogs", new { text = "Work\0log" }, activeEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{ticketId}/findings", new { text = "Find\0ing" }, activeEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{ticketId}/pending", new { pendingReason = "WaitingForParts", pendingNote = "Note\0bad" }, activeEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{ticketId}/diagnosis", new { diagnosis = "Diag\0bad", evidence = "Clean", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, activeEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{ticketId}/diagnosis", new { diagnosis = "Clean", evidence = "Ev\0bad", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, activeEtag)).StatusCode);
        Assert.Equal(eventsBefore, await db.Events.CountAsync(e => e.TicketId == ticketId));

        // Assets + technical endpoints
        var assetsBefore = await db.Set<InternalAsset>().CountAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/v1/assets", new { description = "Asset\0bad", specifications = "Clean", condition = "Good", location = "Lab" })).StatusCode);
        Assert.Equal(assetsBefore, await db.Set<InternalAsset>().CountAsync());

        var assetRes = await Post(admin, "/api/v1/assets", new { description = "Clean asset", specifications = "Clean", condition = "Good", location = "Lab" });
        var assetId = (await ReadJson(assetRes)).GetProperty("id").GetGuid();
        var assetAssigned = await Post(supervisor, $"/api/v1/assets/{assetId}/technician-assignment", new { technicianId = f.TechnicianId }, assetRes.Headers.ETag!.ToString());
        var assetEtag = assetAssigned.Headers.ETag!.ToString();

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, $"/api/v1/assets/{assetId}/custody", new { userId = f.RequesterId, note = "Bad\0note" }, assetEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/assets/{assetId}/inspections", new { observation = "Obs\0bad", conditionObserved = "Good" }, assetEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/assets/{assetId}/component-changes", new { newComponent = new { category = "RAM\0bad" }, slot = "DIMM1", notes = "Clean" }, assetEtag)).StatusCode);

        // Product Service (RMA) endpoints
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync("ServiceStaff"))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("ServiceStaff"))).Succeeded);
        var staffUser = new User { Id = Guid.NewGuid(), UserName = $"staff-nul-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(staffUser, PilotFixture.Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(staffUser, "ServiceStaff")).Succeeded);
        var staffLogin = await loginClient.PostAsJsonAsync("/api/v1/auth/login", new { username = staffUser.UserName, password = PilotFixture.Password });
        Assert.Equal(HttpStatusCode.OK, staffLogin.StatusCode);
        using var staff = f.Client();
        staff.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", (await ReadJson(staffLogin)).GetProperty("accessToken").GetString());

        var rmaBefore = await db.Set<ProductServiceCase>().CountAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(staff, "/api/v1/product-service-cases", new { customerReference = "Cust\0bad", model = "M1", serialNumber = "S1", reportedIssue = "Issue", intakeCondition = "Clean" })).StatusCode);
        Assert.Equal(rmaBefore, await db.Set<ProductServiceCase>().CountAsync());

        var rmaRes = await Post(staff, "/api/v1/product-service-cases", new { customerReference = "Cust1", model = "M1", serialNumber = "S1", reportedIssue = "Issue", intakeCondition = "Clean" });
        Assert.Equal(HttpStatusCode.Created, rmaRes.StatusCode);
        var rmaId = (await ReadJson(rmaRes)).GetProperty("case").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, $"/api/v1/product-service-cases/{rmaId}/assign", new { technicianId = f.TechnicianId, findings = "Bad\0finding" }, rmaRes.Headers.ETag!.ToString())).StatusCode);

        // AI drafts endpoint
        var aiRes = await requester.PostAsJsonAsync("/api/v1/ai/document-drafts", new { task = "refine_ticket", sourceText = "Bad\0ai text", language = "en", recordKind = "ticket" });
        Assert.Equal(HttpStatusCode.BadRequest, aiRes.StatusCode);
    }

    // F-39: DraftProvider uses IHostEnvironment.IsStaging() (works with --environment Staging; rejects Production even if ASPNETCORE_ENVIRONMENT=Staging in config).
    [Fact]
    public async Task DraftProviderHonorsHostEnvironmentStagingAndRejectsProductionOverride()
    {
        var stagingConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "groq",
            ["Ai:Model"] = "openai/gpt-oss-20b",
            ["Ai:AllowExternalSynthetic"] = "true",
            ["Ai:SyntheticDataOnly"] = "true",
            ["Ai:groq:ApiKey"] = "synthetic-key-not-real"
        }).Build();

        // No ASPNETCORE_ENVIRONMENT in config: IHostEnvironment=Staging still succeeds (--environment Staging).
        var resolved = DraftProvider.Resolve(stagingConfig, QualificationFixtures.Host("Staging"));
        Assert.Equal("groq", resolved.Name);
        Assert.True(resolved.External);

        // Even if ASPNETCORE_ENVIRONMENT="Staging" is injected in config, IHostEnvironment=Production fails closed.
        var spoofedConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "groq",
            ["Ai:Model"] = "openai/gpt-oss-20b",
            ["Ai:AllowExternalSynthetic"] = "true",
            ["Ai:SyntheticDataOnly"] = "true",
            ["ASPNETCORE_ENVIRONMENT"] = "Staging",
            ["Ai:groq:ApiKey"] = "synthetic-key-not-real"
        }).Build();
        Assert.Equal("ai_configuration", Assert.Throws<AiDraftFailure>(() => DraftProvider.Resolve(spoofedConfig, QualificationFixtures.Host("Production"))).Code);

        // End-to-end via WebApplicationFactory with UseEnvironment("Staging") and no ASPNETCORE_ENVIRONMENT setting.
        using var app = f.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Staging");
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ai:Provider"] = "groq",
                ["Ai:Model"] = "openai/gpt-oss-20b",
                ["Ai:AllowExternalSynthetic"] = "true",
                ["Ai:SyntheticDataOnly"] = "true",
                ["Ai:groq:ApiKey"] = "synthetic-key-not-real"
            }));
        });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var authed = f.Client(f.RequesterId);
        client.DefaultRequestHeaders.Authorization = authed.DefaultRequestHeaders.Authorization;
        var cap = await client.GetFromJsonAsync<JsonElement>("/api/v1/ai/capabilities");
        Assert.True(cap.GetProperty("enabled").GetBoolean());
        Assert.True(cap.GetProperty("external").GetBoolean());
    }
}
