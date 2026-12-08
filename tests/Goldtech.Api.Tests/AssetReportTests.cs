using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class AssetReportTests(PilotFixture f)
{
    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"Unexpected HTTP{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? version = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (version is not null) request.Headers.TryAddWithoutValidation("If-Match", version);
        return client.SendAsync(request);
    }
    private async Task<(string Path, string Etag)> Asset()
    {
        using var admin = f.Client(f.AssetAdminId); using var supervisor = f.Client(f.SupervisorId);
        var created = await Post(admin, "/api/v1/assets", new { description = "Synthetic report host", specifications = "RAM16GB, model SYNTH-001", condition = "Unknown; not tested", location = "Pilot lab" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = "/api/v1/assets/" + (await Body(created)).GetProperty("id").GetGuid();
        var custody = await Post(admin, path + "/custody", new { userId = f.RequesterId }, created.Headers.ETag!.ToString());
        var assigned = await Post(supervisor, path + "/technician-assignment", new { technicianId = f.TechnicianId }, custody.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode); return (path, assigned.Headers.ETag!.ToString());
    }
    [Fact]
    public async Task ReportContainsPersistedValuesBlankPhysicalFieldsAndExplicitBoundedPages()
    {
        var (path, etag) = await Asset(); using var tech = f.Client(f.TechnicianId); using var requester = f.Client(f.RequesterId);
        foreach (var slot in new[] { "DIMM1", "DIMM2" })
        {
            var installed = await Post(tech, path + "/component-changes", new { newComponent = new { category = "Memory", serialNumber = "SYNTH-" + slot }, slot, notes = "Synthetic physical install; no functional diagnosis inferred" }, etag);
            Assert.Equal(HttpStatusCode.OK, installed.StatusCode); etag = installed.Headers.ETag!.ToString();
            var observed = await Post(tech, path + "/inspections", new { observation = "Possible fault; not tested under load " + slot, conditionObserved = "Further testing needed" }, etag);
            Assert.Equal(HttpStatusCode.OK, observed.StatusCode); etag = observed.Headers.ETag!.ToString();
        }
        var response = await requester.GetAsync(path + "/technical-report?limit=1"); Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.Equal(etag, response.Headers.ETag!.ToString());
        var report = await Body(response); var asset = report.GetProperty("asset");
        Assert.Equal("Synthetic report host", asset.GetProperty("description").GetString()); Assert.Equal("RAM16GB, model SYNTH-001", asset.GetProperty("specifications").GetString());
        Assert.Equal("Unknown; not tested", asset.GetProperty("condition").GetString()); Assert.Equal(f.RequesterId, asset.GetProperty("custodianId").GetGuid()); Assert.Equal(f.TechnicianId, asset.GetProperty("technicianId").GetGuid());
        Assert.False(asset.TryGetProperty("qrToken", out _)); Assert.False(report.TryGetProperty("diagnosis", out _));
        Assert.Equal(long.Parse(etag.Trim('"')), report.GetProperty("sourceAssetVersion").GetInt64()); Assert.Equal(TimeSpan.Zero, report.GetProperty("generatedAt").GetDateTimeOffset().Offset);
        Assert.Equal("bounded_snapshot_page", report.GetProperty("coverage").GetProperty("mode").GetString()); Assert.Equal(1, report.GetProperty("coverage").GetProperty("limit").GetInt32());
        foreach (var value in report.GetProperty("physicalFields").EnumerateObject()) Assert.Equal("", value.Value.GetString());
        foreach (var section in new[] { "currentComponents", "inspections", "componentChanges" })
        {
            Assert.Single(report.GetProperty(section).GetProperty("items").EnumerateArray()); Assert.NotEqual(JsonValueKind.Null, report.GetProperty(section).GetProperty("nextCursor").ValueKind);
        }
        Assert.Contains("not tested", report.GetProperty("inspections").GetProperty("items")[0].GetProperty("observation").GetString());
        var component = report.GetProperty("currentComponents").GetProperty("items")[0]; Assert.Equal("Memory", component.GetProperty("category").GetString()); Assert.StartsWith("SYNTH-", component.GetProperty("serialNumber").GetString());
        var query = $"?limit=1&componentAfter={report.GetProperty("currentComponents").GetProperty("nextCursor").GetGuid()}&inspectionAfter={report.GetProperty("inspections").GetProperty("nextCursor").GetInt64()}&changeAfter={report.GetProperty("componentChanges").GetProperty("nextCursor").GetInt64()}";
        var next = new HttpRequestMessage(HttpMethod.Get, path + "/technical-report" + query); next.Headers.TryAddWithoutValidation("If-Match", etag);
        var second = await Body(await requester.SendAsync(next));
        foreach (var section in new[] { "currentComponents", "inspections", "componentChanges" })
        {
            Assert.Single(second.GetProperty(section).GetProperty("items").EnumerateArray()); Assert.Equal(JsonValueKind.Null, second.GetProperty(section).GetProperty("nextCursor").ValueKind);
        }
    }
    [Fact]
    public async Task ReportEnforcesResourceScopeInputBoundsAndSourceVersion()
    {
        var (path, etag) = await Asset(); using var other = f.Client(f.OtherId); using var anonymous = f.Client(); using var owner = f.Client(f.RequesterId);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path + "/technical-report")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path + "/technical-report")).StatusCode);
        foreach (var query in new[] { "?limit=0", "?limit=101", "?inspectionAfter=-1", "?changeAfter=-1", "?componentAfter=invalid" })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(path + "/technical-report" + query)).StatusCode);
        var stale = new HttpRequestMessage(HttpMethod.Get, path + "/technical-report"); stale.Headers.TryAddWithoutValidation("If-Match", "\"0\"");
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await owner.SendAsync(stale)).StatusCode);
        var expected = new HttpRequestMessage(HttpMethod.Get, path + "/technical-report"); expected.Headers.TryAddWithoutValidation("If-Match", etag);
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(expected)).StatusCode);
    }
    [Fact]
    public async Task ReportSnapshotDoesNotMixOldVersionWithConcurrentNewInspection()
    {
        var (path, etag) = await Asset(); using var tech = f.Client(f.TechnicianId); using var seed = f.Client(f.AssetAdminId);
        var pause = new ReportReadPause();
        using var host = f.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddDbContext<Database>(o => o.AddInterceptors(pause))));
        using var reader = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        reader.DefaultRequestHeaders.Authorization = seed.DefaultRequestHeaders.Authorization;
        var reading = reader.GetAsync(path + "/technical-report");
        try
        {
            await pause.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var update = await Post(tech, path + "/inspections", new { observation = "Concurrent synthetic observation", conditionObserved = "Observed separately" }, etag);
            Assert.Equal(HttpStatusCode.OK, update.StatusCode); Assert.NotEqual(etag, update.Headers.ETag!.ToString());
        }
        finally { pause.Resume.TrySetResult(); }
        var response = await reading; var report = await Body(response);
        Assert.Equal(etag, response.Headers.ETag!.ToString()); Assert.Equal(long.Parse(etag.Trim('"')), report.GetProperty("sourceAssetVersion").GetInt64());
        Assert.Empty(report.GetProperty("inspections").GetProperty("items").EnumerateArray());
        var latest = await tech.GetAsync(path); Assert.NotEqual(etag, latest.Headers.ETag!.ToString());
        Assert.Single((await Body(await tech.GetAsync(path + "/inspections"))).GetProperty("items").EnumerateArray());
    }
    private sealed class ReportReadPause : DbCommandInterceptor
    {
        public TaskCompletionSource FirstRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("AssetTechnicalReportSnapshot", StringComparison.Ordinal))
            {
                FirstRead.TrySetResult(); await Resume.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
