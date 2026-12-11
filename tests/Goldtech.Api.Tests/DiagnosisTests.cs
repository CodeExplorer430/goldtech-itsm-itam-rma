using System.Net;
using System.Text.Json;
using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class TicketTests
{
    private async Task<(Guid Id, string Etag)> StartTicket(HttpClient requester, HttpClient supervisor, HttpClient technician)
    {
        var (id, etag) = await Create(requester);
        var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, etag);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        var started = await Post(technician, $"/api/v1/tickets/{id}/start", new { }, assigned.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        return (id, started.Headers.ETag!.ToString());
    }
    [Fact]
    public async Task ResolutionRequiresVerifiedDiagnosisInCurrentWorkCycle()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await StartTicket(requester, supervisor, tech);
        var missing = await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Synthetic resolution without diagnosis" }, etag);
        Assert.Equal(HttpStatusCode.Conflict, missing.StatusCode);
        Assert.Equal("diagnosis_required", (await Body(missing)).GetProperty("code").GetString());
        var findings = await Post(tech, $"/api/v1/tickets/{id}/findings", new { text = "Cable continuity not yet checked." }, etag);
        Assert.Equal(HttpStatusCode.OK, findings.StatusCode);
        etag = findings.Headers.ETag!.ToString();
        var diagnosis = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Cable discontinuity", evidence = "Synthetic continuity check showed open circuit", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag);
        Assert.Equal(HttpStatusCode.OK, diagnosis.StatusCode);
        etag = diagnosis.Headers.ETag!.ToString();
        var first = await Body(diagnosis);
        var firstDiagnosisId = first.GetProperty("verifiedDiagnosisId").GetGuid();
        var firstCycle = first.GetProperty("workCycle").GetInt32();
        var currentDiagnosis = await tech.GetAsync($"/api/v1/tickets/{id}/diagnosis");
        Assert.Equal(HttpStatusCode.OK, currentDiagnosis.StatusCode);
        Assert.Equal(etag, currentDiagnosis.Headers.ETag!.ToString());
        var currentData = await Body(currentDiagnosis);
        Assert.Equal(firstDiagnosisId, currentData.GetProperty("id").GetGuid());
        Assert.Equal(id, currentData.GetProperty("ticketId").GetGuid());
        Assert.Equal(firstCycle, currentData.GetProperty("workCycle").GetInt32());
        Assert.Equal(f.TechnicianId, currentData.GetProperty("verifiedBy").GetGuid());
        Assert.Equal("Cable discontinuity", currentData.GetProperty("text").GetString());
        Assert.Equal("Synthetic continuity check showed open circuit", currentData.GetProperty("evidence").GetString());
        Assert.NotEqual(default, currentData.GetProperty("at").GetDateTimeOffset());
        using var unrelated = f.Client(f.OtherId);
        Assert.Equal(HttpStatusCode.NotFound, (await unrelated.GetAsync($"/api/v1/tickets/{id}/diagnosis")).StatusCode);
        var resolved = await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Synthetic cable replacement recorded" }, etag);
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        var reopened = await Post(requester, $"/api/v1/tickets/{id}/reopen", new { }, resolved.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        var reopenedTicket = await Body(reopened);
        Assert.Equal(firstCycle + 1, reopenedTicket.GetProperty("workCycle").GetInt32());
        Assert.Equal(JsonValueKind.Null, reopenedTicket.GetProperty("verifiedDiagnosisId").ValueKind);
        var noCurrentDiagnosis = await tech.GetAsync($"/api/v1/tickets/{id}/diagnosis");
        Assert.Equal(HttpStatusCode.NoContent, noCurrentDiagnosis.StatusCode);
        Assert.Equal(reopened.Headers.ETag!.ToString(), noCurrentDiagnosis.Headers.ETag!.ToString());
        var started = await Post(tech, $"/api/v1/tickets/{id}/start", new { }, reopened.Headers.ETag!.ToString());
        etag = started.Headers.ETag!.ToString();
        var staleDiagnosis = await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Old diagnosis is insufficient" }, etag);
        Assert.Equal(HttpStatusCode.Conflict, staleDiagnosis.StatusCode);
        Assert.Equal("diagnosis_required", (await Body(staleDiagnosis)).GetProperty("code").GetString());
        var second = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Connector damage", evidence = "Synthetic inspection after reopen", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual(firstDiagnosisId, (await Body(second)).GetProperty("verifiedDiagnosisId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Synthetic connector repair recorded" }, second.Headers.ETag!.ToString())).StatusCode);
        var detail = await Body(await tech.GetAsync($"/api/v1/tickets/{id}"));
        Assert.Equal("Cable continuity not yet checked.", detail.GetProperty("findings").GetString());
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var mutation = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Diagnoses\" WHERE \"TicketId\" = {id}"));
        Assert.Equal("P0001", mutation.SqlState);
    }
    [Fact]
    public async Task FindingsAndDiagnosisEnforceTechnicianStateAndValidation()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        using var other = f.Client(f.OtherId);
        var (id, etag) = await Create(requester);
        var assigned = await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, etag);
        etag = assigned.Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Synthetic", evidence = "Synthetic", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag)).StatusCode);
        var started = await Post(tech, $"/api/v1/tickets/{id}/start", new { }, etag);
        etag = started.Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(requester, $"/api/v1/tickets/{id}/findings", new { text = "Unauthorized" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Unauthorized", evidence = "None", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(supervisor, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Unassigned supervisor", evidence = "None", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "", evidence = "", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(tech, $"/api/v1/tickets/{id}/findings", new { text = new string('x', 10001) }, etag)).StatusCode);
        var current = await requester.GetAsync($"/api/v1/tickets/{id}");
        Assert.Equal(etag, current.Headers.ETag!.ToString());
        Assert.Equal(JsonValueKind.Null, (await Body(current)).GetProperty("verifiedDiagnosisId").ValueKind);
    }
    [Theory]
    [InlineData("Web")]
    [InlineData("Phone")]
    [InlineData("Viber")]
    [InlineData("WalkIn")]
    [InlineData("VoIP")]
    public async Task ManualIntakeRecordsSourceAndReporter(string sourceChannel)
    {
        using var supervisor = f.Client(f.SupervisorId);
        var result = await Post(supervisor, "/api/v1/tickets", new { title = "Synthetic manual intake", description = "Synthetic source fixture", sourceChannel, requesterId = f.RequesterId });
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        var ticket = await Body(result);
        Assert.Equal(sourceChannel, ticket.GetProperty("sourceChannel").GetString());
        Assert.Equal(f.RequesterId, ticket.GetProperty("requesterId").GetGuid());
        Assert.Equal(f.SupervisorId, ticket.GetProperty("reportedBy").GetGuid());
    }
    [Fact]
    public async Task FindingsChangeInvalidatesPriorVerificationWithoutRemovingHistory()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        using var tech = f.Client(f.TechnicianId);
        var (id, etag) = await StartTicket(requester, supervisor, tech);
        var verified = await Post(tech, $"/api/v1/tickets/{id}/diagnosis", new { diagnosis = "Initial assessment", evidence = "Synthetic initial inspection", causeStatus = "ConfirmedCause", outcomeStatus = "VerifiedResolved" }, etag);
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        var diagnosisId = (await Body(verified)).GetProperty("verifiedDiagnosisId").GetGuid();
        var findings = await Post(tech, $"/api/v1/tickets/{id}/findings", new { text = "New contradictory finding" }, verified.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, findings.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Body(findings)).GetProperty("verifiedDiagnosisId").ValueKind);
        var blocked = await Post(tech, $"/api/v1/tickets/{id}/resolve", new { text = "Prior diagnosis cannot apply to revised findings" }, findings.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("diagnosis_required", (await Body(blocked)).GetProperty("code").GetString());
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        Assert.Equal("Initial assessment", (await db.Diagnoses.SingleAsync(d => d.Id == diagnosisId)).Text);
    }
    [Fact]
    public async Task TechnicianCanRecordManualIntakeWithoutReceivingUnassignedReadAccess()
    {
        using var tech = f.Client(f.TechnicianId);
        var result = await Post(tech, "/api/v1/tickets", new { title = "Synthetic technician intake", description = "Synthetic VoIP report", sourceChannel = "VoIP", requesterId = f.RequesterId });
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        var id = (await Body(result)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
        using var supervisor = f.Client(f.SupervisorId);
        Assert.Equal(HttpStatusCode.OK, (await Post(supervisor, $"/api/v1/tickets/{id}/assign", new { technicianId = f.TechnicianId }, result.Headers.ETag!.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/v1/tickets/{id}")).StatusCode);
    }

}
