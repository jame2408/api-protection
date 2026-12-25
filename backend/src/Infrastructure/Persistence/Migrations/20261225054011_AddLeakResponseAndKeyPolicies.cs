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
            // 已儲存過告警設定的部署：新類型以預設值補上，否則永遠不會評估。
            migrationBuilder.Sql(
                """
                UPDATE "SecurityAlertSettings"
                SET "Rules" = "Rules"
                    || '[{"type":"REVOKED_TOKEN_USED","enabled":true,"threshold":3,"windowMinutes":60}]'::jsonb;
                """);

            migrationBuilder.AddColumn<int>(
                name: "KeyExpiryNoticeDays",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<int>(
                name: "MaxKeyValidityDaysProduction",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 365);

            migrationBuilder.AddColumn<int>(
                name: "MaxKeyValidityDaysSandbox",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 365);

            migrationBuilder.AddColumn<bool>(
                name: "SuspendUnusedKeys",
                table: "PlatformSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "UnusedKeyNoticeDays",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 90);

            migrationBuilder.CreateTable(
                name: "KeyNotices",
                columns: table => new
                {
                    KeyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpiryNoticeDays = table.Column<int>(type: "integer", nullable: true),
                    UnusedNotifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IdleSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SuspensionUnannouncedSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeyNotices", x => x.KeyId);
                });

            migrationBuilder.CreateTable(
                name: "KeyNoticeScanState",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastOutageAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeyNoticeScanState", x => x.Id);
                });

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
                name: "KeyNotices");

            migrationBuilder.DropTable(
                name: "KeyNoticeScanState");

            migrationBuilder.DropTable(
                name: "SignedOutUsers");

            migrationBuilder.DropColumn(
                name: "KeyExpiryNoticeDays",
                table: "PlatformSettings");

            migrationBuilder.DropColumn(
                name: "MaxKeyValidityDaysProduction",
                table: "PlatformSettings");

            migrationBuilder.DropColumn(
                name: "MaxKeyValidityDaysSandbox",
                table: "PlatformSettings");

            migrationBuilder.DropColumn(
                name: "SuspendUnusedKeys",
                table: "PlatformSettings");

            migrationBuilder.DropColumn(
                name: "UnusedKeyNoticeDays",
                table: "PlatformSettings");
        }
    }
}
