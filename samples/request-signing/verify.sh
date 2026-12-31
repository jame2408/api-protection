#!/usr/bin/env bash
# 對真後端的端到端驗證：兩個用戶端各用自己的金鑰經參考 Gateway 送請求，竄改、重送、舊時間戳要被拒。
#
#   bash samples/request-signing/verify.sh
#
# 預設以獨立的 compose 專案起後端，結束時連資料一併刪除。
# VERIFY_API_URL 指向已啟動的開發環境時不動 compose（該環境須用 appsettings.Development.json 的 JWT 金鑰）。
# 會在該環境建立租戶與金鑰，並把 orders:read／orders:write 改為必須簽章；不要對共用環境執行。
# 需要 docker、.NET SDK、Node 20+、curl、openssl。
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"

project="${VERIFY_COMPOSE_PROJECT:-apikeymgmt-reqsig}"
export DEV_POSTGRES_PORT="${DEV_POSTGRES_PORT:-25432}"
export DEV_RABBITMQ_PORT="${DEV_RABBITMQ_PORT:-25672}"
export DEV_RABBITMQ_UI_PORT="${DEV_RABBITMQ_UI_PORT:-25673}"
export DEV_REDIS_PORT="${DEV_REDIS_PORT:-26379}"
export DEV_API_PORT="${DEV_API_PORT:-28080}"
gateway_port="${VERIFY_GATEWAY_PORT:-28090}"
upstream_port="${VERIFY_UPSTREAM_PORT:-28091}"
api="${VERIFY_API_URL:-http://127.0.0.1:$DEV_API_PORT}"
gateway="http://127.0.0.1:$gateway_port"

work="$(mktemp -d)"
gateway_pid=""
upstream_pid=""
compose_started=""

compose() {
    docker compose -p "$project" -f "$repo/docker-compose.yml" --profile app "$@"
}

cleanup() {
    local pid
    for pid in $gateway_pid $upstream_pid; do
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
    done
    [[ -z "$compose_started" ]] || compose down -v >/dev/null 2>&1 || true
    rm -rf "$work"
}
trap cleanup EXIT

fail() {
    echo "[verify] FAIL: $*" >&2
    [[ ! -f "$work/gateway.log" ]] || tail -n 30 "$work/gateway.log" >&2
    exit 1
}

wait_http() {
    local i
    for i in $(seq 1 90); do
        curl -s -o /dev/null --max-time 2 "$1" && return 0
        sleep 1
    done
    fail "no response from $1"
}

json_field() {
    node -e 'let d="";process.stdin.on("data",c=>d+=c).on("end",()=>console.log(JSON.parse(d)[process.argv[1]]))' "$1"
}

# admin_api <method> <path> <json body>
admin_api() {
    local code
    code=$(curl -sS -o "$work/api.json" -w '%{http_code}' -X "$1" "$api$2" \
        -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' -d "$3")
    [[ "$code" == 2* ]] || fail "$1 $2 -> $code $(cat "$work/api.json")"
    cat "$work/api.json"
}

# expect <label> <status> <errorCode or -> <"status body">
expect() {
    local got="${4%% *}"
    [[ "$got" == "$2" ]] || fail "$1: expected $2, got $4"
    [[ "$3" == "-" || "$4" == *"$3"* ]] || fail "$1: expected $3, got $4"
    echo "[verify] ok   $1 -> $2 ${3#-}"
}

# 原樣或竄改後送出先前簽好的標頭。raw <headers file> <method> <path> [body file]
raw() {
    local body_args=()
    [[ -z "${4:-}" ]] || body_args=(--data-binary "@$4")
    local code
    code=$(curl -sS -o "$work/response" -w '%{http_code}' -X "$2" -H "@$1" \
        ${body_args[@]+"${body_args[@]}"} "$gateway$3")
    echo "$code $(cat "$work/response")"
}

echo "[verify] build samples"
dotnet build "$here/csharp/Client" -c Release -o "$work/client" >"$work/build.log" 2>&1 \
    || { tail -n 30 "$work/build.log" >&2; fail "client build"; }
dotnet build "$here/csharp/Gateway" -c Release -o "$work/gateway" >"$work/build.log" 2>&1 \
    || { tail -n 30 "$work/build.log" >&2; fail "gateway build"; }
(cd "$here/node" && npm ci --silent)

cli() {
    local client="$1"
    shift
    if [[ "$client" == csharp ]]; then
        dotnet "$work/client/RequestSigning.Client.dll" "$@"
    else
        node "$here/node/cli.mjs" "$@"
    fi
}

if [[ -z "${VERIFY_API_URL:-}" ]]; then
    echo "[verify] start backend (compose project $project)"
    compose_started=1
    compose up -d --build api
fi
wait_http "$api/api/v1/scopes"

admin_token=$(bash "$repo/scripts/dev-jwt.sh" PlatformAdmin)
gateway_token=$(bash "$repo/scripts/dev-jwt.sh" KeyValidator)
run="$(date +%s)"

tenant_id=$(admin_api POST /api/v1/admin/tenants "{\"name\":\"reqsig-$run\"}" | json_field tenantId)
consumer_id=$(admin_api POST "/api/v1/tenants/$tenant_id/consumers" '{"name":"reqsig-client"}' | json_field consumerId)
for scope in orders:read orders:write; do
    admin_api PUT "/api/v1/admin/scopes/$scope/signature-requirement" '{"required":true,"force":true}' >/dev/null
done

PORT="$upstream_port" node "$here/node/upstream.mjs" >"$work/upstream.log" 2>&1 &
upstream_pid=$!

ASPNETCORE_URLS="$gateway" \
Gateway__ValidateKeyUrl="$api/api/internal/v1/validate-key" \
Gateway__ServiceToken="$gateway_token" \
Gateway__PublicAuthority="127.0.0.1:$gateway_port" \
Gateway__Upstream="http://127.0.0.1:$upstream_port" \
Gateway__Environment=Sandbox \
Gateway__Routes__0__Method=GET Gateway__Routes__0__PathPrefix=/orders Gateway__Routes__0__Scope=orders:read \
Gateway__Routes__1__Method=POST Gateway__Routes__1__PathPrefix=/orders Gateway__Routes__1__Scope=orders:write \
    dotnet "$work/gateway/RequestSigning.Gateway.dll" >"$work/gateway.log" 2>&1 &
gateway_pid=$!
wait_http "$gateway/"
wait_http "http://127.0.0.1:$upstream_port/"
# 埠被占用時上面的探測可能打到別人的程序。
kill -0 "$gateway_pid" 2>/dev/null || fail "gateway exited"
kill -0 "$upstream_pid" 2>/dev/null || fail "upstream exited"

printf '%s' '{"item":"book","qty":1}' >"$work/body.json"
printf '%s' '{"item":"book","qty":9}' >"$work/tampered.json"
expires_at=$(node -p 'new Date(Date.now() + 86400000).toISOString()')

for client in csharp node; do
    openssl ecparam -name secp384r1 -genkey -noout -out "$work/$client.pem"
    public_key=$(openssl ec -in "$work/$client.pem" -pubout 2>/dev/null \
        | node -e 'let d="";process.stdin.on("data",c=>d+=c).on("end",()=>console.log(JSON.stringify(d)))')
    key_id=$(admin_api POST "/api/v1/tenants/$tenant_id/consumers/$consumer_id/keys" \
        "{\"name\":\"$client-key\",\"environment\":\"Sandbox\",\"scopes\":[\"orders:read\",\"orders:write\"],\"expiresAt\":\"$expires_at\",\"credentialType\":\"Signature\",\"publicKey\":$public_key}" \
        | json_field keyId)
    signing=(--key-id "$key_id" --key "$work/$client.pem")

    out=$(cli "$client" send --url "$gateway/orders/1?a=%E8%A8%82" "${signing[@]}") || true
    expect "$client GET" 200 - "$out"
    out=$(cli "$client" send --url "$gateway/orders" --method POST --body-file "$work/body.json" "${signing[@]}") || true
    expect "$client POST" 200 - "$out"

    post=(--url "$gateway/orders" --method POST --body-file "$work/body.json")
    cli "$client" sign "${post[@]}" "${signing[@]}" >"$work/headers"
    expect "$client tampered body" 401 CONTENT_DIGEST_MISMATCH "$(raw "$work/headers" POST /orders "$work/tampered.json")"

    cli "$client" sign --url "$gateway/orders/1" "${signing[@]}" >"$work/headers"
    expect "$client tampered path" 401 SIGNATURE_INVALID "$(raw "$work/headers" GET /orders/2)"

    cli "$client" sign "${post[@]}" "${signing[@]}" >"$work/headers"
    expect "$client first delivery" 200 - "$(raw "$work/headers" POST /orders "$work/body.json")"
    expect "$client replay" 401 SIGNATURE_REPLAYED "$(raw "$work/headers" POST /orders "$work/body.json")"

    cli "$client" sign --url "$gateway/orders/1" --created "$(($(date +%s) - 400))" "${signing[@]}" >"$work/headers"
    expect "$client stale created" 401 SIGNATURE_INVALID "$(raw "$work/headers" GET /orders/1)"
done

code=$(curl -sS -o "$work/response" -w '%{http_code}' "$gateway/orders/1")
expect "unsigned request" 401 SIGNATURE_MISSING "$code $(cat "$work/response")"

echo "[verify] all checks passed"
