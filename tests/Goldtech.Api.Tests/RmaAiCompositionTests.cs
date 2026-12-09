using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Goldtech.Api.Ai;
using Goldtech.Api.Data;
using Goldtech.Api.ProductService;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class RmaAiCompositionTests(PilotFixture f)
{
    private sealed class Adapter : IAiDocumentDraftService
    {
        public int Calls;
        public string? Source;
        public AiDraftFailure? Failure;
        public Task<ModelDraft> DraftAsync(DraftInput input, CancellationToken ct)
        {
            Calls++; Source = input.SourceText;
            if (Failure is not null) throw Failure;
            return Task.FromResult(new ModelDraft("suggested", input.SourceText));
        }
    }
    private HttpClient Client(Adapter adapter, Guid actor, out WebApplicationFactory<Program> host)
    {
        host = f.WithWebHostBuilder(b => b.ConfigureServices(s => { s.RemoveAll<IAiDocumentDraftService>(); s.AddSingleton<IAiDocumentDraftService>(adapter); }));
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var authorized = f.Client(actor); client.DefaultRequestHeaders.Authorization = authorized.DefaultRequestHeaders.Authorization;
        return client;
    }
    internal async Task<Guid> Seed(string issue = "Not tested. Possible intermittent fault.", bool assigned = true)
    {
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var product = new CustomerProduct { Id = Guid.NewGuid(), CustomerReference = "PRIVATE-CUSTOMER-REFERENCE", Model = "PRIVATE-PRODUCT-MODEL", SerialNumber = "PRIVATE-SERIAL-900" };
        var number = await db.Database.SqlQuery<long>($"SELECT nextval('product_service_number') AS \"Value\"").SingleAsync();
        var record = new ProductServiceCase { Id = Guid.NewGuid(), Number = number, ProductId = product.Id, IntakeBy = f.SupervisorId, TechnicianId = assigned ? f.TechnicianId : null, ReceivedAt = DateTimeOffset.UtcNow, Status = "Assessing", ReportedIssue = issue, IntakeCondition = "Synthetic", Findings = "Hindi pa nasubukan.", Evidence = "No completed repair confirmed.", Disposition = "Further evaluation recommended." };
        db.AddRange(product, record, new RmaRecord { Id = Guid.NewGuid(), CaseId = record.Id, Reference = $"GT-RMA-{number:D6}", RecipientReference = "PRIVATE-RECIPIENT", ExternalApprovalReference = "PRIVATE-APPROVAL" });
        await db.SaveChangesAsync(); return record.Id;
    }
    private static DraftRequest Request(Guid id, long? version = 1, string? source = null) => new("draft_report_narrative", source, id, version, "taglish", "product_service_case");
    [Fact]
    public async Task ReportUsesPersistedMinimizedSourceAndNeverMutatesCaseOrHistory()
    {
        var id = await Seed("Not tested: PRIVATE-SERIAL-900 from PRIVATE-CUSTOMER-REFERENCE; PRIVATE-PRODUCT-MODEL. Possible fault.");
        var adapter = new Adapter(); using var tech = Client(adapter, f.TechnicianId, out var host); using var owned = host;
        var response = await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id, source: new string('x', 5000) + " approved warranty and repair complete"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); var draft = await response.Content.ReadFromJsonAsync<DraftResponse>();
        Assert.Equal("suggested", draft!.Status); Assert.True(draft.RequiresUserReview); Assert.Equal(1, draft.SourceVersion); Assert.Equal(1, adapter.Calls);
        Assert.Contains("Not tested", adapter.Source); Assert.Contains("Hindi pa nasubukan", adapter.Source); Assert.DoesNotContain("approved warranty", adapter.Source);
        foreach (var secret in new[] { "PRIVATE-SERIAL-900", "PRIVATE-CUSTOMER-REFERENCE", "PRIVATE-PRODUCT-MODEL", "PRIVATE-RECIPIENT", "PRIVATE-APPROVAL", id.ToString() }) Assert.DoesNotContain(secret, adapter.Source);
        Assert.Contains("[redacted]", adapter.Source);
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var record = await db.Set<ProductServiceCase>().SingleAsync(c => c.Id == id); Assert.Equal(1, record.Version); Assert.Equal("Assessing", record.Status);
        Assert.Contains("PRIVATE-SERIAL-900", record.ReportedIssue); Assert.Empty(await db.Set<ProductServiceEvent>().Where(e => e.CaseId == id).ToListAsync());
    }
    [Fact]
    public async Task AuthorizationPrecedesVersionAndNoDeniedRequestReachesModel()
    {
        var id = await Seed(); var unassigned = await Seed(assigned: false); var adapter = new Adapter();
        using var requester = Client(adapter, f.RequesterId, out var owner1); using var owned1 = owner1;
        Assert.Equal(HttpStatusCode.NotFound, (await requester.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id, null))).StatusCode);
        using var supervisor = Client(adapter, f.SupervisorId, out var owner2); using var owned2 = owner2;
        Assert.Equal(HttpStatusCode.NotFound, (await supervisor.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id, null))).StatusCode);
        using var tech = Client(adapter, f.TechnicianId, out var owner3); using var owned3 = owner3;
        Assert.Equal(HttpStatusCode.NotFound, (await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(unassigned, null))).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id, null))).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id, 99))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", new DraftRequest("refine_worklog", "Not tested.", id, 1, "en", "product_service_case"))).StatusCode);
        Assert.Equal(0, adapter.Calls);
    }
    [Fact]
    public async Task OversizedPersistedContextRejectsAndModelFailureLeavesOrdinaryReportUsable()
    {
        var big = await Seed(new string('x', 4001)); var id = await Seed(); var adapter = new Adapter { Failure = new AiDraftFailure("ai_unavailable", 503) };
        using var tech = Client(adapter, f.TechnicianId, out var owner); using var owned = owner;
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(big))).StatusCode); Assert.Equal(0, adapter.Calls);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id))).StatusCode); Assert.Equal(1, adapter.Calls);
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/v1/product-service-cases/{id}/report")).StatusCode);
    }
    private sealed class PauseCaseRead : DbCommandInterceptor
    {
        public TaskCompletionSource Seen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int paused;
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM \"ProductServiceCases\"", StringComparison.Ordinal) && Interlocked.Exchange(ref paused, 1) == 0)
            {
                Seen.TrySetResult();
                await Continue.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
    [Fact]
    public async Task ContextCannotMixCaseNarrativeWithChangedProductAndReleaseFacts()
    {
        var id = await Seed("PRIVATE-PRODUCT-MODEL not tested. Possible fault.");
        var adapter = new Adapter(); var pause = new PauseCaseRead();
        using var host = f.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IAiDocumentDraftService>(); s.AddSingleton<IAiDocumentDraftService>(adapter);
            s.AddDbContext<Database>(o => o.UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database")).AddInterceptors(pause));
        }));
        using var tech = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var authorized = f.Client(f.TechnicianId); tech.DefaultRequestHeaders.Authorization = authorized.DefaultRequestHeaders.Authorization;
        var read = tech.PostAsJsonAsync("/api/v1/ai/document-drafts", Request(id));
        try
        {
            await pause.Seen.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
            await using var tx = await db.Database.BeginTransactionAsync();
            var record = await db.Set<ProductServiceCase>().SingleAsync(c => c.Id == id);
            record.Version++; record.Status = "Released";
            var product = await db.Set<CustomerProduct>().SingleAsync(p => p.Id == record.ProductId); product.Model = "NEW-PRODUCT-MODEL";
            var rma = await db.Set<RmaRecord>().SingleAsync(r => r.CaseId == id); rma.ReleasedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(); await tx.CommitAsync();
        }
        finally { pause.Continue.TrySetResult(); }
        var response = await read; Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var draft = await response.Content.ReadFromJsonAsync<DraftResponse>(); Assert.Equal(1, draft!.SourceVersion);
        Assert.DoesNotContain("PRIVATE-PRODUCT-MODEL", adapter.Source); Assert.Contains("[redacted] not tested", adapter.Source);
    }
    [Fact]
    public async Task DisabledActorCannotReadContextEvenWithPreviouslyIssuedPrincipal()
    {
        var id = await Seed();
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var user = await db.Users.SingleAsync(u => u.Id == f.TechnicianId); user.Enabled = false; await db.SaveChangesAsync();
        try
        {
            var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, user.Id.ToString()), new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "Technician") }, "test"));
            var reader = scope.ServiceProvider.GetRequiredService<IRmaNarrativeContextReader>();
            var result = await reader.ReadAsync(principal, id, null, default); Assert.Equal(RmaContextStatus.NotFound, result.Status); Assert.Null(result.Context);
        }
        finally { user.Enabled = true; await db.SaveChangesAsync(); }
    }
}
