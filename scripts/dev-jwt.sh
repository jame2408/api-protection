#!/usr/bin/env bash
# dev-jwt.sh — 用 appsettings.Development.json 的 dev 簽章金鑰簽發一小時有效的 JWT。僅供本機開發。
#
#   bash scripts/dev-jwt.sh <role> [tenantId] [consumerId]
#   role: PlatformAdmin | SecurityAdmin | TenantAdmin | Consumer
#         KeyValidator | LeakReporter | KeyLocker（服務用，各只能呼叫一個內部端點）
#         System（舊角色；API 設 Jwt__AcceptLegacySystemRole=false 後不再接受）
set -euo pipefail

role="${1:-}"
tenant_id="${2:-}"
consumer_id="${3:-}"

usage() {
    echo "usage: dev-jwt.sh <PlatformAdmin|SecurityAdmin|KeyValidator|LeakReporter|KeyLocker|System>" >&2
    echo "       dev-jwt.sh TenantAdmin <tenantId>" >&2
    echo "       dev-jwt.sh Consumer <tenantId> <consumerId>" >&2
    exit 2
}

case "$role" in
    PlatformAdmin|SecurityAdmin|KeyValidator|LeakReporter|KeyLocker|System) ;;
    TenantAdmin) [[ -n "$tenant_id" ]] || usage ;;
    Consumer) [[ -n "$tenant_id" && -n "$consumer_id" ]] || usage ;;
    *) usage ;;
esac

# 值會直接嵌進 JSON，只收識別碼字元。
[[ "$tenant_id$consumer_id" =~ ^[A-Za-z0-9._-]*$ ]] || usage

settings="$(dirname "${BASH_SOURCE[0]}")/../backend/src/Host/appsettings.Development.json"
signing_key=$(sed -n 's/.*"SigningKey": *"\([^"]*\)".*/\1/p' "$settings")
[[ -n "$signing_key" ]] || { echo "dev-jwt.sh: Jwt:SigningKey not found in $settings" >&2; exit 1; }
key_hex=$(printf '%s' "$signing_key" | openssl base64 -d -A | od -An -v -tx1 | tr -d ' \n')

base64url() {
    openssl base64 -A | tr '+/' '-_' | tr -d '='
}

# jti 讓同一秒簽出的兩個 token 不同：登出只作廢其中一個（ADR-043）。
claims="\"jti\":\"$(openssl rand -hex 8)\",\"sub\":\"dev-$role\",\"role\":\"$role\",\"iat\":$(date +%s),\"exp\":$(($(date +%s) + 3600))"
[[ -z "$tenant_id" ]] || claims="$claims,\"tenantId\":\"$tenant_id\""
[[ -z "$consumer_id" ]] || claims="$claims,\"consumerId\":\"$consumer_id\""

header=$(printf '%s' '{"alg":"HS256","typ":"JWT"}' | base64url)
payload=$(printf '{%s}' "$claims" | base64url)
signature=$(printf '%s.%s' "$header" "$payload" \
    | openssl dgst -sha256 -mac HMAC -macopt "hexkey:$key_hex" -binary | base64url)

printf '%s.%s.%s\n' "$header" "$payload" "$signature"
