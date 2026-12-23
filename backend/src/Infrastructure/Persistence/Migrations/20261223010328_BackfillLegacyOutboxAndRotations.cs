using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BackfillLegacyOutboxAndRotations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 信封上線前的列沒有 CorrelationId。actor 能從 payload 取回就回填；推不出 TenantId 的列
            // 消費端收不下，直接放棄（"[abandoned] " 即 OutboxRelay.AbandonedPrefix，每小時重試會跳過）。
            migrationBuilder.Sql(
                """
                UPDATE "OutboxMessages" SET "Actor" = COALESCE(
                    "Payload" -> 'revokedBy', "Payload" -> 'suspendedBy',
                    "Payload" -> 'resumedBy', "Payload" -> 'unlockedBy')
                WHERE "CorrelationId" IS NULL AND "Actor" IS NULL;

                UPDATE "OutboxMessages" SET
                    "DeadLetteredAt" = COALESCE("DeadLetteredAt", now()),
                    "LastError" = '[abandoned] TenantId cannot be derived for this pre-envelope row'
                WHERE "CorrelationId" IS NULL AND "TenantId" IS NULL AND "ProcessedAt" IS NULL;

                UPDATE "ApiKeys" SET "GraceDeadline" = now() + interval '24 hours'
                WHERE "Status" = 'Rotating' AND "GraceDeadline" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 資料回填不還原。
        }
    }
}
