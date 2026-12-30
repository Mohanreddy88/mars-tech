using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class SchoolTransport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BusAttendanceEnabled",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "BusShowDriverPhone",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "TransportNoticeOn",
                table: "CompanySettings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TransportBuses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Seats = table.Column<int>(type: "integer", nullable: false),
                    InsuranceUntil = table.Column<DateTime>(type: "date", nullable: true),
                    FitnessUntil = table.Column<DateTime>(type: "date", nullable: true),
                    PermitUntil = table.Column<DateTime>(type: "date", nullable: true),
                    PollutionUntil = table.Column<DateTime>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransportBuses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransportBuses_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TransportPeople",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LicenceNo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    LicenceUntil = table.Column<DateTime>(type: "date", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransportPeople", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransportPeople_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransportPeople_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "TransportRoutes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    BusId = table.Column<int>(type: "integer", nullable: true),
                    DriverId = table.Column<int>(type: "integer", nullable: true),
                    AttendantId = table.Column<int>(type: "integer", nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransportRoutes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransportRoutes_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransportRoutes_TransportBuses_BusId",
                        column: x => x.BusId,
                        principalTable: "TransportBuses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransportRoutes_TransportPeople_AttendantId",
                        column: x => x.AttendantId,
                        principalTable: "TransportPeople",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransportRoutes_TransportPeople_DriverId",
                        column: x => x.DriverId,
                        principalTable: "TransportPeople",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TransportStops",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RouteId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PickupTime = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    DropTime = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    SlabName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransportStops", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransportStops_TransportRoutes_RouteId",
                        column: x => x.RouteId,
                        principalTable: "TransportRoutes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TransportTrips",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RouteId = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EndedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransportTrips", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransportTrips_TransportRoutes_RouteId",
                        column: x => x.RouteId,
                        principalTable: "TransportRoutes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StudentTransports",
                columns: table => new
                {
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    MorningStopId = table.Column<int>(type: "integer", nullable: true),
                    EveningStopId = table.Column<int>(type: "integer", nullable: true),
                    UpdatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentTransports", x => x.StudentId);
                    table.ForeignKey(
                        name: "FK_StudentTransports_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StudentTransports_TransportStops_EveningStopId",
                        column: x => x.EveningStopId,
                        principalTable: "TransportStops",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentTransports_TransportStops_MorningStopId",
                        column: x => x.MorningStopId,
                        principalTable: "TransportStops",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TransportTripChildren",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TripId = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    OnAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    OnByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    OffAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    OffByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransportTripChildren", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransportTripChildren_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TransportTripChildren_TransportTrips_TripId",
                        column: x => x.TripId,
                        principalTable: "TransportTrips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudentTransports_EveningStopId",
                table: "StudentTransports",
                column: "EveningStopId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentTransports_MorningStopId",
                table: "StudentTransports",
                column: "MorningStopId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportBuses_BranchId",
                table: "TransportBuses",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportPeople_BranchId",
                table: "TransportPeople",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportPeople_EmployeeId",
                table: "TransportPeople",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportRoutes_AttendantId",
                table: "TransportRoutes",
                column: "AttendantId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportRoutes_BranchId",
                table: "TransportRoutes",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportRoutes_BusId",
                table: "TransportRoutes",
                column: "BusId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportRoutes_DriverId",
                table: "TransportRoutes",
                column: "DriverId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportStops_RouteId",
                table: "TransportStops",
                column: "RouteId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportTripChildren_StudentId",
                table: "TransportTripChildren",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_TransportTripChildren_TripId_StudentId",
                table: "TransportTripChildren",
                columns: new[] { "TripId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransportTrips_Date",
                table: "TransportTrips",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_TransportTrips_RouteId_Date_Direction",
                table: "TransportTrips",
                columns: new[] { "RouteId", "Date", "Direction" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudentTransports");

            migrationBuilder.DropTable(
                name: "TransportTripChildren");

            migrationBuilder.DropTable(
                name: "TransportStops");

            migrationBuilder.DropTable(
                name: "TransportTrips");

            migrationBuilder.DropTable(
                name: "TransportRoutes");

            migrationBuilder.DropTable(
                name: "TransportBuses");

            migrationBuilder.DropTable(
                name: "TransportPeople");

            migrationBuilder.DropColumn(
                name: "BusAttendanceEnabled",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "BusShowDriverPhone",
                table: "CompanySettings");

            migrationBuilder.DropColumn(
                name: "TransportNoticeOn",
                table: "CompanySettings");
        }
    }
}
