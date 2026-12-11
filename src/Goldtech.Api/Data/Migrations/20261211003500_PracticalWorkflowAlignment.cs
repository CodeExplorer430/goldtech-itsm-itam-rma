using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PracticalWorkflowAlignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "AspNetUsers",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Department",
                table: "Tickets",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EquipmentReference",
                table: "Tickets",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Location",
                table: "Tickets",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PendingNote",
                table: "Tickets",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PendingReason",
                table: "Tickets",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CauseStatus",
                table: "Diagnoses",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "ConfirmedCause");

            migrationBuilder.AddColumn<string>(
                name: "OutcomeStatus",
                table: "Diagnoses",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "VerifiedResolved");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Department",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "EquipmentReference",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "Location",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "PendingNote",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "PendingReason",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "CauseStatus",
                table: "Diagnoses");

            migrationBuilder.DropColumn(
                name: "OutcomeStatus",
                table: "Diagnoses");
        }
    }
}
