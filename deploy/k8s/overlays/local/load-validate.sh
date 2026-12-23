#!/bin/sh
# 在叢集內的 client Pod 持續呼叫 validate-key，直到 /tmp/stop 出現。
# 用法：load-validate.sh <token 檔> <body 檔>
url=http://apikeymgmt-api:8080/api/internal/v1/validate-key
auth="Authorization: Bearer $(cat "$1")"
body="@$2"
rm -f /tmp/stop /tmp/result-*

# 每個請求一條新連線：看得出 Service 有沒有把流量送到正在結束的 Pod。
new_connections() {
    ok=0; fail=0
    while [ ! -f /tmp/stop ]; do
        reply=$(curl -s -m 5 --connect-timeout 2 -w ' %{http_code}| connect=%{time_connect}s %{errormsg}' \
            -H "$auth" -H 'Content-Type: application/json' -d "$body" "$url")
        code=$?
        case "$reply" in
            *'"valid":true'*' 200|'*) ok=$((ok + 1)) ;;
            *) fail=$((fail + 1)); echo "FAIL $(date -u +%T) curl=$code reply=$reply" ;;
        esac
    done
    echo "new-connection ok=$ok fail=$fail" > "/tmp/result-$1"
}

# 重用連線：看得出結束中的 Pod 有沒有把既有連線收乾淨。
keep_alive() {
    : > /tmp/result-keepalive-codes
    while [ ! -f /tmp/stop ]; do
        curl -s -m 5 --rate 50/s -o /dev/null -w '%{http_code} %{errormsg}\n' \
            -H "$auth" -H 'Content-Type: application/json' -d "$body" "$url?n=[1-100]" \
            >> /tmp/result-keepalive-codes
    done
    total=$(grep -c . /tmp/result-keepalive-codes)
    ok=$(grep -c '^200 ' /tmp/result-keepalive-codes)
    grep -v '^200 ' /tmp/result-keepalive-codes | sed 's/^/FAIL keep-alive /'
    echo "keep-alive ok=$ok fail=$((total - ok))" > /tmp/result-keepalive
}

# 管理介面同樣要能無中斷更新。
web_requests() {
    ok=0; fail=0
    while [ ! -f /tmp/stop ]; do
        code=$(curl -s -m 5 --connect-timeout 2 -o /dev/null -w '%{http_code}' http://apikeymgmt-web:3000/api/health)
        case "$code" in
            200) ok=$((ok + 1)) ;;
            *) fail=$((fail + 1)); echo "FAIL web $(date -u +%T) http=$code" ;;
        esac
    done
    echo "web ok=$ok fail=$fail" > /tmp/result-web
}

new_connections 1 &
new_connections 2 &
new_connections 3 &
keep_alive &
web_requests &
wait
cat /tmp/result-1 /tmp/result-2 /tmp/result-3 /tmp/result-keepalive /tmp/result-web
