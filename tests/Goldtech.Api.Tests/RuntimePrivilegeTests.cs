using System.Diagnostics;
using System.Security.Cryptography;
using Npgsql;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class RuntimePrivilegeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StagingMigrationInstallsExplicitRuntimePrivileges(bool legacyGrants)
    {
        var configuration = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__Database"));
        Assert.EndsWith("_test", configuration.Database);
        Assert.Contains(configuration.Host, new[] { "localhost", "127.0.0.1" });
        await using var admin = new NpgsqlConnection(configuration.ConnectionString);
        await admin.OpenAsync();
        var database = $"privilege_{Guid.NewGuid():N}_test";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

        // CREATE ROLE must fail if the cluster already has this identity. Only drop objects created by this test.
        await Execute(admin, $"CREATE ROLE goldtech_runtime LOGIN PASSWORD '{password}'");
        try
        {
            await Execute(admin, $"""CREATE DATABASE "{database}" """);
            try
            {
                configuration.Database = database;
                configuration.Pooling = false;
                await using var owner = new NpgsqlConnection(configuration.ConnectionString);
                await owner.OpenAsync();
                await Execute(owner, "GRANT USAGE ON SCHEMA public TO goldtech_runtime");
                if (legacyGrants)
                {
                    await Execute(owner, "ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO goldtech_runtime");
                    await Execute(owner, "ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO goldtech_runtime");
                    await Migrate(configuration, reconcile: false);
                }

                await Migrate(configuration, reconcile: true);
                await Migrate(configuration, reconcile: true);
                await Execute(owner, "CREATE TABLE public.privilege_future_table (id integer)");
                await Execute(owner, "CREATE SEQUENCE public.privilege_future_sequence");

                configuration.Username = "goldtech_runtime";
                configuration.Password = password;
                await using var runtime = new NpgsqlConnection(configuration.ConnectionString);
                await runtime.OpenAsync();
                async Task<bool> Has(string relation, string privilege)
                {
                    await using var command = new NpgsqlCommand("SELECT has_table_privilege($1, $2)", runtime)
                    {
                        Parameters = { new() { Value = "public.\"" + relation + "\"" }, new() { Value = privilege } }
                    };
                    return (bool)(await command.ExecuteScalarAsync())!;
                }

                foreach (var table in new[] { "Events", "SecurityEvents", "Diagnoses", "DraftOrigins", "AssetHistory", "AssetInspections", "ComponentChanges", "ProductServiceEvents" })
                {
                    Assert.True(await Has(table, "SELECT"), table);
                    Assert.True(await Has(table, "INSERT"), table);
                    foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE" })
                        Assert.False(await Has(table, privilege), $"{table} {privilege}");
                }

                Assert.True(await Has("__EFMigrationsHistory", "SELECT"));
                foreach (var privilege in new[] { "INSERT", "UPDATE", "DELETE", "TRUNCATE" })
                    Assert.False(await Has("__EFMigrationsHistory", privilege), privilege);

                Assert.False(await Has("privilege_future_table", "SELECT, INSERT, UPDATE, DELETE"));
                Assert.False(await Has("AspNetRoleClaims", "SELECT, INSERT, UPDATE, DELETE"));
                Assert.True(await Has("AspNetRoles", "SELECT"));
                Assert.False(await Has("AspNetRoles", "INSERT, UPDATE, DELETE"));
                Assert.True(await Has("AspNetUsers", "SELECT"));
                Assert.True(await Has("AspNetUsers", "INSERT"));
                Assert.True(await Has("AspNetUsers", "UPDATE"));
                Assert.False(await Has("AspNetUsers", "DELETE"));
                Assert.True(await Has("AspNetUserRoles", "SELECT"));
                Assert.True(await Has("AspNetUserRoles", "INSERT"));
                Assert.True(await Has("AspNetUserRoles", "DELETE"));
                Assert.False(await Has("AspNetUserRoles", "UPDATE"));
                Assert.True(await Has("AccountCredentials", "SELECT"));
                Assert.True(await Has("AccountCredentials", "INSERT"));
                Assert.True(await Has("AccountCredentials", "UPDATE"));
                Assert.True(await Has("AccountCredentials", "DELETE"));
                Assert.False(await Has("AccountCredentials", "TRUNCATE, REFERENCES, TRIGGER"));
                Assert.True(await Has("Sessions", "SELECT"));
                Assert.True(await Has("Sessions", "INSERT"));
                Assert.True(await Has("Sessions", "UPDATE"));
                Assert.True(await Has("Sessions", "DELETE"));
                Assert.True(await Has("Commands", "SELECT"));
                Assert.True(await Has("Commands", "INSERT"));
                Assert.True(await Has("Commands", "DELETE"));
                Assert.False(await Has("Commands", "UPDATE"));

                // Defense-in-depth triggers: goldtech_runtime cannot grant AccountAdmin, tamper with IsProtected,
                // disable/rename a protected account, or issue recovery credentials targeting a protected account.
                var testUserId = Guid.NewGuid();
                var protectedUserId = Guid.NewGuid();
                await Execute(owner, $"""
                    INSERT INTO public."AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyStamp")
                    SELECT 'a1c00000-0000-4000-8000-000000000002'::uuid, 'Technician', 'TECHNICIAN', 'a1c00000-0000-4000-8000-000000000002'
                    WHERE NOT EXISTS (SELECT 1 FROM public."AspNetRoles" WHERE "NormalizedName" = 'TECHNICIAN');
                    INSERT INTO public."AspNetUsers" ("Id", "UserName", "NormalizedUserName", "PasswordHash", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount", "Enabled", "AccessCategory", "PendingActivation", "IsProtected", "AccountVersion", "SecurityStamp")
                    VALUES
                        ('{testUserId:D}', 'priv-guard-user', 'PRIV-GUARD-USER', 'hash1', false, false, false, true, 0, true, 'Employee', false, false, 1, 'stamp1'),
                        ('{protectedUserId:D}', 'priv-protected-admin', 'PRIV-PROTECTED-ADMIN', 'hash2', false, false, false, true, 0, true, 'Employee', false, true, 1, 'stamp2')
                    """);
                foreach (var blockedSql in new[]
                {
                    $"""INSERT INTO public."AspNetUserRoles" ("UserId", "RoleId") SELECT '{testUserId:D}'::uuid, "Id" FROM public."AspNetRoles" WHERE "NormalizedName" = 'ACCOUNTADMIN'""",
                    $"""INSERT INTO public."AspNetUserRoles" ("UserId", "RoleId") SELECT '{protectedUserId:D}'::uuid, "Id" FROM public."AspNetRoles" WHERE "NormalizedName" = 'TECHNICIAN'""",
                    $"""INSERT INTO public."AspNetUsers" ("Id", "UserName", "NormalizedUserName", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount", "Enabled", "AccessCategory", "PendingActivation", "IsProtected", "AccountVersion") VALUES ('{Guid.NewGuid():D}', 'rogue-prot', 'ROGUE-PROT', false, false, false, true, 0, true, 'Employee', false, true, 1)""",
                    $"""UPDATE public."AspNetUsers" SET "IsProtected" = false WHERE "Id" = '{protectedUserId:D}'""",
                    $"""UPDATE public."AspNetUsers" SET "Enabled" = false WHERE "Id" = '{protectedUserId:D}'""",
                    $"""UPDATE public."AspNetUsers" SET "UserName" = 'hijacked' WHERE "Id" = '{protectedUserId:D}'""",
                    $"""INSERT INTO public."AccountCredentials" ("Id", "TargetUserId", "IssuedByUserId", "Purpose", "SecretHash", "TargetSecurityStamp", "IssuedAt", "ExpiresAt", "FailedAttempts") VALUES ('{Guid.NewGuid():D}', '{protectedUserId:D}', '{protectedUserId:D}', 'password_reset', 'forgedhash', 'stamp2', now(), now() + interval '10 minutes', 0)"""
                })
                {
                    var blocked = await Assert.ThrowsAsync<PostgresException>(() => Execute(runtime, blockedSql));
                    Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, blocked.SqlState);
                }

                // Legitimate runtime flows for protected users (lockout bookkeeping, password-hash/stamp rotation, self-change) remain permitted.
                await Execute(runtime, $"""
                    UPDATE public."AspNetUsers"
                    SET "AccessFailedCount" = 1, "SecurityStamp" = 'stamp2-rotated', "AccountVersion" = 2
                    WHERE "Id" = '{protectedUserId:D}'
                    """);
                await using (var command = new NpgsqlCommand("SELECT has_sequence_privilege('public.privilege_future_sequence', 'USAGE, SELECT, UPDATE')", runtime))
                    Assert.Equal(false, await command.ExecuteScalarAsync());
                await Execute(runtime, """SELECT nextval('public."AssetServiceTags"'), nextval('public.product_service_number')""");

                await Execute(runtime, """UPDATE public."Sessions" SET "ReauthenticatedAt" = now() WHERE false""");
                await Execute(runtime, """DELETE FROM public."Sessions" WHERE false; DELETE FROM public."Commands" WHERE false""");
                await Execute(runtime, """
                    WITH expired AS (SELECT "Id" FROM public."Sessions" WHERE "ExpiresAt" <= now() ORDER BY "ExpiresAt", "Id" LIMIT 10)
                    DELETE FROM public."Sessions" s USING expired e WHERE s."Id" = e."Id";
                    WITH expired AS (SELECT "Id" FROM public."Commands" WHERE "ExpiresAt" <= now() ORDER BY "ExpiresAt", "Id" LIMIT 10)
                    DELETE FROM public."Commands" c USING expired e WHERE c."Id" = e."Id";
                    """);
                foreach (var sql in new[] {
                    """UPDATE public."Events" SET "Action" = 'forged' WHERE false""",
                    """TRUNCATE public."Events" """,
                    """ALTER TABLE public."Diagnoses" DISABLE TRIGGER ALL""",
                    """CREATE TABLE public.privilege_disallowed (id integer)""" })
                {
                    var failure = await Assert.ThrowsAsync<PostgresException>(() => Execute(runtime, sql));
                    Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
                }
            }
            finally
            {
                await Execute(admin, $"""DROP DATABASE "{database}" """);
            }
        }
        finally
        {
            await Execute(admin, "DROP ROLE goldtech_runtime");
        }
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task Migrate(NpgsqlConnectionStringBuilder connection, bool reconcile)
    {
        var api = typeof(Program).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { api, "--migrate" }
        };
        start.Environment["ConnectionStrings__Database"] = connection.ConnectionString;
        start.Environment["StagingRuntimeRole"] = reconcile ? "true" : "false";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        await Task.WhenAll(stdout, stderr);
        Assert.True(process.ExitCode == 0, "Staging migration command failed. Inspect sanitized operator logs in a disposable database.");
    }
}
