using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class VerifiedDiagnosis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Findings",
                table: "Tickets",
                type: "character varying(10000)",
                maxLength: 10000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "VerifiedDiagnosisId",
                table: "Tickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WorkCycle",
                table: "Tickets",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "Diagnoses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkCycle = table.Column<int>(type: "integer", nullable: false),
                    VerifiedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    Evidence = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Diagnoses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Diagnoses_AspNetUsers_VerifiedBy",
                        column: x => x.VerifiedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Diagnoses_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_VerifiedDiagnosisId",
                table: "Tickets",
                column: "VerifiedDiagnosisId");

            migrationBuilder.CreateIndex(
                name: "IX_Diagnoses_TicketId",
                table: "Diagnoses",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_Diagnoses_VerifiedBy",
                table: "Diagnoses",
                column: "VerifiedBy");

            migrationBuilder.AddForeignKey(
                name: "FK_Tickets_Diagnoses_VerifiedDiagnosisId",
                table: "Tickets",
                column: "VerifiedDiagnosisId",
                principalTable: "Diagnoses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql("""
                CREATE TRIGGER immutable_diagnosis BEFORE UPDATE OR DELETE ON "Diagnoses"
                FOR EACH ROW EXECUTE FUNCTION reject_audit_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tickets_Diagnoses_VerifiedDiagnosisId",
                table: "Tickets");

            migrationBuilder.DropTable(
                name: "Diagnoses");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_VerifiedDiagnosisId",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "Findings",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "VerifiedDiagnosisId",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "WorkCycle",
                table: "Tickets");
        }
    }
}
