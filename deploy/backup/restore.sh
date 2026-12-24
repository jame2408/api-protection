#!/bin/sh
# 把 backup.sh 的檔案還原到「空的」資料庫，並檢查還原結果（docs/operations.md「備份與還原」）。
#
#   PGHOST=… PGUSER=<擁有者> PGPASSWORD=… PGDATABASE=apikeymgmt APP_ROLE=<執行期帳號> sh restore.sh <檔案>
#
# 執行前先依手冊「資料庫帳號」建好兩個帳號與空資料庫，並確認 API 已停止。
set -eu

[ $# -eq 1 ] && [ -f "$1" ] || { echo "usage: restore.sh <backup file>" >&2; exit 2; }
: "${APP_ROLE:?set APP_ROLE to the runtime account}"

die() { echo "restore.sh: $*" >&2; exit 1; }
query() { psql -X -v ON_ERROR_STOP=1 -v app_role="$APP_ROLE" -At; }

if [ -f "$1.sha256" ]; then
    (cd "$(dirname "$1")" && sha256sum -c "$(basename "$1").sha256" >/dev/null) || die "checksum mismatch: the file is damaged"
else
    echo "restore.sh: no checksum file next to the backup; continuing" >&2
fi

# 不覆蓋既有資料：要還原到同一個伺服器時，先建一個新的資料庫。
[ "$(echo "SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace" | query)" = 0 ] \
    || die "the target database is not empty"
[ "$(echo "SELECT count(*) FROM pg_roles WHERE rolname = :'app_role'" | query)" = 1 ] \
    || die "role $APP_ROLE does not exist; create it first, otherwise its permissions are lost"

# 單一交易：失敗時留下的仍是空資料庫，可以直接重試。
pg_restore --exit-on-error --single-transaction --no-owner --dbname="$PGDATABASE" "$1"
# 還原不含統計資訊，沒有它查詢會選錯索引。
echo 'SET client_min_messages = error; ANALYZE' | query >/dev/null

# 稽核的防竄改與執行期帳號的權限不能在還原時悄悄消失。
[ "$(echo "SELECT count(*) FROM pg_trigger WHERE tgrelid = '\"AuditEntries\"'::regclass AND NOT tgisinternal AND tgenabled = 'O'" | query)" = 2 ] \
    || die "the triggers that protect AuditEntries are missing"
[ "$(echo "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = :'app_role'" | query)" = 0 ] \
    || die "$APP_ROLE owns tables; it could disable the audit triggers"
[ "$(echo "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND NOT has_table_privilege(:'app_role', format('%I.%I', schemaname, tablename), 'SELECT, INSERT')" | query)" = 0 ] \
    || die "$APP_ROLE cannot use every table"

echo "restored. last migration: $(echo 'SELECT max("MigrationId") FROM "__EFMigrationsHistory"' | query)"
echo "data ends at (last audit entry): $(echo "SELECT to_char(max(\"OccurredAt\") AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.US\"Z\"') FROM \"AuditEntries\"" | query)"
echo "keys by status:"
echo 'SELECT "Status", count(*) FROM "ApiKeys" GROUP BY 1 ORDER BY 1' | query
echo "NEXT: changes made after that time are gone. Revoked or suspended keys may be usable again;"
echo "      reapply them before letting traffic in (changes-since.sql)."
