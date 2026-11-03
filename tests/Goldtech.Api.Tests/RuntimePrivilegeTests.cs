using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class RuntimePrivilegeTests
{
    [Fact]
    public async Task NonOwnerAuditRoleCannotRewriteTruncateOrAlterHistory()
    {
        var configuration = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__Database"));
        Assert.EndsWith("_test", configuration.Database);
        Assert.Contains(configuration.Host, new[] { "localhost", "127.0.0.1" });
        await using var connection = new NpgsqlConnection(configuration.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var role = "audit_probe_" + Guid.NewGuid().ToString("N");
        async Task Execute(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync();
        }
        try
        {
            // The role and grants are transaction-local test state and are rolled back below.
            await Execute($"CREATE ROLE {role} NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS");
            await Execute($"GRANT USAGE ON SCHEMA public TO {role}");
            await Execute($"GRANT SELECT, INSERT ON \"Events\", \"SecurityEvents\", \"Diagnoses\" TO {role}");
            await Execute($"SET LOCAL ROLE {role}");
            await Execute("SELECT 1 FROM \"Events\" LIMIT 1");
            foreach (var sql in new[] {
                "UPDATE \"Events\" SET \"Action\" = 'forged'",
                "DELETE FROM \"SecurityEvents\"",
                "TRUNCATE \"Events\"",
                "ALTER TABLE \"Diagnoses\" DISABLE TRIGGER ALL",
                "DROP TABLE \"Events\"" })
            {
                await Execute("SAVEPOINT forbidden_action");
                var error = await Assert.ThrowsAsync<PostgresException>(() => Execute(sql));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
                await Execute("ROLLBACK TO SAVEPOINT forbidden_action");
            }
        }
        finally { await transaction.RollbackAsync(); }
    }
}
