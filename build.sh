#!/usr/bin/env bash
# AoQ Mod Manager v2: build every project with mono msbuild and print PASS/FAIL per project.
#
#   ./build.sh               release flavour: plugin (+ preloader shim + updater core, embedded), unit runner, and
#                            every csproj under tests/probes/*/ and tests/fixtures-src/*/ that exists
#   ./build.sh --test        test flavour (AOQMM_TESTBUILD, TestHooks, TEST BUILD marker) for headless dev.sh runs
#   ./build.sh --unit        also run the unit tests (mono tests/unit/bin/Release/MMUnit.exe); exit 1 on failures
#   ./build.sh --core        only the plugin/shim/core + unit runner (skip probes and fixture plugins)
#   VERBOSE=1 ./build.sh     full compiler output for failures
#   AoQGameDir=/path ./build.sh   reference another game install (default <repo>/gameref/, see Directory.Build.props)
#
# Output: <Project>/bin/Release/<Assembly>.dll (both flavours; the DLL carries the test marker in the test flavour).
# Deploy for headless tests: copy <Project>/bin/Release/*.dll into a test game's BepInEx/plugins/AoQModManager/.
# Release zips come only from ./package.sh (clean Package configuration, refuses test builds).
set -uo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
LOGDIR="$ROOT/.buildlogs"; mkdir -p "$LOGDIR"
test=false unit=0 core=0
for a in "$@"; do
  case "$a" in
    --test) test=true ;;
    --unit) unit=1 ;;
    --core) core=1 ;;
    -h|--help) sed -n '2,16p' "$0"; exit 0 ;;
    *) echo "unknown option: $a" >&2; exit 2 ;;
  esac
done
props=(-p:Configuration=Release -p:AoQMMTestBuild=$test)
[ -n "${AoQGameDir:-}" ] && props+=("-p:AoQGameDir=${AoQGameDir%/}/")

MARKER_RE='\x0fAoQMM\.TestBuild\x04true'
has_marker() { LC_ALL=C grep -qaP "$MARKER_RE" "$1"; }

fail=0
# build_one <csproj> <expected dll...>
build_one() {
  local proj="$1"; shift
  local name; name="$(basename "$proj" .csproj)"
  local log="$LOGDIR/$name.log"
  if msbuild -restore -nologo -nr:false -v:m "${props[@]}" "$proj" > "$log" 2>&1; then
    local d missing=""
    for d in "$@"; do [ -f "$d" ] || missing+=" ${d#"$ROOT"/}"; done
    if [ -n "$missing" ]; then echo "FAIL $name (missing:$missing)"; fail=1; return 1; fi
    local warns; warns=$(grep -c "warning CS" "$log" || true)
    local flav=""; [ "$test" = true ] && [ -n "${1:-}" ] && { has_marker "$1" && flav=" TEST BUILD" || { echo "FAIL $name (test flavour requested but no marker in ${1#"$ROOT"/})"; fail=1; return 1; }; }
    echo "PASS $name ($warns warning(s))$flav"
  else
    echo "FAIL $name  (log: ${log#"$ROOT"/})"
    if [ "${VERBOSE:-0}" = 1 ]; then cat "$log"; else
      grep -E "error [A-Z]+[0-9]+" "$log" | sed "s|$ROOT/||g; s| \[.*||" | sort -u | head -n 20 | sed 's/^/     /'
    fi
    fail=1; return 1
  fi
}

R="bin/Release"
build_one "$ROOT/AoQModManager/AoQModManager.csproj" \
  "$ROOT/AoQModManager/$R/AoQModManager.dll" \
  "$ROOT/AoQModManager.Preloader/$R/AoQModManager.Preloader.dll" \
  "$ROOT/AoQModManager.Updater/$R/AoQModManager.Updater.dll"
build_one "$ROOT/tests/unit/MMUnit.csproj" "$ROOT/tests/unit/$R/MMUnit.exe"

if [ "$core" = 0 ]; then
  for proj in "$ROOT"/tests/probes/*/*.csproj "$ROOT"/tests/fixtures-src/*/*.csproj; do
    [ -f "$proj" ] || continue
    build_one "$proj" "$(dirname "$proj")/$R/$(basename "$proj" .csproj).dll"
  done
fi

if [ "$unit" = 1 ] && [ -f "$ROOT/tests/unit/$R/MMUnit.exe" ]; then
  mono "$ROOT/tests/unit/$R/MMUnit.exe" || fail=1
fi
[ "$fail" = 0 ] && echo "build OK$( [ "$test" = true ] && echo ' (test flavour)')" || { echo "build FAILED"; exit 1; }
