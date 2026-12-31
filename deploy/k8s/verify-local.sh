#!/usr/bin/env bash
# verify-local.sh — 在拋棄式 kind 叢集上實測 deploy/k8s（docs/operations.md「本機叢集驗證」）。
#
#   bash deploy/k8s/verify-local.sh                 # 建叢集、跑全部檢查、刪叢集
#   KEEP=1 bash deploy/k8s/verify-local.sh          # 結束後保留叢集
#   WORKDIR=<dir> bash deploy/k8s/verify-local.sh check_pdb ...   # 對保留的叢集重跑指定步驟
#
# 環境變數：KIND（kind 執行檔）、CLUSTER、WORKDIR、KEEP、SKIP_BUILD。
# 只用 WORKDIR 內自己的 kubeconfig，不讀寫 ~/.kube/config。
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/../.."

KIND="${KIND:-kind}"
CLUSTER="${CLUSTER:-apikeymgmt-k}"
WORKDIR="${WORKDIR:-$(mktemp -d)}"
KUBECONFIG_FILE="$WORKDIR/kubeconfig"
NODE_IMAGE="kindest/node:v1.34.11@sha256:44e222ee2132dab25ff87301682f89eb82c7880ea3a1bf543bfe9708fd08d67d"
CURL_IMAGE="curlimages/curl:8.17.0"
# kind 內建的 CNI 在 Pod 汰換時會丟掉受 NetworkPolicy 保護的新連線（實測），改用 Calico。
CALICO_URL=https://raw.githubusercontent.com/projectcalico/calico/v3.33.1/manifests/calico.yaml
CALICO_SHA256=3368e62807b949438842e31f46c9b6df741731b4c755d0a622dd062b2cb20495
APP_IMAGES="apikeymgmt/api:local apikeymgmt/migrations:local apikeymgmt/web:local"
DEPENDENCY_IMAGES="postgres:17-alpine rabbitmq:4-alpine redis:7-alpine $CURL_IMAGE"
# 先在本機拉好再匯入節點：節點各自從 registry 拉會慢到讓 rollout 逾時。
CNI_IMAGES="quay.io/calico/calico:v3.33.1 quay.io/calico/node:v3.33.1 quay.io/calico/third-party-cni-plugins:v3.33.1"
NS=apikeymgmt
OVERLAY=deploy/k8s/overlays/local
WORKER1="$CLUSTER-worker"
WORKER2="$CLUSTER-worker2"
API_PODS="app.kubernetes.io/component=api"
# 測試用的 Pod 放在 control-plane，drain worker 時不受影響。
ON_CONTROL_PLANE='"nodeSelector":{"node-role.kubernetes.io/control-plane":""},"tolerations":[{"key":"node-role.kubernetes.io/control-plane","effect":"NoSchedule"}]'

kube() { kubectl --kubeconfig "$KUBECONFIG_FILE" "$@"; }
kc() { kube -n "$NS" "$@"; }
say() { printf '\n== %s\n' "$*"; }
die() { echo "verify-local.sh: $*" >&2; exit 1; }
json() { python3 -I -c 'import json,sys; print(json.load(sys.stdin)[sys.argv[1]])' "$1"; }

wait_rollouts() {
    kc rollout status deployment/apikeymgmt-api --timeout=240s
    kc rollout status deployment/apikeymgmt-web --timeout=180s
}

# ---- 叢集與部署 ----

create_cluster() {
    say "建立 kind 叢集 ${CLUSTER}（kubeconfig: ${KUBECONFIG_FILE}）"
    if "$KIND" get clusters 2>/dev/null | grep -qx "$CLUSTER"; then
        die "叢集 $CLUSTER 已存在，不覆蓋也不刪除"
    fi
    printf '%s\n' 'kind: Cluster' 'apiVersion: kind.x-k8s.io/v1alpha4' 'nodes:' \
        '  - role: control-plane' '  - role: worker' '  - role: worker' \
        'networking:' '  disableDefaultCNI: true' '  podSubnet: 10.244.0.0/16' > "$WORKDIR/kind.yaml"
    touch "$WORKDIR/owned"
    "$KIND" create cluster --name "$CLUSTER" --image "$NODE_IMAGE" \
        --config "$WORKDIR/kind.yaml" --kubeconfig "$KUBECONFIG_FILE"
}

install_cni() {
    say "安裝 Calico"
    # 同一個 WORKDIR 已有檔案就不重抓（下載站暫時故障時可自行放入）；內容一律驗雜湊。
    [[ -s "$WORKDIR/calico.yaml" ]] || curl -fsSL --retry 5 -o "$WORKDIR/calico.yaml" "$CALICO_URL"
    echo "$CALICO_SHA256  $WORKDIR/calico.yaml" | shasum -a 256 -c -
    kube apply -f "$WORKDIR/calico.yaml" >/dev/null
    kube -n kube-system rollout status daemonset/calico-node --timeout=420s
    kube wait --for=condition=Ready node --all --timeout=180s
}

build_images() {
    if [[ -z "${SKIP_BUILD:-}" ]]; then
        say "建置 image"
        docker build -q -f backend/Dockerfile --target api -t apikeymgmt/api:local .
        docker build -q -f backend/Dockerfile --target migrations -t apikeymgmt/migrations:local .
        docker build -q -t apikeymgmt/web:local frontend
    fi
    local image
    for image in $DEPENDENCY_IMAGES $CNI_IMAGES; do
        docker image inspect "$image" >/dev/null 2>&1 || docker pull -q "$image"
    done
}

load_images() {
    say "載入 image 到節點"
    local image node
    for image in $APP_IMAGES $DEPENDENCY_IMAGES $CNI_IMAGES; do
        # 直接匯入單一平台的存檔：Docker 的 containerd image store 下，kind load 可能因缺少其他平台的內容而失敗。
        docker save "$image" -o "$WORKDIR/image.tar"
        for node in $("$KIND" get nodes --name "$CLUSTER"); do
            docker exec -i "$node" ctr --namespace=k8s.io images import --digests - < "$WORKDIR/image.tar" >/dev/null
        done
    done
    rm -f "$WORKDIR/image.tar"
}

# 機密每次隨機產生，只寫在 WORKDIR（ADR-034：deploy/ 不含機密值）。
create_secrets() {
    say "建立拋棄式機密"
    (
        umask 077
        {
            echo "PG_SUPER=$(openssl rand -hex 16)"
            echo "PG_OWNER=$(openssl rand -hex 16)"
            echo "PG_APP=$(openssl rand -hex 16)"
            echo "RABBIT=$(openssl rand -hex 16)"
            echo "REDIS=$(openssl rand -hex 16)"
            echo "PEPPER=$(openssl rand -base64 32)"
            echo "SIGNING_KEY=$(openssl rand -base64 32)"
            echo "SESSION=$(openssl rand -hex 32)"
        } > "$WORKDIR/secrets.env"
    )
    load_env secrets.env
    secret local-dependencies "postgres=$PG_SUPER" "owner=$PG_OWNER" "app=$PG_APP" \
        "rabbitmq=$RABBIT" "redis=$REDIS"
    secret apikeymgmt-api \
        "ConnectionStrings__Default=Host=postgres;Database=apikeymgmt;Username=apikeymgmt_app;Password=$PG_APP" \
        "Redis__ConnectionString=redis:6379,password=$REDIS" \
        "RabbitMq__Host=amqp://apikeymgmt:$RABBIT@rabbitmq:5672/?heartbeat=10" \
        "ApiKeyHashing__Pepper=$PEPPER" \
        "Jwt__SigningKey=$SIGNING_KEY"
    secret apikeymgmt-migration \
        "ConnectionStrings__Default=Host=postgres;Database=apikeymgmt;Username=apikeymgmt_owner;Password=$PG_OWNER"
    secret apikeymgmt-web "NUXT_SESSION_PASSWORD=$SESSION"
}

secret() {
    local name="$1" pair args=()
    shift
    for pair in "$@"; do args+=("--from-literal=$pair"); done
    kc create secret generic "$name" "${args[@]}"
}

# load_env <檔名>：匯入 WORKDIR 內的 KEY=value 檔。
load_env() {
    local line
    while IFS= read -r line; do
        export "${line%%=*}=${line#*=}"
    done < "$WORKDIR/$1"
}

deploy() {
    say "部署相依服務"
    kc apply -f "$OVERLAY/namespace.yaml"
    create_secrets
    kc apply -k "$OVERLAY" -l app.kubernetes.io/component=dependency
    kc rollout status statefulset/postgres --timeout=180s
    kc rollout status deployment/rabbitmq --timeout=180s
    kc rollout status deployment/redis --timeout=120s

    say "migration Job（擁有者帳號）"
    kc apply -k "$OVERLAY" -l app.kubernetes.io/component=migration
    kc wait --for=condition=complete --timeout=5m job/apikeymgmt-migration
    kc logs job/apikeymgmt-migration --tail=3

    say "部署 API 與管理介面"
    kc apply -k "$OVERLAY"
    wait_rollouts
    kc get pods -o wide
}

start_client() {
    kc run k-client --image="$CURL_IMAGE" --labels=apikeymgmt/api-client=true \
        --overrides="{\"spec\":{$ON_CONTROL_PLANE}}" \
        --command -- sleep 86400
    kc wait --for=condition=Ready pod/k-client --timeout=60s
}

# ---- 呼叫 API ----

base64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }

# mint <role> [tenantId]
mint() {
    local claims header payload signature key_hex
    load_env secrets.env
    claims="\"sub\":\"verify-$1\",\"role\":\"$1\",\"iat\":$(date +%s),\"exp\":$(($(date +%s) + 3600))"
    [[ -z "${2:-}" ]] || claims="$claims,\"tenantId\":\"$2\""
    key_hex=$(printf '%s' "$SIGNING_KEY" | openssl base64 -d -A | od -An -v -tx1 | tr -d ' \n')
    header=$(printf '%s' '{"alg":"HS256","typ":"JWT"}' | base64url)
    payload=$(printf '{%s}' "$claims" | base64url)
    signature=$(printf '%s.%s' "$header" "$payload" \
        | openssl dgst -sha256 -mac HMAC -macopt "hexkey:$key_hex" -binary | base64url)
    printf '%s.%s.%s' "$header" "$payload" "$signature"
}

# 啟用 api-tls 之後改成 https 與測試 CA。
API_URL=http://apikeymgmt-api:8080
CA_OPTS=""

# api <method> <path> <token> [body]
api() {
    # shellcheck disable=SC2086
    kc exec k-client -- curl -sS --fail-with-body -m 10 $CA_OPTS -X "$1" "$API_URL$2" \
        -H "Authorization: Bearer $3" -H 'Content-Type: application/json' ${4:+-d "$4"}
}

# create_key <name> <有效秒數> [scope] [環境]：回應 JSON
create_key() {
    local expires
    expires=$(python3 -I -c 'import datetime,sys; print((datetime.datetime.now(datetime.timezone.utc)+datetime.timedelta(seconds=int(sys.argv[1]))).strftime("%Y-%m-%dT%H:%M:%SZ"))' "$2")
    api POST "/api/v1/tenants/$TENANT/consumers/$CONSUMER/keys" "$(mint PlatformAdmin)" \
        "{\"name\":\"$1\",\"environment\":\"${4:-Sandbox}\",\"scopes\":[\"${3:-orders:read}\"],\"expiresAt\":\"$expires\"}"
}

seed() {
    say "建立租戶、Consumer 與金鑰"
    local admin raw
    admin=$(mint PlatformAdmin)
    TENANT=$(api POST /api/v1/admin/tenants "$admin" '{"name":"Verify"}' | json tenantId)
    CONSUMER=$(api POST "/api/v1/tenants/$TENANT/consumers" "$admin" '{"name":"verify-consumer"}' | json consumerId)
    raw=$(create_key long-lived 86400 | json rawKey)
    printf 'TENANT=%s\nCONSUMER=%s\n' "$TENANT" "$CONSUMER" > "$WORKDIR/state.env"

    mint KeyValidator | kc exec -i k-client -- sh -c 'cat > /tmp/token'
    printf '{"apiKey":"%s","sourceIp":"203.0.113.42","requestedScope":"orders:read","environment":"Sandbox"}' "$raw" \
        | kc exec -i k-client -- sh -c 'cat > /tmp/body'
    kc exec -i k-client -- sh -c 'cat > /tmp/load-validate.sh' < "$OVERLAY/load-validate.sh"
    expect_valid
}

validate_once() {
    kc exec k-client -- sh -c 'curl -sS -m 5 -X POST http://apikeymgmt-api:8080/api/internal/v1/validate-key -H "Authorization: Bearer $(cat /tmp/token)" -H "Content-Type: application/json" -d @/tmp/body'
}

expect_valid() {
    local reply
    reply=$(validate_once) || die "validate-key 呼叫失敗"
    echo "validate-key: ${reply:0:60}..."
    [[ "$reply" == *'"valid":true'* ]] || die "validate-key 未回 valid"
}

psql_super() {
    kc exec postgres-0 -- psql -U postgres -d apikeymgmt -v ON_ERROR_STOP=1 -At -F ' | ' -c "$1"
}

ready_api_endpoints() {
    kc get endpointslices -l kubernetes.io/service-name=apikeymgmt-api \
        -o jsonpath='{range .items[*].endpoints[?(@.conditions.ready==true)]}{.addresses[0]}{"\n"}{end}' \
        | grep -c . || true
}

# ---- 檢查 ----

check_baseline() {
    say "migration 完成、副本就緒"
    kc get job apikeymgmt-migration
    kc get deployment apikeymgmt-api apikeymgmt-web
    [[ "$(kc get deployment apikeymgmt-api -o jsonpath='{.status.readyReplicas}')" == 2 ]] || die "API 未達 2 個就緒副本"
    [[ "$(ready_api_endpoints)" == 2 ]] || die "Service 端點數不是 2"
    # 兩個空的 worker 上排程器應分開放；分散只是偏好，drain 過的叢集單獨重跑這一步可能不成立。
    local component
    kc get pods -o wide -l app.kubernetes.io/name=apikeymgmt
    for component in api web; do
        [[ "$(kc get pods -l "app.kubernetes.io/component=$component" \
            -o jsonpath='{range .items[*]}{.spec.nodeName}{"\n"}{end}' | sort -u | grep -c .)" == 2 ]] \
            || die "兩個 ${component} Pod 在同一個節點"
    done
}

check_web() {
    say "管理介面：登入後經 BFF 呼叫 API"
    local token reply
    token=$(mint PlatformAdmin)
    reply=$(kc exec k-client -- curl -sS -m 10 -i http://apikeymgmt-web:3000/api/auth/login \
        -H 'Origin: http://apikeymgmt-web:3000' -H 'Content-Type: application/json' -d "{\"token\":\"$token\"}")
    echo "$reply" | grep -E '^HTTP|"user"'
    echo "$reply" | grep -q '^HTTP/1.1 200' || die "管理介面登入失敗"
}

check_logs() {
    say "日誌沒有原生函式庫載入失敗"
    local found
    found=$({ kc logs -l "$API_PODS" --tail=-1; kc logs job/apikeymgmt-migration; } | grep -c "Cannot load library" || true)
    echo "Cannot load library: $found 行"
    [[ "$found" == 0 ]] || die "日誌出現函式庫載入失敗"
}

check_least_privilege() {
    say "執行期帳號最小權限"
    echo "API 連線使用的帳號："
    psql_super "SELECT DISTINCT usename FROM pg_stat_activity WHERE datname='apikeymgmt' AND client_addr IS NOT NULL AND usename <> 'postgres'"
    [[ "$(psql_super "SELECT count(*) FROM pg_tables WHERE schemaname='public' AND tableowner='apikeymgmt_app'")" == 0 ]] \
        || die "執行期帳號擁有資料表"
    [[ "$(psql_super "SELECT rolsuper OR rolcreatedb OR rolcreaterole FROM pg_roles WHERE rolname='apikeymgmt_app'")" == f ]] \
        || die "執行期帳號權限過大"
    # 稽核表要有資料，列層級的 trigger 才會觸發。
    local sql output attempt
    for attempt in $(seq 1 30); do
        [[ "$(psql_super 'SELECT count(*) FROM "AuditEntries"')" == 0 ]] || break
        sleep 2
    done
    [[ "$(psql_super 'SELECT count(*) FROM "AuditEntries"')" != 0 ]] || die "稽核表沒有資料"
    for sql in 'TRUNCATE "AuditEntries"' 'UPDATE "AuditEntries" SET "ActorId" = $$x$$' 'DELETE FROM "AuditEntries"' \
        'SELECT purge_audit_entries(now())' \
        'ALTER TABLE "AuditEntries" DISABLE TRIGGER ALL' 'CREATE TABLE forbidden (id int)'; do
        if output=$(kc exec postgres-0 -- sh -c 'PGPASSWORD="$APP_PASSWORD" psql -h 127.0.0.1 -U apikeymgmt_app -d apikeymgmt -v ON_ERROR_STOP=1 -c "$0"' "$sql" 2>&1); then
            die "執行期帳號不應能執行：$sql"
        fi
        echo "拒絕 [$sql] -> $(echo "$output" | grep -m1 ERROR)"
    done
    if kc logs -l "$API_PODS" --tail=-1 | grep -i 'permission denied'; then
        die "API 日誌出現權限不足"
    fi
    echo "API 日誌無 permission denied"
}

# probe_http <namespace> <pod>
probe_http() {
    kube -n "$1" exec "$2" -- \
        curl -s -m 5 -o /dev/null -w '%{http_code}' "http://apikeymgmt-api.$NS:8080/health/live" || true
}

# web_connect <host> <port>：open / blocked
web_connect() {
    kc exec deployment/apikeymgmt-web -- node -e '
        const s = require("net").connect({ host: process.argv[1], port: Number(process.argv[2]) })
        const done = result => { console.log(result); process.exit(0) }
        s.setTimeout(4000, () => done("blocked"))
        s.on("connect", () => done("open"))
        s.on("error", e => done("error " + e.code))' "$1" "$2"
}

check_network_policy() {
    say "NetworkPolicy"
    local other=apikeymgmt-k-other ok
    kube create namespace "$other"
    kube -n "$other" run labelled --image="$CURL_IMAGE" \
        --labels=apikeymgmt/api-client=true --command -- sleep 600
    kube -n "$other" run unlabelled --image="$CURL_IMAGE" --command -- sleep 600
    kc run k-stranger --image="$CURL_IMAGE" --command -- sleep 600
    kube -n "$other" wait --for=condition=Ready pod/labelled pod/unlabelled --timeout=90s
    kc wait --for=condition=Ready pod/k-stranger --timeout=90s

    local row namespace pod expected actual
    for row in "$NS k-client 200" "$other labelled 200" "$NS k-stranger 000" "$other unlabelled 000"; do
        read -r namespace pod expected <<< "$row"
        actual=$(probe_http "$namespace" "$pod")
        echo "$namespace/$pod -> API: HTTP ${actual}（預期 ${expected}）"
        [[ "$actual" == "$expected" ]] || die "NetworkPolicy 結果不符"
    done
    ok=$(web_connect apikeymgmt-api 8080)
    echo "web -> api:8080      $ok"
    [[ "$ok" == open ]] || die "管理介面連不到 API"
    for row in "postgres 5432" "redis 6379" "rabbitmq 5672"; do
        read -r pod expected <<< "$row"
        ok=$(web_connect "$pod" "$expected")
        echo "web -> $pod:$expected  $ok"
        [[ "$ok" == blocked ]] || die "管理介面 egress 應被擋"
    done

    kc delete pod k-stranger --wait=false
    kube delete namespace "$other" --wait=false
}

# OIDC component：啟用前管理介面連不到 443，啟用後連得到。以叢集內的假 IdP 監聽 443。
check_oidc_egress() {
    say "OIDC component：放行管理介面連 IdP 的 443"
    kc run k-idp --image=apikeymgmt/web:local \
        --overrides="{\"spec\":{\"securityContext\":{\"runAsUser\":0},$ON_CONTROL_PLANE}}" \
        --command -- node -e 'require("net").createServer(c => c.end()).listen(443)'
    kc wait --for=condition=Ready pod/k-idp --timeout=60s
    local ip result
    ip=$(kc get pod k-idp -o jsonpath='{.status.podIP}')
    sleep 3
    result=$(web_connect "$ip" 443)
    echo "啟用前 web -> idp:443  $result"
    [[ "$result" == blocked ]] || die "未啟用 component 時應被擋"
    kc apply -f deploy/k8s/components/oidc/web-egress-idp.yaml
    sleep 5
    result=$(web_connect "$ip" 443)
    echo "啟用後 web -> idp:443  $result"
    [[ "$result" == open ]] || die "啟用 component 後應可連線"
    result=$(web_connect postgres 5432)
    echo "啟用後 web -> postgres:5432  $result"
    [[ "$result" == blocked ]] || die "component 不應放行 443 以外的埠"
    kc delete -f deploy/k8s/components/oidc/web-egress-idp.yaml
    kc delete pod k-idp --wait=false
}

check_probes() {
    say "資料庫停機：API 退出 Service，不被重啟；恢復後回來"
    local restarts pod reply
    restarts=$(kc get pods -l "$API_PODS" -o jsonpath='{.items[*].status.containerStatuses[0].restartCount}')
    kc scale statefulset/postgres --replicas=0
    kc wait --for=condition=Ready=false pod -l "$API_PODS" --timeout=120s
    sleep 30
    echo "停機中：就緒端點 $(ready_api_endpoints)"
    kc get pods -l "$API_PODS"
    [[ "$(ready_api_endpoints)" == 0 ]] || die "資料庫停機時 API 仍在 Service"
    [[ "$(kc get pods -l "$API_PODS" -o jsonpath='{.items[*].status.containerStatuses[0].restartCount}')" == "$restarts" ]] \
        || die "資料庫停機讓 API 重啟"

    # 資料庫故障時節點仍要能維護：驅逐未就緒的 Pod 不該被 PDB 擋住（dry run，不會真的刪）。
    pod=$(kc get pods -l "$API_PODS" -o jsonpath='{.items[0].metadata.name}')
    printf '{"apiVersion":"policy/v1","kind":"Eviction","metadata":{"name":"%s","namespace":"%s"},"deleteOptions":{"dryRun":["All"]}}' \
        "$pod" "$NS" > "$WORKDIR/eviction.json"
    reply=$(kube create --raw "/api/v1/namespaces/$NS/pods/$pod/eviction" \
        -f "$WORKDIR/eviction.json" 2>&1) || die "未就緒的 Pod 不能被驅逐：$reply"
    echo "停機中驅逐未就緒 Pod（dry run）：允許"

    kc scale statefulset/postgres --replicas=1
    kc rollout status statefulset/postgres --timeout=120s
    kc wait --for=condition=Ready pod -l "$API_PODS" --timeout=120s
    echo "恢復後：就緒端點 $(ready_api_endpoints)"
    [[ "$(ready_api_endpoints)" == 2 ]] || die "資料庫恢復後端點未回來"
    expect_valid
}

check_rolling_update() {
    say "滾動更新期間持續呼叫 validate-key"
    local load_pid round
    kc exec k-client -- sh /tmp/load-validate.sh /tmp/token /tmp/body > "$WORKDIR/load.log" 2>&1 &
    load_pid=$!
    sleep 5
    for round in 1 2 3; do
        kc rollout restart deployment/apikeymgmt-api
        kc rollout status deployment/apikeymgmt-api --timeout=240s
        kc rollout restart deployment/apikeymgmt-web
        kc rollout status deployment/apikeymgmt-web --timeout=180s
    done
    sleep 15
    kc exec k-client -- touch /tmp/stop
    wait "$load_pid"
    grep -m10 '^FAIL' "$WORKDIR/load.log" || true
    grep -E '^(new-connection|keep-alive|web) ' "$WORKDIR/load.log"
    [[ "$(grep -cE '^(new-connection|keep-alive|web) ok=[1-9][0-9]* fail=0$' "$WORKDIR/load.log")" == 5 ]] \
        || die "滾動更新期間有請求失敗（$WORKDIR/load.log）"
}

check_pdb() {
    say "drain 兩個 worker：第二次應被 PDB 擋住"
    kc get pods -o wide -l app.kubernetes.io/name=apikeymgmt
    kube drain "$WORKER1" --ignore-daemonsets --delete-emptydir-data --timeout=240s
    wait_rollouts
    if kube drain "$WORKER2" --ignore-daemonsets --delete-emptydir-data \
        --timeout=45s > "$WORKDIR/drain.log" 2>&1; then
        die "第二個 worker 不應 drain 成功"
    fi
    grep -m3 -i 'disruption budget' "$WORKDIR/drain.log" || die "drain 失敗原因不是 PDB"
    kc get pdb
    echo "drain 中就緒端點 $(ready_api_endpoints)"
    [[ "$(ready_api_endpoints)" -ge 1 ]] || die "drain 讓 API 全部下線"
    expect_valid
    kube uncordon "$WORKER1" "$WORKER2"
    wait_rollouts
}

connections_from() { psql_super "SELECT count(*) FROM pg_stat_activity WHERE client_addr='$1'"; }

# 等指定金鑰的稽核動作出現。wait_audit <keyId> <action>
wait_audit() {
    local attempt
    for attempt in $(seq 1 60); do
        if [[ "$(psql_super "SELECT count(*) FROM \"AuditEntries\" WHERE \"ResourceId\"='$1' AND \"Action\"='$2'")" != 0 ]]; then
            return 0
        fi
        sleep 2
    done
    die "等不到 $1 的 $2"
}

check_takeover() {
    say "刪除一個 API Pod（替補排不上去），另一副本接手背景工作"
    load_env state.env
    local round victim victim_ip survivor key keys="" pods attempt
    for round in 1 2; do
        kc rollout status deployment/apikeymgmt-api --timeout=180s
        pods=$(kc get pods -l "$API_PODS" --sort-by=.metadata.creationTimestamp -o jsonpath='{.items[*].metadata.name}')
        # 第二輪刪掉第一輪的倖存者（較舊的那個），且不給收尾時間，模擬當機。
        read -r victim survivor <<< "$pods"
        victim_ip=$(kc get pod "$victim" -o jsonpath='{.status.podIP}')
        kube cordon "$WORKER1" "$WORKER2"
        if [[ "$round" == 1 ]]; then
            kc delete pod "$victim"
        else
            kc delete pod "$victim" --force --grace-period=0
        fi
        echo "第 $round 輪：刪除 ${victim}，只剩 $survivor"
        # 端點移除要一點時間，期間的新連線可能打到已消失的 Pod 而逾時。
        for attempt in $(seq 1 30); do
            [[ "$(ready_api_endpoints)" != 1 ]] || break
            sleep 1
        done
        sleep 5
        key=$(create_key "expiring-$round-$(date +%s)" 15 | json keyId)
        keys="$keys $key"
        wait_audit "$key" KEY_CREATED
        wait_audit "$key" KEY_EXPIRED
        kc get pods -l "$API_PODS"
        [[ "$(ready_api_endpoints)" == 1 ]] || die "預期只有倖存者在服務"
        echo "金鑰 $key 的到期掃描、outbox 轉送與稽核由 $survivor 完成"
        # 當機的副本沒有關閉連線；資料庫要自己發現，否則連線名額與鎖會被占住約兩小時。
        for attempt in $(seq 1 30); do
            [[ "$(connections_from "$victim_ip")" != 0 ]] || break
            sleep 2
        done
        [[ "$(connections_from "$victim_ip")" == 0 ]] || die "$victim 的資料庫連線沒有釋放"
        echo "$victim 的資料庫連線已釋放"
        kube uncordon "$WORKER1" "$WORKER2"
    done
    kc rollout status deployment/apikeymgmt-api --timeout=180s
    sleep 15
    for key in $keys; do
        echo "金鑰 ${key}："
        psql_super "SELECT \"Action\", count(*) FROM \"AuditEntries\" WHERE \"ResourceId\"='$key' GROUP BY 1 ORDER BY 1"
        [[ "$(psql_super "SELECT count(*) FROM \"AuditEntries\" WHERE \"ResourceId\"='$key' AND \"Action\"='KEY_EXPIRED'")" == 1 ]] \
            || die "KEY_EXPIRED 不是恰好一筆"
    done
    echo "重複的金鑰建立／到期稽核：$(psql_super "SELECT count(*) FROM (SELECT 1 FROM \"AuditEntries\" WHERE \"Action\" IN ('KEY_CREATED','KEY_EXPIRED') GROUP BY \"ResourceId\",\"Action\" HAVING count(*)>1) d")"
    echo "未送出的 outbox：$(psql_super 'SELECT count(*) FROM "OutboxMessages" WHERE "ProcessedAt" IS NULL')"
    [[ "$(psql_super 'SELECT count(*) FROM "OutboxMessages" WHERE "ProcessedAt" IS NULL')" == 0 ]] || die "outbox 有積壓"
    echo "佇列："
    kc exec deployment/rabbitmq -- rabbitmqctl -q list_queues name messages
    if kc exec deployment/rabbitmq -- rabbitmqctl -q list_queues name messages | grep -E '_error[[:space:]]+[1-9]'; then
        die "有訊息進了 _error 佇列"
    fi
}

# issue_certificate <序號>：同一個 CA 簽發 API 的伺服器憑證。
issue_certificate() {
    local dir="$WORKDIR/tls" name=apikeymgmt-api
    openssl req -newkey rsa:2048 -nodes -subj "/CN=$name" -keyout "$dir/tls-$1.key" -out "$dir/tls-$1.csr" 2>/dev/null
    printf 'subjectAltName=DNS:%s,DNS:%s.%s.svc,DNS:%s.%s.svc.cluster.local\nextendedKeyUsage=serverAuth\n' \
        "$name" "$name" "$NS" "$name" "$NS" > "$dir/san.cnf"
    openssl x509 -req -in "$dir/tls-$1.csr" -CA "$dir/ca.crt" -CAkey "$dir/ca.key" -set_serial "$1" \
        -days 2 -extfile "$dir/san.cnf" -out "$dir/tls-$1.crt" 2>/dev/null
}

tls_secret() {
    kc create secret tls apikeymgmt-api-tls --cert="$WORKDIR/tls/tls-$1.crt" --key="$WORKDIR/tls/tls-$1.key" \
        --dry-run=client -o yaml | kc apply -f -
}

# tls_curl <curl 參數...>：信任測試 CA 的呼叫端，輸出 HTTP 狀態碼（連不上為 000）。
tls_curl() {
    kc exec k-client -- curl -s -m 10 -o /dev/null -w '%{http_code}' --cacert /tmp/ca.crt "$@" || true
}

served_serial() {
    kc exec k-client -- curl -s -m 10 -o /dev/null -w '%{certs}' --cacert /tmp/ca.crt https://apikeymgmt-api:8080/health/live \
        | grep -i -m1 '^serial number'
}

expect() {
    echo "$1: ${3}（預期 ${2}）"
    [[ "$3" == "$2" ]] || die "$1 結果不符"
}

# 收尾中的舊 Pod 還在收請求：切換協定時要等它們消失才檢查得準。
wait_old_pods() {
    local attempt
    for attempt in $(seq 1 60); do
        [[ "$(kc get pods -l 'app.kubernetes.io/component in (api,web)' --no-headers | grep -c .)" != 4 ]] || return 0
        sleep 2
    done
    die "舊的 Pod 沒有結束"
}

# ---- 更換 pepper ----

fingerprint() { printf '%s' "$1" | openssl dgst -sha256 | awk '{print $NF}'; }
secret_data() { kc get secret apikeymgmt-api -o jsonpath='{.data}'; }
api_pod_ids() {
    kc get pods -l "$API_PODS" -o jsonpath='{.items[*].metadata.uid}/{.items[*].status.containerStatuses[0].restartCount}'
}

# new_canary <名稱>：建一把 ops:canary 金鑰，印出回應 JSON。與 SOP-01 一樣是 Production：rotate-pepper.sh 以該環境驗證。
new_canary() { create_key "$1" 86400 ops:canary Production; }

# validate_raw <金鑰> <scope> <環境>：回 valid 或錯誤回應
validate_raw() {
    local reply
    reply=$(printf '{"apiKey":"%s","sourceIp":"192.0.2.1","requestedScope":"%s","environment":"%s"}' "$1" "$2" "$3" \
        | kc exec -i k-client -- sh -c 'curl -sS -m 5 '"$CA_OPTS"' -X POST '"$API_URL"'/api/internal/v1/validate-key \
            -H "Authorization: Bearer $(cat /tmp/token)" -H "Content-Type: application/json" -d @-')
    [[ "$reply" == *'"valid":true'* ]] && echo valid || echo "$reply"
}

# rotate <舊指紋的來源值> <新指紋的來源值> <貼上的新 pepper> <canary>：像操作者一樣執行腳本，輸入從 stdin 餵。
rotate() {
    local token
    token=$(mint KeyValidator)
    printf '%s\n' "$token" >> "$WORKDIR/secrets-in-use"
    printf '%s\n' "$4" >> "$WORKDIR/secrets-in-use"
    printf '%s\n' "$3" "$4" "$token" \
        | KUBECONFIG="$KUBECONFIG_FILE" PATH="$WORKDIR/shim:$PATH" \
            bash deploy/k8s/rotate-pepper.sh "$(fingerprint "$1")" "$(fingerprint "$2")" 2>&1
}

# 記下腳本傳給 curl 的參數：同一台機器的 ps 看得到的就是這些。
install_curl_shim() {
    mkdir -p "$WORKDIR/shim"
    printf '%s\n' '#!/bin/sh' "printf '%s\\n' \"\$@\" >> '$WORKDIR/curl.argv'" "exec '$(command -v curl)' \"\$@\"" \
        > "$WORKDIR/shim/curl"
    chmod +x "$WORKDIR/shim/curl"
    : > "$WORKDIR/curl.argv"
    : > "$WORKDIR/secrets-in-use"
}

assert_no_secret_in_argv() {
    [[ -s "$WORKDIR/curl.argv" ]] || die "沒有記到 curl 的參數"
    if grep -qFf "$WORKDIR/secrets-in-use" "$WORKDIR/curl.argv"; then
        die "curl 的參數出現權杖或 canary 金鑰"
    fi
    echo "curl 的參數不含權杖與 canary 金鑰"
}

# expect_abort <情境> <應出現的訊息> <rotate 參數...>：中止、Secret 不變、正式 Pod 沒動。
expect_abort() {
    local label="$1" message="$2" secret pods output
    shift 2
    secret=$(secret_data)
    pods=$(api_pod_ids)
    if output=$(rotate "$@"); then
        die "${label}：應該中止卻成功了"
    fi
    printf '%s\n' "--- ${label}" "$output"
    [[ "$output" == *"$message"* ]] || die "${label}：訊息裡沒有「${message}」"
    [[ "$(secret_data)" == "$secret" ]] || die "${label}：Secret 被改了"
    [[ "$(api_pod_ids)" == "$pods" ]] || die "${label}：正式的 Pod 被重啟"
    echo "${label}：中止，Secret 不變，API Pod 沒有重啟"
}

pepper_usage() { api GET /api/v1/admin/pepper-usage "$(mint PlatformAdmin)"; }

usable_bearer_keys() {
    psql_super "SELECT count(*) FROM \"ApiKeys\" WHERE \"CredentialType\"='Bearer' AND \"Status\" NOT IN ('Revoked','Expired') AND \"ExpiresAt\" > now()"
}

# rotate_successfully <舊 pepper> <新 pepper> <canary>：成功、新金鑰用新 pepper、pepper-usage 正確。
rotate_successfully() {
    local output old_keys usage raw
    old_keys=$(usable_bearer_keys)
    output=$(rotate "$1" "$2" "$2" "$3") || { echo "$output"; die "更換沒有成功"; }
    echo "$output"
    [[ "$output" == *完成。* ]] || die "沒有印出完成"
    wait_rollouts
    wait_old_pods
    [[ "$(validate_raw "$3" ops:canary Production)" == valid ]] || die "更換後舊金鑰不能用"
    raw=$(create_key "after-rotate-$(date +%s)" 86400 | json rawKey)
    [[ "$(validate_raw "$raw" orders:read Sandbox)" == valid ]] || die "新金鑰不能用"
    usage=$(pepper_usage)
    echo "pepper-usage: $usage"
    [[ "$usage" == *'"previousPepperConfigured":true'* && "$usage" == *"\"keysNotOnCurrentPepper\":${old_keys},"* ]] \
        || die "pepper-usage 應回報 ${old_keys} 把舊金鑰"
}

check_rotate_pepper() {
    say "更換 pepper：rotate-pepper.sh"
    load_env secrets.env
    load_env state.env
    install_curl_shim
    local new_pepper canary revoked revoked_id load_pid
    new_pepper=$(openssl rand -base64 32)
    canary=$(new_canary "canary-$(date +%s)" | json rawKey)
    [[ "$(validate_raw "$canary" ops:canary Production)" == valid ]] || die "canary 金鑰不能用"

    expect_abort "舊指紋給錯" "的指紋和你給的不同" "$new_pepper" "$new_pepper-x" "$new_pepper" "$canary"
    expect_abort "新指紋給錯" "新的 pepper 的指紋和你給的不同" "$PEPPER" "$PEPPER-x" "$new_pepper" "$canary"
    kc patch secret apikeymgmt-api --type json -p '[{"op":"remove","path":"/data/ApiKeyHashing__Pepper"}]'
    expect_abort "Secret 沒有這個鍵" "是空的" "$PEPPER" "$new_pepper" "$new_pepper" "$canary"
    kc patch secret apikeymgmt-api --type merge -p "{\"stringData\":{\"ApiKeyHashing__Pepper\":\"$PEPPER\"}}"

    revoked=$(new_canary "canary-revoked-$(date +%s)")
    revoked_id=$(echo "$revoked" | json keyId)
    api POST "/api/v1/tenants/$TENANT/keys/$revoked_id/revoke" "$(mint PlatformAdmin)" '{"reason":"verify"}' >/dev/null
    expect_abort "寫入後驗證失敗（canary 已撤銷）" "已把 Secret 改回只有舊的 pepper" \
        "$PEPPER" "$new_pepper" "$new_pepper" "$(echo "$revoked" | json rawKey)"

    say "正常更換：期間持續用舊金鑰呼叫 validate-key"
    kc exec k-client -- sh /tmp/load-validate.sh /tmp/token /tmp/body > "$WORKDIR/load-rotate.log" 2>&1 &
    load_pid=$!
    sleep 5
    rotate_successfully "$PEPPER" "$new_pepper" "$canary"
    kc exec k-client -- touch /tmp/stop
    wait "$load_pid"
    grep -m10 '^FAIL' "$WORKDIR/load-rotate.log" || true
    grep -E '^(new-connection|keep-alive|web) ' "$WORKDIR/load-rotate.log"
    [[ "$(grep -cE '^(new-connection|keep-alive|web) ok=[1-9][0-9]* fail=0$' "$WORKDIR/load-rotate.log")" == 5 ]] \
        || die "更換期間有請求失敗（$WORKDIR/load-rotate.log）"
    assert_no_secret_in_argv
    printf 'PEPPER=%s\n' "$new_pepper" >> "$WORKDIR/secrets.env"
}

# 放在 check_api_tls 之後：API 只聽 https 時腳本也要能跑。
check_rotate_pepper_tls() {
    say "api-tls 啟用時更換 pepper"
    load_env secrets.env
    load_env state.env
    install_curl_shim
    API_URL=https://apikeymgmt-api:8080
    CA_OPTS="--cacert /tmp/ca.crt"
    # SOP-05 步驟 5：上一輪的舊 pepper 移除後才能再換。
    kc patch secret apikeymgmt-api --type json -p '[{"op":"remove","path":"/data/ApiKeyHashing__PreviousPepper"}]'
    kc rollout restart deployment/apikeymgmt-api
    wait_rollouts
    wait_old_pods
    local new_pepper canary
    new_pepper=$(openssl rand -base64 32)
    canary=$(new_canary "canary-tls-$(date +%s)" | json rawKey)
    [[ "$(validate_raw "$canary" ops:canary Production)" == valid ]] || die "canary 金鑰不能用"
    rotate_successfully "$PEPPER" "$new_pepper" "$canary"
    assert_no_secret_in_argv
}

# 啟用後叢集就停在 https。
check_api_tls() {
    say "api-tls component：API 改提供 https"
    mkdir -p "$WORKDIR/tls"
    openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj /CN=apikeymgmt-test-ca \
        -addext basicConstraints=critical,CA:TRUE \
        -keyout "$WORKDIR/tls/ca.key" -out "$WORKDIR/tls/ca.crt" 2>/dev/null
    issue_certificate 1001
    tls_secret 1001
    kc create configmap apikeymgmt-api-ca --from-file=ca.crt="$WORKDIR/tls/ca.crt" --dry-run=client -o yaml \
        | kc apply -f -
    kc apply -k deploy/k8s/overlays/local-tls
    wait_rollouts
    wait_old_pods
    kc get pods -o wide
    kc exec -i k-client -- sh -c 'cat > /tmp/ca.crt' < "$WORKDIR/tls/ca.crt"

    local url=https://apikeymgmt-api:8080 reply token cookie
    expect "https 健康檢查" 200 "$(tls_curl "$url/health/ready")"
    expect "不信任該 CA 的呼叫端" 000 \
        "$(kc exec k-client -- curl -s -m 10 -o /dev/null -w '%{http_code}' "$url/health/live" || true)"
    expect "明文 http" 000 "$(probe_http "$NS" k-client)"
    expect "TLS 1.2" 200 "$(tls_curl --tlsv1.2 --tls-max 1.2 "$url/health/live")"
    expect "TLS 1.3" 200 "$(tls_curl --tlsv1.3 "$url/health/live")"
    # SECLEVEL=0 讓用戶端願意送出舊版握手，被拒才是伺服器的決定。
    expect "TLS 1.1" 000 \
        "$(tls_curl --tlsv1.1 --tls-max 1.1 --ciphers 'DEFAULT@SECLEVEL=0' "$url/health/live")"

    # 1.2 只收 ECDHE＋AEAD：CBC（SHA-1 與 SHA-256）與 RSA 金鑰交換都要被拒。
    expect "ECDHE-GCM" 200 "$(tls_curl --tlsv1.2 --tls-max 1.2 --ciphers ECDHE-RSA-AES128-GCM-SHA256 "$url/health/live")"
    local cipher
    for cipher in AES128-SHA ECDHE-RSA-AES128-SHA ECDHE-RSA-AES128-SHA256 AES128-GCM-SHA256; do
        expect "$cipher" 000 \
            "$(tls_curl --tlsv1.2 --tls-max 1.2 --ciphers "$cipher:@SECLEVEL=0" "$url/health/live")"
    done

    reply=$(kc exec k-client -- sh -c 'curl -sS -m 5 --cacert /tmp/ca.crt -X POST https://apikeymgmt-api:8080/api/internal/v1/validate-key -H "Authorization: Bearer $(cat /tmp/token)" -H "Content-Type: application/json" -d @/tmp/body')
    echo "validate-key: ${reply:0:60}..."
    [[ "$reply" == *'"valid":true'* ]] || die "https 上 validate-key 未回 valid"

    say "管理介面經 https 呼叫 API"
    token=$(mint PlatformAdmin)
    reply=$(kc exec k-client -- curl -sS -m 10 -i http://apikeymgmt-web:3000/api/auth/login \
        -H 'Origin: http://apikeymgmt-web:3000' -H 'Content-Type: application/json' -d "{\"token\":\"$token\"}")
    echo "$reply" | grep -q '^HTTP/1.1 200' || die "管理介面登入失敗"
    # __Host- cookie 在 http 直連時 curl 不會收進 cookie jar：直接取回應標頭帶回去。
    cookie=$(echo "$reply" | tr -d '\r' | sed -n 's/^[Ss]et-[Cc]ookie: *\([^;]*\).*/\1/p' | paste -sd ';' -)
    reply=$(kc exec k-client -- curl -sS -m 10 -i http://apikeymgmt-web:3000/api/bff/admin/tenants -H "Cookie: $cookie")
    echo "$reply" | head -1
    echo "$reply" | grep -q '^HTTP/1.1 200' || die "管理介面連不到 https 的 API"
    echo "$reply" | grep -q '"name":"Verify"' || die "回應不是 API 的租戶清單"

    say "換憑證不用重啟"
    local before after pods attempt
    before=$(served_serial)
    pods=$(kc get pods -l "$API_PODS" -o jsonpath='{.items[*].metadata.uid}/{.items[*].status.containerStatuses[0].restartCount}')
    issue_certificate 2002
    tls_secret 2002
    # kubelet 要一兩分鐘才把新內容寫進 Pod，之後 Kestrel 自己重新載入。
    for attempt in $(seq 1 60); do
        after=$(served_serial)
        [[ "$after" == "$before" ]] || break
        sleep 5
    done
    echo "憑證序號：換之前 ${before}，換之後 ${after}"
    [[ -n "$after" && "$after" != "$before" ]] || die "五分鐘內沒有換成新憑證"
    [[ "$(kc get pods -l "$API_PODS" -o jsonpath='{.items[*].metadata.uid}/{.items[*].status.containerStatuses[0].restartCount}')" == "$pods" ]] \
        || die "API Pod 重啟過，不能證明是重新載入"
}

delete_cluster() {
    # 只刪這個 WORKDIR 建立的叢集。
    [[ -f "$WORKDIR/owned" ]] || return 0
    say "刪除叢集 $CLUSTER"
    "$KIND" delete cluster --name "$CLUSTER" --kubeconfig "$KUBECONFIG_FILE"
    rm -f "$WORKDIR/owned" "$WORKDIR/secrets.env"
    rm -rf "$WORKDIR/tls" "$WORKDIR/shim" "$WORKDIR/secrets-in-use" "$WORKDIR/curl.argv"
}

mkdir -p "$WORKDIR"

if [[ $# -gt 0 ]]; then
    [[ ! -f "$WORKDIR/state.env" ]] || load_env state.env
    for step in "$@"; do "$step"; done
    exit 0
fi

[[ -n "${KEEP:-}" ]] || trap delete_cluster EXIT
build_images
create_cluster
load_images
install_cni
deploy
start_client
seed
check_baseline
check_web
check_logs
check_least_privilege
check_network_policy
check_oidc_egress
check_probes
check_rolling_update
check_pdb
check_takeover
check_rotate_pepper
check_api_tls
check_rotate_pepper_tls
say "全部通過"
