using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class SchoolGate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "GateApproval",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "GateCloseAt",
                table: "CompanySettings",
                type: "character varying(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "17:00");

            migrationBuilder.AddColumn<bool>(
                name: "GateEnabled",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GateNoticeOn",
                table: "CompanySettings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatePhotoRequired",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "GateBlocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    LiftedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LiftedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GateBlocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GateBlocks_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GatePasses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    PassNo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    PersonName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ClassName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CollectorName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    CollectorPhone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CollectorAs = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    CollectorOther = table.Column<bool>(type: "boolean", nullable: false),
                    AllowedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    WillReturn = table.Column<bool>(type: "boolean", nullable: false),
                    ReturnBy = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    OutAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    OutByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    BackAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    BackByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    CheckedOut = table.Column<bool>(type: "boolean", nullable: false),
                    ClientKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GatePasses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GatePasses_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GatePasses_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_GatePasses_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "GateStaff",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GateStaff", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_GateStaff_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GateVisits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    PassNo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    From = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Purpose = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    HostEmployeeId = table.Column<int>(type: "integer", nullable: true),
                    HostName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: true),
                    StudentName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    People = table.Column<int>(type: "integer", nullable: false),
                    VehicleNo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CardNo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    PhotoPath = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ExpectedAt = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    Asked = table.Column<bool>(type: "boolean", nullable: false),
                    AnsweredByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    AnsweredAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Answer = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    NoAnswer = table.Column<bool>(type: "boolean", nullable: false),
                    InAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    InByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    OutAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    OutByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    ClientKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GateVisits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GateVisits_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GateVisits_Employees_HostEmployeeId",
                        column: x => x.HostEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_GateVisits_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GateBlocks_BranchId",
                table: "GateBlocks",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_GateBlocks_Phone",
                table: "GateBlocks",
                column: "Phone");

            migrationBuilder.CreateIndex(
                name: "IX_GatePasses_BranchId",
                table: "GatePasses",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_GatePasses_ClientKey",
                table: "GatePasses",
                column: "ClientKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GatePasses_Date",
                table: "GatePasses",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_GatePasses_EmployeeId",
                table: "GatePasses",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_GatePasses_PassNo",
                table: "GatePasses",
                column: "PassNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GatePasses_StudentId",
                table: "GatePasses",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_BranchId",
                table: "GateVisits",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_ClientKey",
                table: "GateVisits",
                column: "ClientKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_Date",
                table: "GateVisits",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_HostEmployeeId",
                table: "GateVisits",
                column: "HostEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_PassNo",
                table: "GateVisits",
                column: "PassNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_Phone_Date",
                table: "GateVisits",
                columns: new[] { "Phone", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_GateVisits_StudentId",
                table: "GateVisits",
                column: "StudentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GateBlocks");

            migrationBuilder.DropTable(
                name: "GatePasses");

            migrationBuilder.DropTable(
                name: "GateStaff");

            migrationBuilder.DropTable(
                name: "GateVisits");

            migrationBuilder.DropColumn(
                name: "GateApproval",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "GateCloseAt",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "GateEnabled",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "GateNoticeOn",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "GatePhotoRequired",
                table: "CompanySettings");
        }
    }
}
