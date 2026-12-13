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

    [Theory]
    [InlineData("InProgress")]
    [InlineData("Resolved")]
    [InlineData("Closed")]
    [InlineData("Reopened")]
    public async Task HistoricalDiagnosesSurviveWithoutAssertedVerification(string priorState)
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
            var ticketStatus = priorState == "Reopened" ? "Assigned" : priorState;
            var workCycle = priorState == "Reopened" ? 2 : 1;
            var recordedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AspNetUsers" ("Id", "UserName", "Enabled", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ({userId}, 'legacy-tech', TRUE, FALSE, FALSE, FALSE, FALSE, 0);
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Tickets" ("Id", "RequesterId", "ReportedBy", "TechnicianId", "Title", "Description", "SourceChannel", "Status", "Version", "Findings", "WorkCycle", "CreatedAt")
                VALUES ({ticketId}, {userId}, {userId}, {userId}, 'Legacy printer fault', 'Printer stalled mid-job', 'WalkIn', {ticketStatus}, 3, 'Paper path checked', {workCycle}, {recordedAt});
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Diagnoses" ("Id", "TicketId", "WorkCycle", "VerifiedBy", "Text", "Evidence", "At")
                VALUES ({diagnosisId}, {ticketId}, 1, {userId}, 'Loose paper sensor cable', 'Re-seated sensor cable and printed test page', {recordedAt});
                """);
            if (priorState != "Reopened")
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE "Tickets" SET "VerifiedDiagnosisId" = {diagnosisId} WHERE "Id" = {ticketId};
                    """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Events" ("TicketId", "ActorId", "Action", "Text", "At")
                VALUES ({ticketId}, {userId}, 'diagnosis', 'Original synthetic audit', {recordedAt});
                """);

            await migrator.MigrateAsync();

            await using (var provenanceColumn = new NpgsqlCommand("SELECT count(*) FROM information_schema.columns WHERE table_schema = @schema AND table_name = 'Diagnoses' AND column_name = 'ExplicitVerification'", admin))
            {
                provenanceColumn.Parameters.AddWithValue("schema", schema);
                Assert.Equal(1L, (long)(await provenanceColumn.ExecuteScalarAsync())!);
            }
            await using (var provenance = new NpgsqlCommand($"SELECT \"ExplicitVerification\" FROM \"{schema}\".\"Diagnoses\" WHERE \"Id\" = @id", admin))
            {
                provenance.Parameters.AddWithValue("id", diagnosisId);
                Assert.False((bool)(await provenance.ExecuteScalarAsync())!);
            }
            var diagnosis = await db.Diagnoses.SingleAsync(d => d.Id == diagnosisId);
            Assert.Equal("ConfirmedCause", diagnosis.CauseStatus);
            Assert.Equal("VerifiedResolved", diagnosis.OutcomeStatus);
            Assert.Equal("Loose paper sensor cable", diagnosis.Text);
            Assert.Equal("Re-seated sensor cable and printed test page", diagnosis.Evidence);
            Assert.Equal(userId, diagnosis.VerifiedBy);
            Assert.Equal(1, diagnosis.WorkCycle);
            Assert.Equal(recordedAt, diagnosis.At);
            var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId);
            Assert.Equal(ticketStatus, ticket.Status);
            Assert.Equal(workCycle, ticket.WorkCycle);
            Assert.Equal(priorState == "Reopened" ? null : diagnosisId, ticket.VerifiedDiagnosisId);
            var audit = await db.Events.SingleAsync(e => e.TicketId == ticketId);
            Assert.Equal("Original synthetic audit", audit.Text);
            Assert.Equal(userId, audit.ActorId);
            Assert.Equal(recordedAt, audit.At);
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

    [Fact]
    public async Task ForwardCorrectionPreservesPreviouslyAppliedPracticalRowsWithoutGuessingProvenance()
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
            var practical = db.Database.GetMigrations().Single(m => m.EndsWith("_PracticalWorkflowAlignment", StringComparison.Ordinal));
            await migrator.MigrateAsync(practical);
            var user = Guid.NewGuid();
            var ticket = Guid.NewGuid();
            var oldDiagnosis = Guid.NewGuid();
            var laterDiagnosis = Guid.NewGuid();
            var at = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AspNetUsers" ("Id", "Enabled", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ({user}, TRUE, FALSE, FALSE, FALSE, FALSE, 0);
                INSERT INTO "Tickets" ("Id", "RequesterId", "ReportedBy", "TechnicianId", "Title", "Description", "SourceChannel", "Status", "Version", "Findings", "WorkCycle", "CreatedAt")
                VALUES ({ticket}, {user}, {user}, {user}, 'Synthetic', 'Original request', 'Web', 'InProgress', 5, '', 1, {at});
                INSERT INTO "Diagnoses" ("Id", "TicketId", "WorkCycle", "VerifiedBy", "Text", "Evidence", "At")
                VALUES ({oldDiagnosis}, {ticket}, 1, {user}, 'Old diagnosis', 'Old evidence', {at});
                INSERT INTO "Diagnoses" ("Id", "TicketId", "WorkCycle", "VerifiedBy", "Text", "Evidence", "CauseStatus", "OutcomeStatus", "At")
                VALUES ({laterDiagnosis}, {ticket}, 1, {user}, 'Later diagnosis', 'Later evidence', 'CauseUnconfirmed', 'WorkaroundApplied', {at});
                INSERT INTO "Events" ("TicketId", "ActorId", "Action", "Text", "At")
                VALUES ({ticket}, {user}, 'diagnosis', 'Original event', {at});
                """);
            await migrator.MigrateAsync();
            var rows = await db.Diagnoses.AsNoTracking().Where(d => d.TicketId == ticket).ToListAsync();
            Assert.Equal(2, rows.Count);
            var old = Assert.Single(rows, d => d.Id == oldDiagnosis);
            var later = Assert.Single(rows, d => d.Id == laterDiagnosis);
            Assert.False(old.ExplicitVerification);
            Assert.False(later.ExplicitVerification);
            Assert.Equal("ConfirmedCause", old.CauseStatus);
            Assert.Equal("VerifiedResolved", old.OutcomeStatus);
            Assert.Equal("CauseUnconfirmed", later.CauseStatus);
            Assert.Equal("WorkaroundApplied", later.OutcomeStatus);
            Assert.Equal("Later evidence", later.Evidence);
            Assert.Equal(user, later.VerifiedBy);
            Assert.Equal(at, later.At);
            Assert.Equal("Original event", (await db.Events.SingleAsync(e => e.TicketId == ticket)).Text);
            var latest = db.Database.GetMigrations().Single(m => m.EndsWith("_HonestDiagnosisProvenance", StringComparison.Ordinal));
            Assert.Throws<NotSupportedException>(() => migrator.GenerateScript(latest, practical));
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task RmaHandoverAndRetentionMigrationPreservesExistingAssessingCasesAndCreatesIndexes()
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
            var prior = db.Database.GetMigrations().Single(m => m.EndsWith("_HonestDiagnosisProvenance", StringComparison.Ordinal));
            await migrator.MigrateAsync(prior);

            var userId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var caseId = Guid.NewGuid();
            var rmaId = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AspNetUsers" ("Id", "Enabled", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ({userId}, TRUE, FALSE, FALSE, FALSE, FALSE, 0);
                INSERT INTO "CustomerProducts" ("Id", "CustomerReference", "Model", "SerialNumber")
                VALUES ({productId}, 'legacy-cust', 'Legacy Model', 'SN-LEG-01');
                INSERT INTO "ProductServiceCases" ("Id", "Number", "ProductId", "IntakeBy", "ReceivedAt", "TechnicianId", "Status", "ReportedIssue", "IntakeCondition", "Findings", "Disposition", "Evidence", "Version")
                VALUES ({caseId}, 1, {productId}, {userId}, {now}, {userId}, 'Assessing', 'Issue', 'OK', 'Existing findings', 'Repair', 'Bench evidence', 3);
                INSERT INTO "RmaRecords" ("Id", "CaseId", "Reference")
                VALUES ({rmaId}, {caseId}, 'GT-RMA-000001');
                """);

            await migrator.MigrateAsync();

            var migratedCase = await db.Set<Goldtech.Api.ProductService.ProductServiceCase>().SingleAsync(c => c.Id == caseId);
            Assert.Equal("Assessing", migratedCase.Status);
            Assert.Equal("Existing findings", migratedCase.Findings);
            Assert.False(migratedCase.AssessmentReconfirmationRequired);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(db.Database.HasPendingModelChanges());

            await using var idxCmd = new NpgsqlCommand("SELECT indexname FROM pg_indexes WHERE schemaname = @schema", admin);
            idxCmd.Parameters.AddWithValue("schema", schema);
            var indexes = new HashSet<string>(StringComparer.Ordinal);
            await using (var reader = await idxCmd.ExecuteReaderAsync())
                while (await reader.ReadAsync()) indexes.Add(reader.GetString(0));
            Assert.Contains("IX_Events_TicketId_Action_Id", indexes);
            Assert.Contains("IX_Sessions_ExpiresAt", indexes);
            Assert.Contains("IX_Commands_ExpiresAt", indexes);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
