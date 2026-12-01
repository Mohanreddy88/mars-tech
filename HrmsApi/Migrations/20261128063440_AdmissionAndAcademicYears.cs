using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class AdmissionAndAcademicYears : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Medium",
                table: "SchoolClasses",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Section",
                table: "SchoolClasses",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Standard",
                table: "SchoolClasses",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AnnualIncome",
                table: "Parents",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Occupation",
                table: "Parents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Qualification",
                table: "Parents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AdmissionNoAuto",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AdmissionNoNext",
                table: "CompanySettings",
                type: "integer",
                nullable: false,
                defaultValue: 1);   // existing companies start counting at 1

            migrationBuilder.AddColumn<string>(
                name: "AdmissionNoPrefix",
                table: "CompanySettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AcademicYears",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StartDate = table.Column<DateTime>(type: "date", nullable: false),
                    EndDate = table.Column<DateTime>(type: "date", nullable: false),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcademicYears", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StudentAdmissions",
                columns: table => new
                {
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    BloodGroup = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    Religion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Category = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    SubCaste = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    IsEws = table.Column<bool>(type: "boolean", nullable: false),
                    MotherTongue = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Nationality = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Cwsn = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    IdentificationMark1 = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    IdentificationMark2 = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    AadhaarEncrypted = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AadhaarLast4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    Pen = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                    ApaarId = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    ChildInfoId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    AdmittedClass = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PreviousSchool = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PreviousClass = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PreviousTcNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    PreviousTcDate = table.Column<DateTime>(type: "date", nullable: true),
                    AddressLine = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    Village = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Mandal = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    District = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    State = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    PinCode = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    LeftOn = table.Column<DateTime>(type: "date", nullable: true),
                    LeavingReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentAdmissions", x => x.StudentId);
                    table.ForeignKey(
                        name: "FK_StudentAdmissions_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StudentDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    DocType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedBy = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentDocuments_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StudentEnrolments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    AcademicYearId = table.Column<int>(type: "integer", nullable: false),
                    ClassId = table.Column<int>(type: "integer", nullable: true),
                    RollNo = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentEnrolments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentEnrolments_AcademicYears_AcademicYearId",
                        column: x => x.AcademicYearId,
                        principalTable: "AcademicYears",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StudentEnrolments_SchoolClasses_ClassId",
                        column: x => x.ClassId,
                        principalTable: "SchoolClasses",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StudentEnrolments_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AcademicYears_Name",
                table: "AcademicYears",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentAdmissions_ApaarId",
                table: "StudentAdmissions",
                column: "ApaarId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentAdmissions_Pen",
                table: "StudentAdmissions",
                column: "Pen");

            migrationBuilder.CreateIndex(
                name: "IX_StudentDocuments_StudentId",
                table: "StudentDocuments",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentEnrolments_AcademicYearId_ClassId",
                table: "StudentEnrolments",
                columns: new[] { "AcademicYearId", "ClassId" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentEnrolments_ClassId",
                table: "StudentEnrolments",
                column: "ClassId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentEnrolments_StudentId_AcademicYearId",
                table: "StudentEnrolments",
                columns: new[] { "StudentId", "AcademicYearId" },
                unique: true);

            // Classes made by the "standard classes" button ("LKG", "1st-A" …) get their standard and
            // section, so year-end promotion can suggest the next class. Indian companies only; other
            // class names are untouched.
            string[] standards =
            {
                "Play", "Nursery", "LKG", "UKG",
                "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th", "9th", "10th", "11th", "12th"
            };
            foreach (var standard in standards)
                migrationBuilder.Sql(
                    $"UPDATE \"SchoolClasses\" SET \"Standard\" = '{standard}', " +
                    $"\"Section\" = NULLIF(SUBSTRING(\"Name\" FROM {standard.Length + 2}), '') " +
                    $"WHERE \"Standard\" IS NULL AND (\"Name\" = '{standard}' OR \"Name\" ~ '^{standard}-[A-E]$') " +
                    "AND EXISTS (SELECT 1 FROM \"CompanySettings\" WHERE \"Country\" = 'IN');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudentAdmissions");

            migrationBuilder.DropTable(
                name: "StudentDocuments");

            migrationBuilder.DropTable(
                name: "StudentEnrolments");

            migrationBuilder.DropTable(
                name: "AcademicYears");

            migrationBuilder.DropColumn(
                name: "Medium",
                table: "SchoolClasses");

            migrationBuilder.DropColumn(
                name: "Section",
                table: "SchoolClasses");

            migrationBuilder.DropColumn(
                name: "Standard",
                table: "SchoolClasses");

            migrationBuilder.DropColumn(
                name: "AnnualIncome",
                table: "Parents");

            migrationBuilder.DropColumn(
                name: "Occupation",
                table: "Parents");

            migrationBuilder.DropColumn(
                name: "Qualification",
                table: "Parents");

            migrationBuilder.DropColumn(
                name: "AdmissionNoAuto",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "AdmissionNoNext",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "AdmissionNoPrefix",
                table: "CompanySettings");
        }
    }
}
