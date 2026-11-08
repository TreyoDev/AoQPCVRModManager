#!/usr/bin/env bash
# WP8: dev.sh deploy / lbr_check checks for Mod Manager v2 (no game is started). Needs a leased, stopped instance X
# and the plugin + fixture builds (./build.sh). Leaves X deployed with TestHarness only (v1 environment).
#   tests/scripts/wp8-deploy-checks.sh X
set -uo pipefail
X="${1:?instance letter}"
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
DEV="$(realpath -m "${AOQ_DEV_SH:?set AOQ_DEV_SH to the headless harness dev.sh}")"; JOB="$(dirname "$(dirname "$DEV")")"
G="$JOB/testenv/inst$X/game/BepInEx"; BASE="$JOB/testenv/game/BepInEx"
fails=0
ok()  { echo "PASS $*"; }
bad() { echo "FAIL $*"; fails=$((fails + 1)); }
chk() { local n="$1"; shift; if "$@"; then ok "$n"; else bad "$n"; fi; }
v1_restored() { # plugins/ = base game + TestHarness, patchers/ = base game, no v2 data, v1 cfg
  local d; d="$(diff -rq "$BASE/plugins" "$G/plugins" 2>&1)"
  [ "$d" = "Only in $G/plugins: TestHarness" ] || { echo "   plugins diff: $d"; return 1; }
  d="$(diff -rq "$BASE/patchers" "$G/patchers" 2>&1)"; [ -z "$d" ] || { echo "   patchers diff: $d"; return 1; }
  [ ! -e "$G/AoQModManager" ] && [ ! -e "$G/disabledPlugins" ] || { echo "   v2 data root / disabledPlugins left"; return 1; }
  if [ -f "$BASE/config/aoq.modManager.cfg" ]; then cmp -s "$BASE/config/aoq.modManager.cfg" "$G/config/aoq.modManager.cfg"
  else [ ! -e "$G/config/aoq.modManager.cfg" ]; fi || { echo "   aoq.modManager.cfg differs from the base game"; return 1; }
}
MM="$REPO/AoQModManager"
[ -f "$MM/bin/Release/AoQModManager.dll" ] && [ -f "$REPO/tests/fixtures-src/_MMFixtureA/bin/Release/_MMFixtureA.dll" ] || { echo "build first"; exit 1; }

# 1. deploy with v2 (+ shim + core projects + fixture A)
"$DEV" deploy "$X" "$MM" "$REPO/AoQModManager.Preloader" "$REPO/AoQModManager.Updater" "$REPO/tests/fixtures-src/_MMFixtureA" >/dev/null || bad "deploy with v2"
chk "with v2: plugins/AoQModManager/AoQModManager.dll" test -f "$G/plugins/AoQModManager/AoQModManager.dll"
chk "with v2: v1 plugins/AoQModManager.dll removed" test ! -e "$G/plugins/AoQModManager.dll"
chk "with v2: shim in patchers/AoQModManager/" test -f "$G/patchers/AoQModManager/AoQModManager.Preloader.dll"
chk "with v2: core in BepInEx/AoQModManager/bin/" test -f "$G/AoQModManager/bin/AoQModManager.Updater.dll"
chk "with v2: no plugins/AoQModManager.Preloader folder" test ! -e "$G/plugins/AoQModManager.Preloader"
chk "with v2: fixture A in plugins/_MMFixtureA/" test -f "$G/plugins/_MMFixtureA/_MMFixtureA.dll"
chk "UnRevive patcher kept" test -d "$G/patchers/UnRevive"

# 2. v2 traces of a test run, then a deploy with v2 keeps its data root; --fresh wipes it
mkdir -p "$G/AoQModManager/cache" "$G/disabledPlugins/Old" "$G/patchers/_MMFixturePatcher"
echo '{}' > "$G/AoQModManager/state.json"; : > "$G/disabledPlugins/Old/Old.dll"; : > "$G/patchers/_MMFixturePatcher/_MMFixturePatcher.dll"
printf '\n[Updates]\n\nCheckOnBoot = false\n' >> "$G/config/aoq.modManager.cfg"
"$DEV" deploy "$X" "$MM" >/dev/null || bad "redeploy with v2"
chk "with v2: data root kept without --fresh" test -f "$G/AoQModManager/state.json"
chk "foreign patcher (MM-installed fixture) removed" test ! -e "$G/patchers/_MMFixturePatcher"
chk "with v2: self-healed shim folder kept" test -d "$G/patchers/AoQModManager"
"$DEV" deploy "$X" "$MM" --fresh >/dev/null || bad "deploy with v2 --fresh"
chk "with v2 --fresh: data root and disabledPlugins wiped" bash -c "[ ! -e '$G/AoQModManager' ] && [ ! -e '$G/disabledPlugins' ]"

# 3. staged LeaderboardRedirector (stub name, .part download, backup copy, GUID inside an innocent name) is refused
stage() { mkdir -p "$(dirname "$G/AoQModManager/$1")"; printf '%s' "${2:-test stub, not the real LeaderboardRedirector}" > "$G/AoQModManager/$1"; }
for spec in "staging/tx1/files/BepInEx/plugins/LeaderboardRedirector/LeaderboardRedirector.dll" \
            "staging/tx2/dl/leaderboardredirector.dll.part" \
            "backup/tx3/BepInEx/plugins/LeaderboardRedirector/LeaderboardRedirector.dll" \
            "staging/tx4/files/BepInEx/plugins/Innocent/Innocent.dll|guid"; do
  path="${spec%|guid}"; content=""; [ "$spec" != "$path" ] && content="xx treyo.aoq.leaderboardredirector xx"
  stage "$path" "$content"; mkdir -p "$G/AoQModManager/staging/keep"; : > "$G/AoQModManager/staging/keep/manifest.json"
  out="$("$DEV" deploy "$X" "$MM" 2>&1)"; rc=$?
  tx="$(cut -d/ -f2 <<< "$path")"; top="$(cut -d/ -f1 <<< "$path")"
  if [ "$top" = staging ]; then gone="$G/AoQModManager/staging/$tx"; else gone="$G/AoQModManager/$path"; fi
  chk "lbr_check refuses $path (rc=$rc)" bash -c "[ $rc != 0 ] && grep -q 'LeaderboardRedirector must never' <<< \"\$1\" && [ ! -e '$gone' ] && [ -f '$G/AoQModManager/staging/keep/manifest.json' ]" _ "$out"
done
mkdir -p "$G/AoQModManager/staging/tx5/files/BepInEx/plugins/LeaderboardRedirector"; : > "$G/AoQModManager/staging/tx5/files/BepInEx/plugins/LeaderboardRedirector/.teststub"
stage "staging/tx5/files/BepInEx/plugins/LeaderboardRedirector/LeaderboardRedirector.dll"
out="$("$DEV" start "$X" 2>&1)"; rc=$?
chk "start refuses a staged stub even with .teststub (rc=$rc)" bash -c "[ $rc != 0 ] && grep -q 'staged by the Mod Manager' <<< \"\$1\"" _ "$out"
"$DEV" stop "$X" >/dev/null 2>&1
stage "../disabledPlugins/LeaderboardRedirector/LeaderboardRedirector.dll"
out="$("$DEV" deploy "$X" "$MM" 2>&1)"; rc=$?
chk "lbr_check also scans disabledPlugins/ (rc=$rc)" bash -c "[ $rc != 0 ] && [ ! -e '$G/disabledPlugins/LeaderboardRedirector/LeaderboardRedirector.dll' ]"

# 4. deploy without v2 restores v1 exactly
mkdir -p "$G/patchers/AoQModManager" "$G/AoQModManager/backup/tx9" "$G/disabledPlugins/X"
"$DEV" deploy "$X" "$REPO/tests/fixtures-src/_MMFixtureA" >/dev/null || bad "deploy without v2"
chk "without v2: fixture A deployed" test -f "$G/plugins/_MMFixtureA/_MMFixtureA.dll"
rm -rf "$G/plugins/_MMFixtureA"
chk "without v2: plugins/ = base + TestHarness, patchers/ = base, no v2 data, v1 cfg (after removing _MMFixtureA)" v1_restored
rm -f "$G/plugins/AoQModManager.dll"
"$DEV" deploy "$X" >/dev/null || bad "plain deploy"
chk "missing v1 DLL restored by a plain deploy" v1_restored
echo "deploy checks: $fails failure(s)"
[ "$fails" = 0 ]
