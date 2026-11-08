#!/usr/bin/env bash
# AoQ Mod Manager v2: release package. Always a CLEAN build in the Package configuration (bin/Package, obj/Package)
# without the test flag; refuses to package any DLL carrying the test marker
# ([assembly: AssemblyMetadata("AoQMM.TestBuild","true")], also inside the embedded shim/core payload).
#
#   ./package.sh                   -> dist/AoQModManager-<version>.zip (+ .sha256), prints the SHA-256 and size
#   ./package.sh --verify PATH...  only check DLLs / directories / zips for the test marker (exit 1 if any has it)
#
# Zip layout (extract into the game folder):
#   BepInEx/plugins/AoQModManager/AoQModManager.dll
#   BepInEx/patchers/AoQModManager/AoQModManager.Preloader.dll
#   BepInEx/AoQModManager/bin/AoQModManager.Updater.dll
# plus ModMenuBridge.cs and README.md under AoQModManager-docs/ when they exist.
# AOQMM_PACKAGE_FORCE_TESTBUILD=1 builds the payload WITH the test flag: for testing the refusal only.
set -uo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
MARKER_RE='\x0fAoQMM\.TestBuild\x04true'
has_marker() { LC_ALL=C grep -qaP "$MARKER_RE" "$1"; }

# verify_paths PATH... : 0 = clean; prints every offending DLL
verify_paths() {
  local bad=0 p f tmp
  for p in "$@"; do
    if [ -d "$p" ]; then
      while IFS= read -r -d '' f; do has_marker "$f" && { echo "TEST BUILD: ${f#"$ROOT"/}"; bad=1; }; done \
        < <(find "$p" -type f \( -iname '*.dll' -o -iname '*.exe' \) -print0)
    elif [[ "${p,,}" == *.zip ]]; then
      tmp="$(mktemp -d)"; unzip -q -o "$p" -d "$tmp" || { echo "cannot read $p"; rm -rf "$tmp"; return 2; }
      while IFS= read -r -d '' f; do has_marker "$f" && { echo "TEST BUILD: $(basename "$p"):${f#"$tmp"/}"; bad=1; }; done \
        < <(find "$tmp" -type f \( -iname '*.dll' -o -iname '*.exe' \) -print0)
      rm -rf "$tmp"
    elif [ -f "$p" ]; then has_marker "$p" && { echo "TEST BUILD: ${p#"$ROOT"/}"; bad=1; }
    else echo "no such file: $p"; return 2; fi
  done
  return $bad
}

if [ "${1:-}" = --verify ]; then
  shift; [ $# -gt 0 ] || { echo "usage: package.sh --verify PATH..." >&2; exit 2; }
  if verify_paths "$@"; then echo "OK: no test-build marker"; exit 0; else echo "REFUSED: test build(s) found"; exit 1; fi
fi

flag=false
[ "${AOQMM_PACKAGE_FORCE_TESTBUILD:-0}" = 1 ] && { flag=true; echo "(AOQMM_PACKAGE_FORCE_TESTBUILD=1: building WITH the test flag to check the refusal)"; }
projs=(AoQModManager AoQModManager.Preloader AoQModManager.Updater)
for p in "${projs[@]}"; do rm -rf "$ROOT/$p/bin/Package" "$ROOT/$p/obj/Package" "$ROOT/$p/obj/Package-Test"; done
log="$ROOT/.buildlogs/package.log"; mkdir -p "$ROOT/.buildlogs"
props=(-p:Configuration=Package -p:AoQMMTestBuild=$flag)
[ -n "${AoQGameDir:-}" ] && props+=("-p:AoQGameDir=${AoQGameDir%/}/")
if ! msbuild -restore -nologo -nr:false -v:m -t:Rebuild "${props[@]}" "$ROOT/AoQModManager/AoQModManager.csproj" > "$log" 2>&1; then
  echo "FAIL package build (log: ${log#"$ROOT"/})"
  grep -E "error [A-Z]+[0-9]+" "$log" | sed "s|$ROOT/||g; s| \[.*||" | sort -u | head -n 20 | sed 's/^/     /'
  exit 1
fi
plugin="$ROOT/AoQModManager/bin/Package/AoQModManager.dll"
shim="$ROOT/AoQModManager.Preloader/bin/Package/AoQModManager.Preloader.dll"
core="$ROOT/AoQModManager.Updater/bin/Package/AoQModManager.Updater.dll"
for f in "$plugin" "$shim" "$core"; do [ -f "$f" ] || { echo "FAIL: missing ${f#"$ROOT"/}"; exit 1; }; done
if ! verify_paths "$plugin" "$shim" "$core"; then
  echo "REFUSED: the package payload carries the test-build marker; nothing was written to dist/"
  exit 1
fi
for r in AoQModManager.Embedded.AoQModManager.Preloader.dll AoQModManager.Embedded.AoQModManager.Updater.dll; do
  LC_ALL=C grep -qaF "$r" "$plugin" || { echo "FAIL: embedded resource $r missing from the plugin"; exit 1; }
done

ver="$(sed -n 's:.*<AoQMMVersion>\(.*\)</AoQMMVersion>.*:\1:p' "$ROOT/Directory.Build.props" | head -n1)"
[ -n "$ver" ] || { echo "FAIL: no AoQMMVersion in Directory.Build.props"; exit 1; }
dist="$ROOT/dist"; stage="$dist/.stage"; zipf="$dist/AoQModManager-$ver.zip"
rm -rf "$stage"; mkdir -p "$stage/BepInEx/plugins/AoQModManager" "$stage/BepInEx/patchers/AoQModManager" "$stage/BepInEx/AoQModManager/bin"
cp "$plugin" "$stage/BepInEx/plugins/AoQModManager/"
cp "$shim" "$stage/BepInEx/patchers/AoQModManager/"
cp "$core" "$stage/BepInEx/AoQModManager/bin/"
if [ -f "$ROOT/Bridge/ModMenuBridge.cs" ] || [ -f "$ROOT/docs/README.md" ]; then
  mkdir -p "$stage/AoQModManager-docs"
  for f in "$ROOT/Bridge/ModMenuBridge.cs" "$ROOT/docs/README.md" "$ROOT/docs/API.md" "$ROOT/docs/REGISTRY.md" "$ROOT/docs/MIGRATION.md"; do
    [ -f "$f" ] && cp "$f" "$stage/AoQModManager-docs/"
  done
fi
find "$stage" -exec touch -h -d '2026-01-01 00:00:00' {} +   # reproducible zip timestamps
rm -f "$zipf" "$zipf.sha256"
(cd "$stage" && zip -q -X -r "$zipf" . ) || { echo "FAIL: zip"; exit 1; }
rm -rf "$stage"
verify_paths "$zipf" >/dev/null || { rm -f "$zipf"; echo "REFUSED: marker found in the zip"; exit 1; }
sha="$(sha256sum "$zipf" | cut -d' ' -f1)"; size="$(stat -c %s "$zipf")"
echo "$sha  $(basename "$zipf")" > "$zipf.sha256"
echo "PACKAGED ${zipf#"$ROOT"/} ($size bytes) sha256 $sha"
