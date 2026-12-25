using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 清除函式以建立者的身分執行，觸發器只認資料表擁有者：兩者不同，稽核就永遠清不掉。
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE table_owner name;
                BEGIN
                    SELECT pg_get_userbyid(relowner) INTO table_owner FROM pg_class
                    WHERE oid = 'public."AuditEntries"'::regclass;
                    IF current_user <> table_owner THEN
                        RAISE EXCEPTION 'AddAuditRetention 必須由資料表 AuditEntries 的擁有者 % 執行，目前是 %。請改用擁有者帳號執行 migration。', table_owner, current_user;
                    END IF;
                END;
                $$;
                """);

            migrationBuilder.AddColumn<int>(
                name: "AuditRetentionDays",
                table: "PlatformSettings",
                type: "integer",
                nullable: false,
                defaultValue: 1095);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_OccurredAt",
                table: "AuditEntries",
                column: "OccurredAt");

            // 安全事件的預設由 90 天改為 185 天；有人改過這個欄位的部署維持原值。
            migrationBuilder.Sql(
                """
                UPDATE "PlatformSettings" SET "SecurityEventRetentionDays" = 185
                WHERE "SecurityEventRetentionDays" = 90 AND NOT EXISTS (
                    SELECT 1 FROM "AuditEntries"
                    WHERE "TenantId" = 'platform' AND "Action" = 'PLATFORM_SETTINGS_CHANGED'
                        AND "SnapshotBefore" -> 'securityEventRetentionDays'
                            IS DISTINCT FROM "SnapshotAfter" -> 'securityEventRetentionDays');
                """);

            // 刪除稽核的唯一途徑（audit-compliance INV-1）。觸發器只認「以資料表擁有者身分執行」加上
            // 一年以上的列：執行期帳號就算自己設了標記或被補回 DELETE 權限，身分也不對。
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION public.reject_audit_entry_change() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF current_setting('apikeymgmt.audit_purge', true) = 'on'
                            AND current_user = (SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid = TG_RELID)
                            AND OLD."OccurredAt" <= now() - interval '8760 hours'
                        THEN
                            RETURN OLD;
                        END IF;
                        RAISE EXCEPTION '審計記錄不可刪除';
                    END IF;
                    IF TG_OP = 'TRUNCATE' THEN
                        RAISE EXCEPTION '審計記錄不可刪除';
                    END IF;
                    RAISE EXCEPTION '審計記錄不可修改';
                END;
                $$;

                CREATE FUNCTION public.reject_forged_audit_purge() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF current_user <> (SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid = TG_RELID) THEN
                        RAISE EXCEPTION '清除紀錄只能由清除函式寫入';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER audit_entries_purge_record BEFORE INSERT ON "AuditEntries"
                    FOR EACH ROW WHEN (NEW."Action" = 'AUDIT_PURGED')
                    EXECUTE FUNCTION public.reject_forged_audit_purge();

                -- 一次刪一批，呼叫端重複呼叫到回 0。紀錄和第一批刪除在同一個交易：直接呼叫函式也留得下痕跡。
                CREATE FUNCTION public.purge_audit_entries(cutoff timestamptz) RETURNS bigint
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    recorded_cutoff text;
                    deleted bigint;
                BEGIN
                    -- 用小時而不是天數：不受呼叫端時區的日光節約影響。
                    IF cutoff IS NULL OR cutoff > now() - interval '8760 hours' THEN
                        RAISE EXCEPTION '只能清除至少 365 天前的審計記錄' USING ERRCODE = '22023';
                    END IF;
                    PERFORM pg_advisory_xact_lock(hashtextextended('purge_audit_entries', 0));
                    recorded_cutoff := to_char(cutoff AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"');
                    IF NOT EXISTS (
                        SELECT 1 FROM public."AuditEntries"
                        WHERE "TenantId" = 'platform' AND "Action" = 'AUDIT_PURGED'
                            AND "SnapshotAfter" ->> 'cutoff' = recorded_cutoff)
                    THEN
                        INSERT INTO public."AuditEntries" ("EventId", "TenantId", "ActorType", "ActorId",
                            "ActorName", "Action", "ResourceType", "ResourceId", "SnapshotAfter", "OccurredAt",
                            "CorrelationId")
                        SELECT gen_random_uuid(), 'platform', 'System', 'system', 'system', 'AUDIT_PURGED',
                            'AuditEntry', 'platform',
                            jsonb_build_object('cutoff', recorded_cutoff, 'count', count(*)), now(),
                            gen_random_uuid()
                        FROM public."AuditEntries" WHERE "OccurredAt" < cutoff
                        HAVING count(*) > 0;
                    END IF;
                    PERFORM set_config('apikeymgmt.audit_purge', 'on', true);
                    DELETE FROM public."AuditEntries" WHERE ctid = ANY (ARRAY(
                        SELECT ctid FROM public."AuditEntries"
                        WHERE "OccurredAt" < cutoff ORDER BY "OccurredAt" LIMIT 5000));
                    GET DIAGNOSTICS deleted = ROW_COUNT;
                    PERFORM set_config('apikeymgmt.audit_purge', 'off', true);
                    RETURN deleted;
                END;
                $$;
                """);

            // migration 不知道執行期帳號的名稱：能寫稽核的非擁有者帳號就是它。
            migrationBuilder.Sql(
                """
                REVOKE ALL ON FUNCTION public.purge_audit_entries(timestamptz) FROM PUBLIC;
                DO $$
                DECLARE
                    writer name;
                    writers int := 0;
                BEGIN
                    FOR writer IN
                        SELECT DISTINCT r.rolname FROM pg_class c
                        CROSS JOIN LATERAL aclexplode(c.relacl) a
                        JOIN pg_roles r ON r.oid = a.grantee
                        WHERE c.oid = 'public."AuditEntries"'::regclass AND a.privilege_type = 'INSERT'
                            AND a.grantee <> c.relowner
                    LOOP
                        writers := writers + 1;
                        EXECUTE format('GRANT EXECUTE ON FUNCTION public.purge_audit_entries(timestamptz) TO %I', writer);
                        EXECUTE format('REVOKE UPDATE, DELETE, TRUNCATE ON public."AuditEntries" FROM %I', writer);
                    END LOOP;
                    IF writers = 0 THEN
                        RAISE NOTICE '沒有找到可寫入 AuditEntries 的非擁有者帳號。授權順序：之後建立執行期帳號時，授權完要再執行 GRANT EXECUTE ON FUNCTION public.purge_audit_entries(timestamptz) TO <帳號>，以及 REVOKE UPDATE, DELETE, TRUNCATE ON public."AuditEntries" FROM <帳號>。';
                    END IF;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE writer name;
                BEGIN
                    FOR writer IN
                        SELECT DISTINCT r.rolname FROM pg_class c
                        CROSS JOIN LATERAL aclexplode(c.relacl) a
                        JOIN pg_roles r ON r.oid = a.grantee
                        WHERE c.oid = 'public."AuditEntries"'::regclass AND a.privilege_type = 'INSERT'
                            AND a.grantee <> c.relowner
                    LOOP
                        EXECUTE format('GRANT UPDATE, DELETE ON public."AuditEntries" TO %I', writer);
                    END LOOP;
                END;
                $$;
                DROP FUNCTION public.purge_audit_entries(timestamptz);
                DROP TRIGGER audit_entries_purge_record ON "AuditEntries";
                DROP FUNCTION public.reject_forged_audit_purge();
                CREATE OR REPLACE FUNCTION reject_audit_entry_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
                        RAISE EXCEPTION '審計記錄不可刪除';
                    END IF;
                    RAISE EXCEPTION '審計記錄不可修改';
                END;
                $$;
                ALTER FUNCTION reject_audit_entry_change() RESET search_path;
                """);

            migrationBuilder.DropIndex(
                name: "IX_AuditEntries_OccurredAt",
                table: "AuditEntries");

            migrationBuilder.DropColumn(
                name: "AuditRetentionDays",
                table: "PlatformSettings");
        }
    }
}
