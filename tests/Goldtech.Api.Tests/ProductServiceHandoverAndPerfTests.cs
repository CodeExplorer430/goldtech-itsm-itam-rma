using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Goldtech.Api.ProductService;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class ProductServiceHandoverAndPerfTests(PilotFixture f, ITestOutputHelper output)
{
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? version = null, string? key = null)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        message.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (version is not null) message.Headers.TryAddWithoutValidation("If-Match", version);
        return client.SendAsync(message);
    }

    private static async Task<JsonElement> Body(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    private async Task<(Guid UserId, HttpClient Client)> CreateUserWithRoles(params string[] roleNames)
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in roleNames)
            if (!await roles.RoleExistsAsync(role))
                Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);

        var user = new User { Id = Guid.NewGuid(), UserName = "ps-handover-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        foreach (var role in roleNames)
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);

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
        return (user.Id, client);
    }

    private static object Intake => new
    {
        customerReference = "synthetic-handover-customer",
        model = "Synthetic Router",
        serialNumber = "SYNTH-HANDOVER-01",
        reportedIssue = "Intermittent link drops; not yet tested.",
        intakeCondition = "Intact casing"
    };

    private static async Task<(Guid Id, string Path, string Version)> CreateAssessingCase(HttpClient staff, HttpClient supervisor, HttpClient tech, Guid techId)
    {
        var created = await Post(staff, "/api/v1/product-service-cases", Intake);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Body(created)).GetProperty("case").GetProperty("id").GetGuid();
        var path = $"/api/v1/product-service-cases/{id}";
        var version = created.Headers.ETag!.ToString();

        var assigned = await Post(supervisor, path + "/assign", new { technicianId = techId }, version);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        version = assigned.Headers.ETag!.ToString();

        var started = await Post(tech, path + "/start", new { }, version);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        version = started.Headers.ETag!.ToString();

        var assessed = await Post(tech, path + "/assessment", new
        {
            findings = "Prior tech observed intermittent port blink.",
            disposition = "Further testing needed",
            evidence = "Bench visual observation only."
        }, version);
        Assert.Equal(HttpStatusCode.OK, assessed.StatusCode);
        return (id, path, assessed.Headers.ETag!.ToString());
    }

    [Fact]
    public async Task DisabledTechnicianHandoverPreservesHistoryAndRequiresNewAssessmentBeforeComplete()
    {
        var (_, staff) = await CreateUserWithRoles("ServiceStaff");
        var (techAId, techA) = await CreateUserWithRoles("Technician");
        var (techBId, techB) = await CreateUserWithRoles("Technician");
        using var ownedStaff = staff;
        using var ownedA = techA;
        using var ownedB = techB;
        using var supervisor = f.Client(f.SupervisorId);

        var (_, path, version) = await CreateAssessingCase(staff, supervisor, techA, techAId);

        // Disable Tech A while case is in Assessing.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var userA = await db.Users.SingleAsync(u => u.Id == techAId);
            userA.Enabled = false;
            await db.SaveChangesAsync();
        }

        // Supervisor hands over Assessing -> Assigned to Tech B with reason.
        var handoverKey = Guid.NewGuid().ToString();
        var handoverBody = new { technicianId = techBId, reason = "Tech A unavailable; reassigning active bench assessment." };
        var handover = await Post(supervisor, path + "/assign", handoverBody, version, handoverKey);
        Assert.Equal(HttpStatusCode.OK, handover.StatusCode);
        var handedOver = await Body(handover);
        var caseNode = handedOver.GetProperty("case");
        Assert.Equal("Assigned", caseNode.GetProperty("status").GetString());
        Assert.Equal(techBId, caseNode.GetProperty("technicianId").GetGuid());
        Assert.True(caseNode.GetProperty("assessmentReconfirmationRequired").GetBoolean());
        // Existing findings/disposition/evidence remain readable!
        Assert.Equal("Prior tech observed intermittent port blink.", caseNode.GetProperty("findings").GetString());
        Assert.Equal("Further testing needed", caseNode.GetProperty("disposition").GetString());
        Assert.Equal("Bench visual observation only.", caseNode.GetProperty("evidence").GetString());

        // Idempotent replay succeeds with identical body and does not duplicate events.
        var replay = await Post(supervisor, path + "/assign", handoverBody, version, handoverKey);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(handover.Headers.ETag, replay.Headers.ETag);
        Assert.Equal(handedOver.GetRawText(), (await Body(replay)).GetRawText());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(supervisor, path + "/assign", new { technicianId = techBId, reason = "Changed reason" }, version, handoverKey)).StatusCode);

        version = handover.Headers.ETag!.ToString();

        // History preserves all prior events and logs previous/new technician IDs + reason.
        var history = (await Body(await staff.GetAsync(path + "/history"))).GetProperty("items");
        Assert.Equal(5, history.GetArrayLength());
        var lastEvent = history[history.GetArrayLength() - 1];
        Assert.Equal("assign", lastEvent.GetProperty("action").GetString());
        Assert.Equal("Assigned", lastEvent.GetProperty("status").GetString());
        using var detailDoc = JsonDocument.Parse(lastEvent.GetProperty("detail").GetString()!);
        Assert.Equal(techAId, detailDoc.RootElement.GetProperty("previousTechnicianId").GetGuid());
        Assert.Equal(techBId, detailDoc.RootElement.GetProperty("technicianId").GetGuid());
        Assert.Equal("Assessing", detailDoc.RootElement.GetProperty("previousStatus").GetString());
        Assert.Equal("Tech A unavailable; reassigning active bench assessment.", detailDoc.RootElement.GetProperty("reason").GetString());

        // Re-enable Tech A and verify stale Tech A is still rejected on assessment/complete.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var userA = await db.Users.SingleAsync(u => u.Id == techAId);
            userA.Enabled = true;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound, (await Post(techA, path + "/assessment", new { findings = "X", disposition = "Y", evidence = "Z" }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(techA, path + "/complete", new { }, version)).StatusCode);

        // Tech B cannot complete before starting.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(techB, path + "/complete", new { }, version)).StatusCode);

        // Tech B starts Assessing, still cannot silently certify prior assessment notes!
        var startedByB = await Post(techB, path + "/start", new { }, version);
        Assert.Equal(HttpStatusCode.OK, startedByB.StatusCode);
        Assert.True((await Body(startedByB)).GetProperty("case").GetProperty("assessmentReconfirmationRequired").GetBoolean());
        version = startedByB.Headers.ETag!.ToString();

        var prematureComplete = await Post(techB, path + "/complete", new { }, version);
        Assert.Equal(HttpStatusCode.Conflict, prematureComplete.StatusCode);
        Assert.Equal("assessment_required", (await Body(prematureComplete)).GetProperty("code").GetString());

        // Tech B records fresh assessment, clearing reconfirmation flag, then completes and staff releases.
        var assessedByB = await Post(techB, path + "/assessment", new
        {
            findings = "Confirmed faulty WAN port after continuity check.",
            disposition = "Board replacement recommended",
            evidence = "Multimeter continuity check on pins 1-8."
        }, version);
        Assert.Equal(HttpStatusCode.OK, assessedByB.StatusCode);
        Assert.False((await Body(assessedByB)).GetProperty("case").GetProperty("assessmentReconfirmationRequired").GetBoolean());
        version = assessedByB.Headers.ETag!.ToString();

        var completed = await Post(techB, path + "/complete", new { }, version);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal("Assessed", (await Body(completed)).GetProperty("case").GetProperty("status").GetString());
        version = completed.Headers.ETag!.ToString();

        var released = await Post(staff, path + "/release", new { recipientReference = "customer-rep", externalApprovalReference = "paper-signoff-01" }, version);
        Assert.Equal(HttpStatusCode.OK, released.StatusCode);
        Assert.Equal("Released", (await Body(released)).GetProperty("case").GetProperty("status").GetString());
    }

    [Fact]
    public async Task RemovedRoleTechnicianHandoverRejectsPreviousTechEvenWithRetainedReadRole()
    {
        var (_, staff) = await CreateUserWithRoles("ServiceStaff");
        var (techAId, techA) = await CreateUserWithRoles("Technician", "ServiceStaff");
        var (techBId, techB) = await CreateUserWithRoles("Technician");
        using var ownedStaff = staff;
        using var ownedA = techA;
        using var ownedB = techB;
        using var supervisor = f.Client(f.SupervisorId);

        var (_, path, version) = await CreateAssessingCase(staff, supervisor, techA, techAId);

        // Remove Technician role from Tech A while retaining ServiceStaff read access.
        using (var scope = f.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var userA = (await users.FindByIdAsync(techAId.ToString()))!;
            Assert.True((await users.RemoveFromRoleAsync(userA, "Technician")).Succeeded);
        }

        var handover = await Post(supervisor, path + "/assign", new { technicianId = techBId, reason = "Role changed" }, version);
        Assert.Equal(HttpStatusCode.OK, handover.StatusCode);
        version = handover.Headers.ETag!.ToString();

        // Tech A can still GET via ServiceStaff, but cannot mutate assessment/complete (403 assigned_technician_required).
        Assert.Equal(HttpStatusCode.OK, (await techA.GetAsync(path)).StatusCode);
        var startByB = await Post(techB, path + "/start", new { }, version);
        Assert.Equal(HttpStatusCode.OK, startByB.StatusCode);
        version = startByB.Headers.ETag!.ToString();

        var rejectedAssess = await Post(techA, path + "/assessment", new { findings = "Unauthorized", disposition = "None", evidence = "None" }, version);
        Assert.Equal(HttpStatusCode.Forbidden, rejectedAssess.StatusCode);
        Assert.Equal("assigned_technician_required", (await Body(rejectedAssess)).GetProperty("code").GetString());

        var rejectedComplete = await Post(techA, path + "/complete", new { }, version);
        Assert.Equal(HttpStatusCode.Forbidden, rejectedComplete.StatusCode);
    }

    [Fact]
    public async Task HandoverEnforcesValidationAuthorizationAndConcurrentSingleWinner()
    {
        var (_, staff) = await CreateUserWithRoles("ServiceStaff");
        var (techAId, techA) = await CreateUserWithRoles("Technician");
        var (techBId, techB) = await CreateUserWithRoles("Technician");
        var (techCId, techC) = await CreateUserWithRoles("Technician");
        var (disabledTechId, disabledTech) = await CreateUserWithRoles("Technician");
        using var ownedStaff = staff;
        using var ownedA = techA;
        using var ownedB = techB;
        using var ownedC = techC;
        using var ownedDisabled = disabledTech;
        using var supervisor = f.Client(f.SupervisorId);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var user = await db.Users.SingleAsync(u => u.Id == disabledTechId);
            user.Enabled = false;
            await db.SaveChangesAsync();
        }

        var (_, path, version) = await CreateAssessingCase(staff, supervisor, techA, techAId);

        // Input validation on Reason (\0 and length > 1000).
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, path + "/assign", new { technicianId = techBId, reason = "bad\0reason" }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, path + "/assign", new { technicianId = techBId, reason = new string('r', 1001) }, version)).StatusCode);

        // Disabled or non-Technician target rejected.
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, path + "/assign", new { technicianId = disabledTechId }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, path + "/assign", new { technicianId = f.RequesterId }, version)).StatusCode);

        // Non-Supervisor rejected.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(staff, path + "/assign", new { technicianId = techBId }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(techA, path + "/assign", new { technicianId = techBId }, version)).StatusCode);

        // Competing concurrent reassignments from Assessing: exactly one 200 OK winner, one 412 loser.
        var racers = await Task.WhenAll(
            Post(supervisor, path + "/assign", new { technicianId = techBId, reason = "Handover B" }, version),
            Post(supervisor, path + "/assign", new { technicianId = techCId, reason = "Handover C" }, version));
        Assert.Single(racers, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(racers, r => r.StatusCode == HttpStatusCode.PreconditionFailed);
    }

    private sealed class SqlCounterInterceptor : DbCommandInterceptor
    {
        public ConcurrentBag<string> Commands { get; } = [];

        public void Reset() => Commands.Clear();

        public int DomainCommandCount => Commands.Count(sql =>
            sql.Contains("ProductServiceCases", StringComparison.Ordinal) ||
            sql.Contains("CustomerProducts", StringComparison.Ordinal) ||
            sql.Contains("RmaRecords", StringComparison.Ordinal) ||
            sql.Contains("SET TRANSACTION READ ONLY", StringComparison.OrdinalIgnoreCase));

        public int ReadSelectCount => Commands.Count(sql =>
            sql.Contains("ProductServiceCases", StringComparison.Ordinal));

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return new ValueTask<InterceptionResult<int>>(result);
        }
    }

    [Fact]
    public async Task RmaListExecutesBoundedSingleJoinedQueryAcross105CasesAndValidatesBeforeTransaction()
    {
        var (techId, techClient) = await CreateUserWithRoles("Technician");
        var (_, staffClient) = await CreateUserWithRoles("ServiceStaff");
        using var ownedTech = techClient;
        using var ownedStaff = staffClient;

        const int seedCount = 105;
        var seededIds = new List<Guid>(seedCount);
        var techAssignedCount = 0;

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            for (var i = 0; i < seedCount; i++)
            {
                var number = await db.Database.SqlQuery<long>($"SELECT nextval('product_service_number') AS \"Value\"").SingleAsync();
                var product = new CustomerProduct
                {
                    Id = Guid.NewGuid(),
                    CustomerReference = $"perf-cust-{i:D3}",
                    Model = $"Synthetic Model {i:D3}",
                    SerialNumber = $"SN-PERF-{number:D6}"
                };
                var assignToTech = i % 5 == 0;
                if (assignToTech) techAssignedCount++;
                var serviceCase = new ProductServiceCase
                {
                    Id = Guid.NewGuid(),
                    Number = number,
                    ProductId = product.Id,
                    IntakeBy = f.SupervisorId,
                    TechnicianId = assignToTech ? techId : null,
                    Status = assignToTech ? "Assigned" : "Received",
                    ReceivedAt = DateTimeOffset.UtcNow,
                    ReportedIssue = $"Synthetic issue #{i}",
                    IntakeCondition = "Normal"
                };
                var rma = new RmaRecord
                {
                    Id = Guid.NewGuid(),
                    CaseId = serviceCase.Id,
                    Reference = $"GT-RMA-{number:D6}"
                };
                db.AddRange(product, serviceCase, rma);
                seededIds.Add(serviceCase.Id);
            }
            await db.SaveChangesAsync();
        }

        var counter = new SqlCounterInterceptor();
        using var perfFactory = f.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<Database>(options =>
                options.UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database")).AddInterceptors(counter))));
        using var countedStaff = perfFactory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        countedStaff.DefaultRequestHeaders.Authorization = staffClient.DefaultRequestHeaders.Authorization;
        using var countedTech = perfFactory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        countedTech.DefaultRequestHeaders.Authorization = techClient.DefaultRequestHeaders.Authorization;

        // Invalid page inputs rejected BEFORE opening DB transaction (0 domain/SET TRANSACTION commands).
        counter.Reset();
        Assert.Equal(HttpStatusCode.BadRequest, (await countedStaff.GetAsync("/api/v1/product-service-cases?limit=101")).StatusCode);
        Assert.Equal(0, counter.DomainCommandCount);

        counter.Reset();
        Assert.Equal(HttpStatusCode.BadRequest, (await countedStaff.GetAsync("/api/v1/product-service-cases?after=-1")).StatusCode);
        Assert.Equal(0, counter.DomainCommandCount);

        // Measure limit=100 page 1.
        counter.Reset();
        var sw100 = Stopwatch.StartNew();
        var page1Resp = await countedStaff.GetAsync("/api/v1/product-service-cases?limit=100");
        sw100.Stop();
        Assert.Equal(HttpStatusCode.OK, page1Resp.StatusCode);
        var domainCount100 = counter.DomainCommandCount;
        var selectCount100 = counter.ReadSelectCount;
        Assert.InRange(domainCount100, 1, 3);
        Assert.Equal(1, selectCount100);

        var page1 = await Body(page1Resp);
        var items1 = page1.GetProperty("items");
        Assert.Equal(100, items1.GetArrayLength());
        var nextCursor = page1.GetProperty("nextCursor").GetInt64();
        Assert.True(nextCursor > 0);

        // Verify strictly ascending order and complete joined DTO fields.
        long prevNumber = 0;
        var seenIds = new HashSet<Guid>();
        foreach (var item in items1.EnumerateArray())
        {
            var num = item.GetProperty("case").GetProperty("number").GetInt64();
            Assert.True(num > prevNumber);
            prevNumber = num;
            seenIds.Add(item.GetProperty("case").GetProperty("id").GetGuid());
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("product").GetProperty("serialNumber").GetString()));
            Assert.StartsWith("GT-RMA-", item.GetProperty("rma").GetProperty("reference").GetString());
        }

        // Measure page 2 via cursor and confirm all seeded IDs are reachable across pages with constant SQL count.
        long? cursor = nextCursor;
        while (cursor.HasValue)
        {
            counter.Reset();
            var nextResp = await countedStaff.GetAsync($"/api/v1/product-service-cases?limit=100&after={cursor.Value}");
            Assert.Equal(HttpStatusCode.OK, nextResp.StatusCode);
            Assert.Equal(domainCount100, counter.DomainCommandCount);
            Assert.Equal(1, counter.ReadSelectCount);
            var nextBody = await Body(nextResp);
            foreach (var item in nextBody.GetProperty("items").EnumerateArray())
            {
                var num = item.GetProperty("case").GetProperty("number").GetInt64();
                Assert.True(num > prevNumber);
                prevNumber = num;
                seenIds.Add(item.GetProperty("case").GetProperty("id").GetGuid());
            }
            var nc = nextBody.GetProperty("nextCursor");
            cursor = nc.ValueKind == JsonValueKind.Null ? null : nc.GetInt64();
        }
        Assert.All(seededIds, id => Assert.Contains(id, seenIds));

        // Compare limit=10 vs limit=100: SQL command count stays identical (O(1), not O(N)).
        counter.Reset();
        var smallResp = await countedStaff.GetAsync("/api/v1/product-service-cases?limit=10");
        Assert.Equal(HttpStatusCode.OK, smallResp.StatusCode);
        Assert.Equal(domainCount100, counter.DomainCommandCount);
        Assert.Equal(1, counter.ReadSelectCount);

        // Technician scoping returns strictly assigned cases with the same constant query count.
        counter.Reset();
        var techResp = await countedTech.GetAsync("/api/v1/product-service-cases?limit=100");
        Assert.Equal(HttpStatusCode.OK, techResp.StatusCode);
        Assert.Equal(domainCount100, counter.DomainCommandCount);
        var techItems = (await Body(techResp)).GetProperty("items");
        Assert.Equal(techAssignedCount, techItems.GetArrayLength());
        Assert.All(techItems.EnumerateArray(), item => Assert.Equal(techId, item.GetProperty("case").GetProperty("technicianId").GetGuid()));

        output.WriteLine($"F-15 measured: limit=100 domainCommands={domainCount100} (selects={selectCount100}), elapsed={sw100.ElapsedMilliseconds}ms, totalSeeded={seedCount}");
    }
}
