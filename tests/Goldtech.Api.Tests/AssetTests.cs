using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Assets;
using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class AssetTests(PilotFixture f)
{
    private static readonly object Registration = new { description = "Synthetic laptop", specifications = "RAM16GB", condition = "Not fully tested", location = "Pilot lab" };
    private static async Task<JsonElement> Body(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object data, string? version = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(data) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (version is not null) request.Headers.TryAddWithoutValidation("If-Match", version);
        return client.SendAsync(request);
    }
    [Fact]
    public async Task ServerAllocatesIdentityAndNeverGrantsAccessByQrPossession()
    {
        using var admin = f.Client(f.AssetAdminId); using var requester = f.Client(f.RequesterId); using var anon = f.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(anon, "/api/v1/assets", Registration)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, "/api/v1/assets", Registration)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/v1/assets", new { description = "Synthetic", specifications = "", condition = "Unknown", location = "Lab", serviceTag = "GT-AST-000001" })).StatusCode);
        var created = await Post(admin, "/api/v1/assets", Registration); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await Body(created); var tag = body.GetProperty("serviceTag").GetString()!; var token = body.GetProperty("qrToken").GetString()!;
        Assert.Matches("^GT-AST-[0-9]{6,}$", tag); Assert.Matches("^[A-F0-9]{64}$", token);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync("/api/v1/assets/qr/" + token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/assets/qr/" + token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/assets/qr/invalid")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/assets/qr/" + new string('0', 64))).StatusCode);
        Assert.Equal(body.GetProperty("id").GetGuid(), (await Body(await admin.GetAsync("/api/v1/assets/qr/" + token))).GetProperty("id").GetGuid());
    }
    [Fact]
    public async Task CustodyPreservesHistoryAndRevokesPriorVisibility()
    {
        using var admin = f.Client(f.AssetAdminId); using var requester = f.Client(f.RequesterId); using var other = f.Client(f.OtherId);
        var create = await Post(admin, "/api/v1/assets", Registration); var asset = await Body(create); var path = "/api/v1/assets/" + asset.GetProperty("id").GetGuid();
        var first = await Post(admin, path + "/custody", new { userId = f.RequesterId, note = "Synthetic first custody" }, create.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var visible = await Body(await requester.GetAsync(path)); Assert.False(visible.TryGetProperty("qrToken", out _));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path + "/history")).StatusCode);
        var moved = await Post(admin, path + "/custody", new { userId = f.OtherId, note = "Synthetic transfer" }, first.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(path)).StatusCode);
        var history = (await Body(await admin.GetAsync(path + "/history"))).GetProperty("items"); Assert.Equal(3, history.GetArrayLength());
        Assert.Equal(f.RequesterId, history[2].GetProperty("previousUserId").GetGuid()); Assert.Equal(f.OtherId, history[2].GetProperty("newUserId").GetGuid());
        Assert.Equal(f.AssetAdminId, history[2].GetProperty("actorId").GetGuid());
    }
    [Fact]
    public async Task TechnicalAssignmentsRequireSupervisorAndValidTechnician()
    {
        using var admin = f.Client(f.AssetAdminId); using var supervisor = f.Client(f.SupervisorId); using var technician = f.Client(f.TechnicianId);
        var create = await Post(admin, "/api/v1/assets", Registration); var path = "/api/v1/assets/" + (await Body(create)).GetProperty("id").GetGuid(); var etag = create.Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.NotFound, (await technician.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(admin, path + "/technician-assignment", new { technicianId = f.TechnicianId }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, path + "/technician-assignment", new { technicianId = f.RequesterId }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(supervisor, path + "/technician-assignment", new { technicianId = f.TechnicianId }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await technician.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(technician, path + "/custody", new { userId = f.TechnicianId }, "\"2\"")).StatusCode);
    }
    [Fact]
    public async Task StaleConcurrentCommandsHaveSingleCommitAndNoPartialHistory()
    {
        using var admin = f.Client(f.AssetAdminId);
        var create = await Post(admin, "/api/v1/assets", Registration); var path = "/api/v1/assets/" + (await Body(create)).GetProperty("id").GetGuid(); var etag = create.Headers.ETag!.ToString();
        Assert.Equal((HttpStatusCode)428, (await Post(admin, path + "/custody", new { userId = f.RequesterId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, path + "/custody", new { }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, path + "/custody", new { userId = Guid.NewGuid() }, etag)).StatusCode);
        var results = await Task.WhenAll(Post(admin, path + "/custody", new { userId = f.RequesterId }, etag), Post(admin, path + "/custody", new { userId = f.OtherId }, etag));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(results, r => r.StatusCode == HttpStatusCode.PreconditionFailed);
        Assert.Equal(2, (await Body(await admin.GetAsync(path))).GetProperty("version").GetInt64());
        Assert.Equal(2, (await Body(await admin.GetAsync(path + "/history"))).GetProperty("items").GetArrayLength());
    }
    [Fact]
    public async Task RegistrationRetryIsAtomicAndTagUniquenessIsDatabaseEnforced()
    {
        using var admin = f.Client(f.AssetAdminId); var key = Guid.NewGuid().ToString();
        var responses = await Task.WhenAll(Post(admin, "/api/v1/assets", Registration, key: key), Post(admin, "/api/v1/assets", Registration, key: key));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode)); Assert.Equal(await responses[0].Content.ReadAsStringAsync(), await responses[1].Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/v1/assets", new { description = "Changed", specifications = "", condition = "Unknown", location = "Lab" }, key: key)).StatusCode);
        var original = await Body(responses[0]); var id = original.GetProperty("id").GetGuid();
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.Single(await db.Set<AssetHistory>().Where(h => h.AssetId == id).ToListAsync());
        db.Add(new InternalAsset { Id = Guid.NewGuid(), ServiceTag = original.GetProperty("serviceTag").GetString()!, QrToken = new string('F', 64), Description = "Synthetic duplicate", Condition = "Unknown", Location = "Lab", CreatedAt = DateTimeOffset.UtcNow });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync()); Assert.Equal("23505", ((PostgresException)error.InnerException!).SqlState);
    }
    [Fact]
    public async Task SequenceAndQrAreUniqueAndPagingNeverLeaksUnrelatedAssets()
    {
        using var admin = f.Client(f.AssetAdminId); using var other = f.Client(f.OtherId);
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Post(admin, "/api/v1/assets", Registration)));
        var assets = await Task.WhenAll(responses.Select(Body));
        Assert.Equal(4, assets.Select(a => a.GetProperty("serviceTag").GetString()).Distinct().Count()); Assert.Equal(4, assets.Select(a => a.GetProperty("qrToken").GetString()).Distinct().Count());
        var page = await Body(await admin.GetAsync("/api/v1/assets?limit=1")); Assert.Single(page.GetProperty("items").EnumerateArray()); Assert.NotEqual(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/assets?limit=101")).StatusCode);
        var visible = (await Body(await other.GetAsync("/api/v1/assets"))).GetProperty("items");
        Assert.All(visible.EnumerateArray(), item => Assert.Equal(f.OtherId, item.GetProperty("custodianId").GetGuid()));
    }
    [Fact]
    public async Task AssetAuditIsImmutableInPostgreSql()
    {
        using var admin = f.Client(f.AssetAdminId); var create = await Post(admin, "/api/v1/assets", Registration); var id = (await Body(create)).GetProperty("id").GetGuid();
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AssetHistory\" SET \"Action\"='tamper' WHERE \"AssetId\"={id}"));
        Assert.Equal("register", (await db.Set<AssetHistory>().SingleAsync(h => h.AssetId == id)).Action);
    }
}
