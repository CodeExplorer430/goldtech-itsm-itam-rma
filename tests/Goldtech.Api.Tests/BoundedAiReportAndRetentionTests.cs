using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Ai;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class BoundedAiReportAndRetentionTests(PilotFixture f)
{
    private sealed class CapturingDraftService : IAiDocumentDraftService
    {
        public int Calls { get; private set; }
        public string? LastSource { get; private set; }

        public Task<ModelDraft> DraftAsync(DraftInput input, CancellationToken ct)
        {
            Calls++;
            LastSource = input.SourceText;
            return Task.FromResult(new ModelDraft("suggested", input.SourceText));
        }
    }

    [Fact]
    public async Task TicketReportNarrativeStreamsEventsAbortsPast4000CharsAndPreservesBoundedOrder()
    {
        var adapter = new CapturingDraftService();
        using var host = f.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IAiDocumentDraftService>();
            s.AddSingleton<IAiDocumentDraftService>(adapter);
        }));
        using var tech = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var auth = f.Client(f.TechnicianId);
        tech.DefaultRequestHeaders.Authorization = auth.DefaultRequestHeaders.Authorization;

        var oversizedId = Guid.NewGuid();
        var boundedId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            db.Tickets.Add(new Ticket
            {
                Id = oversizedId,
                RequesterId = f.RequesterId,
                ReportedBy = f.RequesterId,
                TechnicianId = f.TechnicianId,
                Title = "Oversized stream test",
                Description = "Initial report.",
                Findings = "Checking logs.",
                Status = "InProgress",
                Version = 2,
                CreatedAt = now
            });
            for (var i = 0; i < 200; i++)
            {
                db.Events.Add(new AuditEvent
                {
                    TicketId = oversizedId,
                    ActorId = f.TechnicianId,
                    Action = "worklogs",
                    Text = $"Entry {i:D3}: " + new string('a', 950),
                    At = now.AddSeconds(i)
                });
            }

            db.Tickets.Add(new Ticket
            {
                Id = boundedId,
                RequesterId = f.RequesterId,
                ReportedBy = f.RequesterId,
                TechnicianId = f.TechnicianId,
                Title = "Printer check",
                Description = "Paper jam reported.",
                Findings = "Roller checked.",
                Status = "Resolved",
                Version = 4,
                CreatedAt = now
            });
            db.Events.AddRange(
                new AuditEvent { TicketId = boundedId, ActorId = f.TechnicianId, Action = "create", Text = "Ignored create event", At = now },
                new AuditEvent { TicketId = boundedId, ActorId = f.TechnicianId, Action = "worklogs", Text = "First worklog note.", At = now.AddSeconds(1) },
                new AuditEvent { TicketId = boundedId, ActorId = f.TechnicianId, Action = "worklogs", Text = "   ", At = now.AddSeconds(2) },
                new AuditEvent { TicketId = boundedId, ActorId = f.TechnicianId, Action = "resolve", Text = "Resolved after cleaning.", At = now.AddSeconds(3) });
            await db.SaveChangesAsync();
        }

        // Oversized ticket (> 4000 chars across 200 worklogs) aborts streaming with 413 without reaching the model.
        var rejected = await tech.PostAsJsonAsync("/api/v1/ai/document-drafts",
            new DraftRequest("draft_report_narrative", null, oversizedId, 2, "en", "ticket"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rejected.StatusCode);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ai_context_too_large", problem.GetProperty("code").GetString());
        Assert.Equal(0, adapter.Calls);

        // Bounded ticket (<= 4000 chars) streams exact ordered parts matching legacy concatenation.
        var ok = await tech.PostAsJsonAsync("/api/v1/ai/document-drafts",
            new DraftRequest("draft_report_narrative", null, boundedId, 4, "en", "ticket"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(1, adapter.Calls);
        Assert.Equal(
            "Printer check\nPaper jam reported.\nRoller checked.\nFirst worklog note.\nResolved after cleaning.",
            adapter.LastSource);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private ExpiredRecordCleanupRunner CreateRunner(
        DateTimeOffset now,
        Dictionary<string, string?>? settings = null,
        IServiceScopeFactory? scopeFactory = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings ?? [])
            .Build();
        return new ExpiredRecordCleanupRunner(
            scopeFactory ?? f.Services.GetRequiredService<IServiceScopeFactory>(),
            config,
            new FixedTimeProvider(now),
            NullLogger<ExpiredRecordCleanupRunner>.Instance);
    }

    [Fact]
    public async Task CleanupDeletesOnlyExpiredSessionsAndCommandsInBoundedBatchesAndPreservesActiveAndAudit()
    {
        var now = DateTimeOffset.UtcNow;
        var expiredSessionIds = new List<Guid>();
        var activeSessionId = Guid.NewGuid();
        var boundarySessionId = Guid.NewGuid();
        var expiredCommandKeys = new List<string>();
        var unexpiredCommandKey = "retention-active-" + Guid.NewGuid().ToString("N");
        var opPrefix = "retention-test-" + Guid.NewGuid().ToString("N");

        int eventsBefore, secEventsBefore, rmaEventsBefore;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            // Drain any pre-existing expired rows from earlier tests first so counts are deterministic.
            var drain = CreateRunner(now, new Dictionary<string, string?> { ["Retention:BatchSize"] = "500", ["Retention:MaxBatchesPerSweep"] = "50" });
            await drain.RunSweepAsync(CancellationToken.None);

            eventsBefore = await db.Events.CountAsync();
            secEventsBefore = await db.SecurityEvents.CountAsync();
            rmaEventsBefore = await db.Set<Goldtech.Api.ProductService.ProductServiceEvent>().CountAsync();

            for (var i = 0; i < 7; i++)
            {
                var sid = Guid.NewGuid();
                expiredSessionIds.Add(sid);
                db.Sessions.Add(new Session
                {
                    Id = sid,
                    UserId = f.RequesterId,
                    SecurityStamp = "stamp",
                    TokenHash = SessionAuth.Hash("expired-s-" + sid),
                    ExpiresAt = now.AddMinutes(-(i + 1))
                });
            }
            // Exact boundary (ExpiresAt == now) is expired and should be cleaned up.
            db.Sessions.Add(new Session
            {
                Id = boundarySessionId,
                UserId = f.RequesterId,
                SecurityStamp = "stamp",
                TokenHash = SessionAuth.Hash("boundary-s-" + boundarySessionId),
                ExpiresAt = now
            });
            // Active session (ExpiresAt > now) MUST be preserved.
            db.Sessions.Add(new Session
            {
                Id = activeSessionId,
                UserId = f.RequesterId,
                SecurityStamp = "stamp",
                TokenHash = SessionAuth.Hash("active-s-" + activeSessionId),
                ExpiresAt = now.AddMinutes(30)
            });

            for (var i = 0; i < 8; i++)
            {
                var key = $"expired-cmd-{i}-{Guid.NewGuid():N}";
                expiredCommandKeys.Add(key);
                db.Commands.Add(new CommandResult
                {
                    ActorId = f.RequesterId,
                    Operation = opPrefix,
                    Key = key,
                    RequestHash = "hash",
                    Response = "{}",
                    Version = 1,
                    ExpiresAt = now.AddMinutes(-i)
                });
            }
            db.Commands.Add(new CommandResult
            {
                ActorId = f.RequesterId,
                Operation = opPrefix,
                Key = unexpiredCommandKey,
                RequestHash = "hash",
                Response = "{}",
                Version = 1,
                ExpiresAt = now.AddHours(1)
            });
            await db.SaveChangesAsync();
        }

        // BatchSize=3, MaxBatchesPerSweep=2 -> max 6 rows per table per sweep.
        using var runner = CreateRunner(now, new Dictionary<string, string?>
        {
            ["Retention:BatchSize"] = "3",
            ["Retention:MaxBatchesPerSweep"] = "2"
        });

        var first = await runner.RunSweepAsync(CancellationToken.None);
        Assert.False(first.SkippedMaintenanceBarrier);
        Assert.False(first.SkippedConcurrent);
        Assert.Equal(6, first.DeletedSessions);
        Assert.Equal(2, first.SessionBatches);
        Assert.Equal(6, first.DeletedCommands);
        Assert.Equal(2, first.CommandBatches);

        var second = await runner.RunSweepAsync(CancellationToken.None);
        Assert.Equal(2, second.DeletedSessions);
        Assert.Equal(1, second.SessionBatches);
        Assert.Equal(2, second.DeletedCommands);
        Assert.Equal(1, second.CommandBatches);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            Assert.True(await db.Sessions.AnyAsync(s => s.Id == activeSessionId));
            Assert.False(await db.Sessions.AnyAsync(s => s.Id == boundarySessionId));
            Assert.Equal(0, await db.Sessions.CountAsync(s => expiredSessionIds.Contains(s.Id)));
            Assert.True(await db.Commands.AnyAsync(c => c.Operation == opPrefix && c.Key == unexpiredCommandKey));
            Assert.Equal(0, await db.Commands.CountAsync(c => c.Operation == opPrefix && expiredCommandKeys.Contains(c.Key)));
            // Audit tables strictly untouched.
            Assert.Equal(eventsBefore, await db.Events.CountAsync());
            Assert.Equal(secEventsBefore, await db.SecurityEvents.CountAsync());
            Assert.Equal(rmaEventsBefore, await db.Set<Goldtech.Api.ProductService.ProductServiceEvent>().CountAsync());
        }
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("canary")]
    [InlineData("CANARY")]
    public async Task CleanupSkipsWhenMaintenanceBarrierModeIsActive(string mode)
    {
        var now = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid();
        var cmdKey = "barrier-cmd-" + Guid.NewGuid().ToString("N");

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            db.Sessions.Add(new Session
            {
                Id = sessionId,
                UserId = f.RequesterId,
                SecurityStamp = "stamp",
                TokenHash = SessionAuth.Hash("barrier-" + sessionId),
                ExpiresAt = now.AddMinutes(-10)
            });
            db.Commands.Add(new CommandResult
            {
                ActorId = f.RequesterId,
                Operation = "barrier-op",
                Key = cmdKey,
                RequestHash = "hash",
                Response = "{}",
                Version = 1,
                ExpiresAt = now.AddMinutes(-10)
            });
            await db.SaveChangesAsync();
        }

        using var runner = CreateRunner(now, new Dictionary<string, string?>
        {
            ["MaintenanceBarrier:Mode"] = mode
        });
        var result = await runner.RunSweepAsync(CancellationToken.None);
        Assert.True(result.SkippedMaintenanceBarrier);
        Assert.Equal(0, result.DeletedSessions);
        Assert.Equal(0, result.DeletedCommands);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            Assert.True(await db.Sessions.AnyAsync(s => s.Id == sessionId));
            Assert.True(await db.Commands.AnyAsync(c => c.Operation == "barrier-op" && c.Key == cmdKey));
            // Clean up test rows after verification.
            await db.Sessions.Where(s => s.Id == sessionId).ExecuteDeleteAsync();
            await db.Commands.Where(c => c.Operation == "barrier-op" && c.Key == cmdKey).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task CleanupRespectsPostgreSqlAdvisoryLockForConcurrentWorkers()
    {
        var now = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid();
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            db.Sessions.Add(new Session
            {
                Id = sessionId,
                UserId = f.RequesterId,
                SecurityStamp = "stamp",
                TokenHash = SessionAuth.Hash("lock-" + sessionId),
                ExpiresAt = now.AddMinutes(-5)
            });
            await db.SaveChangesAsync();
        }

        await using var locker = new NpgsqlConnection(Environment.GetEnvironmentVariable("ConnectionStrings__Database"));
        await locker.OpenAsync();
        await using var lockTx = await locker.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(@k)", locker, lockTx))
        {
            cmd.Parameters.AddWithValue("k", ExpiredRecordCleanupRunner.AdvisoryLockKey);
            Assert.True((bool)(await cmd.ExecuteScalarAsync())!);
        }

        using var runner = CreateRunner(now);
        var skipped = await runner.RunSweepAsync(CancellationToken.None);
        Assert.True(skipped.SkippedConcurrent);
        Assert.Equal(0, skipped.DeletedSessions);

        await lockTx.CommitAsync();

        var completed = await runner.RunSweepAsync(CancellationToken.None);
        Assert.False(completed.SkippedConcurrent);
        Assert.True(completed.DeletedSessions >= 1);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            Assert.False(await db.Sessions.AnyAsync(s => s.Id == sessionId));
        }
    }

    [Fact]
    public async Task CleanupServiceHandlesTransientDatabaseFailureGracefully()
    {
        var services = new ServiceCollection();
        services.AddDbContext<Database>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=unavailable_test;Username=synthetic;Password=synthetic;Timeout=1"));
        await using var provider = services.BuildServiceProvider();

        var config = new ConfigurationBuilder().Build();
        using var runner = new ExpiredRecordCleanupRunner(
            provider.GetRequiredService<IServiceScopeFactory>(),
            config,
            TimeProvider.System,
            NullLogger<ExpiredRecordCleanupRunner>.Instance);
        using var service = new ExpiredRecordCleanupService(
            runner,
            config,
            TimeProvider.System,
            NullLogger<ExpiredRecordCleanupService>.Instance);

        var result = await service.RunSafeSweepAsync(CancellationToken.None);
        Assert.Null(result);
    }
}
