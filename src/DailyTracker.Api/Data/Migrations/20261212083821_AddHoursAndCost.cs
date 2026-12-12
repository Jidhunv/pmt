using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DailyTracker.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHoursAndCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "HourlyCost",
                table: "users",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "PlannedMinutes",
                table: "projects",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HourlyCost",
                table: "users");

            migrationBuilder.DropColumn(
                name: "PlannedMinutes",
                table: "projects");
        }
    }
}
