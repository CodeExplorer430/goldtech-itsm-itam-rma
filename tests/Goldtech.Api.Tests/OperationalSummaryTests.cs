using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Assets;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Goldtech.Api.ProductService;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class OperationalSummaryTests(PilotFixture f)
{
    private async Task<(Guid UserId, HttpClient Client)> CreateUser(params string[] roleNames)
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in roleNames)
            if (!await roles.RoleExistsAsync(role))
                Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);

        var user = new User { Id = Guid.NewGuid(), UserName = "summary-" + Guid.NewGuid().ToString("N") };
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

    private static void AssertRestrictedAssetSection(JsonElement assets)
    {
        Assert.Equal("restricted", assets.GetProperty("scope").GetString());
        foreach (var field in new[] { "total", "active", "inRepair", "retired", "assignedToCustodian", "assignedToTechnician" })
            Assert.Equal(JsonValueKind.Null, assets.GetProperty(field).ValueKind);
    }

    private static void AssertRestrictedRmaSection(JsonElement rma)
    {
        Assert.Equal("restricted", rma.GetProperty("scope").GetString());
        foreach (var field in new[] { "total", "received", "assigned", "assessing", "assessed", "released" })
            Assert.Equal(JsonValueKind.Null, rma.GetProperty(field).ValueKind);
    }

    private sealed class QueryCaptureInterceptor : DbCommandInterceptor
    {
        public ConcurrentBag<string> Queries { get; } = [];
        public void Reset() => Queries.Clear();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Queries.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Queries.Add(command.CommandText);
            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }
    }

    [Fact]
    public async Task OperationalSummaryEnforcesRoleScopesAndReturnsNullForRestrictedSections()
    {
        var (reqId, reqClient) = await CreateUser("Requester");
        var (techId, techClient) = await CreateUser("Technician");
        var (assetAdminId, assetAdminClient) = await CreateUser("AssetAdmin");
        var (serviceStaffId, serviceStaffClient) = await CreateUser("ServiceStaff");
        var (supervisorId, supervisorClient) = await CreateUser("Supervisor");
        var (techAssetId, techAssetClient) = await CreateUser("Technician", "AssetAdmin");
        var (reqStaffId, reqStaffClient) = await CreateUser("Requester", "ServiceStaff");

        using var _1 = reqClient;
        using var _2 = techClient;
        using var _3 = assetAdminClient;
        using var _4 = serviceStaffClient;
        using var _5 = supervisorClient;
        using var _6 = techAssetClient;
        using var _7 = reqStaffClient;

        // Capture baseline company totals before seeding our deterministic slice.
        var baseline = await (await supervisorClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        var baseTickets = baseline.GetProperty("tickets");
        var baseAssets = baseline.GetProperty("assets");
        var baseRma = baseline.GetProperty("rmaCases");

        var now = DateTimeOffset.UtcNow;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();

            // Seed 6 tickets covering every status + pending + requester/tech ownership.
            db.Tickets.AddRange(
                new Ticket { Id = Guid.NewGuid(), RequesterId = reqId, ReportedBy = reqId, TechnicianId = null, Title = "S-Open", Description = "d", Status = "Open", CreatedAt = now },
                new Ticket { Id = Guid.NewGuid(), RequesterId = reqId, ReportedBy = reqId, TechnicianId = techId, Title = "S-Assigned", Description = "d", Status = "Assigned", CreatedAt = now },
                new Ticket { Id = Guid.NewGuid(), RequesterId = reqStaffId, ReportedBy = reqStaffId, TechnicianId = techId, Title = "S-InProg-Pending", Description = "d", Status = "InProgress", PendingReason = "WaitingForParts", CreatedAt = now },
                new Ticket { Id = Guid.NewGuid(), RequesterId = techId, ReportedBy = techId, TechnicianId = techAssetId, Title = "S-Resolved", Description = "d", Status = "Resolved", CreatedAt = now },
                new Ticket { Id = Guid.NewGuid(), RequesterId = assetAdminId, ReportedBy = assetAdminId, TechnicianId = techAssetId, Title = "S-Closed", Description = "d", Status = "Closed", CreatedAt = now },
                new Ticket { Id = Guid.NewGuid(), RequesterId = supervisorId, ReportedBy = supervisorId, TechnicianId = null, Title = "S-Open-Unassigned2", Description = "d", Status = "Open", CreatedAt = now });

            // Seed 5 assets across Active, InRepair, Retired, and Other (Not tested).
            async Task AddAsset(string condition, Guid? custodian, Guid? technician)
            {
                var seq = await db.Database.SqlQueryRaw<long>("SELECT nextval('\"AssetServiceTags\"') AS \"Value\"").SingleAsync();
                db.Add(new InternalAsset
                {
                    Id = Guid.NewGuid(),
                    ServiceTag = $"GT-AST-{seq:D6}",
                    QrToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                    Description = "Summary Asset",
                    Specifications = "Spec",
                    Condition = condition,
                    Location = "Lab",
                    CustodianId = custodian,
                    TechnicianId = technician,
                    CreatedAt = now
                });
            }
            await AddAsset("Good", reqId, null);
            await AddAsset("Operational", null, techId);
            await AddAsset("In Repair", reqId, techId);
            await AddAsset("Retired - disposed", null, null);
            await AddAsset("Not tested", null, null);

            // Seed 5 RMA cases across all 5 statuses.
            async Task AddRma(string status, Guid? technician)
            {
                var num = await db.Database.SqlQuery<long>($"SELECT nextval('product_service_number') AS \"Value\"").SingleAsync();
                var prod = new CustomerProduct { Id = Guid.NewGuid(), CustomerReference = "sum-cust", Model = "SumModel", SerialNumber = $"SUM-{num}" };
                var c = new ProductServiceCase { Id = Guid.NewGuid(), Number = num, ProductId = prod.Id, IntakeBy = serviceStaffId, TechnicianId = technician, Status = status, ReceivedAt = now, ReportedIssue = "Issue", IntakeCondition = "OK" };
                var rma = new RmaRecord { Id = Guid.NewGuid(), CaseId = c.Id, Reference = $"GT-RMA-{num:D6}" };
                db.AddRange(prod, c, rma);
            }
            await AddRma("Received", null);
            await AddRma("Assigned", techId);
            await AddRma("Assessing", techId);
            await AddRma("Assessed", techAssetId);
            await AddRma("Released", techAssetId);

            await db.SaveChangesAsync();
        }

        // 1. Supervisor: company scope on all 3 sections with exact deltas.
        var supResp = await supervisorClient.GetAsync("/api/v1/reports/operational-summary");
        Assert.Equal(HttpStatusCode.OK, supResp.StatusCode);
        var sup = await supResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(DateTimeOffset.TryParse(sup.GetProperty("generatedAt").GetString(), out _));

        var supTickets = sup.GetProperty("tickets");
        Assert.Equal("company", supTickets.GetProperty("scope").GetString());
        Assert.Equal(baseTickets.GetProperty("total").GetInt32() + 6, supTickets.GetProperty("total").GetInt32());
        Assert.Equal(baseTickets.GetProperty("open").GetInt32() + 2, supTickets.GetProperty("open").GetInt32());
        Assert.Equal(baseTickets.GetProperty("assigned").GetInt32() + 1, supTickets.GetProperty("assigned").GetInt32());
        Assert.Equal(baseTickets.GetProperty("inProgress").GetInt32() + 1, supTickets.GetProperty("inProgress").GetInt32());
        Assert.Equal(baseTickets.GetProperty("pending").GetInt32() + 1, supTickets.GetProperty("pending").GetInt32());
        Assert.Equal(baseTickets.GetProperty("resolved").GetInt32() + 1, supTickets.GetProperty("resolved").GetInt32());
        Assert.Equal(baseTickets.GetProperty("closed").GetInt32() + 1, supTickets.GetProperty("closed").GetInt32());
        var expectedUnassigned = baseTickets.GetProperty("unassigned").GetInt32() + 2;
        Assert.Equal(expectedUnassigned, supTickets.GetProperty("unassigned").GetInt32());

        var supAssets = sup.GetProperty("assets");
        Assert.Equal("company", supAssets.GetProperty("scope").GetString());
        Assert.Equal(baseAssets.GetProperty("total").GetInt32() + 5, supAssets.GetProperty("total").GetInt32());
        Assert.Equal(baseAssets.GetProperty("active").GetInt32() + 2, supAssets.GetProperty("active").GetInt32());
        Assert.Equal(baseAssets.GetProperty("inRepair").GetInt32() + 1, supAssets.GetProperty("inRepair").GetInt32());
        Assert.Equal(baseAssets.GetProperty("retired").GetInt32() + 1, supAssets.GetProperty("retired").GetInt32());
        Assert.Equal(baseAssets.GetProperty("assignedToCustodian").GetInt32() + 2, supAssets.GetProperty("assignedToCustodian").GetInt32());
        Assert.Equal(baseAssets.GetProperty("assignedToTechnician").GetInt32() + 2, supAssets.GetProperty("assignedToTechnician").GetInt32());

        var supRma = sup.GetProperty("rmaCases");
        Assert.Equal("company", supRma.GetProperty("scope").GetString());
        Assert.Equal(baseRma.GetProperty("total").GetInt32() + 5, supRma.GetProperty("total").GetInt32());
        Assert.Equal(baseRma.GetProperty("received").GetInt32() + 1, supRma.GetProperty("received").GetInt32());
        Assert.Equal(baseRma.GetProperty("assigned").GetInt32() + 1, supRma.GetProperty("assigned").GetInt32());
        Assert.Equal(baseRma.GetProperty("assessing").GetInt32() + 1, supRma.GetProperty("assessing").GetInt32());
        Assert.Equal(baseRma.GetProperty("assessed").GetInt32() + 1, supRma.GetProperty("assessed").GetInt32());
        Assert.Equal(baseRma.GetProperty("released").GetInt32() + 1, supRma.GetProperty("released").GetInt32());

        // 2. Requester: personal tickets (unassigned = null), restricted assets & RMA (all nulls!).
        var req = await (await reqClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        var reqTickets = req.GetProperty("tickets");
        Assert.Equal("personal", reqTickets.GetProperty("scope").GetString());
        Assert.Equal(2, reqTickets.GetProperty("total").GetInt32());
        Assert.Equal(1, reqTickets.GetProperty("open").GetInt32());
        Assert.Equal(1, reqTickets.GetProperty("assigned").GetInt32());
        Assert.Equal(JsonValueKind.Null, reqTickets.GetProperty("unassigned").ValueKind);
        AssertRestrictedAssetSection(req.GetProperty("assets"));
        AssertRestrictedRmaSection(req.GetProperty("rmaCases"));

        // 3. Technician: assigned tickets (RequesterId == actor || TechnicianId == actor) + unassigned queue, restricted assets, assigned RMA.
        var tech = await (await techClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        var techTickets = tech.GetProperty("tickets");
        Assert.Equal("assigned", techTickets.GetProperty("scope").GetString());
        Assert.Equal(3, techTickets.GetProperty("total").GetInt32()); // 2 assigned to tech + 1 requested by tech
        Assert.Equal(1, techTickets.GetProperty("assigned").GetInt32());
        Assert.Equal(1, techTickets.GetProperty("inProgress").GetInt32());
        Assert.Equal(1, techTickets.GetProperty("pending").GetInt32());
        Assert.Equal(1, techTickets.GetProperty("resolved").GetInt32());
        Assert.Equal(expectedUnassigned, techTickets.GetProperty("unassigned").GetInt32());
        AssertRestrictedAssetSection(tech.GetProperty("assets"));
        var techRma = tech.GetProperty("rmaCases");
        Assert.Equal("assigned", techRma.GetProperty("scope").GetString());
        Assert.Equal(2, techRma.GetProperty("total").GetInt32());
        Assert.Equal(0, techRma.GetProperty("received").GetInt32());
        Assert.Equal(1, techRma.GetProperty("assigned").GetInt32());
        Assert.Equal(1, techRma.GetProperty("assessing").GetInt32());
        Assert.Equal(0, techRma.GetProperty("assessed").GetInt32());
        Assert.Equal(0, techRma.GetProperty("released").GetInt32());

        // 4. AssetAdmin: personal tickets, company assets, restricted RMA.
        var aa = await (await assetAdminClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("personal", aa.GetProperty("tickets").GetProperty("scope").GetString());
        Assert.Equal(1, aa.GetProperty("tickets").GetProperty("closed").GetInt32());
        Assert.Equal(JsonValueKind.Null, aa.GetProperty("tickets").GetProperty("unassigned").ValueKind);
        Assert.Equal(supAssets.GetRawText(), aa.GetProperty("assets").GetRawText());
        AssertRestrictedRmaSection(aa.GetProperty("rmaCases"));

        // 5. ServiceStaff: personal tickets, restricted assets, company RMA.
        var ss = await (await serviceStaffClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("personal", ss.GetProperty("tickets").GetProperty("scope").GetString());
        Assert.Equal(0, ss.GetProperty("tickets").GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, ss.GetProperty("tickets").GetProperty("unassigned").ValueKind);
        AssertRestrictedAssetSection(ss.GetProperty("assets"));
        Assert.Equal(supRma.GetRawText(), ss.GetProperty("rmaCases").GetRawText());

        // 6. Dual-role: Technician + AssetAdmin => assigned tickets, company assets, assigned RMA.
        var ta = await (await techAssetClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("assigned", ta.GetProperty("tickets").GetProperty("scope").GetString());
        Assert.Equal(2, ta.GetProperty("tickets").GetProperty("total").GetInt32());
        Assert.Equal(1, ta.GetProperty("tickets").GetProperty("resolved").GetInt32());
        Assert.Equal(1, ta.GetProperty("tickets").GetProperty("closed").GetInt32());
        Assert.Equal(expectedUnassigned, ta.GetProperty("tickets").GetProperty("unassigned").GetInt32());
        Assert.Equal(supAssets.GetRawText(), ta.GetProperty("assets").GetRawText());
        Assert.Equal("assigned", ta.GetProperty("rmaCases").GetProperty("scope").GetString());
        Assert.Equal(2, ta.GetProperty("rmaCases").GetProperty("total").GetInt32());
        Assert.Equal(1, ta.GetProperty("rmaCases").GetProperty("assessed").GetInt32());
        Assert.Equal(1, ta.GetProperty("rmaCases").GetProperty("released").GetInt32());

        // 7. Dual-role: Requester + ServiceStaff => personal tickets, restricted assets, company RMA.
        var rs = await (await reqStaffClient.GetAsync("/api/v1/reports/operational-summary")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("personal", rs.GetProperty("tickets").GetProperty("scope").GetString());
        Assert.Equal(1, rs.GetProperty("tickets").GetProperty("total").GetInt32());
        Assert.Equal(1, rs.GetProperty("tickets").GetProperty("inProgress").GetInt32());
        Assert.Equal(1, rs.GetProperty("tickets").GetProperty("pending").GetInt32());
        Assert.Equal(JsonValueKind.Null, rs.GetProperty("tickets").GetProperty("unassigned").ValueKind);
        AssertRestrictedAssetSection(rs.GetProperty("assets"));
        Assert.Equal(supRma.GetRawText(), rs.GetProperty("rmaCases").GetRawText());

        // 8. Verify restricted sections issue zero SQL queries against InternalAssets/ProductServiceCases.
        var interceptor = new QueryCaptureInterceptor();
        using var spyFactory = f.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddDbContext<Database>(o => o.UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database")).AddInterceptors(interceptor))));
        using var spyReq = spyFactory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        spyReq.DefaultRequestHeaders.Authorization = reqClient.DefaultRequestHeaders.Authorization;

        interceptor.Reset();
        Assert.Equal(HttpStatusCode.OK, (await spyReq.GetAsync("/api/v1/reports/operational-summary")).StatusCode);
        Assert.DoesNotContain(interceptor.Queries, q => q.Contains("InternalAssets", StringComparison.Ordinal));
        Assert.DoesNotContain(interceptor.Queries, q => q.Contains("ProductServiceCases", StringComparison.Ordinal));
        Assert.Contains(interceptor.Queries, q => q.Contains("count(*)", StringComparison.OrdinalIgnoreCase));
    }
}
