using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class WhatsAppMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "WhatsAppAttachReceipt",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "WhatsAppConnectedAt",
                table: "CompanySettings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppDisplayNumber",
                table: "CompanySettings",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppDueTemplate",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WhatsAppEnabled",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppLanguage",
                table: "CompanySettings",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "en");

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppNotConfirmedTemplate",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppPhoneNumberId",
                table: "CompanySettings",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppReceiptTemplate",
                table: "CompanySettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppTokenEncrypted",
                table: "CompanySettings",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppVerifiedName",
                table: "CompanySettings",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WhatsAppMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    ParentId = table.Column<int>(type: "integer", nullable: true),
                    ParentName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Template = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Language = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Variables = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Preview = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    FeeReceiptId = table.Column<int>(type: "integer", nullable: true),
                    FamilyReceiptNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ProviderMessageId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    NextTryAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WhatsAppMessages_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppMessages_CreatedAt",
                table: "WhatsAppMessages",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppMessages_Reference",
                table: "WhatsAppMessages",
                column: "Reference");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppMessages_Status_NextTryAt",
                table: "WhatsAppMessages",
                columns: new[] { "Status", "NextTryAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppMessages_StudentId",
                table: "WhatsAppMessages",
                column: "StudentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "WhatsAppAttachReceipt",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppConnectedAt",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppDisplayNumber",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppDueTemplate",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppEnabled",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppLanguage",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppNotConfirmedTemplate",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppPhoneNumberId",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppReceiptTemplate",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppTokenEncrypted",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppVerifiedName",
                table: "CompanySettings");
        }
    }
}
