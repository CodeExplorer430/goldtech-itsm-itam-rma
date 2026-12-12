using System.Net;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class TicketTests
{
    [Theory]
    [InlineData("VerifiedResolved", false)]
    [InlineData("LegacyUnknown", true)]
    [InlineData("Unresolved", true)]
    [InlineData("UnexpectedOutcome", true)]
    public async Task UnprovenOrIneligibleVerificationCannotResolve(string outcome, bool explicitVerification)
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await StartTicket(requester, supervisor, tech);
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var diagnosis = new Diagnosis
            {
                Id = Guid.NewGuid(),
                TicketId = id,
                WorkCycle = 1,
                VerifiedBy = f.TechnicianId,
                Text = "Synthetic assessment",
                Evidence = "Synthetic observations",
                CauseStatus = "ConfirmedCause",
                OutcomeStatus = outcome,
                ExplicitVerification = explicitVerification,
                At = DateTimeOffset.UtcNow
            };
            db.Diagnoses.Add(diagnosis);
            (await db.Tickets.SingleAsync(t => t.Id == id)).VerifiedDiagnosisId = diagnosis.Id;
            await db.SaveChangesAsync();
        }
        if (!explicitVerification)
        {
            var view = await Body(await tech.GetAsync($"/api/v1/tickets/{id}/diagnosis"));
            Assert.Equal("LegacyUnknown", view.GetProperty("causeStatus").GetString());
            Assert.Equal("LegacyUnknown", view.GetProperty("outcomeStatus").GetString());
        }
        var result = await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Cannot close yet" }, etag);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal("diagnosis_required", (await Body(result)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task LegacyReceiptReplaysButNewReceiptsDistinguishMissingStatuses()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await StartTicket(requester, supervisor, tech);
        const string legacyKey = "synthetic-legacy-retry";
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var ticket = await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == id);
            var oldBody = new { Diagnosis = "Previous note", Evidence = "Previous check", CauseStatus = "ConfirmedCause", OutcomeStatus = "VerifiedResolved" };
            db.Commands.Add(new CommandResult
            {
                ActorId = f.TechnicianId,
                Operation = $"{id}/diagnosis",
                Key = legacyKey,
                RequestHash = SessionAuth.Hash(JsonSerializer.Serialize(oldBody) + etag),
                Response = JsonSerializer.Serialize(ticket, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Version = ticket.Version,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
            });
            await db.SaveChangesAsync();
        }
        var legacy = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Previous note", evidence = "Previous check" }, etag, legacyKey);
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        const string newKey = "synthetic-new-retry";
        var current = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "New note", evidence = "New check", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag, newKey);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var changed = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "New note", evidence = "New check" }, etag, newKey);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("idempotency_mismatch", (await Body(changed)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ClaimReplayRequiresCurrentTechnicianRoleAndAssignment()
    {
        using var requester = f.Client(f.RequesterId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await Create(requester);
        const string key = "synthetic-claim-replay";
        var path = $"/api/v1/tickets/{id}/claim";
        var claimed = await Post(tech, path, new { }, etag, key);
        Assert.Equal(HttpStatusCode.OK, claimed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(tech, path, new { }, etag, key)).StatusCode);
        var ownDuplicate = await Post(tech, path, new { }, claimed.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.Conflict, ownDuplicate.StatusCode);
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(f.TechnicianId.ToString()))!;
        Assert.True((await users.RemoveFromRoleAsync(user, "Technician")).Succeeded);
        try
        {
            var denied = await Post(tech, path, new { }, etag, key);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Null(denied.Headers.ETag);
        }
        finally { Assert.True((await users.AddToRoleAsync(user, "Technician")).Succeeded); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryShowsOnlyProvenDiagnosisStatusesWithoutChangingAudit(bool explicitVerification)
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, _) = await StartTicket(requester, supervisor, tech);
        string original;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var diagnosis = new Diagnosis
            {
                Id = Guid.NewGuid(),
                TicketId = id,
                WorkCycle = 1,
                VerifiedBy = f.TechnicianId,
                Text = "Synthetic note",
                Evidence = "Synthetic check",
                CauseStatus = "ConfirmedCause",
                OutcomeStatus = "VerifiedResolved",
                ExplicitVerification = explicitVerification,
                At = DateTimeOffset.UtcNow
            };
            original = JsonSerializer.Serialize(diagnosis);
            db.Diagnoses.Add(diagnosis);
            db.Events.Add(new AuditEvent { TicketId = id, ActorId = f.TechnicianId, Action = "diagnosis", Text = original, At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var history = await Body(await tech.GetAsync($"/api/v1/tickets/{id}/history?limit=100"));
        var entry = Assert.Single(history.GetProperty("items").EnumerateArray(), e => e.GetProperty("action").GetString() == "diagnosis");
        using var details = JsonDocument.Parse(entry.GetProperty("text").GetString()!);
        Assert.Equal(explicitVerification ? "ConfirmedCause" : "LegacyUnknown", details.RootElement.GetProperty("CauseStatus").GetString());
        Assert.Equal(explicitVerification ? "VerifiedResolved" : "LegacyUnknown", details.RootElement.GetProperty("OutcomeStatus").GetString());
        using var check = f.Services.CreateScope();
        var audit = await check.ServiceProvider.GetRequiredService<Database>().Events.SingleAsync(e => e.TicketId == id && e.Action == "diagnosis");
        Assert.Equal(original, audit.Text);
    }

    [Fact]
    public async Task TechnicalReceiptReplayRequiresCurrentTechnicianAuthorization()
    {
        using var tech = f.Client(f.TechnicianId);
        using var supervisor = f.Client(f.SupervisorId);
        var (id, etag) = await StartTicket(tech, supervisor, tech);
        const string key = "synthetic-diagnosis-replay";
        var path = $"/api/v1/tickets/{id}/diagnosis";
        var input = new { diagnosis = "Synthetic finding", evidence = "Synthetic check", causeStatus = "CauseUnconfirmed", outcomeStatus = "VerifiedResolved" };
        Assert.Equal(HttpStatusCode.OK, (await Post(tech, path, input, etag, key)).StatusCode);
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(f.TechnicianId.ToString()))!;
        Assert.True((await users.RemoveFromRoleAsync(user, "Technician")).Succeeded);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
            var denied = await Post(tech, path, input, etag, key);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Null(denied.Headers.ETag);
        }
        finally { Assert.True((await users.AddToRoleAsync(user, "Technician")).Succeeded); }
    }

    [Fact]
    public async Task ReassignedTechnicianCannotReplayTechnicalReceiptEvenIfSupervisorCanStillRead()
    {
        using var requester = f.Client(f.RequesterId);
        using var tech = f.Client(f.TechnicianId);
        using var supervisor = f.Client(f.SupervisorId);
        var (id, etag) = await StartTicket(requester, supervisor, tech);
        const string key = "synthetic-reassigned-replay";
        var path = $"/api/v1/tickets/{id}/diagnosis";
        var input = new { diagnosis = "Synthetic finding", evidence = "Synthetic check", causeStatus = "CauseUnconfirmed", outcomeStatus = "VerifiedResolved" };
        var saved = await Post(tech, path, input, etag, key);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var oldTechnician = (await users.FindByIdAsync(f.TechnicianId.ToString()))!;
        var newTechnician = (await users.FindByIdAsync(f.OtherId.ToString()))!;
        Assert.True((await users.AddToRoleAsync(oldTechnician, "Supervisor")).Succeeded);
        Assert.True((await users.AddToRoleAsync(newTechnician, "Technician")).Succeeded);
        try
        {
            var reassigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.OtherId }, saved.Headers.ETag!.ToString());
            Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
            var denied = await Post(tech, path, input, etag, key);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Null(denied.Headers.ETag);
        }
        finally
        {
            Assert.True((await users.RemoveFromRoleAsync(oldTechnician, "Supervisor")).Succeeded);
            Assert.True((await users.RemoveFromRoleAsync(newTechnician, "Technician")).Succeeded);
        }
    }

    [Fact]
    public async Task PrePracticalTwoFieldReceiptStillReplaysWithoutDuplicateWrites()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await StartTicket(requester, supervisor, tech);
        const string key = "pre-practical-retry";
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            var ticket = await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == id);
            var original = new { Diagnosis = "Legacy note", Evidence = "Legacy check" };
            db.Commands.Add(new CommandResult
            {
                ActorId = f.TechnicianId,
                Operation = $"{id}/diagnosis",
                Key = key,
                RequestHash = SessionAuth.Hash(JsonSerializer.Serialize(original) + etag),
                Response = JsonSerializer.Serialize(ticket, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Version = ticket.Version,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
            });
            await db.SaveChangesAsync();
        }
        var path = $"/api/v1/tickets/{id}/diagnosis";
        var replay = await Post(tech, path, new { diagnosis = "Legacy note", evidence = "Legacy check" }, etag, key);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var changed = await Post(tech, path, new { diagnosis = "Changed note", evidence = "Legacy check" }, etag, key);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using var check = f.Services.CreateScope();
        Assert.Empty(await check.ServiceProvider.GetRequiredService<Database>().Diagnoses.Where(d => d.TicketId == id).ToListAsync());
    }

    [Fact]
    public async Task AssignReceiptReplayRequiresCurrentSupervisorRole()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        var (id, etag) = await Create(requester);
        const string key = "synthetic-assign-replay";
        var path = $"/api/v1/tickets/{id}/assign";
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByIdAsync(f.SupervisorId.ToString()))!;
        Assert.True((await users.AddToRoleAsync(user, "Technician")).Succeeded);
        try
        {
            var input = new { technicianId = f.SupervisorId, text = "Self-assigned by dual-role supervisor" };
            var assigned = await Post(supervisor, path, input, etag, key);
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
            Assert.True((await users.RemoveFromRoleAsync(user, "Supervisor")).Succeeded);
            try
            {
                Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
                var denied = await Post(supervisor, path, input, etag, key);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                Assert.Equal("assignment_forbidden", (await Body(denied)).GetProperty("code").GetString());
                Assert.Null(denied.Headers.ETag);
            }
            finally { Assert.True((await users.AddToRoleAsync(user, "Supervisor")).Succeeded); }
        }
        finally { Assert.True((await users.RemoveFromRoleAsync(user, "Technician")).Succeeded); }
    }
}
