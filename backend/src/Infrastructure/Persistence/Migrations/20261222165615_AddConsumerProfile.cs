using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddConsumerProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Consumers_TenantId",
                table: "Consumers");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "Consumers",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Consumers",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "Consumers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            // 既有列沒有名稱與建立時間：以 Id 回填（主鍵唯一，可過複合索引），時間取遷移當下。
            migrationBuilder.Sql("UPDATE \"Consumers\" SET \"Name\" = \"Id\", \"CreatedAt\" = now();");

            migrationBuilder.CreateIndex(
                name: "IX_Consumers_TenantId_Name",
                table: "Consumers",
                columns: new[] { "TenantId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Consumers_TenantId_Name",
                table: "Consumers");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Consumers");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Consumers");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "Consumers");

            migrationBuilder.CreateIndex(
                name: "IX_Consumers_TenantId",
                table: "Consumers",
                column: "TenantId");
        }
    }
}
