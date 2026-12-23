using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class FeeCheques : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FeeCheques",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SlipNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    StudentIds = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    InvoiceIds = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AdvanceStudentId = table.Column<int>(type: "integer", nullable: true),
                    UseAdvance = table.Column<bool>(type: "boolean", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    ChequeNo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    BankName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ChequeDate = table.Column<DateTime>(type: "date", nullable: false),
                    ReceivedOn = table.Column<DateTime>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DecidedOn = table.Column<DateTime>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    FeeReceiptId = table.Column<int>(type: "integer", nullable: true),
                    ReceiptNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DecidedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeeCheques", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FeeCheques_FeeReceipts_FeeReceiptId",
                        column: x => x.FeeReceiptId,
                        principalTable: "FeeReceipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FeeCheques_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FeeCheques_FeeReceiptId",
                table: "FeeCheques",
                column: "FeeReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_FeeCheques_SlipNo",
                table: "FeeCheques",
                column: "SlipNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FeeCheques_Status_ReceivedOn",
                table: "FeeCheques",
                columns: new[] { "Status", "ReceivedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_FeeCheques_StudentId_ChequeNo",
                table: "FeeCheques",
                columns: new[] { "StudentId", "ChequeNo" },
                unique: true,
                filter: "\"Status\" = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FeeCheques");
        }
    }
}
