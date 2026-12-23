using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StoreAuditExportsInChunks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditExportChunks",
                columns: table => new
                {
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditExportChunks", x => new { x.JobId, x.Sequence });
                    table.ForeignKey(
                        name: "FK_AuditExportChunks_AuditExportJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "AuditExportJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // 已完成的匯出仍可下載到期滿為止。
            migrationBuilder.Sql(
                """
                INSERT INTO "AuditExportChunks" ("JobId", "Sequence", "Content")
                SELECT "Id", 0, "Content" FROM "AuditExportJobs" WHERE "Content" IS NOT NULL
                """);

            migrationBuilder.DropColumn(
                name: "Content",
                table: "AuditExportJobs");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Content",
                table: "AuditExportJobs",
                type: "text",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "AuditExportJobs" j SET "Content" = file.content
                FROM (SELECT "JobId", string_agg("Content", '' ORDER BY "Sequence") AS content
                      FROM "AuditExportChunks" GROUP BY "JobId") file
                WHERE j."Id" = file."JobId" AND j."Status" = 'Completed'
                """);

            migrationBuilder.DropTable(
                name: "AuditExportChunks");
        }
    }
}
