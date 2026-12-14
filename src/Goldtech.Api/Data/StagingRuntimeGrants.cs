using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Data;

internal static class StagingRuntimeGrants
{
    // Remove legacy defaults before a migration can create more broadly accessible tables.
    internal static Task RemoveDefaultGrantsAsync(Database database) => database.Database.ExecuteSqlRawAsync("""
        ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM goldtech_runtime;
        ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM goldtech_runtime;
        """);

    internal static async Task ApplyAsync(Database database)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.Database.ExecuteSqlRawAsync("""
            REVOKE ALL ON ALL TABLES IN SCHEMA public FROM goldtech_runtime;
            REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM goldtech_runtime;
            GRANT SELECT ON public."__EFMigrationsHistory", public."AspNetRoles"
                TO goldtech_runtime;
            GRANT SELECT, INSERT, UPDATE ON public."AspNetUsers" TO goldtech_runtime;
            GRANT SELECT, INSERT, DELETE ON public."AspNetUserRoles" TO goldtech_runtime;
            GRANT SELECT, INSERT, UPDATE, DELETE ON public."AccountCredentials", public."Sessions" TO goldtech_runtime;
            GRANT SELECT, INSERT, DELETE ON public."Commands" TO goldtech_runtime;
            GRANT SELECT, INSERT, UPDATE ON public."Tickets", public."InternalAssets", public."ComponentInstallations",
                public."ProductServiceCases", public."RmaRecords" TO goldtech_runtime;
            GRANT SELECT, INSERT ON public."Events", public."SecurityEvents", public."Diagnoses", public."DraftOrigins",
                public."AssetHistory", public."AssetInspections", public."ComponentChanges", public."ProductServiceEvents",
                public."AssetComponents", public."CustomerProducts" TO goldtech_runtime;
            GRANT USAGE ON SEQUENCE public."AssetServiceTags", public.product_service_number TO goldtech_runtime;
            """);
        await transaction.CommitAsync();
    }
}
