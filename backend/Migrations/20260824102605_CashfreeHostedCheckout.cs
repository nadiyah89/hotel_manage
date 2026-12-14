using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dotnetdashboard.Migrations
{
    /// <inheritdoc />
    public partial class CashfreeHostedCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CashfreeOrderId",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CashfreeOrderStatus",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CashfreePaymentSessionId",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PublicToken",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CashfreeOrderId",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "CashfreeOrderStatus",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "CashfreePaymentSessionId",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "PublicToken",
                table: "FoodOrders");
        }
    }
}
