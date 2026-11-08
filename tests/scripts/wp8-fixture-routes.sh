#!/usr/bin/env bash
# WP8: check the fixture server and its failure routes with curl (no game). Uses the harness's dev.sh fixture command.
#   tests/scripts/wp8-fixture-routes.sh X      (X = your instance letter; the server uses port 18700+index of X)
# Prints PASS/FAIL per check, exit 1 on any failure. Always stops the server again.
set -uo pipefail
X="${1:?instance letter}"
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
DEV="$(realpath -m "${AOQ_DEV_SH:?set AOQ_DEV_SH to the headless harness dev.sh}")"; JOB="$(dirname "$(dirname "$DEV")")"
LOG="$JOB/testenv/inst$X/fixture-requests.log"
fails=0
ok()   { echo "PASS $*"; }
bad()  { echo "FAIL $*"; fails=$((fails + 1)); }
chk()  { local name="$1"; shift; if "$@"; then ok "$name"; else bad "$name"; fi; }
trap '"$DEV" fixture "$X" stop >/dev/null 2>&1' EXIT

"$DEV" fixture "$X" start nosuchscenario >/dev/null 2>&1 && bad "unknown scenario refused" || ok "unknown scenario refused"
"$DEV" fixture "$X" start _artifacts >/dev/null 2>&1 && bad "_artifacts is not a scenario" || ok "_artifacts is not a scenario"
"$DEV" fixture "$X" start basic || { echo "FAIL fixture start"; exit 1; }
B="$("$DEV" fixture "$X" url)"; PORT="${B##*:}"
code() { curl -s -o /dev/null -w '%{http_code}' "$@"; }

chk "health" grep -q '"scenario": "basic"' <<< "$(curl -s "$B/_health")"
chk "bound to 127.0.0.1 only" bash -c "ss -ltn | awk '{print \$4}' | grep -qx '127.0.0.1:$PORT' && ! ss -ltn | awk '{print \$4}' | grep -E '^(0\.0\.0\.0|\*|\[::\]):$PORT\$' -q"
reg="$(curl -s "$B/registry.json")"
chk "registry.json: __BASE__ replaced by $B" bash -c "grep -q '\"url\": \"$B/a/MMFixtureA-1.1.0.dll\"' <<< '$reg' && ! grep -q __BASE__ <<< '$reg'"
chk "registry-pcvr.json served" test "$(code "$B/registry-pcvr.json")" = 200
etag="$(curl -sI "$B/registry.json" | tr -d '\r' | sed -n 's/^ETag: //Ip')"
lm="$(curl -sI "$B/registry.json" | tr -d '\r' | sed -n 's/^Last-Modified: //Ip')"
chk "ETag present" test -n "$etag"
chk "If-None-Match -> 304" test "$(code -H "If-None-Match: $etag" "$B/registry.json")" = 304
chk "If-None-Match other -> 200" test "$(code -H 'If-None-Match: "zzz"' "$B/registry.json")" = 200
chk "If-Modified-Since -> 304" test "$(code -H "If-Modified-Since: $lm" "$B/registry.json")" = 304
chk "HEAD: 200, no body" bash -c "[ \"\$(curl -s -I -o /dev/null -w '%{http_code}' '$B/a/MMFixtureA-1.1.0.dll')\" = 200 ] && [ -z \"\$(curl -s --head '$B/a/MMFixtureA-1.1.0.dll' | tr -d '\r' | sed '/^\$/q' | grep -v ':' | grep -v HTTP)\" ]"
want="$(python3 -c "import json,sys; r=json.load(sys.stdin); a=[x for x in r['mods'][0]['releases'][0]['platforms']['pcvr']['artifacts']][0]; print(a['sha256'], a['size'])" <<< "$reg")"
got="$(curl -s "$B/a/MMFixtureA-1.1.0.dll" | sha256sum | cut -d' ' -f1)"
chk "artifact hash matches the registry" test "$got" = "${want% *}"
bh="$(curl -s "$B/badhash/a/MMFixtureA-1.1.0.dll" | tee /tmp/.wp8bh.$$ | sha256sum | cut -d' ' -f1)"; bhs="$(stat -c %s /tmp/.wp8bh.$$)"; rm -f /tmp/.wp8bh.$$
chk "badhash: same size, different hash" bash -c "[ '$bhs' = '${want#* }' ] && [ '$bh' != '$got' ]"
curl -s -o /dev/null "$B/truncate/a/MMFixtureA-1.1.0.dll"; rc=$?
chk "truncate: curl reports a partial transfer (rc=$rc)" test "$rc" = 18
chk "flaky: 500 500 200" test "$(code "$B/flaky/registry.json") $(code "$B/flaky/registry.json") $(code "$B/flaky/registry.json")" = "500 500 200"
chk "flaky/1: 500 200" test "$(code "$B/flaky/1/a/MMFixtureB-1.0.0.dll") $(code "$B/flaky/1/a/MMFixtureB-1.0.0.dll")" = "500 200"
curl -s "$B/_reset" >/dev/null
chk "_reset: flaky again" test "$(code "$B/flaky/registry.json")" = 500
t0=$(date +%s%N); c="$(code "$B/slow/1/registry-quest.json")"; t1=$(date +%s%N); ms=$(( (t1 - t0) / 1000000 ))
chk "slow/1: 200 after >= 1 s (${ms} ms)" bash -c "[ '$c' = 200 ] && [ $ms -ge 1000 ]"
t0=$(date +%s%N); c="$(code "$B/slow/a/MMFixtureA-1.1.0.dll")"; t1=$(date +%s%N); ms=$(( (t1 - t0) / 1000000 ))
chk "slow: 4.6 KB throttled to 1 KB/s + 2 s delay (${ms} ms)" bash -c "[ '$c' = 200 ] && [ $ms -ge 5000 ]"
loc="$(curl -s -o /dev/null -w '%{http_code} %{redirect_url}' "$B/redirect-http/a/MMFixtureA-1.1.0.dll")"
chk "redirect-http: 302 to plain-http non-loopback ($loc)" test "$loc" = "302 http://redirect-target.invalid/a/MMFixtureA-1.1.0.dll"
chk "redirect: 302 to same server, followed -> 200" bash -c "[ \"\$(curl -s -o /dev/null -w '%{http_code}' '$B/redirect/registry.json')\" = 302 ] && [ \"\$(curl -sL -o /dev/null -w '%{http_code}' '$B/redirect/registry.json')\" = 200 ]"
chk "404 route" test "$(code "$B/404/registry.json")" = 404
chk "missing file 404" test "$(code "$B/nope.json")" = 404
chk "traversal refused" test "$(code --path-as-is "$B/a/../../fixture_server.py") $(code --path-as-is "$B/../fixture_server.py") $(code "$B/a/%2e%2e/%2e%2e/fixture_server.py")" = "404 404 404"
chk "hidden files refused" test "$(code "$B/a/img/.gitkeep")" = 404
chk "POST -> 405" test "$(code -X POST -d x "$B/registry.json")" = 405
chk "request log: one line per request, 304s and If-None-Match logged" bash -c "[ \$(grep -c ' GET \| HEAD \| POST ' '$LOG') -ge 25 ] && grep -q ' GET /registry.json 304 0 inm=1' '$LOG'"

# scenario switch + second registry
"$DEV" fixture "$X" start two-sources >/dev/null || bad "restart with two-sources"
chk "two-sources: registry2.json is the alt source" grep -q '"id": "fixture-alt"' <<< "$(curl -s "$B/registry2.json")"
chk "log cleared on start" bash -c "! grep -q flaky '$LOG' && grep -q START '$LOG'"
"$DEV" fixture "$X" stop >/dev/null
chk "stop: port closed" test "$(code --max-time 2 "$B/_health")" = 000
"$DEV" fixture "$X" start basic >/dev/null && "$DEV" stop "$X" >/dev/null
chk "dev.sh stop X also stops the fixture server" test "$(code --max-time 2 "$B/_health")" = 000
echo "fixture route checks: $fails failure(s)"
[ "$fails" = 0 ]
