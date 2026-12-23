using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScopeOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OwnerTeamId",
                table: "ScopeRegistry",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScopeRegistry_OwnerTeamId",
                table: "ScopeRegistry",
                column: "OwnerTeamId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ScopeRegistry_OwnerTeamId",
                table: "ScopeRegistry");

            migrationBuilder.DropColumn(
                name: "OwnerTeamId",
                table: "ScopeRegistry");
        }
    }
}
