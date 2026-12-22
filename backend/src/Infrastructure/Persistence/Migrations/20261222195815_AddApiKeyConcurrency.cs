using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApiKeyConcurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 並行權杖是 PostgreSQL 系統欄 xmin，不需要 AddColumn。
            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_ActiveName",
                table: "ApiKeys",
                columns: new[] { "TenantId", "ConsumerId", "Environment", "Name" },
                unique: true,
                filter: "\"Status\" = 'Active'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ApiKeys_ActiveName",
                table: "ApiKeys");
        }
    }
}
