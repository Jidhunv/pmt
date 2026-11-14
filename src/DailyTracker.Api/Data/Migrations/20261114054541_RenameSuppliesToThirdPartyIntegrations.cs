using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DailyTracker.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameSuppliesToThirdPartyIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "SuppliesAdded",
                table: "releases",
                newName: "ThirdPartyIntegrations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "ThirdPartyIntegrations",
                table: "releases",
                newName: "SuppliesAdded");
        }
    }
}
