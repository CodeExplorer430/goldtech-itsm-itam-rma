using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AssetTechnicalHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AssetComponents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SerialNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetComponents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AssetInspections",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Observation = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    ConditionObserved = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetInspections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssetInspections_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AssetInspections_InternalAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "InternalAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ComponentInstallations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    ComponentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Slot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    InstalledBy = table.Column<Guid>(type: "uuid", nullable: false),
                    InstalledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RemovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComponentInstallations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComponentInstallations_AspNetUsers_InstalledBy",
                        column: x => x.InstalledBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComponentInstallations_AspNetUsers_RemovedBy",
                        column: x => x.RemovedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComponentInstallations_AssetComponents_ComponentId",
                        column: x => x.ComponentId,
                        principalTable: "AssetComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComponentInstallations_InternalAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "InternalAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ComponentChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    RemovedInstallationId = table.Column<Guid>(type: "uuid", nullable: true),
                    InstalledInstallationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComponentChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComponentChanges_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComponentChanges_ComponentInstallations_InstalledInstallati~",
                        column: x => x.InstalledInstallationId,
                        principalTable: "ComponentInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComponentChanges_ComponentInstallations_RemovedInstallation~",
                        column: x => x.RemovedInstallationId,
                        principalTable: "ComponentInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComponentChanges_InternalAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "InternalAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssetInspections_ActorId",
                table: "AssetInspections",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetInspections_AssetId_Id",
                table: "AssetInspections",
                columns: new[] { "AssetId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ComponentChanges_ActorId",
                table: "ComponentChanges",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentChanges_AssetId_Id",
                table: "ComponentChanges",
                columns: new[] { "AssetId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ComponentChanges_InstalledInstallationId",
                table: "ComponentChanges",
                column: "InstalledInstallationId");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentChanges_RemovedInstallationId",
                table: "ComponentChanges",
                column: "RemovedInstallationId");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentInstallations_AssetId_Slot",
                table: "ComponentInstallations",
                columns: new[] { "AssetId", "Slot" },
                unique: true,
                filter: "\"RemovedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentInstallations_ComponentId",
                table: "ComponentInstallations",
                column: "ComponentId",
                unique: true,
                filter: "\"RemovedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentInstallations_InstalledBy",
                table: "ComponentInstallations",
                column: "InstalledBy");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentInstallations_RemovedBy",
                table: "ComponentInstallations",
                column: "RemovedBy");
            migrationBuilder.Sql("""
                CREATE TRIGGER immutable_asset_inspection BEFORE UPDATE OR DELETE ON "AssetInspections"
                FOR EACH ROW EXECUTE FUNCTION reject_audit_change();
                CREATE TRIGGER immutable_component_change BEFORE UPDATE OR DELETE ON "ComponentChanges"
                FOR EACH ROW EXECUTE FUNCTION reject_audit_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetInspections");

            migrationBuilder.DropTable(
                name: "ComponentChanges");

            migrationBuilder.DropTable(
                name: "ComponentInstallations");

            migrationBuilder.DropTable(
                name: "AssetComponents");
        }
    }
}
