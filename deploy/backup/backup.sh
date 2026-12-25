#!/bin/sh
# 備份資料庫到一個檔案（docs/operations.md「備份與還原」）。需要 PostgreSQL 17 以上的 pg_dump，或在固定 digest 的 postgres image 內執行：
#   postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325
#
#   PGHOST=… PGUSER=<擁有者> PGPASSWORD=… PGDATABASE=apikeymgmt sh backup.sh <輸出目錄>
#
# 檔案含金鑰雜湊與個資（使用者識別碼、名稱、IP 位址）：存放處要加密並限制存取，且不要和 pepper 放在一起。
set -eu

[ $# -eq 1 ] && [ -d "$1" ] || { echo "usage: backup.sh <existing output directory>" >&2; exit 2; }
umask 077

name="apikeymgmt-$(date -u +%Y%m%dT%H%M%SZ).dump"
partial="$1/.$name.partial"
trap 'rm -f "$partial"' EXIT

pg_dump --format=custom --file="$partial"

# 讀得回目錄才算備份成功；空的或截斷的檔案在這裡就失敗，而不是等到要還原的那天。
contents=$(pg_restore --list "$partial")
for table in ApiKeys AccessPolicies Tenants AuditEntries __EFMigrationsHistory; do
    echo "$contents" | grep -q "TABLE DATA public $table " \
        || { echo "backup.sh: $table is missing from the backup" >&2; exit 1; }
done

mv "$partial" "$1/$name"
(cd "$1" && sha256sum "$name" >"$name.sha256")
echo "$1/$name"
