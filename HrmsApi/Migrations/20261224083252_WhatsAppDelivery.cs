using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class WhatsAppDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ByOffice",
                table: "WhatsAppMessages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveredAt",
                table: "WhatsAppMessages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReadAt",
                table: "WhatsAppMessages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppAppSecretEncrypted",
                table: "CompanySettings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "WhatsAppWebhookAt",
                table: "CompanySettings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppMessages_ProviderMessageId",
                table: "WhatsAppMessages",
                column: "ProviderMessageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WhatsAppMessages_ProviderMessageId",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "ByOffice",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "DeliveredAt",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "ReadAt",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "WhatsAppAppSecretEncrypted",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "WhatsAppWebhookAt",
                table: "CompanySettings");
        }
    }
}
