using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RmaHandoverAndRetentionIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Events_TicketId",
                table: "Events");

            migrationBuilder.AddColumn<bool>(
                name: "AssessmentReconfirmationRequired",
                table: "ProductServiceCases",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_ExpiresAt",
                table: "Sessions",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_Events_TicketId_Action_Id",
                table: "Events",
                columns: new[] { "TicketId", "Action", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Commands_ExpiresAt",
                table: "Commands",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Sessions_ExpiresAt",
                table: "Sessions");

            migrationBuilder.DropIndex(
                name: "IX_Events_TicketId_Action_Id",
                table: "Events");

            migrationBuilder.DropIndex(
                name: "IX_Commands_ExpiresAt",
                table: "Commands");

            migrationBuilder.DropColumn(
                name: "AssessmentReconfirmationRequired",
                table: "ProductServiceCases");

            migrationBuilder.CreateIndex(
                name: "IX_Events_TicketId",
                table: "Events",
                column: "TicketId");
        }
    }
}
