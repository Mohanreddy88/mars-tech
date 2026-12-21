using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class ExamMarksSheet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CountsInTotal",
                table: "Subjects",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxPercent",
                table: "Subjects",
                type: "integer",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<int>(
                name: "InternalPercent",
                table: "Exams",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "Internal",
                table: "ExamMarks",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Written",
                table: "ExamMarks",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExamPassPercent",
                table: "CompanySettings",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 35m);

            // Summative exams nobody has entered marks for yet: 20% internal (FA) + 80% written, the CCE split.
            // Exams that already have marks keep one mark per subject, so nothing entered looks empty.
            migrationBuilder.Sql(@"UPDATE ""Exams"" SET ""InternalPercent"" = 20
                WHERE ""Kind"" = 'Summative' AND NOT EXISTS (SELECT 1 FROM ""ExamMarks"" m WHERE m.""ExamId"" = ""Exams"".""Id"");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CountsInTotal",
                table: "Subjects");

            migrationBuilder.DropColumn(
                name: "MaxPercent",
                table: "Subjects");

            migrationBuilder.DropColumn(
                name: "InternalPercent",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "Internal",
                table: "ExamMarks");

            migrationBuilder.DropColumn(
                name: "Written",
                table: "ExamMarks");

            migrationBuilder.DropColumn(
                name: "ExamPassPercent",
                table: "CompanySettings");
        }
    }
}
