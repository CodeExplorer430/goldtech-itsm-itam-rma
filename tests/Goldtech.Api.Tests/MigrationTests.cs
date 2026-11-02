using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class MigrationTests
{
    [Fact]
    public async Task InitialPilotRowsSurviveDiagnosisMigrationWithSafeDefaults()
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Database") ?? throw new InvalidOperationException("Isolated test database required");
        var config = new NpgsqlConnectionStringBuilder(connection);
        Assert.EndsWith("_test", config.Database);
        var schema = "migration_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            config.SearchPath = schema;
            config.Pooling = false;
            var options = new DbContextOptionsBuilder<Database>().UseNpgsql(config.ConnectionString, o => o.MigrationsHistoryTable("__EFMigrationsHistory", schema)).Options;
            await using var db = new Database(options);
            var migrator = db.GetService<IMigrator>();
            var initial = db.Database.GetMigrations().First();
            await migrator.MigrateAsync(initial);
            var userId = Guid.NewGuid();
            var ticketId = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AspNetUsers" ("Id", "Enabled", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ({userId}, TRUE, FALSE, FALSE, FALSE, FALSE, 0);
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Tickets" ("Id", "RequesterId", "ReportedBy", "Title", "Description", "SourceChannel", "Status", "Version", "CreatedAt")
                VALUES ({ticketId}, {userId}, {userId}, 'Synthetic legacy title', 'Original not-tested narrative', 'Web', 'Resolved', 7, {DateTimeOffset.UtcNow});
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Events" ("TicketId", "ActorId", "Action", "Text", "At")
                VALUES ({ticketId}, {userId}, 'resolve', 'Synthetic prior resolution remains historical', {DateTimeOffset.UtcNow});
                """);
            await migrator.MigrateAsync();
            var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId);
            Assert.Equal("Synthetic legacy title", ticket.Title);
            Assert.Equal("Original not-tested narrative", ticket.Description);
            Assert.Equal("Resolved", ticket.Status);
            Assert.Equal(7, ticket.Version);
            Assert.Equal(1, ticket.WorkCycle);
            Assert.Equal("", ticket.Findings);
            Assert.Null(ticket.VerifiedDiagnosisId);
            Assert.Empty(await db.Diagnoses.ToListAsync());
            Assert.Equal("Synthetic prior resolution remains historical", (await db.Events.SingleAsync(e => e.TicketId == ticketId)).Text);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(db.Database.HasPendingModelChanges());
        }
        finally
        {
            // The generated schema is owned solely by this test; shared database tables remain intact.
            await using var drop = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
