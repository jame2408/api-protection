using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccessPolicyRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BurstLimit",
                table: "AccessPolicies",
                type: "integer",
                nullable: false,
                defaultValue: 150);

            migrationBuilder.AddColumn<string>(
                name: "IpAllowlist",
                table: "AccessPolicies",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "QuotaLimit",
                table: "AccessPolicies",
                type: "integer",
                nullable: false,
                defaultValue: 10000);

            migrationBuilder.AddColumn<string>(
                name: "QuotaPeriod",
                table: "AccessPolicies",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "PT1H");

            migrationBuilder.AddColumn<int>(
                name: "RateLimit",
                table: "AccessPolicies",
                type: "integer",
                nullable: false,
                defaultValue: 100);

            // 舊版建立流程寫入的是隨機 KeyId；以金鑰側的 PolicyId 回填，讓 1:1 關聯成立。
            migrationBuilder.Sql(
                """
                UPDATE "AccessPolicies" AS p SET "KeyId" = k."Id"
                FROM "ApiKeys" AS k
                WHERE k."PolicyId" = p."Id" AND p."KeyId" <> k."Id";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BurstLimit",
                table: "AccessPolicies");

            migrationBuilder.DropColumn(
                name: "IpAllowlist",
                table: "AccessPolicies");

            migrationBuilder.DropColumn(
                name: "QuotaLimit",
                table: "AccessPolicies");

            migrationBuilder.DropColumn(
                name: "QuotaPeriod",
                table: "AccessPolicies");

            migrationBuilder.DropColumn(
                name: "RateLimit",
                table: "AccessPolicies");
        }
    }
}
