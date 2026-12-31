#!/usr/bin/env bash
# bdd-lint.sh — no '@ignore' in any tracked .feature file (no state, working tree only).
#
# A skipped scenario still leaves the suite green, so the tag is not allowed at all
# (docs/adr/adr-059-vertical-slices-without-the-kanban.md). Only tag lines count:
# a comment or a step that merely mentions the tag is not a violation. Matching is
# case-insensitive because Reqnroll ignores the case of the tag.
# Part of the ci-checks.sh gate (fast and full).
set -euo pipefail

REPO_ROOT="$(git rev-parse --show-toplevel)"
cd "$REPO_ROOT"

total=0
violations=0
while IFS= read -r f; do
    [[ -f "$f" ]] || continue # deleted in the working tree, not yet staged
    c=$(grep -cE '^[[:space:]]*Scenario( Outline| Template)?:' "$f" || true)
    total=$((total + c))
    hits=$(grep -niE '^[[:space:]]*@(.*[[:space:]]@)?ignore([[:space:]]|$)' "$f" || true)
    if [[ -n "$hits" ]]; then
        while IFS= read -r hit; do
            echo "[bdd-lint] FAIL $f:${hit%%:*}: '@ignore' is not allowed" >&2
            violations=$((violations + 1))
        done <<<"$hits"
    fi
done < <(git -c core.quotePath=false ls-files '*.feature')

if [[ "$violations" -ne 0 ]]; then
    echo "[bdd-lint] fix: make the scenario pass or, with the user's approval, delete it" >&2
    exit 1
fi

# A pathspec that stops matching would turn this check into one that always passes.
if [[ "$total" -eq 0 ]]; then
    echo "[bdd-lint] FAIL found no scenario in any tracked .feature file" >&2
    exit 1
fi

echo "[bdd-lint] ✓ no '@ignore' (${total} scenarios)"
