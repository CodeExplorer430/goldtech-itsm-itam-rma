using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AssetRegistry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "AssetServiceTags");

            migrationBuilder.CreateTable(
                name: "InternalAssets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServiceTag = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    QrToken = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Specifications = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    Condition = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CustodianId = table.Column<Guid>(type: "uuid", nullable: true),
                    TechnicianId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InternalAssets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InternalAssets_AspNetUsers_CustodianId",
                        column: x => x.CustodianId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InternalAssets_AspNetUsers_TechnicianId",
                        column: x => x.TechnicianId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AssetHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    PreviousUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    NewUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssetHistory_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AssetHistory_AspNetUsers_NewUserId",
                        column: x => x.NewUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AssetHistory_AspNetUsers_PreviousUserId",
                        column: x => x.PreviousUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AssetHistory_InternalAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "InternalAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssetHistory_ActorId",
                table: "AssetHistory",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetHistory_AssetId_Id",
                table: "AssetHistory",
                columns: new[] { "AssetId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AssetHistory_NewUserId",
                table: "AssetHistory",
                column: "NewUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetHistory_PreviousUserId",
                table: "AssetHistory",
                column: "PreviousUserId");

            migrationBuilder.CreateIndex(
                name: "IX_InternalAssets_CustodianId",
                table: "InternalAssets",
                column: "CustodianId");

            migrationBuilder.CreateIndex(
                name: "IX_InternalAssets_QrToken",
                table: "InternalAssets",
                column: "QrToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InternalAssets_ServiceTag",
                table: "InternalAssets",
                column: "ServiceTag",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InternalAssets_TechnicianId",
                table: "InternalAssets",
                column: "TechnicianId");
            migrationBuilder.Sql("""
                CREATE TRIGGER immutable_asset_history BEFORE UPDATE OR DELETE ON "AssetHistory"
                FOR EACH ROW EXECUTE FUNCTION reject_audit_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetHistory");

            migrationBuilder.DropTable(
                name: "InternalAssets");

            migrationBuilder.DropSequence(
                name: "AssetServiceTags");
        }
    }
}
