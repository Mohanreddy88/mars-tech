using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HrmsApi.Migrations
{
    /// <inheritdoc />
    public partial class SchoolStore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "StoreEnabled",
                table: "CompanySettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "StoreItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    LowStock = table.Column<int>(type: "integer", nullable: false),
                    ForSale = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreItems_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StorePurchases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Supplier = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    BillNo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ExpenseId = table.Column<int>(type: "integer", nullable: true),
                    FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    FileType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    StoragePath = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("PK_StorePurchases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StorePurchases_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StorePurchases_MoneyEntries_ExpenseId",
                        column: x => x.ExpenseId,
                        principalTable: "MoneyEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StoreSales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    SaleNo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: true),
                    PersonName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ClassName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    InvoiceId = table.Column<int>(type: "integer", nullable: true),
                    Total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CancelledByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    ClientKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CreatedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreSales_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreSales_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StoreSales_FeeInvoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "FeeInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreSales_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "StoreSets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreSets_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StoreStaff",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreStaff", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_StoreStaff_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StoreSizes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Size = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    Stock = table.Column<int>(type: "integer", nullable: false),
                    Cost = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSizes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreSizes_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreSizes_StoreItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "StoreItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StorePayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SaleId = table.Column<int>(type: "integer", nullable: false),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorePayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StorePayments_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StorePayments_StoreSales_SaleId",
                        column: x => x.SaleId,
                        principalTable: "StoreSales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StoreSetClasses",
                columns: table => new
                {
                    SetId = table.Column<int>(type: "integer", nullable: false),
                    ClassId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSetClasses", x => new { x.SetId, x.ClassId });
                    table.ForeignKey(
                        name: "FK_StoreSetClasses_SchoolClasses_ClassId",
                        column: x => x.ClassId,
                        principalTable: "SchoolClasses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StoreSetClasses_StoreSets_SetId",
                        column: x => x.SetId,
                        principalTable: "StoreSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StoreMoves",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BranchId = table.Column<int>(type: "integer", nullable: true),
                    SizeId = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Qty = table.Column<int>(type: "integer", nullable: false),
                    StockAfter = table.Column<int>(type: "integer", nullable: false),
                    Cost = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    SaleId = table.Column<int>(type: "integer", nullable: true),
                    PurchaseId = table.Column<int>(type: "integer", nullable: true),
                    Party = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreMoves", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreMoves_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreMoves_StorePurchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "StorePurchases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreMoves_StoreSales_SaleId",
                        column: x => x.SaleId,
                        principalTable: "StoreSales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreMoves_StoreSizes_SizeId",
                        column: x => x.SizeId,
                        principalTable: "StoreSizes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StorePurchaseLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PurchaseId = table.Column<int>(type: "integer", nullable: false),
                    SizeId = table.Column<int>(type: "integer", nullable: false),
                    Qty = table.Column<int>(type: "integer", nullable: false),
                    Cost = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorePurchaseLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StorePurchaseLines_StorePurchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "StorePurchases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StorePurchaseLines_StoreSizes_SizeId",
                        column: x => x.SizeId,
                        principalTable: "StoreSizes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StoreSaleLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SaleId = table.Column<int>(type: "integer", nullable: false),
                    SizeId = table.Column<int>(type: "integer", nullable: false),
                    ItemName = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: false),
                    Qty = table.Column<int>(type: "integer", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    FullPrice = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    Cost = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    Waiting = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    ReturnOfId = table.Column<int>(type: "integer", nullable: true),
                    ByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSaleLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreSaleLines_StoreSaleLines_ReturnOfId",
                        column: x => x.ReturnOfId,
                        principalTable: "StoreSaleLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreSaleLines_StoreSales_SaleId",
                        column: x => x.SaleId,
                        principalTable: "StoreSales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StoreSaleLines_StoreSizes_SizeId",
                        column: x => x.SizeId,
                        principalTable: "StoreSizes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StoreSetLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SetId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    SizeId = table.Column<int>(type: "integer", nullable: true),
                    Qty = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSetLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StoreSetLines_StoreItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "StoreItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StoreSetLines_StoreSets_SetId",
                        column: x => x.SetId,
                        principalTable: "StoreSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StoreSetLines_StoreSizes_SizeId",
                        column: x => x.SizeId,
                        principalTable: "StoreSizes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StoreItems_BranchId_Name",
                table: "StoreItems",
                columns: new[] { "BranchId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_StoreMoves_BranchId",
                table: "StoreMoves",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreMoves_Kind_Date",
                table: "StoreMoves",
                columns: new[] { "Kind", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_StoreMoves_PurchaseId",
                table: "StoreMoves",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreMoves_SaleId",
                table: "StoreMoves",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreMoves_SizeId_Id",
                table: "StoreMoves",
                columns: new[] { "SizeId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_StorePayments_BranchId",
                table: "StorePayments",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StorePayments_Date",
                table: "StorePayments",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_StorePayments_SaleId",
                table: "StorePayments",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_StorePurchaseLines_PurchaseId",
                table: "StorePurchaseLines",
                column: "PurchaseId");

            migrationBuilder.CreateIndex(
                name: "IX_StorePurchaseLines_SizeId",
                table: "StorePurchaseLines",
                column: "SizeId");

            migrationBuilder.CreateIndex(
                name: "IX_StorePurchases_BranchId",
                table: "StorePurchases",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StorePurchases_Date",
                table: "StorePurchases",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_StorePurchases_ExpenseId",
                table: "StorePurchases",
                column: "ExpenseId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSaleLines_Date",
                table: "StoreSaleLines",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSaleLines_ReturnOfId",
                table: "StoreSaleLines",
                column: "ReturnOfId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSaleLines_SaleId",
                table: "StoreSaleLines",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSaleLines_SizeId",
                table: "StoreSaleLines",
                column: "SizeId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSaleLines_Waiting",
                table: "StoreSaleLines",
                column: "Waiting",
                filter: "\"Waiting\" > 0");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_BranchId",
                table: "StoreSales",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_ClientKey",
                table: "StoreSales",
                column: "ClientKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_Date",
                table: "StoreSales",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_EmployeeId",
                table: "StoreSales",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_InvoiceId",
                table: "StoreSales",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_SaleNo",
                table: "StoreSales",
                column: "SaleNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoreSales_StudentId",
                table: "StoreSales",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSetClasses_ClassId",
                table: "StoreSetClasses",
                column: "ClassId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSetLines_ItemId",
                table: "StoreSetLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSetLines_SetId",
                table: "StoreSetLines",
                column: "SetId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSetLines_SizeId",
                table: "StoreSetLines",
                column: "SizeId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSets_BranchId",
                table: "StoreSets",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSizes_BranchId",
                table: "StoreSizes",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StoreSizes_ItemId_Size",
                table: "StoreSizes",
                columns: new[] { "ItemId", "Size" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StoreMoves");

            migrationBuilder.DropTable(
                name: "StorePayments");

            migrationBuilder.DropTable(
                name: "StorePurchaseLines");

            migrationBuilder.DropTable(
                name: "StoreSaleLines");

            migrationBuilder.DropTable(
                name: "StoreSetClasses");

            migrationBuilder.DropTable(
                name: "StoreSetLines");

            migrationBuilder.DropTable(
                name: "StoreStaff");

            migrationBuilder.DropTable(
                name: "StorePurchases");

            migrationBuilder.DropTable(
                name: "StoreSales");

            migrationBuilder.DropTable(
                name: "StoreSets");

            migrationBuilder.DropTable(
                name: "StoreSizes");

            migrationBuilder.DropTable(
                name: "StoreItems");

            migrationBuilder.DropColumn(
                name: "StoreEnabled",
                table: "CompanySettings");
        }
    }
}
