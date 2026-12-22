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
            // 舊版沒擋住並行建立時留下的同名 Active 金鑰會讓索引建不起來：保留最新一把的名稱，
            // 較舊的加上 id 前 8 碼（名稱上限 200，先截到 191）。
            migrationBuilder.Sql(
                """
                UPDATE "ApiKeys" k SET "Name" = left(k."Name", 191) || '-' || left(k."Id"::text, 8)
                FROM (
                    SELECT "Id", row_number() OVER (
                        PARTITION BY "TenantId", "ConsumerId", "Environment", "Name"
                        ORDER BY "CreatedAt" DESC, "Id") AS rn
                    FROM "ApiKeys" WHERE "Status" = 'Active'
                ) d
                WHERE d."Id" = k."Id" AND d.rn > 1
                """);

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
