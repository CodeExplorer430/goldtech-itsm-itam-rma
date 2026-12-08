using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AcceptedDraftOrigins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DraftOrigins",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operation = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SourceText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    AcceptedText = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    AcceptedTicketVersion = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DraftOrigins", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DraftOrigins_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DraftOrigins_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DraftOrigins_ActorId",
                table: "DraftOrigins",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_DraftOrigins_TicketId",
                table: "DraftOrigins",
                column: "TicketId");
            migrationBuilder.Sql("""
                CREATE TRIGGER immutable_draft_origin BEFORE UPDATE OR DELETE ON "DraftOrigins"
                FOR EACH ROW EXECUTE FUNCTION reject_audit_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DraftOrigins");
        }
    }
}
