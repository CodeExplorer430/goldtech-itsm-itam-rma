using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountAdministrationAndRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AccessCategory",
                table: "AspNetUsers",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Employee");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AccessExpiresAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "AccountVersion",
                table: "AspNetUsers",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.AddColumn<string>(
                name: "Department",
                table: "AspNetUsers",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsProtected",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "PendingActivation",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Site",
                table: "AspNetUsers",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportedOrganization",
                table: "AspNetUsers",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReauthenticatedAt",
                table: "Sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Detail",
                table: "SecurityEvents",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Result",
                table: "SecurityEvents",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "succeeded");

            migrationBuilder.AddColumn<Guid>(
                name: "TargetUserId",
                table: "SecurityEvents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountCredentials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SecretHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TargetSecurityStamp = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountCredentials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountCredentials_AspNetUsers_IssuedByUserId",
                        column: x => x.IssuedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccountCredentials_AspNetUsers_TargetUserId",
                        column: x => x.TargetUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_TargetUserId_Id",
                table: "SecurityEvents",
                columns: new[] { "TargetUserId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountCredentials_ExpiresAt",
                table: "AccountCredentials",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_AccountCredentials_IssuedByUserId",
                table: "AccountCredentials",
                column: "IssuedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountCredentials_SecretHash",
                table: "AccountCredentials",
                column: "SecretHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountCredentials_TargetUserId_Purpose",
                table: "AccountCredentials",
                columns: new[] { "TargetUserId", "Purpose" });

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityEvents_AspNetUsers_TargetUserId",
                table: "SecurityEvents",
                column: "TargetUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Seed the composable AccountAdmin role idempotently so runtime never needs INSERT on AspNetRoles.
            migrationBuilder.Sql("""
                INSERT INTO "AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyStamp")
                SELECT 'a1c00000-0000-4000-8000-000000000006'::uuid, 'AccountAdmin', 'ACCOUNTADMIN', 'a1c00000-0000-4000-8000-000000000006'
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetRoles" WHERE "NormalizedName" = 'ACCOUNTADMIN');
                """);

            // Defense-in-depth database triggers preventing goldtech_runtime from granting/revoking AccountAdmin,
            // tampering with IsProtected / AccountAdmin rows, or issuing recovery credentials for protected users.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION guard_account_admin_membership()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    v_role_name text;
                    v_target_protected boolean;
                BEGIN
                    IF current_user = 'goldtech_runtime' THEN
                        IF TG_OP IN ('INSERT', 'UPDATE') THEN
                            EXECUTE format('SELECT "NormalizedName" FROM %I."AspNetRoles" WHERE "Id" = $1', TG_TABLE_SCHEMA)
                                INTO v_role_name USING NEW."RoleId";
                            IF v_role_name = 'ACCOUNTADMIN' THEN
                                RAISE EXCEPTION 'Runtime role cannot grant or modify AccountAdmin membership' USING ERRCODE = '42501';
                            END IF;
                            EXECUTE format(
                                'SELECT EXISTS (SELECT 1 FROM %I."AspNetUsers" u WHERE u."Id" = $1 AND (u."IsProtected" IS TRUE OR EXISTS (SELECT 1 FROM %I."AspNetUserRoles" ur JOIN %I."AspNetRoles" r ON r."Id" = ur."RoleId" WHERE ur."UserId" = u."Id" AND r."NormalizedName" = ''ACCOUNTADMIN'')))',
                                TG_TABLE_SCHEMA, TG_TABLE_SCHEMA, TG_TABLE_SCHEMA)
                                INTO v_target_protected USING NEW."UserId";
                            IF v_target_protected THEN
                                RAISE EXCEPTION 'Runtime role cannot modify role memberships of protected accounts' USING ERRCODE = '42501';
                            END IF;
                        END IF;
                        IF TG_OP IN ('DELETE', 'UPDATE') THEN
                            EXECUTE format('SELECT "NormalizedName" FROM %I."AspNetRoles" WHERE "Id" = $1', TG_TABLE_SCHEMA)
                                INTO v_role_name USING OLD."RoleId";
                            IF v_role_name = 'ACCOUNTADMIN' THEN
                                RAISE EXCEPTION 'Runtime role cannot revoke or modify AccountAdmin membership' USING ERRCODE = '42501';
                            END IF;
                            EXECUTE format(
                                'SELECT EXISTS (SELECT 1 FROM %I."AspNetUsers" u WHERE u."Id" = $1 AND (u."IsProtected" IS TRUE OR EXISTS (SELECT 1 FROM %I."AspNetUserRoles" ur JOIN %I."AspNetRoles" r ON r."Id" = ur."RoleId" WHERE ur."UserId" = u."Id" AND r."NormalizedName" = ''ACCOUNTADMIN'')))',
                                TG_TABLE_SCHEMA, TG_TABLE_SCHEMA, TG_TABLE_SCHEMA)
                                INTO v_target_protected USING OLD."UserId";
                            IF v_target_protected THEN
                                RAISE EXCEPTION 'Runtime role cannot revoke role memberships of protected accounts' USING ERRCODE = '42501';
                            END IF;
                        END IF;
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                DROP TRIGGER IF EXISTS trg_guard_account_admin_membership ON "AspNetUserRoles";
                CREATE TRIGGER trg_guard_account_admin_membership
                BEFORE INSERT OR UPDATE OR DELETE ON "AspNetUserRoles"
                FOR EACH ROW
                EXECUTE FUNCTION guard_account_admin_membership();

                CREATE OR REPLACE FUNCTION guard_protected_users()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    v_is_protected boolean;
                BEGIN
                    IF current_user = 'goldtech_runtime' THEN
                        IF TG_OP = 'INSERT' THEN
                            IF NEW."IsProtected" IS TRUE THEN
                                RAISE EXCEPTION 'Runtime role cannot create protected accounts' USING ERRCODE = '42501';
                            END IF;
                            RETURN NEW;
                        END IF;

                        IF NEW."IsProtected" IS DISTINCT FROM OLD."IsProtected" THEN
                            RAISE EXCEPTION 'Runtime role cannot change IsProtected flag' USING ERRCODE = '42501';
                        END IF;

                        v_is_protected := OLD."IsProtected" IS TRUE;
                        IF NOT v_is_protected THEN
                            EXECUTE format(
                                'SELECT EXISTS (SELECT 1 FROM %I."AspNetUserRoles" ur JOIN %I."AspNetRoles" r ON r."Id" = ur."RoleId" WHERE ur."UserId" = $1 AND r."NormalizedName" = ''ACCOUNTADMIN'')',
                                TG_TABLE_SCHEMA, TG_TABLE_SCHEMA)
                                INTO v_is_protected USING OLD."Id";
                        END IF;

                        IF v_is_protected THEN
                            IF NEW."Id" IS DISTINCT FROM OLD."Id"
                               OR NEW."Enabled" IS DISTINCT FROM OLD."Enabled"
                               OR NEW."PendingActivation" IS DISTINCT FROM OLD."PendingActivation"
                               OR NEW."AccessExpiresAt" IS DISTINCT FROM OLD."AccessExpiresAt"
                               OR NEW."AccessCategory" IS DISTINCT FROM OLD."AccessCategory"
                               OR NEW."UserName" IS DISTINCT FROM OLD."UserName"
                               OR NEW."NormalizedUserName" IS DISTINCT FROM OLD."NormalizedUserName"
                               OR NEW."Email" IS DISTINCT FROM OLD."Email"
                               OR NEW."NormalizedEmail" IS DISTINCT FROM OLD."NormalizedEmail"
                               OR NEW."EmailConfirmed" IS DISTINCT FROM OLD."EmailConfirmed"
                               OR NEW."PhoneNumber" IS DISTINCT FROM OLD."PhoneNumber"
                               OR NEW."PhoneNumberConfirmed" IS DISTINCT FROM OLD."PhoneNumberConfirmed"
                               OR NEW."TwoFactorEnabled" IS DISTINCT FROM OLD."TwoFactorEnabled"
                               OR NEW."LockoutEnabled" IS DISTINCT FROM OLD."LockoutEnabled"
                               OR NEW."DisplayName" IS DISTINCT FROM OLD."DisplayName"
                               OR NEW."Department" IS DISTINCT FROM OLD."Department"
                               OR NEW."SupportedOrganization" IS DISTINCT FROM OLD."SupportedOrganization"
                               OR NEW."Site" IS DISTINCT FROM OLD."Site"
                               OR (OLD."PasswordHash" IS NOT NULL AND NEW."PasswordHash" IS NULL)
                               OR NEW."AccountVersion" < OLD."AccountVersion" THEN
                                RAISE EXCEPTION 'Runtime role cannot alter protected account status, identity, or metadata' USING ERRCODE = '42501';
                            END IF;
                        END IF;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                DROP TRIGGER IF EXISTS trg_guard_protected_users ON "AspNetUsers";
                CREATE TRIGGER trg_guard_protected_users
                BEFORE INSERT OR UPDATE ON "AspNetUsers"
                FOR EACH ROW
                EXECUTE FUNCTION guard_protected_users();

                CREATE OR REPLACE FUNCTION guard_protected_account_credentials()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    v_target_protected boolean;
                BEGIN
                    IF current_user = 'goldtech_runtime' THEN
                        IF TG_OP = 'INSERT' THEN
                            EXECUTE format(
                                'SELECT EXISTS (SELECT 1 FROM %I."AspNetUsers" u WHERE u."Id" = $1 AND (u."IsProtected" IS TRUE OR EXISTS (SELECT 1 FROM %I."AspNetUserRoles" ur JOIN %I."AspNetRoles" r ON r."Id" = ur."RoleId" WHERE ur."UserId" = u."Id" AND r."NormalizedName" = ''ACCOUNTADMIN'')))',
                                TG_TABLE_SCHEMA, TG_TABLE_SCHEMA, TG_TABLE_SCHEMA)
                                INTO v_target_protected USING NEW."TargetUserId";
                            IF v_target_protected THEN
                                RAISE EXCEPTION 'Runtime role cannot issue recovery or activation credentials for protected accounts' USING ERRCODE = '42501';
                            END IF;
                            RETURN NEW;
                        END IF;

                        IF NEW."TargetUserId" IS DISTINCT FROM OLD."TargetUserId" THEN
                            RAISE EXCEPTION 'Runtime role cannot retarget account credentials' USING ERRCODE = '42501';
                        END IF;

                        EXECUTE format(
                            'SELECT EXISTS (SELECT 1 FROM %I."AspNetUsers" u WHERE u."Id" = $1 AND (u."IsProtected" IS TRUE OR EXISTS (SELECT 1 FROM %I."AspNetUserRoles" ur JOIN %I."AspNetRoles" r ON r."Id" = ur."RoleId" WHERE ur."UserId" = u."Id" AND r."NormalizedName" = ''ACCOUNTADMIN'')))',
                            TG_TABLE_SCHEMA, TG_TABLE_SCHEMA, TG_TABLE_SCHEMA)
                            INTO v_target_protected USING OLD."TargetUserId";
                        IF v_target_protected THEN
                            IF NOT (OLD."RevokedAt" IS NULL AND NEW."RevokedAt" IS NOT NULL
                                    AND NEW."Id" IS NOT DISTINCT FROM OLD."Id"
                                    AND NEW."IssuedByUserId" IS NOT DISTINCT FROM OLD."IssuedByUserId"
                                    AND NEW."Purpose" IS NOT DISTINCT FROM OLD."Purpose"
                                    AND NEW."SecretHash" IS NOT DISTINCT FROM OLD."SecretHash"
                                    AND NEW."TargetSecurityStamp" IS NOT DISTINCT FROM OLD."TargetSecurityStamp"
                                    AND NEW."IssuedAt" IS NOT DISTINCT FROM OLD."IssuedAt"
                                    AND NEW."ExpiresAt" IS NOT DISTINCT FROM OLD."ExpiresAt"
                                    AND NEW."ConsumedAt" IS NOT DISTINCT FROM OLD."ConsumedAt"
                                    AND NEW."FailedAttempts" IS NOT DISTINCT FROM OLD."FailedAttempts") THEN
                                RAISE EXCEPTION 'Runtime role can only revoke existing credentials for protected accounts' USING ERRCODE = '42501';
                            END IF;
                        END IF;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                DROP TRIGGER IF EXISTS trg_guard_protected_account_credentials ON "AccountCredentials";
                CREATE TRIGGER trg_guard_protected_account_credentials
                BEFORE INSERT OR UPDATE ON "AccountCredentials"
                FOR EACH ROW
                EXECUTE FUNCTION guard_protected_account_credentials();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_guard_protected_account_credentials ON "AccountCredentials";
                DROP FUNCTION IF EXISTS guard_protected_account_credentials();
                DROP TRIGGER IF EXISTS trg_guard_protected_users ON "AspNetUsers";
                DROP FUNCTION IF EXISTS guard_protected_users();
                DROP TRIGGER IF EXISTS trg_guard_account_admin_membership ON "AspNetUserRoles";
                DROP FUNCTION IF EXISTS guard_account_admin_membership();
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityEvents_AspNetUsers_TargetUserId",
                table: "SecurityEvents");

            migrationBuilder.DropTable(
                name: "AccountCredentials");

            migrationBuilder.DropIndex(
                name: "IX_SecurityEvents_TargetUserId_Id",
                table: "SecurityEvents");

            migrationBuilder.DropColumn(
                name: "Detail",
                table: "SecurityEvents");

            migrationBuilder.DropColumn(
                name: "Result",
                table: "SecurityEvents");

            migrationBuilder.DropColumn(
                name: "TargetUserId",
                table: "SecurityEvents");

            migrationBuilder.DropColumn(
                name: "ReauthenticatedAt",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "AccessCategory",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AccessExpiresAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AccountVersion",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Department",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "IsProtected",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "PendingActivation",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Site",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "SupportedOrganization",
                table: "AspNetUsers");
        }
    }
}
