using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DailyTracker.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReleaseChecklist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClientChanges",
                table: "releases",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "DbUpdateFirst",
                table: "releases",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FrontendFeatures",
                table: "releases",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProjectFeatures",
                table: "releases",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "RunsOnLinux",
                table: "releases",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SuppliesAdded",
                table: "releases",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClientChanges",
                table: "releases");

            migrationBuilder.DropColumn(
                name: "DbUpdateFirst",
                table: "releases");

            migrationBuilder.DropColumn(
                name: "FrontendFeatures",
                table: "releases");

            migrationBuilder.DropColumn(
                name: "ProjectFeatures",
                table: "releases");

            migrationBuilder.DropColumn(
                name: "RunsOnLinux",
                table: "releases");

            migrationBuilder.DropColumn(
                name: "SuppliesAdded",
                table: "releases");
        }
    }
}
