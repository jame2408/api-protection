using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MoveLastUsedAtToApiKeyUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiKeyUsage",
                columns: table => new
                {
                    KeyId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiKeyUsage", x => x.KeyId);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO "ApiKeyUsage" ("KeyId", "LastUsedAt")
                SELECT "Id", "LastUsedAt" FROM "ApiKeys" WHERE "LastUsedAt" IS NOT NULL
                """);

            migrationBuilder.DropColumn(
                name: "LastUsedAt",
                table: "ApiKeys");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastUsedAt",
                table: "ApiKeys",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "ApiKeys" k SET "LastUsedAt" = u."LastUsedAt" FROM "ApiKeyUsage" u WHERE u."KeyId" = k."Id"
                """);

            migrationBuilder.DropTable(
                name: "ApiKeyUsage");
        }
    }
}
