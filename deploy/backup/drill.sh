#!/usr/bin/env bash
# 還原演練：起整套服務、備份、刪掉資料庫、還原，再確認金鑰與管制都還在（docs/operations.md「備份與還原」）。
#
#   bash deploy/backup/drill.sh          # 約兩分鐘；自建自清，只用 compose 專案 apikeymgmt-drill
#
# 環境變數：DRILL_PORT（預設 18090）、KEEP=1（保留環境）、SKIP_BUILD=1。需要 Docker、python3、openssl、curl。
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")"
repo="$(cd ../.. && pwd)"

DRILL_WORK=$(mktemp -d)
# postgres 容器以自己的帳號寫入這個目錄。
chmod 777 "$DRILL_WORK"
log="$DRILL_WORK/drill.log"
DRILL_DB_PASSWORD=$(openssl rand -hex 16)
pepper=$(openssl rand -base64 32)
DRILL_PEPPER="$pepper"
export DRILL_WORK DRILL_DB_PASSWORD DRILL_PEPPER DRILL_PORT="${DRILL_PORT:-18090}"
api="http://127.0.0.1:$DRILL_PORT"

# bash 3.2 執行 trap 時，失敗那一行的輸出導向仍有效，訊息要走先保存的 stderr。
exec 3>&2
compose() { docker compose -f drill.compose.yml "$@"; }
cleanup() {
    local status=$?
    if [[ "$status" -ne 0 && -s "$log" ]]; then
        echo "drill.sh: 中止（exit ${status}），最後的輸出：" >&3
        tail -n 20 "$log" >&3
    fi
    if [[ "${KEEP:-0}" == 1 ]]; then
        echo "drill.sh: KEEP=1；清除：docker compose -p apikeymgmt-drill down -v"
        return
    fi
    compose down -v --remove-orphans >/dev/null 2>&1 || true
    rm -rf "$DRILL_WORK"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

failures=0
check() { # <說明> <預期> <實得>
    if [[ "$2" == "$3" ]]; then
        echo "  OK  $1"
    else
        echo "  !!  $1：預期 $2，實得 $3"
        failures=$((failures + 1))
    fi
}
field() { python3 -I -c 'import json,sys; v=json.load(sys.stdin).get(sys.argv[1]); print({None:"null",True:"true",False:"false"}.get(v, v) if not isinstance(v,(int,str)) or isinstance(v,bool) else v)' "$1"; }
call() { # <method> <path> [body]；token 由 $token 決定
    local body=()
    [[ -z "${3:-}" ]] || body=(-H 'Content-Type: application/json' --data "$3")
    curl -sS -X "$1" -H "Authorization: Bearer $token" ${body[@]+"${body[@]}"} "$api$2"
}
validate() { # <raw key> [source ip]：回 true 或錯誤碼
    local token="$gateway_token" answer
    answer=$(call POST /api/internal/v1/validate-key \
        "{\"apiKey\":\"$1\",\"sourceIp\":\"${2:-192.0.2.10}\",\"requestedScope\":\"orders:read\",\"environment\":\"Sandbox\",\"requestId\":\"drill\"}")
    if [[ "$(field valid <<<"$answer")" == true ]]; then echo true; else field errorCode <<<"$answer"; fi
}
new_key() { # <名稱>：設定 key_id 與 raw_key
    local answer
    answer=$(call POST "$tenant/consumers/$consumer_id/keys" \
        "{\"name\":\"$1\",\"environment\":\"Sandbox\",\"scopes\":[\"orders:read\"],\"expiresAt\":\"$expires_at\"}")
    key_id=$(field keyId <<<"$answer")
    raw_key=$(field rawKey <<<"$answer")
}
in_db() { compose exec -T -e PGHOST=127.0.0.1 -e PGDATABASE=apikeymgmt -e PGUSER="$1" -e APP_ROLE=apikeymgmt_app postgres "${@:2}"; }
sql() { in_db "$1" psql -X -v ON_ERROR_STOP=1 -Atc "$2"; }
wait_api() {
    local i
    for ((i = 0; i < 60; i++)); do
        curl -fsS -m 2 -o /dev/null "$api/health/ready" 2>/dev/null && return 0
        sleep 1
    done
    compose logs --tail 30 api >&2
    echo "drill.sh: API 未就緒" >&2
    return 1
}
# 稽核經由 outbox 非同步寫入。
wait_audited() {
    local i
    for ((i = 0; i < 30; i++)); do
        [[ "$(sql postgres "SELECT count(*) FROM \"AuditEntries\" WHERE \"Action\" = '$1' AND \"ResourceId\" = '$2'")" != 0 ]] && return 0
        sleep 1
    done
    echo "drill.sh: 等不到 $1 的稽核" >&2
    return 1
}

echo "[1] 建立環境與資料"
[[ "${SKIP_BUILD:-0}" == 1 ]] || compose build -q migrate api
# 沒有任何設定時 API 拒絕啟動；容器要跟著結束，不能停在那裡占滿 CPU（.NET 的 SIGABRT 對容器的第一個行程無效）。
unconfigured=$(docker run -d apikeymgmt-drill/api:local)
for _ in $(seq 20); do
    [[ "$(docker inspect -f '{{.State.Running}}' "$unconfigured")" == true ]] || break
    sleep 1
done
check "API 拒絕啟動時容器會結束" "exited 1" "$(docker inspect -f '{{.State.Status}} {{.State.ExitCode}}' "$unconfigured")"
docker rm -f "$unconfigured" >/dev/null
# 上次中斷留下的資料庫用的是另一組密碼。
compose down -v --remove-orphans >/dev/null 2>&1
compose up -d --wait postgres redis rabbitmq >>"$log" 2>&1
compose run --rm -T migrate >>"$log" 2>&1
compose up -d api >>"$log" 2>&1
wait_api
token=$(bash "$repo/scripts/dev-jwt.sh" PlatformAdmin)
gateway_token=$(bash "$repo/scripts/dev-jwt.sh" KeyValidator)
expires_at=$(python3 -I -c 'import datetime as d; print((d.datetime.now(d.timezone.utc)+d.timedelta(days=30)).strftime("%Y-%m-%dT%H:%M:%SZ"))')
tenant_id=$(call POST /api/v1/admin/tenants '{"name":"drill"}' | field tenantId)
tenant="/api/v1/tenants/$tenant_id"
consumer_id=$(call POST "$tenant/consumers" '{"name":"drill-client"}' | field consumerId)

new_key canary; canary=$raw_key
call PUT "$tenant/keys/$key_id/policy/ip-allowlist" '{"ipAllowlist":["192.0.2.0/24"]}' >/dev/null
new_key revoked; revoked=$raw_key
call POST "$tenant/keys/$key_id/revoke" '{"reason":"before backup"}' >/dev/null
new_key suspended; suspended=$raw_key; suspended_id=$key_id
call POST "$tenant/keys/$key_id/suspend" '{"reason":"before backup"}' >/dev/null
new_key late; late=$raw_key; late_id=$key_id
settings='{"maxGracePeriodDays":3,"suspendedTenantBlocksKeys":true,"securityEventRetentionDays":90,"auditRetentionDays":1095,"managementRequestsPerMinute":300,"heavyOperationsPerMinute":30,"anonymousRequestsPerMinute":60,"maxKeyValidityDaysProduction":365,"maxKeyValidityDaysSandbox":365,"keyExpiryNoticeDays":30,"unusedKeyNoticeDays":90,"suspendUnusedKeys":false,"version":"0"}'
call PUT /api/v1/admin/settings "$settings" >/dev/null
wait_audited KEY_SUSPENDED "$suspended_id"
check "備份前可用" true "$(validate "$canary")"

echo "[2] 備份"
file=$(in_db apikeymgmt_owner sh /backup/backup.sh /work)
echo "  $(basename "$file")"

echo "[3] 備份之後又撤銷一把、新建一把"
call POST "$tenant/keys/$late_id/revoke" '{"reason":"leaked after backup"}' >/dev/null
new_key newborn; newborn=$raw_key
wait_audited KEY_REVOKED "$late_id"
check "撤銷立即生效" KEY_REVOKED "$(validate "$late")"

echo "[4] 停 API；確認還原腳本不會覆蓋既有資料、不收損壞的檔案"
compose stop api >>"$log" 2>&1
refused=0; in_db apikeymgmt_owner sh /backup/restore.sh "$file" >/dev/null 2>&1 || refused=1
check "目標不是空的就拒絕" 1 "$refused"
compose exec -T postgres sh -c "head -c 20000 $file > /work/damaged.dump && cp $file.sha256 /work/damaged.dump.sha256 && sed -i 's/ .*/  damaged.dump/' /work/damaged.dump.sha256"
damaged=$(in_db apikeymgmt_owner sh /backup/restore.sh /work/damaged.dump 2>&1 || true)
check "損壞的檔案被擋下" 1 "$(grep -c 'checksum mismatch' <<<"$damaged")"
# 模擬舊資料庫還讀得到：先取出全部的管理操作，等知道還原到哪個時間點再篩。
in_db apikeymgmt_owner psql -X -v since=1970-01-01T00:00:00Z --csv -f /backup/changes-since.sql >"$DRILL_WORK/all-changes.csv"

echo "[5] 刪掉資料庫，還原到全新的一台"
started=$SECONDS
compose rm -sfv postgres >>"$log" 2>&1
compose up -d --wait postgres >>"$log" 2>&1
report=$(in_db apikeymgmt_owner sh /backup/restore.sh "$file")
sed 's/^/  /' <<<"$report"
since=$(sed -n 's/^data ends at (last audit entry): //p' <<<"$report")
compose run --rm -T migrate >>"$log" 2>&1
echo "  還原耗時 $((SECONDS - started)) 秒"

echo "[6] pepper 不對就什麼都驗不過"
DRILL_PEPPER=$(openssl rand -base64 32) compose up -d api >>"$log" 2>&1
wait_api
check "用錯 pepper 時 canary 失敗" KEY_NOT_FOUND "$(validate "$canary")"
compose up -d api >>"$log" 2>&1
wait_api
check "用原本的 pepper 時 canary 可用" true "$(validate "$canary")"

echo "[7] 管制與防竄改都還在"
check "IP 白名單仍有效" IP_NOT_ALLOWED "$(validate "$canary" 198.51.100.1)"
check "備份前撤銷的仍撤銷" KEY_REVOKED "$(validate "$revoked")"
check "備份前暫停的仍暫停" KEY_INACTIVE "$(validate "$suspended")"
check "平台設定還在" 3 "$(call GET /api/v1/admin/settings | field maxGracePeriodDays)"
denied=0; sql apikeymgmt_app 'UPDATE "AuditEntries" SET "Reason" = NULL' >/dev/null 2>&1 || denied=$((denied + 1))
sql apikeymgmt_app 'DELETE FROM "AuditEntries"' >/dev/null 2>&1 || denied=$((denied + 1))
sql apikeymgmt_app 'TRUNCATE "AuditEntries"' >/dev/null 2>&1 || denied=$((denied + 1))
check "執行期帳號不能改、刪、清空稽核" 3 "$denied"
sql apikeymgmt_app 'INSERT INTO "AuditEntries" ("EventId", "TenantId", "ActorType", "ActorId", "ActorName", "Action", "ResourceType", "ResourceId", "OccurredAt", "CorrelationId") VALUES (gen_random_uuid(), '"'drill', 'System', 'drill', 'drill', 'DRILL', 'Drill', 'drill', now() - interval '400 days', gen_random_uuid())" >/dev/null
recent=refused; ! sql apikeymgmt_app 'SELECT purge_audit_entries(now())' >/dev/null 2>&1 || recent=accepted
check "清除函式拒絕一年內的截止時間" refused "$recent"
check "執行期帳號可用清除函式刪到期的稽核" 1 "$(sql apikeymgmt_app "SELECT purge_audit_entries(now() - interval '366 days')")"
new_key after-restore
check "可以建立並使用新金鑰" true "$(validate "$raw_key")"
wait_audited KEY_CREATED "$key_id"

echo "[8] 補做備份之後的操作"
check "備份後才撤銷的金鑰復活了，這正是要補做的原因" true "$(validate "$late")"
check "備份後才建立的金鑰已不存在" KEY_NOT_FOUND "$(validate "$newborn")"
todo=$(python3 -I -c '
import csv, datetime as d, sys
at = lambda s: d.datetime.fromisoformat(s.replace("Z", "+00:00") if s.endswith("Z") else (s + ":00" if s[-3] in "+-" else s))
since = at(sys.argv[2])
for r in csv.DictReader(open(sys.argv[1], encoding="utf-8")):
    if at(r["OccurredAt"]) > since and r["Priority"].startswith("1") and r["Action"] == "KEY_REVOKED":
        print(r["ResourceId"])' "$DRILL_WORK/all-changes.csv" "$since")
check "清單找得到那次撤銷" "$late_id" "$todo"
for id in $todo; do
    call POST "$tenant/keys/$id/revoke" '{"reason":"reapplied after restore"}' >/dev/null
done
check "補做後不再可用" KEY_REVOKED "$(validate "$late")"

if [[ "$failures" -gt 0 ]]; then
    echo "drill.sh: $failures 項未通過" >&2
    exit 1
fi
echo "drill.sh: 全部通過"
