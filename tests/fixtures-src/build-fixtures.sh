#!/usr/bin/env bash
# Build the Mod Manager v2 test fixtures (WP8):
#   1. fixture plugins at every version the scenarios need -> tests/fixtures/_artifacts/<Name>-<ver>.dll
#   2. icons, zip packages, a dummy Quest .so (make-assets.py)
#   3. tests/fixtures/<scenario>/registry*.json from scenarios/*.src.json via server/scripts/fill-registry.mjs --from-dir
#
#   tests/fixtures-src/build-fixtures.sh           rebuild everything (DLLs are deterministic: no PDB, same refs)
#   tests/fixtures-src/build-fixtures.sh --check   rebuild into a temp dir and compare with the checked-in artifacts
#                                                  and registries byte for byte (exit 1 on any difference)
#   tests/fixtures-src/build-fixtures.sh --registries   only step 3 (after editing a scenario)
# The game references come from AoQGameDir (default <repo>/gameref/, see Directory.Build.props).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
ART="$REPO/tests/fixtures/_artifacts"
mode=build
case "${1:-}" in --check) mode=check ;; --registries) mode=reg ;; "") ;; *) echo "usage: $0 [--check|--registries]" >&2; exit 2 ;; esac
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

# project  version  artifact name
BUILDS=(
  "_MMFixtureA 0.9.0 MMFixtureA-0.9.0.dll"
  "_MMFixtureA 1.0.0 MMFixtureA-1.0.0.dll"
  "_MMFixtureA 1.1.0 MMFixtureA-1.1.0.dll"
  "_MMFixtureA 1.2.0 MMFixtureA-1.2.0.dll"
  "_MMFixtureB 1.0.0 MMFixtureB-1.0.0.dll"
  "_MMFixturePatcher 1.0.0 MMFixturePatcher-1.0.0.dll"
  "_MMBrokenManager 2.99.0 MMBrokenManager-2.99.0.dll"
)

build_into() { # dir
  local out="$1" b proj ver name log
  mkdir -p "$out"
  for b in "${BUILDS[@]}"; do
    read -r proj ver name <<< "$b"
    log="$REPO/.buildlogs/fixture-$proj-$ver.log"; mkdir -p "$REPO/.buildlogs"
    props=(-p:Configuration=Release -p:AoQMMTestBuild=false -p:FixtureVersion="$ver"
           -p:OutputPath="bin/Fixture-$ver/" -p:IntermediateOutputPath="obj/Fixture-$ver/")
    [ -n "${AoQGameDir:-}" ] && props+=("-p:AoQGameDir=${AoQGameDir%/}/")
    if ! msbuild -restore -nologo -nr:false -v:m "${props[@]}" "$HERE/$proj/$proj.csproj" > "$log" 2>&1; then
      echo "FAIL $proj $ver (log: ${log#"$REPO"/})"; grep -E "error [A-Z]+[0-9]+" "$log" | sort -u | head -n 10; exit 1
    fi
    cp "$HERE/$proj/bin/Fixture-$ver/$proj.dll" "$out/$name"
    echo "built $name"
  done
  python3 -I "$HERE/make-assets.py" "$out"
}

if [ "$mode" = build ]; then
  build_into "$ART"
  node "$HERE/gen-fixtures.mjs"
elif [ "$mode" = reg ]; then
  node "$HERE/gen-fixtures.mjs"
else
  tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
  build_into "$tmp/art" > "$tmp/build.out" || { cat "$tmp/build.out"; exit 1; }
  diffs=0
  while IFS= read -r -d '' f; do
    rel="${f#"$tmp/art/"}"
    if ! cmp -s "$f" "$ART/$rel"; then echo "DIFFERS: _artifacts/$rel"; diffs=$((diffs + 1)); fi
  done < <(find "$tmp/art" -type f -print0)
  [ "$diffs" = 0 ] && echo "artifacts: rebuilt byte-identical ($(find "$tmp/art" -type f | wc -l) files)"
  node "$HERE/gen-fixtures.mjs" --check || diffs=$((diffs + 1))
  [ "$diffs" = 0 ] || { echo "fixture check FAILED"; exit 1; }
  echo "fixture check OK"
fi
