using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class CompanyCountryAndType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing companies: Malaysia, "Both" (HR & payroll + School menu when switched on) — unchanged behaviour
            migrationBuilder.AddColumn<string>(
                name: "CompanyType",
                table: "CompanySettings",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Both");

            migrationBuilder.AddColumn<string>(
                name: "Country",
                table: "CompanySettings",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "MY");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompanyType",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "Country",
                table: "CompanySettings");
        }
    }
}
