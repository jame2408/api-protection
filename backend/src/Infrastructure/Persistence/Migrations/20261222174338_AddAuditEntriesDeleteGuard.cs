using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEntriesDeleteGuard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION reject_audit_entry_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION '審計記錄不可刪除';
                    END IF;
                    RAISE EXCEPTION '審計記錄不可修改';
                END;
                $$;
                DROP TRIGGER audit_entries_worm ON "AuditEntries";
                CREATE TRIGGER audit_entries_worm BEFORE UPDATE OR DELETE ON "AuditEntries"
                    FOR EACH ROW EXECUTE FUNCTION reject_audit_entry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION reject_audit_entry_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION '審計記錄不可修改';
                END;
                $$;
                DROP TRIGGER audit_entries_worm ON "AuditEntries";
                CREATE TRIGGER audit_entries_worm BEFORE UPDATE ON "AuditEntries"
                    FOR EACH ROW EXECUTE FUNCTION reject_audit_entry_change();
                """);
        }
    }
}
