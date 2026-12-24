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
            migrationBuilder.AddColumn<int>(
                name: "ChunkCount",
                table: "AuditExportJobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "FileId",
                table: "AuditExportJobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AuditExportChunks",
                columns: table => new
                {
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditExportChunks", x => new { x.FileId, x.Sequence });
                    table.ForeignKey(
                        name: "FK_AuditExportChunks_AuditExportJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "AuditExportJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditExportChunks_JobId",
                table: "AuditExportChunks",
                column: "JobId");

            // 已完成的匯出仍可下載到期滿為止。
            migrationBuilder.Sql(
                """
                INSERT INTO "AuditExportChunks" ("FileId", "Sequence", "JobId", "Content")
                SELECT "Id", 0, "Id", "Content" FROM "AuditExportJobs" WHERE "Content" IS NOT NULL;
                UPDATE "AuditExportJobs" SET "FileId" = "Id", "ChunkCount" = 1 WHERE "Content" IS NOT NULL;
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
                FROM (SELECT "FileId", string_agg("Content", '' ORDER BY "Sequence") AS content
                      FROM "AuditExportChunks" GROUP BY "FileId") file
                WHERE j."FileId" = file."FileId" AND j."Status" = 'Completed'
                """);

            migrationBuilder.DropTable(
                name: "AuditExportChunks");

            migrationBuilder.DropColumn(
                name: "ChunkCount",
                table: "AuditExportJobs");

            migrationBuilder.DropColumn(
                name: "FileId",
                table: "AuditExportJobs");
        }
    }
}
