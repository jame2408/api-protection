#!/usr/bin/env bash
# 啟動後留著的本機練習環境：後端、參考 Gateway、假的業務 API、可直接使用的金鑰與權杖。
#
#   bash samples/sandbox/sandbox.sh up|status|check|down
#
# 僅供本機開發。用法見同目錄的 README.md。需要 docker、.NET SDK、Node 20+、curl、openssl。
set -euo pipefail
umask 077

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
# shellcheck source=../lib/stack.sh
source "$repo/samples/lib/stack.sh"

state="$here/.state"
json="$state/sandbox.json"
work="$state/tmp"
detach=nohup
routes=("GET /orders orders:read" "POST /orders orders:write" "GET /payments payments:read")
# 權杖效期一小時（scripts/dev-jwt.sh），到這個秒數就換新。
refresh_after=2700

say() { echo "[sandbox] $*"; }

fail() {
    echo "[sandbox] FAIL: $*" >&2
    exit 1
}

# ---- 狀態 ----

# save <變數名稱>...：寫進 $state/env，供之後的子命令讀取。
save() {
    local name
    for name in "$@"; do
        printf '%s=%q\n' "$name" "${!name}" >>"$state/env"
    done
}

load_env() {
    # shellcheck disable=SC1091
    source "$state/env"
    export DEV_POSTGRES_PORT DEV_RABBITMQ_PORT DEV_RABBITMQ_UI_PORT DEV_REDIS_PORT DEV_API_PORT
    api="http://127.0.0.1:$DEV_API_PORT"
    gateway="http://127.0.0.1:$gateway_port"
    gateway_token_file="$state/gateway-token"
}

configure() {
    project="${SANDBOX_COMPOSE_PROJECT:-apikeymgmt-sandbox}"
    DEV_POSTGRES_PORT="${SANDBOX_POSTGRES_PORT:-35432}"
    DEV_RABBITMQ_PORT="${SANDBOX_RABBITMQ_PORT:-35672}"
    DEV_RABBITMQ_UI_PORT="${SANDBOX_RABBITMQ_UI_PORT:-35673}"
    DEV_REDIS_PORT="${SANDBOX_REDIS_PORT:-36379}"
    DEV_API_PORT="${SANDBOX_API_PORT:-38080}"
    gateway_port="${SANDBOX_GATEWAY_PORT:-38090}"
    upstream_port="${SANDBOX_UPSTREAM_PORT:-38091}"
}

# ---- 背景程序：以啟動時間加完整命令列確認身分，pid 被重用時不會誤殺 ----

identity() {
    LC_ALL=C ps -ww -o lstart= -o command= -p "$1" 2>/dev/null || true
}

record_pid() {
    printf '%s\n%s\n' "$2" "$(identity "$2")" >"$state/$1.pid"
}

recorded_pid() {
    sed -n 1p "$state/$1.pid"
}

alive() {
    [[ -f "$state/$1.pid" ]] || return 1
    local current
    current=$(identity "$(recorded_pid "$1")")
    [[ -n "$current" && "$current" == "$(sed -n 2p "$state/$1.pid")" ]]
}

stop_recorded() {
    [[ -f "$state/$1.pid" ]] || return 0
    local pid i
    pid=$(recorded_pid "$1")
    if alive "$1"; then
        kill "$pid" 2>/dev/null || true
        for i in $(seq 1 50); do
            alive "$1" || break
            sleep 0.2
        done
        ! alive "$1" || kill -9 "$pid" 2>/dev/null || true
        say "已停止 ${1}（pid ${pid}）"
    elif [[ -n "$(identity "$pid")" ]]; then
        say "pid $pid 已是別的程序，不是啟動的 ${1}，不動它"
    fi
    rm -f "$state/$1.pid"
}

port_in_use() {
    node -e '
const net = require("net");
const port = Number(process.argv[1]);
const client = net.connect(port, "127.0.0.1");
client.on("connect", () => { client.destroy(); process.exit(0); });
client.on("error", () => {
  const server = net.createServer();
  server.once("error", () => process.exit(0));
  server.listen(port, "127.0.0.1", () => server.close(() => process.exit(1)));
});' "$1"
}

project_resources() {
    docker ps -aq --filter "label=com.docker.compose.project=$project"
    docker volume ls -q --filter "label=com.docker.compose.project=$project"
}

# ---- 權杖與 sandbox.json ----

jwt() {
    bash "$repo/scripts/dev-jwt.sh" "$@"
}

# 重簽所有角色的權杖，換掉 Gateway 用的那一個，改寫 sandbox.json。
write_tokens() {
    local now platform security tenant consumer validator reporter locker
    now=$(date +%s)
    platform=$(jwt PlatformAdmin) || return 1
    security=$(jwt SecurityAdmin) || return 1
    tenant=$(jwt TenantAdmin "$tenant_id") || return 1
    consumer=$(jwt Consumer "$tenant_id" "$consumer_id") || return 1
    validator=$(jwt KeyValidator) || return 1
    reporter=$(jwt LeakReporter) || return 1
    locker=$(jwt KeyLocker) || return 1

    printf '%s\n' "$validator" >"$gateway_token_file.$$"
    mv "$gateway_token_file.$$" "$gateway_token_file"

    SB_EXPIRES=$((now + 3600)) SB_API="$api" SB_GATEWAY="$gateway" SB_TENANT="$tenant_id" SB_CONSUMER="$consumer_id" \
    SB_PlatformAdmin="$platform" SB_SecurityAdmin="$security" SB_TenantAdmin="$tenant" SB_Consumer="$consumer" \
    SB_KeyValidator="$validator" SB_LeakReporter="$reporter" SB_KeyLocker="$locker" \
    SB_SIGNATURE_KEY_ID="$signature_key_id" SB_SIGNATURE_KEY="$state/signing.pem" \
    SB_BEARER_KEY_ID="$bearer_key_id" SB_BEARER_KEY="$state/bearer.key" SB_REPO="$repo" \
        node -e '
const env = process.env;
const roles = ["PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer", "KeyValidator", "LeakReporter", "KeyLocker"];
const routes = process.argv.slice(1).map((route) => {
  const [method, pathPrefix, scope] = route.split(" ");
  return { method, pathPrefix, scope, signatureRequired: scope.startsWith("orders:") };
});
console.log(JSON.stringify({
  warning: "僅供本機開發的機密，不可用於其他環境，不可提交或貼給別人。",
  environment: "Sandbox",
  urls: {
    adminApi: env.SB_API,
    gateway: env.SB_GATEWAY,
    validateKey: env.SB_API + "/api/internal/v1/validate-key",
  },
  tenantId: env.SB_TENANT,
  consumerId: env.SB_CONSUMER,
  tokensExpireAt: new Date(Number(env.SB_EXPIRES) * 1000).toISOString(),
  tokens: Object.fromEntries(roles.map((role) => [role, env["SB_" + role]])),
  signatureKey: {
    keyId: env.SB_SIGNATURE_KEY_ID,
    privateKeyPath: env.SB_SIGNATURE_KEY,
    scopes: ["orders:read", "orders:write"],
  },
  bearerKey: {
    keyId: env.SB_BEARER_KEY_ID,
    rawKey: require("fs").readFileSync(env.SB_BEARER_KEY, "utf8").trim(),
    scopes: ["payments:read"],
  },
  openapi: {
    admin: env.SB_REPO + "/docs/api/admin.openapi.json",
    integration: env.SB_REPO + "/docs/api/integration.openapi.json",
  },
  routes,
}, null, 2));' "${routes[@]}" >"$json.$$" || return 1
    mv "$json.$$" "$json"
    echo "$now" >"$state/tokens-at"
}

# 背景程序：權杖到期前換新，環境才能一直留著用。
refresh_loop() {
    load_env
    record_pid refresher $$
    local sleeper=""
    trap 'kill $sleeper 2>/dev/null || true; exit 0' TERM INT
    while [[ -d "$state" ]]; do
        sleep 30 &
        sleeper=$!
        wait "$sleeper" || true
        if [[ -f "$state/ready" ]] && (($(date +%s) - $(cat "$state/tokens-at") > refresh_after)); then
            write_tokens || echo "token refresh failed at $(date)"
        fi
    done
}

summary() {
    node -e '
const s = require(process.argv[1]);
console.log(`
管理 API      ${s.urls.adminApi}
Gateway       ${s.urls.gateway}
validate-key  ${s.urls.validateKey}
tenantId      ${s.tenantId}
consumerId    ${s.consumerId}
簽章金鑰      ${s.signatureKey.keyId}（${s.signatureKey.scopes.join("、")}）
Bearer 金鑰   ${s.bearerKey.keyId}（${s.bearerKey.scopes.join("、")}）
路由          ${s.routes.map((r) => `${r.method} ${r.pathPrefix} → ${r.scope}${r.signatureRequired ? "（必須簽章）" : ""}`).join("\n              ")}
權杖效期      到 ${new Date(s.tokensExpireAt).toLocaleString("zh-TW", { hour12: false })}，到期前自動換新
機密與設定    ${process.argv[1]}`);' "$json"
    cat <<EOF

下一步（在 $repo 執行）：
  bash samples/sandbox/sandbox.sh check
  node samples/request-signing/node/cli.mjs send --url $gateway/orders/1 \\
      --key-id $signature_key_id --key $state/signing.pem
  curl -H "Authorization: Bearer \$(node -p 'require("$json").bearerKey.rawKey')" $gateway/payments/1
  bash samples/sandbox/sandbox.sh down
EOF
}

# ---- 子命令 ----

up_cleanup() {
    local status=$? pid
    trap - EXIT
    [[ -z "$up_done" ]] || return 0
    set +e
    echo "[sandbox] 啟動失敗，清除這次建立的東西" >&2
    stop_recorded refresher
    # 直接子程序尚未回收，pid 不會被別人重用。
    for pid in $gateway_pid $upstream_pid; do
        kill "$pid" 2>/dev/null
        wait "$pid" 2>/dev/null
    done
    if [[ -f "$state/compose-started" ]]; then
        if ! compose down -v >"$state/compose-down.log" 2>&1; then
            cat "$state/compose-down.log" >&2
            echo "[sandbox] compose 清除失敗，保留狀態；排除原因後執行 down" >&2
            exit 1
        fi
    fi
    rm -rf "$state"
    exit "$((status == 0 ? 1 : status))"
}

show_log() {
    echo "---- $1 ----" >&2
    tail -n 30 "$1" >&2
}

# wait_started <名稱> <網址> <pid> <log>：程序結束就立刻失敗並印出紀錄，不等到逾時。
wait_started() {
    local i
    for i in $(seq 1 90); do
        kill -0 "$3" 2>/dev/null || break
        if curl -s -o /dev/null --max-time 2 "$2"; then
            kill -0 "$3" 2>/dev/null && return 0
        fi
        sleep 1
    done
    show_log "$4"
    fail "$1 沒有啟動"
}

up() {
    local tool port name started=$SECONDS
    for tool in docker dotnet node npm curl openssl; do
        command -v "$tool" >/dev/null || fail "找不到 $tool"
    done
    docker info >/dev/null 2>&1 || fail "docker 沒有在執行"

    if [[ -e "$state" ]]; then
        if [[ -f "$state/ready" ]]; then
            load_env
            if alive gateway && alive upstream && alive refresher && curl -s -o /dev/null --max-time 5 "$api/api/v1/scopes"; then
                write_tokens || fail "權杖換新失敗"
                say "已在執行，沿用現有環境（權杖已換新）"
                summary
                return 0
            fi
        fi
        fail "$state 已存在但環境不完整（啟動中、上次中斷，或部分程序已停）。先執行：bash samples/sandbox/sandbox.sh down"
    fi

    configure
    [[ -z "$(project_resources)" ]] \
        || fail "compose 專案 $project 已有容器或 volume，不是這個目錄啟動的，不動它。用 SANDBOX_COMPOSE_PROJECT 換名稱，或自行確認後移除"
    for name in DEV_API_PORT:SANDBOX_API_PORT DEV_POSTGRES_PORT:SANDBOX_POSTGRES_PORT \
        DEV_RABBITMQ_PORT:SANDBOX_RABBITMQ_PORT DEV_RABBITMQ_UI_PORT:SANDBOX_RABBITMQ_UI_PORT \
        DEV_REDIS_PORT:SANDBOX_REDIS_PORT gateway_port:SANDBOX_GATEWAY_PORT upstream_port:SANDBOX_UPSTREAM_PORT; do
        port="${name%%:*}"
        port="${!port}"
        ! port_in_use "$port" || fail "127.0.0.1:$port 已被占用；停掉占用的程序，或以 ${name#*:}=<埠> 換一個"
    done

    mkdir "$state" || fail "無法建立 $state"
    up_done="" gateway_pid="" upstream_pid=""
    trap up_cleanup EXIT
    trap 'exit 130' INT TERM HUP
    mkdir "$work"
    save project DEV_POSTGRES_PORT DEV_RABBITMQ_PORT DEV_RABBITMQ_UI_PORT DEV_REDIS_PORT DEV_API_PORT \
        gateway_port upstream_port
    load_env

    say "建置參考 Gateway 與 Node 用戶端"
    # 建置產物沿用一般權限；--disable-build-servers 讓結束後不留下建置用的常駐程序。
    (umask 022 && build_sample Gateway "$state/gateway" "$state/build.log" --disable-build-servers) \
        || { show_log "$state/build.log"; fail "gateway build"; }
    (umask 022 && cd "$repo/samples/request-signing/node" && npm ci --silent)

    say "啟動後端（compose 專案 ${project}，第一次要建映像檔）"
    touch "$state/compose-started"
    (umask 022 && compose up -d --build api) >"$state/compose.log" 2>&1 \
        || { show_log "$state/compose.log"; fail "compose up"; }
    wait_http "$api/api/v1/scopes"

    say "建立租戶、Consumer 與金鑰"
    local expires_at
    admin_token=$(jwt PlatformAdmin)
    create_tenant_consumer "sandbox-$(date +%s)" sandbox-client
    require_signature orders:read orders:write
    expires_at=$(days_from_now 30)
    signature_key_id=$(create_signature_key "$state/signing.pem" sandbox-signature "$expires_at")
    bearer_key_id=$(create_bearer_key sandbox-bearer "$state/bearer.key" "$expires_at")
    save tenant_id consumer_id signature_key_id bearer_key_id
    write_tokens || fail "無法簽發權杖"

    say "啟動假的業務 API 與參考 Gateway"
    start_upstream "$state/upstream.log"
    start_gateway "$state/gateway/RequestSigning.Gateway.dll" "$state/gateway.log" "${routes[@]}"
    wait_started gateway "$gateway/" "$gateway_pid" "$state/gateway.log"
    wait_started upstream "http://127.0.0.1:$upstream_port/" "$upstream_pid" "$state/upstream.log"
    record_pid gateway "$gateway_pid"
    record_pid upstream "$upstream_pid"

    nohup bash "$here/sandbox.sh" _refresh >"$state/refresher.log" 2>&1 </dev/null &
    for port in $(seq 1 50); do
        alive refresher && break
        sleep 0.2
    done
    alive refresher || { show_log "$state/refresher.log"; fail "權杖更新程序沒有啟動"; }

    rm -rf "$work"
    touch "$state/ready"
    up_done=1
    say "環境就緒（$((SECONDS - started)) 秒）"
    summary
}

# create_bearer_key <名稱> <原始金鑰輸出路徑> <到期時間>：印出 keyId
create_bearer_key() {
    local created
    created=$(admin_api POST "/api/v1/tenants/$tenant_id/consumers/$consumer_id/keys" \
        "{\"name\":\"$1\",\"environment\":\"Sandbox\",\"scopes\":[\"payments:read\"],\"expiresAt\":\"$3\",\"credentialType\":\"Bearer\"}") \
        || return 1
    printf '%s' "$created" | json_field rawKey >"$2"
    printf '%s' "$created" | json_field keyId
}

status() {
    if [[ ! -f "$state/env" ]]; then
        say "沒有啟動中的環境"
        return 1
    fi
    load_env
    local broken=0 name
    [[ -f "$state/ready" ]] || { say "啟動未完成"; broken=1; }
    if curl -s -o /dev/null --max-time 5 "$api/api/v1/scopes"; then
        say "後端        執行中  ${api}（compose 專案 ${project}）"
    else
        say "後端        沒有回應  $api"
        broken=1
    fi
    for name in gateway upstream refresher; do
        if alive "$name"; then
            say "$name  執行中  pid $(recorded_pid "$name")"
        else
            say "$name  已停止"
            broken=1
        fi
    done
    if [[ -f "$state/tokens-at" ]]; then
        say "權杖剩餘 $((($(cat "$state/tokens-at") + 3600 - $(date +%s)) / 60)) 分鐘"
    fi
    [[ "$broken" == 0 ]] || say "環境不完整；執行 down 再 up"
    return "$broken"
}

# expect <項目> <狀態碼> <errorCode 或 -> <"狀態碼 本文">
expect() {
    local got="${4%% *}" code mark=ok
    code=$(printf '%s' "${4#* }" | node -e '
let d = "";
process.stdin.on("data", (c) => (d += c)).on("end", () => {
  try { console.log(JSON.parse(d).errorCode ?? "-"); } catch { console.log("-"); }
});')
    if [[ "$got" != "$2" || "$code" != "$3" ]]; then
        mark=FAIL
        failures=$((failures + 1))
    fi
    local want="$2" actual="$got"
    [[ "$3" == - ]] || want="$2 $3"
    [[ "$code" == - ]] || actual="$got $code"
    say "$(printf '%-4s' "$mark") ${1}：預期 ${want}，實際 ${actual}"
}

check() {
    [[ -f "$state/ready" ]] || fail "沒有就緒的環境，先執行 up"
    load_env
    alive gateway && alive upstream || fail "Gateway 或業務 API 已停止；執行 down 再 up"
    write_tokens || fail "權杖換新失敗"

    work=$(mktemp -d "$state/check.XXXXXX")
    temp_key_id=""
    trap check_cleanup EXIT
    admin_token=$(jwt PlatformAdmin)
    failures=0

    local signing=(--key-id "$signature_key_id" --key "$state/signing.pem")
    sign() {
        node "$repo/samples/request-signing/node/cli.mjs" sign "$@" "${signing[@]}"
    }

    printf '%s' '{"item":"book","qty":1}' >"$work/body.json"
    printf '%s' '{"item":"book","qty":9}' >"$work/tampered.json"

    sign --url "$gateway/orders" --method POST --body-file "$work/body.json" >"$work/headers"
    expect "簽章請求" 200 - "$(raw "$work/headers" POST /orders "$work/body.json")"
    expect "原樣重送" 401 SIGNATURE_REPLAYED "$(raw "$work/headers" POST /orders "$work/body.json")"

    sign --url "$gateway/orders" --method POST --body-file "$work/body.json" >"$work/headers"
    expect "竄改內容" 401 CONTENT_DIGEST_MISMATCH "$(raw "$work/headers" POST /orders "$work/tampered.json")"

    echo "Authorization: Bearer $(cat "$state/bearer.key")" >"$work/headers"
    expect "Bearer 金鑰" 200 - "$(raw "$work/headers" GET /payments/1)"

    sign --url "$gateway/payments/1" >"$work/headers"
    expect "金鑰沒有這個 scope" 403 SCOPE_INSUFFICIENT "$(raw "$work/headers" GET /payments/1)"

    temp_key_id=$(create_bearer_key "sandbox-check-$(date +%s)-$$" "$work/temp.key" "$(days_from_now 1)")
    echo "Authorization: Bearer $(cat "$work/temp.key")" >"$work/headers"
    expect "臨時金鑰撤銷前" 200 - "$(raw "$work/headers" GET /payments/1)"
    revoke_temp_key
    expect "臨時金鑰撤銷後" 401 KEY_REVOKED "$(raw "$work/headers" GET /payments/1)"

    [[ "$failures" == 0 ]] || fail "$failures 項不符；Gateway 紀錄在 $state/gateway.log"
    say "全部符合預期"
}

revoke_temp_key() {
    admin_api POST "/api/v1/tenants/$tenant_id/keys/$temp_key_id/revoke" '{"reason":"sandbox check"}' >/dev/null
    temp_key_id=""
}

check_cleanup() {
    # 中途失敗也撤銷臨時金鑰，免得累積到金鑰數上限。
    [[ -z "$temp_key_id" ]] || (revoke_temp_key) || true
    rm -rf "$work"
}

down() {
    if [[ ! -f "$state/env" ]]; then
        rm -rf "$state"
        say "沒有啟動中的環境，什麼都沒做"
        return 0
    fi
    load_env
    stop_recorded refresher
    stop_recorded gateway
    stop_recorded upstream
    if [[ -f "$state/compose-started" ]]; then
        compose down -v || fail "compose 清除失敗，狀態保留在 ${state}；排除原因後再執行 down"
    fi
    rm -rf "$state"
    say "已清除"
}

case "${1:-}" in
    up) up ;;
    status) status ;;
    check) check ;;
    down) down ;;
    _refresh) refresh_loop ;;
    *)
        echo "usage: sandbox.sh up|status|check|down" >&2
        exit 2
        ;;
esac
