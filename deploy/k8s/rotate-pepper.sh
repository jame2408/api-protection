#!/usr/bin/env bash
# 更換 pepper：檢查 → 寫入新舊兩個值 → 在不收流量的 Pod 上驗證 → 全部重啟。
# 重啟之前任何一步失敗都會把 Secret 改回原狀。
# 用法：bash deploy/k8s/rotate-pepper.sh <舊 pepper 的指紋> <新 pepper 的指紋>
# 依序詢問新的 pepper（Secret 由外部工具同步好時略過）、canary 金鑰、KeyValidator 權杖，畫面不回顯。
# 操作步驟與失敗處理見 docs/sop/sop-05-secrets-and-pepper.md；verify-local.sh check_rotate_pepper 實測本檔。
set -euo pipefail
NS=apikeymgmt SECRET=apikeymgmt-api CHECK=apikeymgmt-pepper-check
old_fp=${1:-} new_fp=${2:-} patched=no forward='' tmp=$(mktemp -d)

stop() { echo "中止：$*" >&2; exit 1; }
k() { kubectl -n "$NS" "$@"; }
b64() { printf '%s' "$1" | openssl base64 -A; }
fingerprint() { printf '%s' "$1" | openssl dgst -sha256 | awk '{print $NF}'; }
secret_value() { k get secret "$SECRET" -o jsonpath="{.data.$1}" | openssl base64 -d -A; }
write_secret() {  # <pepper> <previous 的 JSON 值>
    printf '{"data":{"ApiKeyHashing__Pepper":"%s","ApiKeyHashing__PreviousPepper":%s}}' "$(b64 "$1")" "$2" \
        | k patch secret "$SECRET" --type merge --patch-file /dev/stdin >/dev/null
}
check() {  # <名稱> <值> <指紋>：不靠人眼比對
    [ -n "$2" ] || stop "$1 是空的（檢查 kubectl 的 context、namespace 與鍵名）"
    [[ "$2" =~ ^[A-Za-z0-9+/]+={0,2}$ ]] || stop "$1 不是 Base64"
    [ "$(printf '%s' "$2" | openssl base64 -d -A | wc -c)" -ge 32 ] || stop "$1 解碼後不到 32 bytes"
    [ "$(fingerprint "$2")" = "$3" ] || stop "$1 的指紋和你給的不同"
}
finish() {
    local result=$?
    trap - EXIT
    restore_terminal
    [ -z "$forward" ] || kill "$forward" 2>/dev/null || true
    k delete pod "$CHECK" --ignore-not-found --wait=false >/dev/null 2>&1 || true
    if [ "$patched" = yes ]; then
        if write_secret "$old" null; then
            echo "已把 Secret 改回只有舊的 pepper；執行中的 Pod 沒有動過。" >&2
        else
            echo "改回 Secret 失敗！在改回之前不要重啟任何 API Pod，立刻找平台維運。" >&2
        fi
    fi
    rm -rf "$tmp"
    exit "$result"
}
terminal=""
restore_terminal() { [ -z "$terminal" ] || stty "$terminal"; terminal=""; }
trap finish EXIT
trap 'exit 130' INT TERM

[[ "$old_fp" =~ ^[0-9a-f]{64}$ && "$new_fp" =~ ^[0-9a-f]{64}$ ]] || stop "要給舊、新兩個指紋（各 64 個十六進位字元）"
[ "$old_fp" != "$new_fp" ] || stop "新舊指紋相同"
echo "叢集：$(kubectl config current-context)"

# 1. 目前的狀態
old=$(secret_value ApiKeyHashing__Pepper)
previous=$(secret_value ApiKeyHashing__PreviousPepper)
if [ -n "$previous" ]; then
    # 外部工具已同步，或上次中斷：兩個值都對就接著驗證，不寫入。
    check "Secret 裡的新 pepper" "$old" "$new_fp"
    check "Secret 裡的舊 pepper" "$previous" "$old_fp"
else
    check "Secret 裡的舊 pepper" "$old" "$old_fp"
    owner=$(k get secret "$SECRET" -o jsonpath='{.metadata.ownerReferences[*].kind}')
    [ -z "$owner" ] || stop "這個 Secret 由外部工具管理。到工具裡設定兩個鍵，同步後再執行一次"
    read -rsp "貼上新的 pepper：" new; echo
    check "新的 pepper" "$new" "$new_fp"
fi
read -rsp "貼上目前的 canary 金鑰：" canary; echo
# macOS 的終端機一行最多收 1024 個字元，權杖通常更長：逐字元讀取就沒有這個限制。
[ ! -t 0 ] || { terminal=$(stty -g); stty -icanon; }
read -rsp "貼上 KeyValidator 的權杖：" token; echo
restore_terminal
# 兩者會寫進 curl 的設定內容，引號與反斜線會改變它的意思。
plain='^[A-Za-z0-9._~+/=-]+$'
canary_ok='^apk_[A-Za-z0-9_]+$'
[[ "$canary" =~ $canary_ok && "$token" =~ $plain ]] || stop "canary 金鑰或權杖是空的，或貼到了多餘的字元"

# 2. 寫入兩個值。執行中的 Pod 不受影響，重啟才會讀到。
if [ -z "$previous" ]; then
    patched=yes
    write_secret "$new" "\"$(b64 "$old")\""
fi

# 3. 用同樣的設定起一個不收流量的 Pod（標籤不同，Service 不會選到它），確認舊金鑰仍可用。
k delete pod "$CHECK" --ignore-not-found >/dev/null  # 上一次執行的可能還在收尾
k get deployment apikeymgmt-api -o json | python3 -I -c '
import json, sys
spec = json.load(sys.stdin)["spec"]["template"]["spec"]
spec["restartPolicy"] = "Never"
api = next(c for c in spec["containers"] if c["name"] == "api")
api["env"] = [e for e in api.get("env", []) if e["name"] != "BackgroundJobs__Enabled"]
api["env"].append({"name": "BackgroundJobs__Enabled", "value": "false"})
labels = {"app.kubernetes.io/name": "apikeymgmt", "app.kubernetes.io/component": "pepper-check"}
print(json.dumps({"apiVersion": "v1", "kind": "Pod",
                  "metadata": {"name": sys.argv[1], "labels": labels}, "spec": spec}))' "$CHECK" \
    | k create -f - >/dev/null
k wait --for=condition=Ready "pod/$CHECK" --timeout=5m >/dev/null || {
    k get pod "$CHECK" >&2 || true
    k logs "$CHECK" --tail=20 >&2 || true  # 等一下就會刪掉這個 Pod，先印出來
    stop "檢查用的 Pod 沒有就緒，原因看上面的日誌"
}
# 埠由系統挑：固定的埠若被別的 port-forward 占用，會驗到別的 Pod 而誤判成功。
kubectl -n "$NS" port-forward "pod/$CHECK" :8080 >"$tmp/forward" 2>&1 &
forward=$!
port=''
for _ in $(seq 1 30); do
    port=$(sed -n 's/^Forwarding from 127\.0\.0\.1:\([0-9]*\).*/\1/p' "$tmp/forward")
    [ -z "$port" ] || break
    sleep 1
done
[ -n "$port" ] || stop "port-forward 沒有成功：$(cat "$tmp/forward")"
url="http://127.0.0.1:$port"
k get configmap apikeymgmt-api-ca -o jsonpath='{.data.ca\.crt}' >"$tmp/ca.crt" 2>/dev/null || true
[ ! -s "$tmp/ca.crt" ] || url="https://apikeymgmt-api:8080"
# canary 與權杖從 stdin 交給 curl（-K -）：放在參數上，同一台機器的其他人用 ps 看得到。
request() {
    printf 'header = "Authorization: Bearer %s"\n' "$token"
    printf 'header = "Content-Type: application/json"\n'
    printf 'data = "{\\"apiKey\\":\\"%s\\",\\"sourceIp\\":\\"192.0.2.1\\",\\"requestedScope\\":\\"ops:canary\\",\\"environment\\":\\"Production\\"}"\n' "$canary"
    [ ! -s "$tmp/ca.crt" ] \
        || printf 'cacert = "%s"\nconnect-to = "apikeymgmt-api:8080:127.0.0.1:%s"\n' "$tmp/ca.crt" "$port"
}
reply=$(request | curl -sS --retry 10 --retry-delay 1 --retry-all-errors -m 15 -K - \
    "$url/api/internal/v1/validate-key") || stop "連不到檢查用的 Pod"
[[ "$reply" == *'"valid":true'* ]] || stop "舊的 canary 金鑰驗證沒有通過：${reply:-（空的回應，多半是權杖不對）}"
echo "檢查用的 Pod 接受舊的 canary 金鑰。"

# 4. 全部重啟。從這裡開始不再改回：兩個值都在，新舊金鑰都能用。
patched=no
k rollout restart deployment/apikeymgmt-api || stop "沒有重啟成功。不要改 Secret，直接重新執行 rollout restart"
k rollout status deployment/apikeymgmt-api --timeout=10m \
    || stop "重啟沒有完成。不要改 Secret；查明原因後重新執行 rollout restart"
echo "完成。"
