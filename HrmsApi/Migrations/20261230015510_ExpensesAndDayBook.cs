using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class ExpensesAndDayBook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RefundMethod",
                table: "StudentDeposits",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RefundedOn",
                table: "StudentDeposits",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvanceMethods",
                table: "FeeReceipts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExpenseNotifyFrom",
                table: "CompanySettings",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 5000m);

            migrationBuilder.CreateTable(
                name: "DayBookCloses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    ExpectedCash = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    CountedCash = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Difference = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ClosedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ReopenedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReopenedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    ReopenReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayBookCloses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DayBookCloses_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DayBookLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Seq = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RefNo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    EntryId = table.Column<int>(type: "integer", nullable: true),
                    ForDate = table.Column<DateTime>(type: "date", nullable: true),
                    ByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayBookLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DayBookLines_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DayBookStarts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    StartDate = table.Column<DateTime>(type: "date", nullable: false),
                    OpeningCash = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    SetByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayBookStarts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DayBookStarts_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseStaff",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseStaff", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_ExpenseStaff_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MoneyTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Monthly = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoneyTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MoneyEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    VoucherNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    TypeId = table.Column<int>(type: "integer", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Party = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    BusId = table.Column<int>(type: "integer", nullable: true),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    FileType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    StoragePath = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CancelledByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoneyEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MoneyEntries_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MoneyEntries_MoneyTypes_TypeId",
                        column: x => x.TypeId,
                        principalTable: "MoneyTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MoneyEntries_TransportBuses_BusId",
                        column: x => x.BusId,
                        principalTable: "TransportBuses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DayBookCloses_BranchId",
                table: "DayBookCloses",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_DayBookCloses_Date",
                table: "DayBookCloses",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_DayBookLines_BranchId",
                table: "DayBookLines",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_DayBookLines_Date",
                table: "DayBookLines",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_DayBookLines_SourceKey_Seq",
                table: "DayBookLines",
                columns: new[] { "SourceKey", "Seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DayBookStarts_BranchId",
                table: "DayBookStarts",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyEntries_BranchId",
                table: "MoneyEntries",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyEntries_BusId",
                table: "MoneyEntries",
                column: "BusId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyEntries_Date",
                table: "MoneyEntries",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyEntries_TypeId",
                table: "MoneyEntries",
                column: "TypeId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyEntries_VoucherNo",
                table: "MoneyEntries",
                column: "VoucherNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MoneyTypes_Kind_Name",
                table: "MoneyTypes",
                columns: new[] { "Kind", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DayBookCloses");

            migrationBuilder.DropTable(
                name: "DayBookLines");

            migrationBuilder.DropTable(
                name: "DayBookStarts");

            migrationBuilder.DropTable(
                name: "ExpenseStaff");

            migrationBuilder.DropTable(
                name: "MoneyEntries");

            migrationBuilder.DropTable(
                name: "MoneyTypes");

            migrationBuilder.DropColumn(
                name: "RefundMethod",
                table: "StudentDeposits");

            migrationBuilder.DropColumn(
                name: "RefundedOn",
                table: "StudentDeposits");

            migrationBuilder.DropColumn(
                name: "AdvanceMethods",
                table: "FeeReceipts");

            migrationBuilder.DropColumn(
                name: "ExpenseNotifyFrom",
                table: "CompanySettings");
        }
    }
}
