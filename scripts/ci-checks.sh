#!/usr/bin/env bash
# ci-checks.sh — the single source of truth for this repo's checks.
#
# One script, so the subsets can never drift from the full gate:
#   full  → 7 cheap checks (format, adr-lint, hook-smoke, zh-lint, source-lint,
#           machinery-check, bdd-lint) + restore/build/test     (pre-push hook)
#   fast  → the same 7 cheap checks only, no build/test         (pre-commit hook)
#   static, shard <1-4>, coverage <dir>
#         → `full` in pieces that CI runs side by side          (docs/adr/adr-049)
#
# Invariant: static + all shards + coverage run the same functions over the same tests as
# `full`, so "passes pre-push" means "passes ci.yml and static.yml". The security scans (code-scanning.yml) are not
# part of it; scripts/deploy-scan.sh can be run locally. `fast` is a quick pre-commit early-warning —
# a strict subset of the same commands, not a separate gate.
#
# Notes:
#   - Checks the working tree (what is on disk), not the staged index.
#   - `full` runs Testcontainers-based BDD tests, so it needs Docker running;
#     `fast` does not touch Docker.
set -euo pipefail

REPO_ROOT="$(git rev-parse --show-toplevel)"
cd "$REPO_ROOT"
SOLUTION="backend/ApiKeyManagement.slnx"
MODE="${1:-full}"

# Must run before format_check: `dotnet format` restores implicitly and hides the reason when
# that restore fails. --force matters locally: an up-to-date restore is a no-op that skips the
# NuGet vulnerability audit (ADR-015), so newly published advisories would only fail in CI.
restore_audited() {
    # Locked: a packages.lock.json that no longer matches its project fails here instead of being
    # rewritten. After changing a package: dotnet restore $SOLUTION --force-evaluate
    echo "[ci-checks] restore (locked; forced, so the NuGet audit re-runs)"
    dotnet restore "$SOLUTION" --force --locked-mode
}

format_check() {
    echo "[ci-checks] format --verify-no-changes"
    dotnet format "$SOLUTION" --verify-no-changes
}

adr_lint() {
    echo "[ci-checks] adr structural lint"
    bash "$REPO_ROOT/scripts/adr-lint.sh"
}

hook_smoke() {
    echo "[ci-checks] hook smoke test (shared Claude/Codex parity)"
    bash "$REPO_ROOT/scripts/hook-smoke.sh"
}

zh_lint() {
    echo "[ci-checks] zh lint (no Simplified Chinese in tracked files)"
    bash "$REPO_ROOT/scripts/zh-lint.sh"
}

source_lint() {
    echo "[ci-checks] source lint (C# bans / msbuild xml / bash 3.2 compat)"
    bash "$REPO_ROOT/scripts/source-lint.sh"
}

machinery_check() {
    echo "[ci-checks] machinery check (settings/hooks wiring + doc pointer integrity)"
    bash "$REPO_ROOT/scripts/machinery-check.sh"
    bash "$REPO_ROOT/scripts/docs-only.sh" --check
}

bdd_lint() {
    echo "[ci-checks] bdd lint (no @ignore in .feature files)"
    bash "$REPO_ROOT/scripts/bdd-lint.sh"
}

static_checks() {
    format_check
    adr_lint
    hook_smoke
    zh_lint
    source_lint
    machinery_check
    bdd_lint
}

COVERAGE_DIR="${CI_COVERAGE_DIR:-${TMPDIR:-/tmp}/ci-checks-coverage}"

# build_and_test [test filter]
build_and_test() {
    echo "[ci-checks] build (Release)"
    dotnet build "$SOLUTION" --no-restore -c Release
    echo "[ci-checks] test (unit + architecture + BDD functional)${1:+, filter: $1}"
    # Only the default directory is ours to empty; one given by the caller must be new.
    [[ -n "${CI_COVERAGE_DIR:-}" ]] || rm -rf "$COVERAGE_DIR"
    mkdir "$COVERAGE_DIR"
    dotnet test "$SOLUTION" --no-build -c Release ${1:+--filter "$1"} \
        --collect:"XPlat Code Coverage" --results-directory "$COVERAGE_DIR"
}

coverage_gate() {
    echo "[ci-checks] Handler coverage gate (docs/adr/adr-014-handler-coverage-gate.md)"
    bash "$REPO_ROOT/scripts/coverage-check.sh" "$1"
}

SHARDS=4

# Groups of about equal duration, by the first letters of the class name. The last two are defined by
# exclusion, so a new test class always lands in exactly one group.
shard_filter() {
    local messaging="FunctionalTests.Messaging."
    local groups=("O S" "K M T AuditP") filters=() rest="" group prefix filter
    for group in "${groups[@]}"; do
        filter=""
        for prefix in $group; do
            filter="${filter:+$filter|}FullyQualifiedName~${messaging}${prefix}"
            rest="${rest}&FullyQualifiedName!~${messaging}${prefix}"
        done
        filters+=("$filter")
    done
    filters+=("FullyQualifiedName~${messaging}${rest}" "FullyQualifiedName!~${messaging}")
    case "$1" in
        [1-$SHARDS]) echo "${filters[$(($1 - 1))]}" ;;
        *) echo "usage: ci-checks.sh shard <1-$SHARDS>" >&2; return 2 ;;
    esac
}

case "$MODE" in
    fast)
        # Cheap, Docker-free early warning for every commit.
        static_checks
        ;;
    full)
        # Complete gate. Cheap checks first so a format/adr/source
        # error fails in seconds instead of after a full build+test.
        restore_audited
        static_checks
        build_and_test
        coverage_gate "$COVERAGE_DIR"
        ;;
    static)
        restore_audited
        static_checks
        ;;
    shard)
        filter=$(shard_filter "${2:-}")
        restore_audited
        log=$(mktemp)
        trap 'rm -f "$log"' EXIT
        export DOTNET_CLI_UI_LANGUAGE=en # the check below reads the summary line
        build_and_test "$filter" | tee "$log"
        # `dotnet test` succeeds when a filter matches nothing.
        if ! grep -qE 'Passed: +[1-9][0-9]*,.*FunctionalTests\.dll' "$log"; then
            echo "[ci-checks] shard $2 ran no functional tests — fix shard_filter" >&2
            exit 1
        fi
        ;;
    coverage)
        dir="${2:?usage: ci-checks.sh coverage <dir>}"
        groups=$(find "$dir" -mindepth 1 -maxdepth 1 -type d -name 'coverage-*' | wc -l | tr -d ' ')
        if [[ "$groups" -ne "$SHARDS" ]]; then
            echo "[ci-checks] expected the reports of $SHARDS shards, found $groups" >&2
            exit 1
        fi
        coverage_gate "$dir"
        ;;
    *)
        echo "usage: ci-checks.sh [fast|full|static|shard <1-4>|coverage <dir>]" >&2
        exit 2
        ;;
esac

echo "[ci-checks] ✓ ${MODE} checks passed"
