using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEntriesUpdateGuard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // WORM（audit-compliance INV-1）：繞過 EF 的 SQL 也改不動。
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_audit_entry_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION '審計記錄不可修改';
                END;
                $$;
                CREATE TRIGGER audit_entries_worm BEFORE UPDATE ON "AuditEntries"
                    FOR EACH ROW EXECUTE FUNCTION reject_audit_entry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER audit_entries_worm ON "AuditEntries";
                DROP FUNCTION reject_audit_entry_change();
                """);
        }
    }
}
