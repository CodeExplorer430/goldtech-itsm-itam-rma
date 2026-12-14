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

            // Defense-in-depth database trigger preventing goldtech_runtime from granting, altering, or revoking AccountAdmin memberships.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION guard_account_admin_membership()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    v_role_name text;
                BEGIN
                    IF current_user = 'goldtech_runtime' THEN
                        IF TG_OP IN ('INSERT', 'UPDATE') THEN
                            EXECUTE format('SELECT "NormalizedName" FROM %I."AspNetRoles" WHERE "Id" = $1', TG_TABLE_SCHEMA)
                                INTO v_role_name USING NEW."RoleId";
                            IF v_role_name = 'ACCOUNTADMIN' THEN
                                RAISE EXCEPTION 'Runtime role cannot grant or modify AccountAdmin membership' USING ERRCODE = '42501';
                            END IF;
                        END IF;
                        IF TG_OP IN ('DELETE', 'UPDATE') THEN
                            EXECUTE format('SELECT "NormalizedName" FROM %I."AspNetRoles" WHERE "Id" = $1', TG_TABLE_SCHEMA)
                                INTO v_role_name USING OLD."RoleId";
                            IF v_role_name = 'ACCOUNTADMIN' THEN
                                RAISE EXCEPTION 'Runtime role cannot revoke or modify AccountAdmin membership' USING ERRCODE = '42501';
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
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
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
