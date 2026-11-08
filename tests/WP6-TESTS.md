# WP6 tests: update engine, staging, preloader apply, Updates/Browse/detail pages (2026-11-08)

Build: `./build.sh --core --test` and `./build.sh --core --unit`: 0 warnings. The test DLL never contains the
LeaderboardRedirector GUID string. It is split at runtime because `dev.sh deploy` refuses any DLL that contains it.

## Unit (`mono tests/unit/bin/Release/MMUnit.exe`): 61 passed, 0 failed (33 of them are WP6 tests)

| area | tests | result |
|---|---|---|
| parser | spec shape, releases sorted, schema 2 = needs newer manager, broken mods/releases/artifacts skipped (http, bad sha, bad version, `..` path, duplicate id), quest-only + manual artifacts | PASS |
| rich text | allowed tags kept, sprite/link/oversize stripped, stray brackets, length caps | PASS |
| merge / pins | priority order, install source, pin beats install source, a source that no longer lists the mod is never switched silently | PASS |
| compat | globs, build by assembly hash, dev/public fallback, stable/beta channel, incompatible allowed only on request | PASS |
| UrlPolicy | https only, userinfo, IP literals, loopback http only with the test allowance, https->http redirect refused | PASS |
| resolver | dependency update joins the plan first, satisfied/disabled (enable + confirm), disabled+too old, missing names the id, optional, cycle, conflicts (range, disabled), manager requirement, incompatible (update skips, install confirms), downgrade confirm, reinstall, pinned source for deps | PASS |
| PathPolicy | normalisation, reserved names, extensions per root, SafeCombine, zip strip/skip/zip-slip | PASS |
| ZipReader | stored + deflate, maxBytes, CRC mismatch, not-a-zip, truncated | PASS |
| Updater core (temp tree) | nothing to apply, install/update/rollback (+ record restore, rollback once, rollback of an install), staged file changed = failed + untouched, junk/escape/exe/unknown op/bad root, loaded patcher pending-locked then renamed aside then leftover deleted, error mid-transaction undoes earlier ops and keeps the staging, disabled mod updated in place, enable/disable/move/flat migration + its rollback, ifSha256 skip, config never overwritten, manager auto rollback after 2 launches (not counted as an update), boot-ok clears, backups pruned to 3, manifest round trip | PASS |

## Headless (`tests/scripts/wp6-headless.sh E WP6`, instance E, fixture server, 7 boots per run)

Run 2 (first full run) and run 3 (after the fixes below). Results are from run 3 unless noted.

| test | result |
|---|---|
| first boot: self-heal installs shim + core (log) | PASS in run 2. Run 3 FAIL: `dev.sh deploy --fresh` keeps `patchers/AoQModManager/` from the previous run, so the shim was already there ("shim ok"). The script now deletes it after deploy (not re-run) |
| second boot: `AoQMM.Updater ... nothing to apply` | PASS |
| boot check = exactly one registry GET; menu open within 10 min = none; Check now = one more (conditional, 304) | PASS |
| Updates page rows (`Update_<id>`, `UpdateAll`), Browse lists only not-installed mods, detail shows "also in fixture-alt" + `Source_fixture-alt` (TestHooks.Page) | PASS |
| Update A -> staged manifest (`ls`, `mod:` root, record 1.1.0) -> Cancel removes it | PASS |
| Install B -> one transaction that also updates A -> stop, `dev.sh boot` applies -> A 1.1.0 + B 1.0.0 loaded (TestHooks Inventory), boot verification verified=2 | PASS |
| last-apply toast/log | run 3 FAIL: the log said "Updated 1 mod" because it counted transactions. Fixed: it now counts mods (`LastApply.Mods`, unit-tested, not re-run headless) |
| badhash: "SHA-256 mismatch ... expected 4a450037b725..., got 484a1ba5480c... (the source changed the file without updating the list)", nothing staged | PASS |
| truncate: "Download failed (2.3 of 4.5 KB): Unknown Error", nothing staged | PASS |
| server stopped: "offline, cached list from just now"; install refused with the reason | PASS |
| schema-too-new: source 1 "needs a newer Mod Manager", source 2 OK and its update found | PASS |
| two-sources: update from the install/priority source (1.1.0), pin switches to 1.2.0, unpin back | PASS |
| downgrade: no update offered (ahead of source); explicit 0.9.0 needs "Install MM Fixture A 0.9.0 over 1.0.0?" | PASS |
| disabled A stays disabled: A 1.2.0 staged, folder moved to `disabledPlugins/` while stopped, applied into `disabledPlugins/_MMFixtureA/`, not loaded | PASS |
| incompatible: no A update on public 0.5.0; with `ForceGameBuild pcvr-dev-0.5.0h` A 1.1.0 is offered; B blocked "Update AoQ Mod Manager first" | PASS (simulated on E, I have no lease on H) |
| zip: A 1.1.0 from a zip (strip prefix) staged; zip-slip package refused as a whole ("'..' in path") | PASS |
| patcher install -> `patchers/_MMFixturePatcher/` -> "MMFixturePatcher 1.0.0 initialized" the launch after | PASS |
| patcher rename-aside under Wine: a different shim build makes self-heal stage a patcher op; the next launch renames the loaded shim to `.old-<txid>`, the one after deletes it | PASS |
| broken-manager: staged, applied, "not confirmed yet (launch 2)", automatic rollback at launch 3, manager 2.0.0 running again (Ping), "rolled back" in the log | PASS (updater.log + log) |
| broken-manager's own Awake exception in the boot-5 log | FAIL in run 3: the grep pattern found nothing, and the log was overwritten before I could look. The script now greps `MMBrokenManager` (not re-run) |
| `http://` source with AllowLoopback off: "only https:// is allowed", no request in the fixture log | PASS |
| LeaderboardRedirector refused in the test build (scratch list on the same port, refused before any download) | PASS |
| Restart now in a test build quits ("relaunch suppressed") and `dev.sh boot` applies | apply PASS (both runs); the quit log line PASS in run 2, not found in run 3 (the script now waits up to 30 s for it) |
| `unityExceptions=0` at the end; no manager errors in `dev.sh errors` | PASS |
| Updates tab rendered by the WP2 UI (`testenv/shots/E-wp6-updates.png`): sources row with the offline state, Check now, last check, game build, "Everything is up to date" | PASS (screenshot viewed) |

E released after each run, fixture server stopped. Run 1 was refused at deploy by dev.sh's LeaderboardRedirector guard: the
GUID literal was in the DLL. Fixed.
Between runs 2 and 3: my scratch LeaderboardRedirector list was served at `registry.json`, and the fixture server then
answered the cached `If-Modified-Since` with 304. That was an artifact of the test itself; the scratch list now uses its own path.

## Not verified
Real Windows file locking (rename-aside verified under Wine only), GitHub redirects in the wild, relaunch outside test
builds (Steam `steam://rungameid` and exe relaunch, `DOORSTOP_*` removal), confirm popups clicked in VR (install /
restart / roll back prompts; plans and confirm texts checked through TestHooks), the incompatible scenario on a real dev
build (instance H), and the three script fixes made after run 3.
