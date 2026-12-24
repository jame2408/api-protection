using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddKeySuspensionLevel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SuspendedBySecurity",
                table: "ApiKeys",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // 既有的暫停查不到是誰下的，取較嚴的一邊：只有資安層級能恢復。
            migrationBuilder.Sql("""UPDATE "ApiKeys" SET "SuspendedBySecurity" = TRUE WHERE "Status" = 'Suspended';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SuspendedBySecurity",
                table: "ApiKeys");
        }
    }
}
