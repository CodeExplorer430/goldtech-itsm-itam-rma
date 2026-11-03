using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Goldtech.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProductService : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "product_service_number");

            migrationBuilder.CreateTable(
                name: "CustomerProducts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SerialNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerProducts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProductServiceCases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    IntakeBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TechnicianId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReportedIssue = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    IntakeCondition = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    Findings = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    Disposition = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Evidence = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductServiceCases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductServiceCases_AspNetUsers_IntakeBy",
                        column: x => x.IntakeBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductServiceCases_AspNetUsers_TechnicianId",
                        column: x => x.TechnicianId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductServiceCases_CustomerProducts_ProductId",
                        column: x => x.ProductId,
                        principalTable: "CustomerProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductServiceEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Detail = table.Column<string>(type: "text", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductServiceEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductServiceEvents_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductServiceEvents_ProductServiceCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ProductServiceCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RmaRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RecipientReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ExternalApprovalReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ReleasedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RmaRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RmaRecords_AspNetUsers_ReleasedBy",
                        column: x => x.ReleasedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RmaRecords_ProductServiceCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ProductServiceCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductServiceCases_IntakeBy",
                table: "ProductServiceCases",
                column: "IntakeBy");

            migrationBuilder.CreateIndex(
                name: "IX_ProductServiceCases_Number",
                table: "ProductServiceCases",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductServiceCases_ProductId",
                table: "ProductServiceCases",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductServiceCases_TechnicianId",
                table: "ProductServiceCases",
                column: "TechnicianId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductServiceEvents_ActorId",
                table: "ProductServiceEvents",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductServiceEvents_CaseId",
                table: "ProductServiceEvents",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_RmaRecords_CaseId",
                table: "RmaRecords",
                column: "CaseId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RmaRecords_Reference",
                table: "RmaRecords",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RmaRecords_ReleasedBy",
                table: "RmaRecords",
                column: "ReleasedBy");
            migrationBuilder.Sql("""
                CREATE TRIGGER immutable_product_service BEFORE UPDATE OR DELETE ON "ProductServiceEvents"
                FOR EACH ROW EXECUTE FUNCTION reject_audit_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductServiceEvents");

            migrationBuilder.DropTable(
                name: "RmaRecords");

            migrationBuilder.DropTable(
                name: "ProductServiceCases");

            migrationBuilder.DropTable(
                name: "CustomerProducts");

            migrationBuilder.DropSequence(
                name: "product_service_number");
        }
    }
}
