using System.Net;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class TicketTests
{
    [Fact]
    public void OmittedOriginPreservesExistingRetryFingerprintSerialization()
    {
        Assert.Equal(JsonSerializer.Serialize(new { Title = "T", Description = "D", SourceChannel = "Web", RequesterId = (Guid?)null }), JsonSerializer.Serialize(new CreateTicket("T", "D")));
        Assert.Equal(JsonSerializer.Serialize(new { TechnicianId = (Guid?)null, Text = "D" }), JsonSerializer.Serialize(new TicketCommand(Text: "D")));
    }
    [Fact]
    public async Task IntakeRequiresExplicitReviewAndPreservesOriginWithIdempotentReplay()
    {
        using var requester = f.Client(f.RequesterId);
        using var other = f.Client(f.OtherId);
        var invalid = new { title = "Synthetic", description = "Accepted words", draftOrigin = new { sourceText = "Original words", reviewAccepted = false } };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(requester, "/api/v1/tickets", invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(requester, "/api/v1/tickets", new { title = "Synthetic", description = "Accepted words", draftOrigin = new { sourceText = "Original words" } })).StatusCode);
        var input = new { title = "Synthetic", description = "PC-004 remains untested.", draftOrigin = new { sourceText = "PC-004 not tested.", reviewAccepted = true } };
        var key = Guid.NewGuid().ToString();
        var first = await Post(requester, "/api/v1/tickets", input, key: key);
        var second = await Post(requester, "/api/v1/tickets", input, key: key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode); Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        var id = (await Body(first)).GetProperty("id").GetGuid();
        var path = $"/api/v1/tickets/{id}/draft-origins";
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        var origins = (await Body(await requester.GetAsync(path))).GetProperty("items");
        Assert.Single(origins.EnumerateArray());
        var row = origins[0]; Assert.Equal("PC-004 not tested.", row.GetProperty("sourceText").GetString());
        Assert.Equal("PC-004 remains untested.", row.GetProperty("acceptedText").GetString());
        Assert.Equal(f.RequesterId, row.GetProperty("actorId").GetGuid()); Assert.Equal(1, row.GetProperty("acceptedTicketVersion").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.GetAsync(path + "?limit=101")).StatusCode);
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var originId = row.GetProperty("id").GetGuid();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"DraftOrigins\" SET \"SourceText\" = 'changed' WHERE \"Id\" = {originId}"));
    }
    [Fact]
    public async Task WorklogOriginCommitsWithAuthorizedVersionAndInvalidWritesLeaveNoOrigin()
    {
        using var requester = f.Client(f.RequesterId); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId);
        var (id, version) = await Create(requester);
        var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, version);
        var started = await Post(tech, $"/api/v1/tickets/{id}/start", new { }, assigned.Headers.ETag!.ToString()); version = started.Headers.ETag!.ToString();
        var input = new { text = "Possible cable fault; testing pending.", draftOrigin = new { sourceText = "Possible cable fault. Not yet tested.", reviewAccepted = true } };
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Post(tech, $"/api/v1/tickets/{id}/worklogs", input, "\"0\"")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, $"/api/v1/tickets/{id}/worklogs", input, version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id}/resolve", input, version)).StatusCode);
        Assert.Empty((await Body(await requester.GetAsync($"/api/v1/tickets/{id}/draft-origins"))).GetProperty("items").EnumerateArray());
        var key = Guid.NewGuid().ToString(); var accepted = await Post(tech, $"/api/v1/tickets/{id}/worklogs", input, version, key);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(tech, $"/api/v1/tickets/{id}/worklogs", input, version, key)).StatusCode);
        Assert.Empty((await Body(await requester.GetAsync($"/api/v1/tickets/{id}/draft-origins"))).GetProperty("items").EnumerateArray());
        var origin = Assert.Single((await Body(await tech.GetAsync($"/api/v1/tickets/{id}/draft-origins"))).GetProperty("items").EnumerateArray());
        Assert.Equal("Possible cable fault. Not yet tested.", origin.GetProperty("sourceText").GetString());
        Assert.Equal((await Body(accepted)).GetProperty("version").GetInt64(), origin.GetProperty("acceptedTicketVersion").GetInt64());
        Assert.Equal(f.TechnicianId, origin.GetProperty("actorId").GetGuid());
    }
}
