using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class AdmissionEnquiries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EnquiryFormEnabled",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "EnquiryNoticeOn",
                table: "CompanySettings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Enquiries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    ParentName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Relation = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ClassWanted = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ForYear = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ChildName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    DateOfBirth = table.Column<DateTime>(type: "date", nullable: true),
                    PresentSchool = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Online = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    NextDate = table.Column<DateTime>(type: "date", nullable: true),
                    HandledByUserId = table.Column<int>(type: "integer", nullable: true),
                    HandledByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    StudentId = table.Column<int>(type: "integer", nullable: true),
                    EnquiredOn = table.Column<DateTime>(type: "date", nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Enquiries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Enquiries_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Enquiries_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Enquiries_Users_HandledByUserId",
                        column: x => x.HandledByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "EnquiryStaff",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnquiryStaff", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_EnquiryStaff_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EnquiryFollowUps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EnquiryId = table.Column<int>(type: "integer", nullable: false),
                    Note = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    NextDate = table.Column<DateTime>(type: "date", nullable: true),
                    ByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnquiryFollowUps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EnquiryFollowUps_Enquiries_EnquiryId",
                        column: x => x.EnquiryId,
                        principalTable: "Enquiries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_BranchId",
                table: "Enquiries",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_ForYear",
                table: "Enquiries",
                column: "ForYear");

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_HandledByUserId",
                table: "Enquiries",
                column: "HandledByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_Mobile",
                table: "Enquiries",
                column: "Mobile");

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_Status_NextDate",
                table: "Enquiries",
                columns: new[] { "Status", "NextDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_StudentId",
                table: "Enquiries",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_EnquiryFollowUps_EnquiryId",
                table: "EnquiryFollowUps",
                column: "EnquiryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EnquiryFollowUps");

            migrationBuilder.DropTable(
                name: "EnquiryStaff");

            migrationBuilder.DropTable(
                name: "Enquiries");

            migrationBuilder.DropColumn(
                name: "EnquiryFormEnabled",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "EnquiryNoticeOn",
                table: "CompanySettings");
        }
    }
}
