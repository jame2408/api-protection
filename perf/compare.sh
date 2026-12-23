#!/usr/bin/env bash
# A/B 比較兩組結果目錄（perf/results/<label>，內含 run-1、run-2…）。
set -euo pipefail

if [[ $# -ne 2 ]]; then
    echo "usage: perf/compare.sh <基準結果目錄> <新結果目錄>" >&2
    exit 2
fi

exec python3 -I "$(dirname "${BASH_SOURCE[0]}")/lib/compare.py" "$1" "$2"
