using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Assets;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class AssetTechnicalTests(PilotFixture f)
{
    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"Unexpected HTTP{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? version = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (version is not null) request.Headers.TryAddWithoutValidation("If-Match", version);
        return client.SendAsync(request);
    }
    private async Task<(string Path, string Etag)> AssignedAsset()
    {
        using var admin = f.Client(f.AssetAdminId); using var supervisor = f.Client(f.SupervisorId);
        var created = await Post(admin, "/api/v1/assets", new { description = "Synthetic repair host", specifications = "RAM16GB", condition = "Unknown", location = "Pilot bench" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = "/api/v1/assets/" + (await Body(created)).GetProperty("id").GetGuid();
        var assigned = await Post(supervisor, path + "/technician-assignment", new { technicianId = f.TechnicianId }, created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode); return (path, assigned.Headers.ETag!.ToString());
    }
    private static object Install(string slot, string serial = "Synthetic serial") => new { newComponent = new { category = "Memory", serialNumber = serial }, slot, notes = "Synthetic installation observed" };
    [Fact]
    public async Task InspectionReplayHidesQrWhenAssetAdminRoleIsRemoved()
    {
        var (path, etag) = await AssignedAsset();
        using var technician = f.Client(f.TechnicianId);
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(f.TechnicianId.ToString()))!;
        Assert.True((await users.AddToRoleAsync(user, "AssetAdmin")).Succeeded);
        var input = new { observation = "Synthetic inspection, display not tested", conditionObserved = "Unknown" };
        var key = Guid.NewGuid().ToString();
        var first = await Post(technician, path + "/inspections", input, etag, key);
        try
        {
            Assert.True((await Body(first)).TryGetProperty("qrToken", out _));
        }
        finally
        {
            Assert.True((await users.RemoveFromRoleAsync(user, "AssetAdmin")).Succeeded);
        }

        var replay = await Post(technician, path + "/inspections", input, etag, key);
        var replayBody = await Body(replay);
        Assert.False(replayBody.TryGetProperty("qrToken", out _));
        Assert.Equal(first.Headers.ETag, replay.Headers.ETag);
        Assert.Single((await Body(await technician.GetAsync(path + "/inspections"))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task InspectionsAreScopedImmutableAndDoNotInferAuthoritativeCondition()
    {
        var (path, version) = await AssignedAsset();
        using var tech = f.Client(f.TechnicianId); using var other = f.Client(f.OtherId); using var supervisor = f.Client(f.SupervisorId);
        var input = new { observation = "Not tested. Possible connector fault.", conditionObserved = "Needs examination" };
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, path + "/inspections", input, version)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(supervisor, path + "/inspections", input, version)).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await Post(tech, path + "/inspections", input)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, path + "/inspections", new { observation = "", conditionObserved = "Unknown" }, version)).StatusCode);
        var key = Guid.NewGuid().ToString(); var first = await Post(tech, path + "/inspections", input, version, key);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode); Assert.Equal("Unknown", (await Body(first)).GetProperty("condition").GetString());
        var retry = await Post(tech, path + "/inspections", input, version, key); Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Post(tech, path + "/inspections", input, version)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path + "/inspections")).StatusCode);
        var rows = (await Body(await tech.GetAsync(path + "/inspections"))).GetProperty("items"); Assert.Single(rows.EnumerateArray());
        Assert.Equal(input.observation, rows[0].GetProperty("observation").GetString()); Assert.Equal(f.TechnicianId, rows[0].GetProperty("actorId").GetGuid());
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>(); var row = rows[0].GetProperty("id").GetInt64();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AssetInspections\" SET \"Observation\"='tamper' WHERE \"Id\"={row}"));
    }
    [Fact]
    public async Task ReplacementRetainsOldComponentAndAttributedRepairHistory()
    {
        var (path, etag) = await AssignedAsset(); using var tech = f.Client(f.TechnicianId);
        var installed = await Post(tech, path + "/component-changes", Install("DIMM1"), etag); Assert.Equal(HttpStatusCode.OK, installed.StatusCode);
        var current = (await Body(await tech.GetAsync(path + "/components"))).GetProperty("items")[0];
        var oldId = current.GetProperty("installationId").GetGuid(); var oldComponent = current.GetProperty("componentId").GetGuid();
        var replaced = await Post(tech, path + "/component-changes", new { removedInstallationId = oldId, newComponent = new { category = "Memory", serialNumber = "Synthetic replacement" }, slot = "dimm1", notes = "Synthetic swap; no benchmark implied" }, installed.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var now = (await Body(await tech.GetAsync(path + "/components"))).GetProperty("items"); Assert.Single(now.EnumerateArray()); Assert.NotEqual(oldComponent, now[0].GetProperty("componentId").GetGuid());
        var changes = (await Body(await tech.GetAsync(path + "/component-changes"))).GetProperty("items"); Assert.Equal(2, changes.GetArrayLength());
        Assert.Equal(oldId, changes[1].GetProperty("removedInstallationId").GetGuid()); Assert.Equal(f.TechnicianId, changes[1].GetProperty("actorId").GetGuid());
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var prior = await db.Set<ComponentInstallation>().SingleAsync(i => i.Id == oldId); Assert.NotNull(prior.RemovedAt); Assert.Equal(f.TechnicianId, prior.RemovedBy);
        Assert.NotNull(await db.Set<AssetComponent>().FindAsync(oldComponent));
        var changeId = changes[1].GetProperty("id").GetInt64();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ComponentChanges\" WHERE \"Id\"={changeId}"));
    }
    [Fact]
    public async Task InvalidChangesLeaveCurrentInstallationsAndAssetVersionIntact()
    {
        var (path, etag) = await AssignedAsset(); using var tech = f.Client(f.TechnicianId); using var supervisor = f.Client(f.SupervisorId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(supervisor, path + "/component-changes", Install("DIMM1"), etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, path + "/component-changes", new { notes = "No actual change" }, etag)).StatusCode);
        var installed = await Post(tech, path + "/component-changes", Install("DIMM1"), etag); var version = installed.Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech, path + "/component-changes", Install("DIMM1"), version)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(tech, path + "/component-changes", new { removedInstallationId = Guid.NewGuid(), notes = "Unknown installation" }, version)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(tech, path + "/component-changes", new { installedComponentId = Guid.NewGuid(), slot = "DIMM2", notes = "Unknown part" }, version)).StatusCode);
        Assert.Equal(version, (await tech.GetAsync(path)).Headers.ETag!.ToString());
        Assert.Single((await Body(await tech.GetAsync(path + "/components"))).GetProperty("items").EnumerateArray());
        Assert.Single((await Body(await tech.GetAsync(path + "/component-changes"))).GetProperty("items").EnumerateArray());
    }
    [Fact]
    public async Task ComponentIdentityCannotBeInstalledInTwoAssetsAndRetryDoesNotDuplicate()
    {
        var one = await AssignedAsset(); var two = await AssignedAsset(); using var tech = f.Client(f.TechnicianId);
        var key = Guid.NewGuid().ToString(); var input = Install("DIMM1");
        var first = await Post(tech, one.Path + "/component-changes", input, one.Etag, key); var retry = await Post(tech, one.Path + "/component-changes", input, one.Etag, key);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode); Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        var installation = (await Body(await tech.GetAsync(one.Path + "/components"))).GetProperty("items")[0];
        var componentId = installation.GetProperty("componentId").GetGuid(); var installationId = installation.GetProperty("installationId").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech, two.Path + "/component-changes", new { installedComponentId = componentId, slot = "DIMM1", notes = "Cannot reuse active part" }, two.Etag)).StatusCode);
        var removed = await Post(tech, one.Path + "/component-changes", new { removedInstallationId = installationId, notes = "Removed for controlled move" }, first.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        using var supervisor = f.Client(f.SupervisorId);
        var unassigned = await Post(supervisor, one.Path + "/technician-assignment", new { technicianId = (Guid?)null }, removed.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, unassigned.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(tech, two.Path + "/component-changes", new { installedComponentId = componentId, slot = "DIMM1", notes = "UUID does not grant source access" }, two.Etag)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(supervisor, one.Path + "/technician-assignment", new { technicianId = f.TechnicianId }, unassigned.Headers.ETag!.ToString())).StatusCode);
        var three = await AssignedAsset();
        var moved = await Task.WhenAll(Post(tech, two.Path + "/component-changes", new { installedComponentId = componentId, slot = "DIMM1", notes = "Competing move2" }, two.Etag), Post(tech, three.Path + "/component-changes", new { installedComponentId = componentId, slot = "DIMM1", notes = "Competing move3" }, three.Etag));
        Assert.Single(moved, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(moved, r => r.StatusCode == HttpStatusCode.Conflict);
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.Single(await db.Set<ComponentInstallation>().Where(i => i.ComponentId == componentId && i.RemovedAt == null).ToListAsync());
    }
    [Fact]
    public async Task AuditFailureRollsBackRemovalReplacementAndRepairActivity()
    {
        var (path, etag) = await AssignedAsset(); using var tech = f.Client(f.TechnicianId);
        var initial = await Post(tech, path + "/component-changes", Install("DIMM1"), etag); var version = initial.Headers.ETag!.ToString();
        var installation = (await Body(await tech.GetAsync(path + "/components"))).GetProperty("items")[0].GetProperty("installationId").GetGuid();
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var asset = (await Body(initial)).GetProperty("id").GetGuid(); var marker = "review_" + Guid.NewGuid().ToString("N");
        await ExecuteDdl(db, $"CREATE FUNCTION {marker}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.\"AssetId\"='{asset}'::uuid AND NEW.\"Action\"='component_change' THEN RAISE EXCEPTION 'synthetic audit failure'; END IF; RETURN NEW; END $$; CREATE TRIGGER {marker} BEFORE INSERT ON \"AssetHistory\" FOR EACH ROW EXECUTE FUNCTION {marker}();");
        try
        {
            var componentsBefore = await db.Set<AssetComponent>().CountAsync();
            var failed = await Post(tech, path + "/component-changes", new { removedInstallationId = installation, newComponent = new { category = "Memory" }, slot = "DIMM1", notes = "Synthetic failure probe" }, version);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(version, (await tech.GetAsync(path)).Headers.ETag!.ToString());
            Assert.Equal(componentsBefore, await db.Set<AssetComponent>().CountAsync());
            Assert.Null((await db.Set<ComponentInstallation>().SingleAsync(i => i.Id == installation)).RemovedAt);
            Assert.Single((await Body(await tech.GetAsync(path + "/component-changes"))).GetProperty("items").EnumerateArray());
        }
        finally { await ExecuteDdl(db, $"DROP TRIGGER {marker} ON \"AssetHistory\"; DROP FUNCTION {marker}();"); }
    }
    private static async Task ExecuteDdl(Database db, string sql)
    {
        // Identifiers come only from Guid.NewGuid().ToString("N"); no external input enters this isolated test DDL.
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

}
