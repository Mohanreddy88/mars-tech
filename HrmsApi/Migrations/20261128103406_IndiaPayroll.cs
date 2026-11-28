using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class IndiaPayroll : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EpsEmployerAmount",
                table: "Payrolls",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EpsWages",
                table: "Payrolls",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EsiWages",
                table: "Payrolls",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LopDeduction",
                table: "Payrolls",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PfWages",
                table: "Payrolls",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StatutoryCountry",
                table: "Payrolls",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "MY");

            migrationBuilder.AddColumn<string>(
                name: "EsiNumber",
                table: "Employees",
                type: "character varying(17)",
                maxLength: 17,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PfBasicDa",
                table: "Employees",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PfOptOut",
                table: "Employees",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Uan",
                table: "Employees",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IndiaStatutoryRateSets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    PfEmployeeRate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    PfEmployerRate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    EpsRate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    PfWageCeiling = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PfOnActualWages = table.Column<bool>(type: "boolean", nullable: false),
                    EpsAgeLimit = table.Column<int>(type: "integer", nullable: false),
                    EsiEmployeeRate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    EsiEmployerRate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    EsiWageLimit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PtState = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PtSlabsJson = table.Column<string>(type: "text", nullable: false),
                    TdsStandardDeduction = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TdsBandsJson = table.Column<string>(type: "text", nullable: false),
                    TdsRebateLimit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TdsRebateMax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TdsCessRate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndiaStatutoryRateSets", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IndiaStatutoryRateSets_EffectiveFrom",
                table: "IndiaStatutoryRateSets",
                column: "EffectiveFrom",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IndiaStatutoryRateSets");

            migrationBuilder.DropColumn(
                name: "EpsEmployerAmount",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "EpsWages",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "EsiWages",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "LopDeduction",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "PfWages",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "StatutoryCountry",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "EsiNumber",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "PfBasicDa",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "PfOptOut",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Uan",
                table: "Employees");
        }
    }
}
