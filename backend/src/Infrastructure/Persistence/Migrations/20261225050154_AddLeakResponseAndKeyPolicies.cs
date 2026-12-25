using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLeakResponseAndKeyPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SignedOutUsers",
                columns: table => new
                {
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RevokedBefore = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SignedOutUsers", x => x.Subject);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SignedOutUsers_RevokedBefore",
                table: "SignedOutUsers",
                column: "RevokedBefore");

            // 已儲存過告警設定的部署：新類型以預設值補上，否則永遠不會評估。
            migrationBuilder.Sql(
                """
                UPDATE "SecurityAlertSettings"
                SET "Rules" = "Rules"
                    || '[{"type":"REVOKED_TOKEN_USED","enabled":true,"threshold":3,"windowMinutes":60}]'::jsonb;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "SecurityAlertSettings"
                SET "Rules" = (SELECT coalesce(jsonb_agg(rule), '[]'::jsonb)
                               FROM jsonb_array_elements("Rules") AS rule
                               WHERE rule ->> 'type' <> 'REVOKED_TOKEN_USED');
                """);
            migrationBuilder.DropTable(
                name: "SignedOutUsers");
        }
    }
}
