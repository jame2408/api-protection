using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddManagementRateLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AnonymousRequestsPerMinute",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<int>(
                name: "HeavyOperationsPerMinute",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<int>(
                name: "ManagementRequestsPerMinute",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 300);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnonymousRequestsPerMinute",
                table: "PlatformSettings");

            migrationBuilder.DropColumn(
                name: "HeavyOperationsPerMinute",
                table: "PlatformSettings");

            migrationBuilder.DropColumn(
                name: "ManagementRequestsPerMinute",
                table: "PlatformSettings");
        }
    }
}
