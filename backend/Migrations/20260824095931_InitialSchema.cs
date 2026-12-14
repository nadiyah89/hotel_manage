using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dotnetdashboard.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Purchases",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false),
                    Supplier = table.Column<string>(nullable: false),
                    PurchaseAccount = table.Column<string>(nullable: false),
                    Store = table.Column<string>(nullable: false),
                    Grn = table.Column<string>(nullable: false),
                    InvoiceNo = table.Column<string>(nullable: false),
                    InvoiceDate = table.Column<DateTime>(nullable: false),
                    PurchaseInvoiceNo = table.Column<string>(nullable: false),
                    SpecialNotes = table.Column<string>(nullable: false),
                    SubTotal = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    TaxTotal = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    DiscountTotal = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    OtherCharges = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    Total = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    CreatedBy = table.Column<string>(nullable: false),
                    CreatedAt = table.Column<DateTime>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Purchases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseItems",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false),
                    PurchaseId = table.Column<int>(nullable: false),
                    ItemName = table.Column<string>(nullable: false),
                    Quantity = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    Unit = table.Column<string>(nullable: false),
                    Size = table.Column<string>(nullable: false),
                    Rate = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    Discount = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    Tax = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseItems_Purchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "Purchases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseItems_PurchaseId",
                table: "PurchaseItems",
                column: "PurchaseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseItems");

            migrationBuilder.DropTable(
                name: "Purchases");
        }
    }
}
