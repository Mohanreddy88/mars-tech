using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class SchoolLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "LibraryEnabled",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LibraryNoticeOn",
                table: "CompanySettings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LibraryRenewals",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "LibraryStaffBooks",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddColumn<int>(
                name: "LibraryStaffDays",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<int>(
                name: "LibraryStudentBooks",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "LibraryStudentDays",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.CreateTable(
                name: "LibraryCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LibraryStaff",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryStaff", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_LibraryStaff_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LibraryStockChecks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    StartedOn = table.Column<DateTime>(type: "date", nullable: false),
                    StartedBy = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    FinishedOn = table.Column<DateTime>(type: "date", nullable: true),
                    FinishedBy = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryStockChecks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LibraryStockChecks_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LibraryBooks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Author = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Publisher = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Subject = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Language = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ClassLevel = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Isbn = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    Shelf = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CategoryId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryBooks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LibraryBooks_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LibraryBooks_LibraryCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "LibraryCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LibraryCopies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BookId = table.Column<int>(type: "integer", nullable: false),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    AccessionNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    AddedOn = table.Column<DateTime>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryCopies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LibraryCopies_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LibraryCopies_LibraryBooks_BookId",
                        column: x => x.BookId,
                        principalTable: "LibraryBooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LibraryReservations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BookId = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    PersonName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryReservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LibraryReservations_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LibraryReservations_LibraryBooks_BookId",
                        column: x => x.BookId,
                        principalTable: "LibraryBooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LibraryReservations_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LibraryLoans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CopyId = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    PersonName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    GivenOn = table.Column<DateTime>(type: "date", nullable: false),
                    DueOn = table.Column<DateTime>(type: "date", nullable: false),
                    Renewals = table.Column<int>(type: "integer", nullable: false),
                    GivenByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ClosedOn = table.Column<DateTime>(type: "date", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    ClosedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Charge = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    ChargeStatus = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    InvoiceId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryLoans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LibraryLoans_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_LibraryLoans_LibraryCopies_CopyId",
                        column: x => x.CopyId,
                        principalTable: "LibraryCopies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LibraryLoans_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LibraryStockCopies",
                columns: table => new
                {
                    CheckId = table.Column<int>(type: "integer", nullable: false),
                    CopyId = table.Column<int>(type: "integer", nullable: false),
                    Seen = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibraryStockCopies", x => new { x.CheckId, x.CopyId });
                    table.ForeignKey(
                        name: "FK_LibraryStockCopies_LibraryCopies_CopyId",
                        column: x => x.CopyId,
                        principalTable: "LibraryCopies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LibraryStockCopies_LibraryStockChecks_CheckId",
                        column: x => x.CheckId,
                        principalTable: "LibraryStockChecks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LibraryBooks_BranchId",
                table: "LibraryBooks",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryBooks_CategoryId",
                table: "LibraryBooks",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryBooks_Title",
                table: "LibraryBooks",
                column: "Title");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryCategories_Name",
                table: "LibraryCategories",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LibraryCopies_BookId",
                table: "LibraryCopies",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryCopies_BranchId_AccessionNo",
                table: "LibraryCopies",
                columns: new[] { "BranchId", "AccessionNo" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_LibraryLoans_ClosedOn",
                table: "LibraryLoans",
                column: "ClosedOn");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryLoans_CopyId",
                table: "LibraryLoans",
                column: "CopyId",
                unique: true,
                filter: "\"ClosedOn\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryLoans_EmployeeId",
                table: "LibraryLoans",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryLoans_InvoiceId",
                table: "LibraryLoans",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryLoans_StudentId",
                table: "LibraryLoans",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryReservations_BookId_Status",
                table: "LibraryReservations",
                columns: new[] { "BookId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_LibraryReservations_EmployeeId",
                table: "LibraryReservations",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryReservations_StudentId",
                table: "LibraryReservations",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryStockChecks_BranchId",
                table: "LibraryStockChecks",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_LibraryStockCopies_CopyId",
                table: "LibraryStockCopies",
                column: "CopyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LibraryLoans");

            migrationBuilder.DropTable(
                name: "LibraryReservations");

            migrationBuilder.DropTable(
                name: "LibraryStaff");

            migrationBuilder.DropTable(
                name: "LibraryStockCopies");

            migrationBuilder.DropTable(
                name: "LibraryCopies");

            migrationBuilder.DropTable(
                name: "LibraryStockChecks");

            migrationBuilder.DropTable(
                name: "LibraryBooks");

            migrationBuilder.DropTable(
                name: "LibraryCategories");

            migrationBuilder.DropColumn(
                name: "LibraryEnabled",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "LibraryNoticeOn",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "LibraryRenewals",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "LibraryStaffBooks",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "LibraryStaffDays",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "LibraryStudentBooks",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "LibraryStudentDays",
                table: "CompanySettings");
        }
    }
}
