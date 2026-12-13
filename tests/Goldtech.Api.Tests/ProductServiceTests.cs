using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Goldtech.Api.ProductService;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed partial class ProductServiceTests(PilotFixture f)
{
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? version = null, string? key = null)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        message.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (version is not null) message.Headers.TryAddWithoutValidation("If-Match", version);
        return client.SendAsync(message);
    }
    private static async Task<JsonElement> Body(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    private async Task<HttpClient> Staff()
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync("ServiceStaff")) Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("ServiceStaff"))).Succeeded);
        var user = new User { Id = Guid.NewGuid(), UserName = "rma-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, "ServiceStaff")).Succeeded);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = user.Id, SecurityStamp = user.SecurityStamp!, TokenHash = SessionAuth.Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await db.SaveChangesAsync();
        var client = f.Client(); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
    private static object Intake => new { customerReference = "synthetic-customer", model = "Synthetic Mouse", serialNumber = "SYNTHETIC-001", reportedIssue = "Not tested; intermittent connection.", intakeCondition = "Synthetic observation" };
    private static async Task<(string Path, string Version, JsonElement Record)> Create(HttpClient staff)
    {
        var r = await Post(staff, "/api/v1/product-service-cases", Intake);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = await Body(r);
        return ("/api/v1/product-service-cases/" + body.GetProperty("case").GetProperty("id").GetGuid(), r.Headers.ETag!.ToString(), body);
    }
    [Fact]
    public async Task FullProductServiceLifecyclePreservesProductAndPhysicalSignatureBoundary()
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId);
        var (path, version, original) = await Create(staff);
        Assert.StartsWith("GT-RMA-", original.GetProperty("rma").GetProperty("reference").GetString());
        var phases = new (HttpClient Client, string Op, object Input, string Expected)[] {
            (supervisor,"assign",new {technicianId=f.TechnicianId},"Assigned"),
            (tech,"start",new {},"Assessing"),
            (tech,"assessment",new {findings="Synthetic human findings",disposition="Further evaluation recommended",evidence="Synthetic controlled test"},"Assessing"),
            (tech,"complete",new {},"Assessed"),
            (staff,"release",new {recipientReference="synthetic-recipient",externalApprovalReference="synthetic-paper-ref"},"Released") };
        foreach (var phase in phases)
        {
            var r = await Post(phase.Client, path + "/" + phase.Op, phase.Input, version);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal(phase.Expected, (await Body(r)).GetProperty("case").GetProperty("status").GetString());
            version = r.Headers.ETag!.ToString();
            if (phase.Expected == "Assessed")
            {
                Assert.Equal(HttpStatusCode.BadRequest, (await Post(staff, path + "/release", new { }, version)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await Post(tech, path + "/release", new { recipientReference = "synthetic", externalApprovalReference = "synthetic" }, version)).StatusCode);
            }
        }
        var report = await Body(await staff.GetAsync(path + "/report"));
        Assert.Equal("", report.GetProperty("physicalSignature").GetString()); Assert.Equal("", report.GetProperty("approvalSignature").GetString()); Assert.False(report.GetProperty("isDraft").GetBoolean());
        var record = report.GetProperty("record");
        Assert.Equal(original.GetProperty("product").GetRawText(), record.GetProperty("product").GetRawText());
        Assert.Equal("Not tested; intermittent connection.", record.GetProperty("case").GetProperty("reportedIssue").GetString());
        Assert.Equal("synthetic-paper-ref", record.GetProperty("rma").GetProperty("externalApprovalReference").GetString());
        var history = (await Body(await staff.GetAsync(path + "/history"))).GetProperty("items");
        Assert.Equal(6, history.GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech, path + "/assessment", new { findings = "edited", disposition = "edited", evidence = "edited" }, version)).StatusCode);
    }
    [Fact]
    public async Task AuthorizationVersionsAndCompletionAreServerEnforced()
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId); using var requester = f.Client(f.RequesterId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, "/api/v1/product-service-cases", Intake)).StatusCode);
        var (path, version, _) = await Create(staff);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync(path + "/report")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(staff, path + "/assign", new { technicianId = f.TechnicianId }, version)).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await Post(supervisor, path + "/assign", new { technicianId = f.TechnicianId })).StatusCode);
        var assigned = await Post(supervisor, path + "/assign", new { technicianId = f.TechnicianId }, version); Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Post(supervisor, path + "/assign", new { technicianId = f.TechnicianId }, version)).StatusCode);
        version = assigned.Headers.ETag!.ToString();
        var start = await Post(tech, path + "/start", new { }, version); version = start.Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech, path + "/complete", new { }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(supervisor, path + "/assessment", new { findings = "X", disposition = "Y", evidence = "Z" }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(staff, path + "/release", new { recipientReference = "X", externalApprovalReference = "Y" }, version)).StatusCode);
        var row = (await Body(await staff.GetAsync(path))).GetProperty("case"); Assert.Equal("Assessing", row.GetProperty("status").GetString()); Assert.Equal(3, row.GetProperty("version").GetInt64());
        Assert.Equal(3, (await Body(await staff.GetAsync(path + "/history"))).GetProperty("items").GetArrayLength());
    }
    [Fact]
    public async Task RetryIsAtomicAndConcurrentAssignmentHasSingleWinner()
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); var key = Guid.NewGuid().ToString();
        var requests = await Task.WhenAll(Post(staff, "/api/v1/product-service-cases", Intake, key: key), Post(staff, "/api/v1/product-service-cases", Intake, key: key));
        Assert.All(requests, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode)); Assert.Equal(await requests[0].Content.ReadAsStringAsync(), await requests[1].Content.ReadAsStringAsync());
        var body = await Body(requests[0]); var path = "/api/v1/product-service-cases/" + body.GetProperty("case").GetProperty("id").GetGuid(); var version = requests[0].Headers.ETag!.ToString();
        var racers = await Task.WhenAll(Post(supervisor, path + "/assign", new { technicianId = f.TechnicianId }, version), Post(supervisor, path + "/assign", new { technicianId = f.TechnicianId }, version));
        Assert.Single(racers, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(racers, r => r.StatusCode == HttpStatusCode.PreconditionFailed);
        Assert.Equal(2, (await Body(await staff.GetAsync(path + "/history"))).GetProperty("items").GetArrayLength());
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE \"ProductServiceEvents\" SET \"Action\"='changed'"));
    }
    [Fact]
    public async Task ValidationAndRetryMismatchCannotCreateAdditionalRecords()
    {
        using var staff = await Staff(); var key = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(staff, "/api/v1/product-service-cases", new { customerReference = "", model = "", serialNumber = "", reportedIssue = "", intakeCondition = "" })).StatusCode);
        var created = await Post(staff, "/api/v1/product-service-cases", Intake, key: key); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(staff, "/api/v1/product-service-cases", new { customerReference = "changed", model = "X", serialNumber = "Y", reportedIssue = "Z", intakeCondition = "Q" }, key: key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync("/api/v1/product-service-cases?limit=101")).StatusCode);
    }
    [Fact]
    public async Task DistinctConcurrentIntakesReceiveUniqueServerReferences()
    {
        using var staff = await Staff();
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Post(staff, "/api/v1/product-service-cases", Intake)));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var references = new List<string>();
        foreach (var response in responses)
        {
            var body = await Body(response);
            references.Add(body.GetProperty("rma").GetProperty("reference").GetString()!);
        }
        Assert.Equal(4, references.Distinct().Count());
    }
    [Fact]
    public async Task ReleaseResponseAndIdempotentReplayIncludePopulatedRmaReleaseMetadata()
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId);
        var (path, version, _) = await Create(staff);
        foreach (var step in new (HttpClient Client, string Op, object Input)[] {
            (supervisor, "assign", new { technicianId = f.TechnicianId }),
            (tech, "start", new { }),
            (tech, "assessment", new { findings = "Synthetic check", disposition = "Return unit", evidence = "Bench check" }),
            (tech, "complete", new { }) })
        {
            var r = await Post(step.Client, path + "/" + step.Op, step.Input, version);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            version = r.Headers.ETag!.ToString();
        }
        var releaseKey = Guid.NewGuid().ToString();
        var releaseBody = new { recipientReference = "recipient-release-check", externalApprovalReference = "paper-approval-check" };
        var fresh = await Post(staff, path + "/release", releaseBody, version, releaseKey);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        var freshJson = await Body(fresh);
        var freshRma = freshJson.GetProperty("rma");
        Assert.Equal("recipient-release-check", freshRma.GetProperty("recipientReference").GetString());
        Assert.Equal("paper-approval-check", freshRma.GetProperty("externalApprovalReference").GetString());
        Assert.Equal(JsonValueKind.String, freshRma.GetProperty("releasedBy").ValueKind);
        Assert.NotEqual(Guid.Empty, freshRma.GetProperty("releasedBy").GetGuid());
        Assert.Equal(JsonValueKind.String, freshRma.GetProperty("releasedAt").ValueKind);
        Assert.True(DateTimeOffset.TryParse(freshRma.GetProperty("releasedAt").GetString(), out _));

        var replay = await Post(staff, path + "/release", releaseBody, version, releaseKey);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(fresh.Headers.ETag, replay.Headers.ETag);
        Assert.Equal(freshJson.GetRawText(), (await Body(replay)).GetRawText());
    }

}
