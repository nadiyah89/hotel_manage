using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dotnetdashboard.Migrations
{
    /// <inheritdoc />
    public partial class EnhanceFoodMenuAndPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PaymentReference",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PaymentStatus",
                table: "FoodOrders",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "ServiceCharge",
                table: "FoodOrders",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SubTotal",
                table: "FoodOrders",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ImagePath",
                table: "FoodItems",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsFeatured",
                table: "FoodItems",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsVegetarian",
                table: "FoodItems",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MealPeriod",
                table: "FoodItems",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "PrepMinutes",
                table: "FoodItems",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                table: "FoodItems",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "PaymentReference",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "PaymentStatus",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "ServiceCharge",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "SubTotal",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "ImagePath",
                table: "FoodItems");

            migrationBuilder.DropColumn(
                name: "IsFeatured",
                table: "FoodItems");

            migrationBuilder.DropColumn(
                name: "IsVegetarian",
                table: "FoodItems");

            migrationBuilder.DropColumn(
                name: "MealPeriod",
                table: "FoodItems");

            migrationBuilder.DropColumn(
                name: "PrepMinutes",
                table: "FoodItems");

            migrationBuilder.DropColumn(
                name: "SortOrder",
                table: "FoodItems");
        }
    }
}
