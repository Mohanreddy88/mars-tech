using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class FamilyPayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FamilyReceiptNo",
                table: "FeeReceipts",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FeeReceipts_FamilyReceiptNo",
                table: "FeeReceipts",
                column: "FamilyReceiptNo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FeeReceipts_FamilyReceiptNo",
                table: "FeeReceipts");

            migrationBuilder.DropColumn(
                name: "FamilyReceiptNo",
                table: "FeeReceipts");
        }
    }
}
