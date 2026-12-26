#!/usr/bin/env bash
# docs-only.sh — whether a change touches nothing but documents (docs/adr/adr-054-documents-skip-build-and-tests.md).
#
#   docs-only.sh <base> <head>   exit 0: every changed file is a document; exit 1: something else changed,
#                                nothing changed, or it cannot be told
#   docs-only.sh --check         exit 0: every workflow that skips documents uses the same list
#
# The list exists once per trigger in the workflows (GitHub cannot share it) and is read from ci.yml here, so
# that the pre-push hook and GitHub decide alike. Only `<directory>/**` entries are supported.
set -euo pipefail
set -f # the entries are patterns to compare, not to expand

cd "$(git rev-parse --show-toplevel)"
WORKFLOWS=(.github/workflows/ci.yml .github/workflows/code-scanning.yml)

# One line per `paths-ignore:` block, its entries separated by spaces.
lists() {
    awk '
        function flush() { if (inside) print entries; inside = 0; entries = "" }
        FNR == 1 { flush() }
        /^[[:space:]]*paths-ignore:[[:space:]]*$/ { flush(); inside = 1; next }
        inside && /^[[:space:]]*-[[:space:]]/ {
            sub(/^[[:space:]]*-[[:space:]]*/, ""); gsub(/["\047[:space:]]/, "")
            entries = entries (entries == "" ? "" : " ") $0
            next
        }
        { flush() }
        END { flush() }' "$@"
}

if [[ "${1:-}" == --check ]]; then
    for workflow in "${WORKFLOWS[@]}"; do
        blocks=$(lists "$workflow" | grep -c . || true)
        if [[ "$blocks" -ne 2 ]]; then
            echo "[docs-only] $workflow: expected paths-ignore for push and pull_request, found $blocks" >&2
            exit 1
        fi
    done
    different=$(lists "${WORKFLOWS[@]}" | sort -u)
    if [[ $(echo "$different" | wc -l) -ne 1 ]]; then
        echo "[docs-only] the paths-ignore lists differ:" >&2
        echo "$different" | sed 's/^/  /' >&2
        exit 1
    fi
    for entry in $different; do
        [[ "$entry" =~ ^[A-Za-z0-9._/-]+/\*\*$ ]] || { echo "[docs-only] unsupported entry: $entry" >&2; exit 1; }
    done
    echo "[docs-only] ✓ documents: $different"
    exit 0
fi

[[ $# -eq 2 ]] || { echo "usage: docs-only.sh <base> <head> | --check" >&2; exit 2; }
# Renames count on both sides: moving code into docs/ is not a document change.
changed=$(git -c core.quotePath=false diff --no-renames --name-only "$1" "$2") || exit 1
[[ -n "$changed" ]] || exit 1

entries=($(lists "${WORKFLOWS[0]}" | head -n 1))
[[ ${#entries[@]} -gt 0 ]] || exit 1
while IFS= read -r file; do
    document=0
    for entry in "${entries[@]}"; do
        [[ "$file" != "${entry%\*\*}"* ]] || document=1
    done
    [[ "$document" == 1 ]] || exit 1
done <<<"$changed"
