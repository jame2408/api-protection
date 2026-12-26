#!/usr/bin/env bash
# 壓力與負載測試入口（方法與判讀見 docs/performance.md）。自建自清，失敗也清理。
#
#   perf/run.sh <scenario[,scenario...]> [--replicas N] [--profile k8s|host] [--repeat N] [--label NAME] [--diagnose] [--short]
#
# scenario: smoke load breakpoint lb spike overload soak dependency control-plane console cost gate scale allocations maintenance
# 環境變數: CAPACITY（breakpoint 量到的上限）、MIX（mixed|bearer|signature）、START、FACTOR、STEPS、
#   STEADY、ADMIN_RATE、EXPORT_RATE、CONSOLE_RATE、SOAK_SECONDS、KEEP=1（保留環境）、SKIP_BUILD=1、
#   PERF_KEYS、PERF_TENANTS、PERF_AUDIT、PERF_LB_PORT、PERF_SIGNER_PORT、PERF_PG_SHARED_BUFFERS、MAINTENANCE_CONTROL
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project=apikeymgmt-perf

usage() {
    sed -n '2,9p' "${BASH_SOURCE[0]}" >&2
    exit 2
}

[[ $# -ge 1 ]] || usage
IFS=, read -r -a scenarios <<<"$1"
shift
replicas=1
profile=k8s
repeat=1
label=""
diagnose=0
short=0
while [[ $# -gt 0 ]]; do
    case "$1" in
        --replicas) replicas="$2"; shift 2 ;;
        --profile) profile="$2"; shift 2 ;;
        --repeat) repeat="$2"; shift 2 ;;
        --label) label="$2"; shift 2 ;;
        --diagnose) diagnose=1; shift ;;
        --short) short=1; shift ;;
        *) usage ;;
    esac
done
for scenario in "${scenarios[@]}"; do
    case "$scenario" in
        smoke | load | breakpoint | lb | spike | overload | soak | dependency | control-plane | console | cost | gate | scale | allocations | maintenance) ;;
        *) usage ;;
    esac
done
includes() {
    [[ " ${scenarios[*]} " == *" $1 "* ]]
}
[[ "$profile" == k8s || "$profile" == host ]] || usage
[[ "$replicas" =~ ^[1-9]$ && "$repeat" =~ ^[1-9][0-9]*$ ]] || usage
first="${scenarios[0]}"
[[ ${#scenarios[@]} -eq 1 ]] || first=suite
[[ -n "$label" ]] || label="$(date +%Y%m%d-%H%M%S)-$first-$profile-r$replicas"
[[ "$label" =~ ^[A-Za-z0-9._-]+$ ]] || usage
[[ "$diagnose" == 0 ]] || label="$label-diagnose"

cpus=$(docker info --format '{{.NCPU}}')
if [[ "$cpus" -lt 16 && -z "${PERF_CPUSET_LOAD:-}" ]]; then
    echo "run.sh: 預設 CPU 分配需要 Docker 有 16 核（目前 $cpus）；以 PERF_CPUSET_* 覆寫。" >&2
    exit 1
fi

# 機密每次隨機產生，只在行程環境內。
PERF_DB_PASSWORD=$(openssl rand -hex 16)
PERF_PEPPER=$(openssl rand -base64 32)
PERF_JWT_KEY=$(openssl rand -base64 32)
PERF_UID=$(id -u)
export PERF_DB_PASSWORD PERF_PEPPER PERF_JWT_KEY PERF_UID

if [[ "$profile" == host ]]; then
    # 受測端全部不設限、共用 0-11；產生器與簽署器固定在 12-15。
    export PERF_API_CPUS=0 PERF_API_MEM=0 PERF_PG_CPUS=0 PERF_PG_MEM=0 PERF_REDIS_CPUS=0 PERF_REDIS_MEM=0
    export PERF_RABBIT_CPUS=0 PERF_RABBIT_MEM=0 PERF_LB_CPUS=0 PERF_WEB_CPUS=0 PERF_WEB_MEM=0
    export PERF_CPUSET_API=0-11 PERF_CPUSET_POSTGRES=0-11 PERF_CPUSET_REDIS=0-11 PERF_CPUSET_RABBIT=0-11
    export PERF_CPUSET_LB=0-11
fi
results="$root/results/$label"
export PERF_OUT_DIR="$results"
mkdir -p "$results"

compose() {
    docker compose -f "$root/docker-compose.perf.yml" --profile load --profile console "$@"
}

observer=""
helper=""
stop_helpers() {
    if [[ -n "$helper" ]]; then
        kill "$helper" 2>/dev/null || true
        wait "$helper" 2>/dev/null || true
        helper=""
    fi
    if [[ -n "$observer" ]]; then
        kill "$observer" 2>/dev/null || true
        wait "$observer" 2>/dev/null || true
        observer=""
    fi
}

cleanup() {
    stop_helpers
    local leftover
    leftover=$(docker ps -aq --filter "name=$project-diag-")
    # shellcheck disable=SC2086
    [[ -z "$leftover" ]] || docker rm -f $leftover >/dev/null
    if [[ "${KEEP:-0}" == 1 ]]; then
        echo "run.sh: KEEP=1，環境保留；清除：docker compose -p $project down -v --remove-orphans"
    else
        compose down -v --remove-orphans >/dev/null 2>&1 || true
        rm -rf "$root/results/data"
    fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM

build() {
    [[ "${SKIP_BUILD:-0}" == 1 ]] && return 0
    local services="seed api" quiet=-q
    # CI 上印出每一步的時間。
    [[ -z "${CI:-}" ]] || quiet="--progress=plain"
    ! includes console || services="$services web"
    if [[ "$diagnose" == 1 ]] || includes cost || includes allocations; then services="$services diag"; fi
    # shellcheck disable=SC2086
    compose build $quiet $services
}

start_stack() {
    compose down -v --remove-orphans >/dev/null 2>&1 || true
    rm -rf "$root/results/data"
    mkdir -p "$root/results/data"
    compose up -d --wait postgres redis rabbitmq
    compose run --rm -T migrate
    compose run --rm -T seed
    compose exec -T postgres psql -U postgres -d apikeymgmt -q -c 'CREATE EXTENSION IF NOT EXISTS pg_stat_statements'
    compose up -d signer
}

wait_http() {
    local url="$1" i
    for ((i = 0; i < 90; i++)); do
        curl -fsS -m 2 -o /dev/null "$url" 2>/dev/null && return 0
        sleep 1
    done
    echo "run.sh: $url 未就緒" >&2
    compose logs --tail 50 api >&2
    return 1
}

# 每次量測前回到相同起點：API 重啟、Redis 清空、nonce 與統計歸零。
start_api() {
    local n="$1"
    compose rm -sf lb api >/dev/null 2>&1
    compose exec -T redis redis-cli flushall >/dev/null
    compose exec -T postgres psql -U postgres -d apikeymgmt -q -c \
        'TRUNCATE "SignatureNonces", "UsageMinuteBuckets", "ApiKeyUsage"' -c 'CHECKPOINT' \
        -c 'SELECT pg_stat_statements_reset()' -c 'SELECT pg_stat_reset()' -o /dev/null
    compose up -d --no-deps --scale "api=$n" api
    local id i
    for id in $(compose ps -q api); do
        for ((i = 0; i < 90; i++)); do
            docker logs "$id" 2>&1 | grep 'Application started' >/dev/null && break
            sleep 1
        done
    done
    # 副本都起來後才啟動 LB，upstream 才會解析到全部位址。
    compose up -d --no-deps lb
    wait_http "http://127.0.0.1:${PERF_LB_PORT:-18880}/health/ready"
    wait_http "http://127.0.0.1:${PERF_SIGNER_PORT:-18881}/health"
    if [[ "$scenario" == console ]]; then
        compose up -d --no-deps web
        for ((i = 0; i < 60; i++)); do
            compose exec -T web wget -qO /dev/null http://127.0.0.1:3000/api/health 2>/dev/null && break
            sleep 1
        done
    fi
}

# 依 k6/plan.js 的階段秒數停啟相依服務。時間是從 k6 開始送流量起算的絕對秒數，
# 停啟本身花的時間不會讓後面的步驟往後漂移。
dependency_schedule() {
    local begin=$SECONDS
    at() {
        local wait=$(($1 - (SECONDS - begin)))
        ((wait <= 0)) || sleep "$wait"
        compose "$2" "$3"
    }
    if [[ "$short" == 1 ]]; then
        # 縮短版只跑到前幾個階段：停啟 Redis 一次證明機制可用。
        at 4 stop redis
        at 6 start redis
        return 0
    fi
    at 50 stop redis
    at 70 start redis
    at 110 stop rabbitmq
    at 130 start rabbitmq
    at 170 stop postgres
    at 190 start postgres
}

wait_k6_start() {
    local log="$1" i
    for ((i = 0; i < 120; i++)); do
        grep -q 'running (' "$log" 2>/dev/null && return 0
        sleep 0.5
    done
}

run_once() {
    local out="$1" n="$2" since exit_code=0 interval=5
    mkdir -p "$out"
    # cost 量單一請求：關背景工作、開診斷。其他情境只有 --diagnose 才開。
    export PERF_BACKGROUND_JOBS=true PERF_DIAGNOSTICS="$diagnose"
    if [[ "$scenario" == cost ]]; then
        export PERF_BACKGROUND_JOBS=false PERF_DIAGNOSTICS=1
        n=1
    fi
    [[ "$scenario" != allocations ]] || export PERF_DIAGNOSTICS=1
    export PERF_OUT_DIR="$out"
    if [[ "$scenario" == maintenance ]]; then
        # 一天與一小時一輪的工作改短，讓它們落在量測期間；沒有通知管道時金鑰掃描不執行。
        printf '%s\n' 'BackgroundJobs__RetentionInterval=00:01:00' 'BackgroundJobs__KeyNoticeInterval=00:00:20' \
            'Notifications__WebhookUrl=http://lb:8080/perf/lb-probe' >"$out/api.env"
        export PERF_API_ENV_FILE="$out/api.env"
    fi
    start_api "$n"
    if [[ "$scenario" == maintenance ]]; then
        # MAINTENANCE_CONTROL=1：同樣的流量但沒有東西可清，用來分辨變慢是不是清理造成的。
        [[ "${MAINTENANCE_CONTROL:-0}" == 1 ]] ||
            compose exec -T postgres psql -U postgres -d apikeymgmt -v ON_ERROR_STOP=1 <"$root/lib/maintenance.sql"
        # 剛塞進去的資料先落盤，量到的才是清理本身，不是準備資料留下的寫入。
        compose exec -T postgres psql -U postgres -d apikeymgmt -q -c 'CHECKPOINT'
        # 直接呼叫 docker 而不是 compose()：背景跑函式時 kill 只結束 subshell，取樣會一路寫到下一輪。
        docker compose -f "$root/docker-compose.perf.yml" exec -T postgres \
            psql -U postgres -d apikeymgmt -XAt <"$root/lib/waits.sql" >"$out/waits.txt" 2>/dev/null &
        helper=$!
    fi
    python3 -I "$root/lib/perf.py" env "$out" "$profile" "$n" "$diagnose"

    if [[ "$scenario" == cost ]]; then
        python3 -I "$root/lib/perf.py" cost "$out" "${COST_REQUESTS:-2000}" "${COST_WINDOW:-40}" || failed=1
        python3 -I "$root/lib/perf.py" pg-report "$out"
        return 0
    fi

    since=$(date -u +%Y-%m-%dT%H:%M:%SZ)
    [[ "$diagnose" == 0 ]] || interval=1
    python3 -I "$root/lib/perf.py" observe "$out" "$interval" &
    observer=$!

    local args=(-e "SCENARIO=$scenario" -e "SHORT=$short") name
    for name in CAPACITY MIX START FACTOR STEPS STEP_SECONDS STEADY ADMIN_RATE EXPORT_RATE CONSOLE_RATE SOAK_SECONDS; do
        [[ -z "${!name:-}" ]] || args+=(-e "$name=${!name}")
    done

    : >"$out/k6.log"
    if [[ "$scenario" == dependency || "$scenario" == allocations || "$diagnose" == 1 ]]; then
        (
            wait_k6_start "$out/k6.log"
            if [[ "$diagnose" == 1 ]]; then
                # 暖身之後的穩態取樣；短版只取幾秒。
                if [[ "$short" == 1 ]]; then
                    python3 -I "$root/lib/perf.py" diag "$out" 1 5 &
                else
                    python3 -I "$root/lib/perf.py" diag "$out" "${DIAG_AT:-30}" 30 &
                fi
            fi
            [[ "$scenario" != dependency ]] || dependency_schedule
            [[ "$scenario" != allocations ]] || python3 -I "$root/lib/perf.py" allocations "$out" 30 60
            wait
        ) >"$out/helper.log" 2>&1 &
        helper=$!
    fi

    compose run --rm -T --no-deps k6 run "${args[@]}" /scripts/main.js 2>&1 | tee "$out/k6.log" || exit_code=$?

    if [[ -n "$helper" && "$scenario" != maintenance ]]; then
        wait "$helper" || echo "run.sh: 輔助程序失敗，見 $out/helper.log" >&2
        helper=""
    fi
    # 讓遙測與 outbox 有時間落盤後再收尾。
    sleep 3
    stop_helpers
    if [[ "$scenario" == maintenance ]]; then
        # 證明清理真的在量測期間進行：remaining 要明顯少於放進去的 100 萬筆。同一天只留一筆清除紀錄，
        # --repeat 的第二輪起 purge_started、purged 仍是第一輪的；keys_notified 也是累計。
        compose exec -T postgres psql -U postgres -d apikeymgmt -c \
            "SELECT \"OccurredAt\" AS purge_started, \"SnapshotAfter\" ->> 'count' AS purged,
                (SELECT count(*) FROM \"AuditEntries\" WHERE \"OccurredAt\" < now() - interval '1096 days') AS remaining,
                (SELECT count(*) FROM \"KeyNotices\") AS keys_notified
             FROM \"AuditEntries\" WHERE \"Action\" = 'AUDIT_PURGED'" | tee "$out/maintenance.txt"
        compose logs --no-log-prefix --since "$since" postgres 2>&1 | grep -i checkpoint >>"$out/maintenance.txt" || true
        unset PERF_API_ENV_FILE
    fi
    python3 -I "$root/lib/perf.py" api-log "$out" "$since"
    python3 -I "$root/lib/perf.py" pg-report "$out"
    python3 -I "$root/lib/perf.py" summarize "$out" "$exit_code"
    [[ "$exit_code" == 0 ]] || failed=$exit_code
}

failed=0
build
start_stack
base_start="${START:-}"
for entry in "${scenarios[@]}"; do
    scenario="$entry"
    base="$results"
    [[ ${#scenarios[@]} -eq 1 ]] || base="$results/$entry"
    if [[ "$entry" == scale ]]; then
        scenario=breakpoint
        for n in 1 2 4; do
            START=$((${base_start:-100} * n))
            for ((r = 1; r <= repeat; r++)); do
                run_once "$base/replicas-$n/run-$r" "$n"
            done
        done
        START="$base_start"
    else
        for ((r = 1; r <= repeat; r++)); do
            run_once "$base/run-$r" "$replicas"
        done
    fi
done

echo "run.sh: 結果在 $results"
exit "$failed"
