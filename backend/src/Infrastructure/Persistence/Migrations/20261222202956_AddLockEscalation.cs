using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLockEscalation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EscalatedAt",
                table: "LockRequestDeadLetters",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FailedAttempts",
                table: "LockRequestDeadLetters",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // 升級前排入的鎖定請求都是重試耗盡後才寫入的，已告警過，不得再告警一次。
            migrationBuilder.Sql("UPDATE \"LockRequestDeadLetters\" SET \"EscalatedAt\" = \"CreatedAt\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EscalatedAt",
                table: "LockRequestDeadLetters");

            migrationBuilder.DropColumn(
                name: "FailedAttempts",
                table: "LockRequestDeadLetters");
        }
    }
}
