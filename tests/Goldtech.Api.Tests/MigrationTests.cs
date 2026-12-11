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
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            Assert.Null(user.DisplayName);
            var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId);
            Assert.Equal("Synthetic legacy title", ticket.Title);
            Assert.Equal("Original not-tested narrative", ticket.Description);
            Assert.Equal("Resolved", ticket.Status);
            Assert.Equal(7, ticket.Version);
            Assert.Equal(1, ticket.WorkCycle);
            Assert.Equal("", ticket.Findings);
            Assert.Null(ticket.VerifiedDiagnosisId);
            Assert.Null(ticket.EquipmentReference);
            Assert.Null(ticket.Location);
            Assert.Null(ticket.Department);
            Assert.Null(ticket.PendingReason);
            Assert.Null(ticket.PendingNote);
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

    [Fact]
    public async Task VerifiedDiagnosisRowsSurvivePracticalWorkflowAlignmentWithSafeDefaults()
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
            var verifiedDiagnosisMigration = db.Database.GetMigrations().Single(m => m.EndsWith("_VerifiedDiagnosis", StringComparison.Ordinal));
            await migrator.MigrateAsync(verifiedDiagnosisMigration);
            var userId = Guid.NewGuid();
            var ticketId = Guid.NewGuid();
            var diagnosisId = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AspNetUsers" ("Id", "UserName", "Enabled", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ({userId}, 'legacy-tech', TRUE, FALSE, FALSE, FALSE, FALSE, 0);
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Tickets" ("Id", "RequesterId", "ReportedBy", "TechnicianId", "Title", "Description", "SourceChannel", "Status", "Version", "Findings", "WorkCycle", "CreatedAt")
                VALUES ({ticketId}, {userId}, {userId}, {userId}, 'Legacy printer fault', 'Printer stalled mid-job', 'WalkIn', 'InProgress', 3, 'Paper path checked', 1, {DateTimeOffset.UtcNow});
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Diagnoses" ("Id", "TicketId", "WorkCycle", "VerifiedBy", "Text", "Evidence", "At")
                VALUES ({diagnosisId}, {ticketId}, 1, {userId}, 'Loose paper sensor cable', 'Re-seated sensor cable and printed test page', {DateTimeOffset.UtcNow});
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "Tickets" SET "VerifiedDiagnosisId" = {diagnosisId} WHERE "Id" = {ticketId};
                """);

            await migrator.MigrateAsync();

            var diagnosis = await db.Diagnoses.SingleAsync(d => d.Id == diagnosisId);
            Assert.Equal("ConfirmedCause", diagnosis.CauseStatus);
            Assert.Equal("VerifiedResolved", diagnosis.OutcomeStatus);
            var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId);
            Assert.Equal(diagnosisId, ticket.VerifiedDiagnosisId);
            Assert.Null(ticket.EquipmentReference);
            Assert.Null(ticket.Location);
            Assert.Null(ticket.Department);
            Assert.Null(ticket.PendingReason);
            Assert.Null(ticket.PendingNote);
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            Assert.Null(user.DisplayName);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(db.Database.HasPendingModelChanges());
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
