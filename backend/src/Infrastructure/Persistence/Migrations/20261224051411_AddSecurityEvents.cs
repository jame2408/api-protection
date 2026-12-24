using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSecurityEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SecurityEvents",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceIp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Role = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TenantId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TargetTenantId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    KeyId = table.Column<Guid>(type: "uuid", nullable: true),
                    Method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Route = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UserAgent = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Count = table.Column<long>(type: "bigint", nullable: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecurityEvents", x => x.EventId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_FirstSeenAt_EventId",
                table: "SecurityEvents",
                columns: new[] { "FirstSeenAt", "EventId" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_SourceIp_FirstSeenAt",
                table: "SecurityEvents",
                columns: new[] { "SourceIp", "FirstSeenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_Subject_FirstSeenAt",
                table: "SecurityEvents",
                columns: new[] { "Subject", "FirstSeenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_TargetTenantId_FirstSeenAt",
                table: "SecurityEvents",
                columns: new[] { "TargetTenantId", "FirstSeenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_TenantId_FirstSeenAt",
                table: "SecurityEvents",
                columns: new[] { "TenantId", "FirstSeenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityEvents_Type_FirstSeenAt",
                table: "SecurityEvents",
                columns: new[] { "Type", "FirstSeenAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SecurityEvents");
        }
    }
}
