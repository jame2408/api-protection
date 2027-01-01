#!/usr/bin/env bash
# verify.sh 與 sandbox.sh 共用的步驟。只供 source，不單獨執行。
#
# 呼叫端要先定義 fail()，並依用到的函式設定：
#   repo project api gateway gateway_port upstream_port work admin_token
# start_gateway 另需 gateway_token 或 gateway_token_file；detach=nohup 時程序不隨終端機結束。

compose() {
    docker compose -p "$project" -f "$repo/docker-compose.yml" --profile app "$@"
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

# 原樣或竄改後送出先前備好的標頭。raw <headers file> <method> <path> [body file]
raw() {
    local body_args=()
    [[ -z "${4:-}" ]] || body_args=(--data-binary "@$4")
    local code
    code=$(curl -sS -o "$work/response" -w '%{http_code}' -X "$2" -H "@$1" \
        ${body_args[@]+"${body_args[@]}"} "$gateway$3")
    echo "$code $(cat "$work/response")"
}

# build_sample <Client|Gateway> <輸出目錄> <log> [dotnet build 的其他參數]
build_sample() {
    dotnet build "$repo/samples/request-signing/csharp/$1" -c Release -o "$2" "${@:4}" >"$3" 2>&1
}

# create_tenant_consumer <租戶名稱> <Consumer 名稱>：設定 tenant_id、consumer_id
create_tenant_consumer() {
    tenant_id=$(admin_api POST /api/v1/admin/tenants "{\"name\":\"$1\"}" | json_field tenantId)
    consumer_id=$(admin_api POST "/api/v1/tenants/$tenant_id/consumers" "{\"name\":\"$2\"}" | json_field consumerId)
}

# require_signature <scope>...
require_signature() {
    local scope
    for scope in "$@"; do
        admin_api PUT "/api/v1/admin/scopes/$scope/signature-requirement" '{"required":true,"force":true}' >/dev/null
    done
}

# days_from_now <天數>
days_from_now() {
    node -p "new Date(Date.now() + $1 * 86400000).toISOString()"
}

# create_signature_key <私鑰輸出路徑> <金鑰名稱> <到期時間>：印出 keyId
create_signature_key() {
    openssl ecparam -name secp384r1 -genkey -noout -out "$1" || fail "cannot create private key $1"
    local public_key
    public_key=$(openssl ec -in "$1" -pubout 2>/dev/null \
        | node -e 'let d="";process.stdin.on("data",c=>d+=c).on("end",()=>console.log(JSON.stringify(d)))')
    admin_api POST "/api/v1/tenants/$tenant_id/consumers/$consumer_id/keys" \
        "{\"name\":\"$2\",\"environment\":\"Sandbox\",\"scopes\":[\"orders:read\",\"orders:write\"],\"expiresAt\":\"$3\",\"credentialType\":\"Signature\",\"publicKey\":$public_key}" \
        | json_field keyId
}

# start_upstream <log>：設定 upstream_pid
start_upstream() {
    PORT="$upstream_port" ${detach:-} node "$repo/samples/request-signing/node/upstream.mjs" >"$1" 2>&1 </dev/null &
    upstream_pid=$!
}

# start_gateway <dll> <log> "<METHOD> <路徑前綴> <scope>"...：設定 gateway_pid
start_gateway() {
    local dll="$1" log="$2" route method rest index=0
    local routes=()
    shift 2
    for route in "$@"; do
        method="${route%% *}"
        rest="${route#* }"
        routes+=("Gateway__Routes__${index}__Method=$method"
            "Gateway__Routes__${index}__PathPrefix=${rest%% *}"
            "Gateway__Routes__${index}__Scope=${rest#* }")
        index=$((index + 1))
    done

    ASPNETCORE_URLS="$gateway" \
    Gateway__ValidateKeyUrl="$api/api/internal/v1/validate-key" \
    Gateway__ServiceToken="${gateway_token:-}" \
    Gateway__ServiceTokenFile="${gateway_token_file:-}" \
    Gateway__PublicAuthority="127.0.0.1:$gateway_port" \
    Gateway__Upstream="http://127.0.0.1:$upstream_port" \
    Gateway__Environment=Sandbox \
        ${detach:-} env "${routes[@]}" dotnet "$dll" >"$log" 2>&1 </dev/null &
    gateway_pid=$!
}
