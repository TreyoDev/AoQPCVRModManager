#!/usr/bin/env bash
# WP6 headless test run (update engine): one instance (default E), 7 boots, fixture server scenarios.
#   tests/scripts/wp6-headless.sh [X] [owner]     results -> $OUT (default .buildlogs/wp6-headless.txt), exit 1 on any FAIL
# Needs a test build (./build.sh --test) and the fixture plugins (./build.sh builds them).
set -uo pipefail
X="${1:-E}"; O="${2:-WP6}"
R="$(cd "$(dirname "$0")/../.." && pwd)"
D="$(realpath -m "${AOQ_DEV_SH:?set AOQ_DEV_SH to the headless harness dev.sh}")"; DJ="$(dirname "$(dirname "$D")")"
G="$DJ/testenv/inst$X/game/BepInEx"
L="$G/LogOutput.log"
FL="$DJ/testenv/inst$X/fixture-requests.log"
OUT="${OUT:-$R/.buildlogs/wp6-headless.txt}"
RELSHIM="${RELSHIM:-}"     # optional: a different (release-flavour) shim build for the rename-aside test
mkdir -p "$(dirname "$OUT")"; : > "$OUT"
fails=0
say()  { echo "$*" | tee -a "$OUT"; }
pass() { say "PASS $*"; }
fail() { say "FAIL $*"; fails=$((fails + 1)); }
chk()  { local name="$1"; shift; if "$@"; then pass "$name"; else fail "$name"; fi; }
has()  { grep -q -- "$2" <<< "$1"; }
logh() { grep -c -- "$1" "$L" 2>/dev/null || true; }
gets() { grep -c ' GET /registry' "$FL" 2>/dev/null || true; }
hk()   { "$D" do "$X" "call AoQModManager.TestHooks $*" 90 2>&1 | tail -n 1 | cut -c1-900; }
hset() { "$D" do "$X" "set $1 $2" 30 2>&1 | tail -n 1 | cut -c1-300; }
nap()  { "$D" do "$X" "sleep $1" $(( $1 + 30 )) >/dev/null 2>&1; }
waitop() { local i r; for i in $(seq 1 40); do r="$(hk LastOp)"; has "$r" running || { echo "$r"; return 0; }; nap 1; done; echo "$r"; }
waitcheck() { local i r; nap 2; for i in $(seq 1 30); do r="$(hk UpdateState)"; has "$r" "checking=0" && { echo "$r"; return 0; }; nap 1; done; echo "$r"; }
boot() { "$D" boot "$X" > /dev/null 2>&1 || { fail "boot $1"; return 1; }; say "-- boot $1 ok"; }
stopx() { "$D" stop "$X" > /dev/null 2>&1; }
URL="http://127.0.0.1:$(( 18700 + $(expr index ABCDEFH "$X") - 1 ))"
SRC="AoQModManager.Registry.RegistrySubsystem.Sources.Value"
A=aoq.mmfixture.a; B=aoq.mmfixture.b

trap '"$D" fixture "$X" stop >/dev/null 2>&1; "$D" release "$X" --owner "$O" >/dev/null 2>&1; echo "released $X" >> "$OUT"' EXIT
"$D" acquire "$X" --owner "$O" --wait > /dev/null || { echo "acquire failed"; exit 2; }

# ---------------- setup ----------------
"$D" deploy "$X" "$R/AoQModManager" "$R/tests/fixtures-src/_MMFixtureA" --fresh > /dev/null 2>&1 || { fail "deploy"; exit 1; }
rm -rf "$G/patchers/AoQModManager" "$G/AoQModManager"     # first-boot self-heal must install shim + core itself
cp "$R/tests/fixtures/_artifacts/MMFixtureA-1.0.0.dll" "$G/plugins/_MMFixtureA/_MMFixtureA.dll"   # exactly the registry's 1.0.0
mkdir -p "$G/config"
printf '[Updates]\n\nSources = %s/registry.json\n' "$URL" > "$G/config/aoq.modManager.cfg"
"$D" fixture "$X" start basic > /dev/null || fail "fixture start basic"

# ---------------- boot 1: self-heal, check counts, failure scenarios (nothing left staged) ----------------
boot 1 || exit 1
chk "boot1: shim installed by self-heal" grep -q "installed the preloader shim" "$L"
chk "boot1: core installed by self-heal" grep -q "installed the Updater core" "$L"
chk "boot1: shim + core files exist" test -f "$G/patchers/AoQModManager/AoQModManager.Preloader.dll" -a -f "$G/AoQModManager/bin/AoQModManager.Updater.dll"
chk "boot1: TEST BUILD loopback warning" grep -q "TEST BUILD: loopback http allowed" "$L"
nap 8
s="$(hk UpdateState)"; say "  state: ${s:0:400}"
chk "boot check: exactly one registry GET" test "$(gets)" = 1
chk "update A 1.0.0->1.1.0 listed" has "$s" "$A 1.0.0->1.1.0"
r="$(hk MenuOpened)"; nap 2
chk "menu open within 10 min: no GET ($r)" test "$(gets)" = 1
hk CheckNow > /dev/null; s="$(waitcheck)"
chk "Check now: one more GET (304 allowed)" test "$(gets)" = 2
chk "second GET is conditional" grep -q 'GET /registry.json 304 .* inm=1' "$FL"
p="$(hk Page Updates)"; say "  page: ${p:0:500}"
chk "Updates page lists MM_Update_$A + UpdateAll" bash -c "grep -q 'Update_$A' <<< \"\$0\" && grep -q 'UpdateAll' <<< \"\$0\"" "$p"
p="$(hk Page Browse)"; say "  browse: ${p:0:300}"
chk "Browse lists B (not installed), not A" bash -c "grep -q 'Mod_' <<< \"\$0\" && ! grep -q '#Mod_MMFixtureA' <<< \"\$0\"" "$p"
hk Update $A > /dev/null; r="$(waitop)"; say "  update: $r"
chk "Update A staged" has "$r" "OK "
m="$(ls "$G"/AoQModManager/staging/*/manifest.json 2>/dev/null | head -1)"
chk "staged manifest exists (ls)" test -n "$m"
[ -n "$m" ] && chk "manifest: put mod:$A + record 1.1.0" bash -c "grep -q '\"root\": \"mod:$A\"' '$m' && grep -q '\"version\": \"1.1.0\"' '$m'"
r="$(hk Cancel first)"; say "  cancel: $r"
chk "Cancel removes the transaction" bash -c "! ls '$G'/AoQModManager/staging/*/manifest.json >/dev/null 2>&1"

"$D" fixture "$X" start badhash > /dev/null; hk CheckNow > /dev/null; waitcheck > /dev/null
hk Update $A > /dev/null; r="$(waitop)"; say "  badhash: $r"
chk "badhash: SHA-256 mismatch with hash prefixes" bash -c "grep -q 'SHA-256 mismatch' <<< \"\$0\" && grep -q 'expected 4a450037b725' <<< \"\$0\"" "$r"
chk "badhash: nothing staged" bash -c "! ls '$G'/AoQModManager/staging/* >/dev/null 2>&1"

"$D" fixture "$X" start truncate > /dev/null; hk CheckNow > /dev/null; waitcheck > /dev/null
hk Update $A > /dev/null; r="$(waitop)"; say "  truncate: $r"
chk "truncate: Download failed (x of y MB), nothing staged" bash -c "grep -q 'Download failed' <<< \"\$0\" && ! ls '$G'/AoQModManager/staging/* >/dev/null 2>&1" "$r"

"$D" fixture "$X" start schema-too-new > /dev/null
hset "$SRC" "\"$URL/registry.json;$URL/registry2.json\"" > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"; say "  schema: ${s:0:400}"
chk "schema-too-new: source 1 NeedsNewerManager, source 2 ok + update found" bash -c "grep -q 'NeedsNewerManager' <<< \"\$0\" && grep -q '=Ok:' <<< \"\$0\" && grep -q '$A 1.0.0->1.1.0' <<< \"\$0\"" "$s"

"$D" fixture "$X" start two-sources > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"
chk "two-sources: update from the main source (1.1.0)" has "$s" "$A 1.0.0->1.1.0"
p="$(hk Page Detail:$A)"; say "  detail: ${p:0:500}"
chk "detail: also in fixture-alt + Use source button" bash -c "grep -q 'also in fixture-alt' <<< \"\$0\" && grep -q 'Source_fixture-alt' <<< \"\$0\"" "$p"
hk Pin $A "$URL/registry2.json" > /dev/null; s="$(hk UpdateState)"
chk "two-sources: pin switches to 1.2.0" has "$s" "$A 1.0.0->1.2.0"
hk Pin $A null > /dev/null; s="$(hk UpdateState)"
chk "two-sources: unpin back to 1.1.0" has "$s" "$A 1.0.0->1.1.0"

"$D" fixture "$X" stop > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"; say "  offline: ${s:0:300}"
chk "server stopped: offline + cached list age" bash -c "grep -q 'Offline:offline, cached list from' <<< \"\$0\"" "$s"
hk Update $A > /dev/null; r="$(waitop)"
chk "offline: install refused with the reason ($r)" has "$r" "is offline"

"$D" fixture "$X" start basic > /dev/null; hset "$SRC" "\"$URL/registry.json\"" > /dev/null
n0="$(gets)"; hk AllowLoopback false > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"; say "  https-only: ${s:0:300}"
chk "http:// source with loopback off: rejected, no request" bash -c "grep -q 'only https://' <<< \"\$0\" && [ \"\$(grep -c ' GET /registry' '$FL')\" = '$n0' ]" "$s"
hk AllowLoopback true > /dev/null

"$D" fixture "$X" start incompatible > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"
chk "incompatible: no update of A on public 0.5.0" bash -c "! grep -q '$A 1.0.0->1.1.0' <<< \"\$0\" && grep -q 'build=pcvr-public-0.5.0' <<< \"\$0\"" "$s"
hk ForceGameBuild pcvr-dev-0.5.0h > /dev/null; s="$(hk UpdateState)"
chk "incompatible: forced dev build sees A 1.1.0" has "$s" "$A 1.0.0->1.1.0"
hk ForceGameBuild null > /dev/null
r="$(hk Plan $B null)"; say "  plan B: $r"
chk "incompatible: B needs a newer manager" has "$r" "Update AoQ Mod Manager first"

"$D" fixture "$X" start downgrade > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"
chk "downgrade: no update offered (ahead of source)" bash -c "! grep -q '$A 1.0.0->' <<< \"\$0\"" "$s"
r="$(hk Plan $A 0.9.0)"; say "  downgrade plan: $r"
chk "downgrade: explicit install needs the confirm" has "$r" "Install MM Fixture A 0.9.0 over 1.0.0?"

# LeaderboardRedirector refusal (test build): scratch registry served on the same port
"$D" fixture "$X" stop > /dev/null
LBR="$(mktemp -d -p "${SCRATCH:-${TMPDIR:-/tmp}}")"; trap '"$D" fixture "$X" stop >/dev/null 2>&1; pkill -f "http.server $((${URL##*:})) --bind 127.0.0.1" 2>/dev/null; rm -rf "$LBR"; "$D" release "$X" --owner "$O" >/dev/null 2>&1; echo "released $X" >> "$OUT"' EXIT
cat > "$LBR/lbr.json" <<EOF
{"schema":1,"id":"lbrtest","name":"lbr","updated":"2026-11-07T00:00:00Z","mods":[{"id":"treyo.aoq.leaderboardredirector","name":"LBR","summary":"x","authors":["t"],
"releases":[{"version":"9.0.0","platforms":{"pcvr":{"artifacts":[{"kind":"plugin","format":"file","url":"$URL/LeaderboardRedirector.dll","sha256":"$(printf '1%.0s' $(seq 1 64))","size":10}]}}}]}]}
EOF
(cd "$LBR" && nohup python3 -I -m http.server "${URL##*:}" --bind 127.0.0.1 > /dev/null 2>&1 &)
sleep 1; hset "$SRC" "\"$URL/lbr.json\"" > /dev/null; hk CheckNow > /dev/null; waitcheck > /dev/null
r="$(hk Install treyo.aoq.leaderboardredirector null)"; r2="$(waitop)"; say "  lbr: $r2"
chk "LeaderboardRedirector refused in the test build" has "$r2" "LeaderboardRedirector is never installed"
pkill -f "http.server ${URL##*:} --bind 127.0.0.1" 2>/dev/null; sleep 1
hset "$SRC" "\"$URL/registry.json\"" > /dev/null

"$D" fixture "$X" start zip > /dev/null; hk CheckNow > /dev/null; waitcheck > /dev/null
hk Update $A > /dev/null; r="$(waitop)"; say "  zip: $r"
m="$(ls "$G"/AoQModManager/staging/*/manifest.json 2>/dev/null | head -1)"
chk "zip: A 1.1.0 from a zip staged (dll extracted under the strip prefix)" bash -c "grep -q 'OK ' <<< \"\$0\" && [ -n '$m' ] && grep -q '\"to\": \"_MMFixtureA.dll\"' '$m'" "$r"
hk Cancel first > /dev/null
r="$(hk Install aoq.mmfixture.zipslip null)"; r2="$(waitop)"; say "  zipslip: $r2"
chk "zip-slip package refused as a whole, nothing staged" bash -c "grep -q 'FAILED' <<< \"\$0\" && ! ls '$G'/AoQModManager/staging/* >/dev/null 2>&1" "$r2"
chk "boot1: no staging left" bash -c "! ls '$G'/AoQModManager/staging/* >/dev/null 2>&1"
"$D" errors "$X" 2>/dev/null | grep -v 'MMBroken' | grep -iE 'AoQModManager|AoQMM' | head -5 | tee -a "$OUT"
stopx

# ---------------- boot 2: nothing to apply; Install B pulls the A update into the same transaction; Restart ----------------
"$D" fixture "$X" start basic > /dev/null
boot 2 || exit 1
chk "boot2: AoQMM.Updater: nothing to apply" grep -q "AoQMM.Updater.*nothing to apply" "$L"
nap 8
r="$(hk Install $B null)"; say "  install B: $r"
r2="$(waitop)"; say "  -> $r2"
m="$(ls "$G"/AoQModManager/staging/*/manifest.json 2>/dev/null | head -1)"
chk "Install B: one transaction updating A + installing B" bash -c "[ -n '$m' ] && grep -q '\"id\": \"$A\"' '$m' && grep -q '\"id\": \"$B\"' '$m' && [ \$(ls -d '$G'/AoQModManager/staging/*/ | wc -l) = 1 ]"
"$D" do "$X" "call AoQModManager.TestHooks Restart" 30 > /dev/null 2>&1
for _ in $(seq 1 30); do grep -q "TEST BUILD: relaunch suppressed, quitting only" "$L" && break; sleep 1; done
chk "Restart now (test build): relaunch suppressed, quit" grep -q "TEST BUILD: relaunch suppressed, quitting only" "$L"
stopx

# ---------------- boot 3: applied by dev.sh boot; toast; verify; stage A 1.2.0 + patcher ----------------
boot 3 || exit 1
chk "boot3: preloader applied the transaction" grep -q "applied .*Install MM Fixture B" "$L"
nap 8
i="$(hk Inventory)"; say "  inv: ${i:0:400}"
chk "boot3: A 1.1.0 and B 1.0.0 loaded" bash -c "grep -q '$A 1.1.0 L' <<< \"\$0\" && grep -q '$B 1.0.0 L' <<< \"\$0\"" "$i"
chk "boot3: last apply toast/log 'Updated 2 mods'" grep -q "last apply: Updated 2 mods" "$L"   # one transaction, two mods
s="$(hk UpdateState)"
chk "boot3: boot verification ok (verified=2)" has "$s" "verified=2"
"$D" do "$X" "key F5" 20 > /dev/null 2>&1; nap 2; "$D" do "$X" "click MM_Tab_Updates" 20 > /dev/null 2>&1; nap 2
"$D" shot "$X" wp6-updates > /dev/null 2>&1
"$D" do "$X" "key F5" 20 > /dev/null 2>&1
"$D" fixture "$X" start two-sources > /dev/null
hset "$SRC" "\"$URL/registry.json;$URL/registry2.json\"" > /dev/null; hk CheckNow > /dev/null; waitcheck > /dev/null
hk Pin $A "$URL/registry2.json" > /dev/null
hk Update $A > /dev/null; r="$(waitop)"; say "  A 1.2.0: $r"
chk "stage A 1.2.0 (pinned source)" has "$r" "OK "
"$D" fixture "$X" start patcher > /dev/null; hset "$SRC" "\"$URL/registry.json\"" > /dev/null; hk CheckNow > /dev/null; waitcheck > /dev/null
hk Install aoq.mmfixture.patcher null > /dev/null; r="$(waitop)"; say "  patcher: $r"
chk "stage patcher install" has "$r" "OK "
stopx
# simulate Manage Mods "disable A" after the update was staged; swap in a different shim build
mkdir -p "$G/disabledPlugins"; mv "$G/plugins/_MMFixtureA" "$G/disabledPlugins/_MMFixtureA"
[ -n "$RELSHIM" ] && cp "$RELSHIM" "$G/patchers/AoQModManager/AoQModManager.Preloader.dll"

# ---------------- boot 4: disabled A updated and still disabled; patcher installed; shim update staged; broken manager staged ----------------
boot 4 || exit 1
nap 8
i="$(hk Inventory)"; say "  inv: ${i:0:500}"
chk "boot4: A 1.2.0 updated in disabledPlugins, not loaded" bash -c "grep -q '$A 1.2.0 D' <<< \"\$0\" && [ -f '$G/disabledPlugins/_MMFixtureA/_MMFixtureA.dll' ] && [ ! -d '$G/plugins/_MMFixtureA' ]" "$i"
chk "boot4: patcher installed in patchers/_MMFixturePatcher" test -f "$G/patchers/_MMFixturePatcher/_MMFixturePatcher.dll"
[ -n "$RELSHIM" ] && chk "boot4: different shim -> update staged" grep -q "preloader shim differs from this build" "$L"
"$D" fixture "$X" start broken-manager > /dev/null; hk CheckNow > /dev/null; s="$(waitcheck)"
chk "broken-manager: manager update 2.0.0->2.99.0 listed" has "$s" "aoq.modManager 2.0.0->2.99.0"
hk Update aoq.modManager > /dev/null; r="$(waitop)"; say "  manager: $r"
chk "stage manager update" has "$r" "OK "
stopx

# ---------------- boot 5: shim renamed aside; broken manager boots (throws); patcher runs ----------------
boot 5 || exit 1
[ -n "$RELSHIM" ] && chk "boot5: loaded shim renamed aside (.old-*)" bash -c "ls '$G'/patchers/AoQModManager/AoQModManager.Preloader.dll.old-* >/dev/null 2>&1"
chk "boot5: patcher initialized" grep -q "MMFixturePatcher 1.0.0 initialized" "$L"
chk "boot5: broken manager 2.99.0 loaded and threw" grep -q "MMBrokenManager" "$L"
stopx
# ---------------- boot 6: still broken; leftovers deleted ----------------
boot 6 || exit 1
[ -n "$RELSHIM" ] && chk "boot6: .old-* leftover deleted" bash -c "! ls '$G'/patchers/AoQModManager/*.old-* >/dev/null 2>&1"
chk "boot6: manager not confirmed yet (launch 2)" grep -q "not confirmed yet (launch 2)" "$G/AoQModManager/updater.log"
stopx
# ---------------- boot 7: automatic rollback ----------------
boot 7 || exit 1
chk "boot7: core rolled the manager back automatically" grep -q "did not start in 2 launches: rolling it back" "$L"
nap 6
s="$(hk Ping)"; say "  ping: $s"
chk "boot7: good manager 2.0.0 running again" has "$s" "AoQ Mod Manager 2.0.0 TEST BUILD"
chk "boot7: rollback reported (last apply)" grep -q "rolled back" "$L"
st="$("$D" status "$X" 2>/dev/null | grep -E '^unityExceptions=' )"; say "  $st"
"$D" errors "$X" 2>/dev/null | grep -iE 'AoQModManager|AoQMM' | head -5 | tee -a "$OUT"
stopx
say "fails=$fails"
[ "$fails" = 0 ]
