#!/usr/bin/env bash
# source-lint.sh — cheap, mechanically-checkable bans that reflection / NetArchTest /
# the compiler cannot see on their own: C# syntax living in method bodies (constructor
# calls, parameter names) rather than the type graph, plus repo-hygiene checks (e.g. MSBuild
# XML validity, scripts staying bash-3.2 compatible, one .NET SDK version). Part of the
# ci-checks.sh gate (runs in both fast and full modes).
set -euo pipefail

REPO_ROOT="$(git rev-parse --show-toplevel)"
SRC="$REPO_ROOT/backend/src"
status=0

# Rule (CLAUDE.md / exceptions.rule.md §A): never `new Failure(...)` — construct via
# FailureProvider.CreateFailure(*FailureCodes.X). The sole legitimate construction is the
# factory itself, FailureProvider.cs.
new_failure=$(grep -rnE 'new Failure\(' "$SRC" --include='*.cs' \
    | grep -v '/obj/' | grep -v '/FailureProvider\.cs:' || true)
if [[ -n "$new_failure" ]]; then
    echo "[source-lint] forbidden 'new Failure(' — use FailureProvider.CreateFailure():" >&2
    echo "$new_failure" | sed 's/^/  /' >&2
    status=1
fi

# Rule (exceptions.rule.md §E): failure codes are referenced via *FailureCodes constants,
# never as a bare string literal — `CreateFailure("FOO")` should be `CreateFailure(XFailureCodes.Foo)`.
bare_code=$(grep -rnE 'CreateFailure\("' "$SRC" --include='*.cs' \
    | grep -v '/obj/' || true)
if [[ -n "$bare_code" ]]; then
    echo "[source-lint] bare-string failure code — use a *FailureCodes constant:" >&2
    echo "$bare_code" | sed 's/^/  /' >&2
    status=1
fi

# Rule (CLAUDE.md / naming.guide.md §B): CancellationToken parameters are named `cancel`,
# never `cancellationToken` or `ct`.
bad_cancel=$(grep -rnE 'CancellationToken (cancellationToken|ct)\b' "$SRC" --include='*.cs' \
    | grep -v '/obj/' || true)
if [[ -n "$bad_cancel" ]]; then
    echo "[source-lint] CancellationToken must be named 'cancel' (not cancellationToken / ct):" >&2
    echo "$bad_cancel" | sed 's/^/  /' >&2
    status=1
fi

# Rule (docs/adr/adr-038-hotpath-capacity-and-overload.md Implementation Rule 6): pooled connections
# are returned without a reset, so nothing may change session-level state. Uppercase SQL only.
session_state=$(grep -rnE "\"[^\"]*\b(SET (SESSION|search_path|statement_timeout|lock_timeout|ROLE|TIME ZONE)|LISTEN |CREATE TEMP|pg_(try_)?advisory_lock(_shared)?\()" \
    "$SRC" --include='*.cs' | grep -v '/obj/' | grep -v '/Migrations/' || true)
if [[ -n "$session_state" ]]; then
    echo "[source-lint] session-level database state leaks to the next user of the connection — use a transaction-level form:" >&2
    echo "$session_state" | sed 's/^/  /' >&2
    status=1
fi

# Rule (tasks/lessons/20260704-msbuild-xml-comment-double-dash-nu1015.md): every
# MSBuild props/targets file must be well-formed XML — an XML
# comment containing `--` silently invalidates the whole file (NU1015) instead of failing
# loudly, so validity is checked directly rather than trusting `dotnet restore` to complain.
bad_xml=""
while IFS= read -r f; do
    full="$REPO_ROOT/$f"
    if ! python3 -c 'import sys, xml.dom.minidom; xml.dom.minidom.parse(sys.argv[1])' "$full" >/dev/null 2>&1; then
        bad_xml="${bad_xml}${full}"$'\n'
    fi
done < <(git -C "$REPO_ROOT" ls-files '*.props' '*.targets')
if [[ -n "$bad_xml" ]]; then
    echo "[source-lint] invalid MSBuild XML — a comment containing '--' would make MSBuild silently skip the whole file (NU1015):" >&2
    echo "$bad_xml" | sed 's/^/  /' >&2
    status=1
fi

# Rule (tasks/lessons/20260705-bash-3-2-compat.md): repo scripts must stay
# bash 3.2 compatible — `mapfile`/`readarray` are bash 4+ builtins, and `trap ... RETURN`
# does not fire when a function aborts under `set -e`. Excludes this file itself, whose
# rule text below is a literal self-match, not a violation.
bash_compat=$(grep -rnE '\bmapfile\b|\breadarray\b|trap .* RETURN' "$REPO_ROOT/scripts" --include='*.sh' \
    | grep -v '/source-lint\.sh:' || true)
if [[ -n "$bash_compat" ]]; then
    echo "[source-lint] bash 3.2 incompatible construct (mapfile / readarray / trap ... RETURN):" >&2
    echo "$bash_compat" | sed 's/^/  /' >&2
    status=1
fi

# Rule (tasks/lessons/20260712-pipe-while-subshell-dead-lint.md): no `while` on the right of a pipe, on the
# same line or the next one. It runs in a subshell, so a violation counted inside it is lost and the gate
# passes. Use `while ...; done < <(cmd)`.
pipe_while=$(git -C "$REPO_ROOT" ls-files -z --cached --others --exclude-standard -- '*.sh' 'scripts/git-hooks/*' \
    | (cd "$REPO_ROOT" && xargs -0 awk '
        FNR == 1 { piped = 0 }
        /^[[:space:]]*#/ { next }
        /[^|]\|[[:space:]]*while([[:space:]]|$)/ || (piped && /^[[:space:]]*while([[:space:]]|$)/) {
            print FILENAME ":" FNR ": " $0
        }
        { piped = /[^|]\|[[:space:]]*\\?$/ }'))
if [[ -n "$pipe_while" ]]; then
    echo "[source-lint] 'while' on the right of a pipe loses its variables — use 'done < <(cmd)':" >&2
    echo "$pipe_while" | sed 's/^/  /' >&2
    status=1
fi

# Rule (.claude/references/dotnet/di.rule.md §C): Scoped services (Handler/Service/Repository)
# must have dependencies injected directly, never build a child scope via
# IServiceScopeFactory.CreateScope() — that pattern is reserved for Singleton Middleware
# avoiding captive dependencies (di.rule.md §C's CookieValidationMiddleware example).
# *Middleware.cs, *BackgroundService.cs (ADR-032 §4) and Program.cs are exempt as the
# legitimate call sites.
bad_scope=$(grep -rnE 'IServiceScopeFactory|\.CreateScope\(' "$SRC" --include='*.cs' \
    | grep -v '/obj/' | grep -vE '/[^/]*(Middleware|BackgroundService)\.cs:' | grep -vE '/Program\.cs:' || true)
if [[ -n "$bad_scope" ]]; then
    echo "[source-lint] forbidden IServiceScopeFactory / .CreateScope( outside *Middleware.cs / *BackgroundService.cs / Program.cs — Scoped services inject dependencies directly (di.rule.md §C):" >&2
    echo "$bad_scope" | sed 's/^/  /' >&2
    status=1
fi

# Rule (tasks/lessons/20260710-generated-code-marker-is-full-analyzer-exemption.md):
# `generated_code = true` makes Roslyn skip every analyzer rule for matching files
# (not just formatting) and changes their nullable context, so it is reserved for
# true tool artifacts — currently only EF Core migrations. Any occurrence under an
# .editorconfig section whose glob does not mention Migrations is a silent
# analyzer blind spot (the 2026-07-10 CA1310 incident hid behind exactly this).
bad_generated=""
while IFS= read -r f; do
    hits=$(awk -v file="$f" '
        /^\[/ { section = $0 }
        /^[[:space:]]*generated_code[[:space:]]*=[[:space:]]*true/ && section !~ /Migrations/ {
            print file ":" FNR ": " $0 "  (section: " (section == "" ? "<global>" : section) ")"
        }' "$REPO_ROOT/$f" || true)
    if [[ -n "$hits" ]]; then
        bad_generated="${bad_generated}${hits}"$'\n'
    fi
done < <(git -C "$REPO_ROOT" ls-files '*.editorconfig')
if [[ -n "$bad_generated" ]]; then
    echo "[source-lint] 'generated_code = true' outside a Migrations section — whole-file analyzer exemption is reserved for tool artifacts, never hand-written files:" >&2
    echo "$bad_generated" | sed 's/^/  /' >&2
    status=1
fi

# Rule (docs/operations.md「Image」): the SDK images and global.json name the same SDK. A newer image in the
# same feature band still builds, so nothing else notices the difference.
sdk_version=$(sed -nE 's/.*"version": *"([^"]+)".*/\1/p' "$REPO_ROOT/global.json")
bad_sdk=$(git -C "$REPO_ROOT" grep -nE '^FROM .*dotnet/sdk:' -- '*Dockerfile' \
    | grep -vF "dotnet/sdk:${sdk_version}@" | grep -vE "dotnet/sdk:${sdk_version//./\\.}( |$)" || true)
if [[ -z "$sdk_version" || -n "$bad_sdk" ]]; then
    echo "[source-lint] .NET SDK image differs from global.json (${sdk_version:-version not found}):" >&2
    echo "$bad_sdk" | sed 's/^/  /' >&2
    status=1
fi

if [[ $status -eq 0 ]]; then
    echo "[source-lint] ✓ no forbidden patterns"
fi
exit $status
