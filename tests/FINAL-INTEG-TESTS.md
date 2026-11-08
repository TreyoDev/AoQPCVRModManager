# Final integration after the hand-test feedback pass (2026-11-08)

Setup: instances A, B (public 0.5.0) and H (dev 0.5.0h). Installed: the manager test build with its preloader and
updater, 27 third-party mods (one of them a child menu with 11 tabs), and UnRevive. The run-scripts are kept with
the third-party package (`mm-integration/tests/scripts/fint-*.txt`), so this repo stays free of its name.

| test | result |
|---|---|
| `./build.sh --test --unit` | PASS: 0 warnings, MMUnit 64/64 |
| `server/`: `npm test` | PASS 43/43 |
| A solo: the game menu has only `ModManagerButton` "Mods"; no `MM_Shortcut_*` | PASS |
| A: first open shows the usage-stats notice; OK (`MM_Confirm_No`) closes it | PASS |
| A: home tabs Mods / Browse / Updates / Manage / Settings all draw | PASS |
| A: clicking a mod row opens `mod:<guid>` directly: `MM_ModEnabled` "Load this mod", then `MM_Details`, then the settings | PASS |
| A: auto page text field `MM_CustomText_kbd` -> keyboard; physical Z + `MM_Key_OK` -> value `HIB` -> `HIBZ` | PASS |
| A: child menu with all 11 tabs, including the tab pager (`DM_TabsNext`, 1/2 -> 2/2) | PASS |
| A: child menu toggle (row click on/off), triggers (`_run`), and a text field on a child page (`_kbd` + physical key + OK) | PASS |
| A: child menu triggers that return a toast: shown in the panel (`ToastState`) | PASS |
| A: `MM_GameMenu` -> game menu open, panel closed; *Mods* reopens at the last child page; the child menu's close button closes all | PASS |
| A host + B client (2/4): child menu player list shows both players on both sides; title status `HOST 2/4` | PASS (screenshot `A-fint-mp-host-players`) |
| H (dev): the same solo steps (row toggles, triggers, both text fields, timescale) | PASS |
| `unityExceptions` / `unityErrors` / `bepErrors` on A, B and H | 0 / 0 / 0 |
| `tests/scripts/wp6-headless.sh A` (registry suite, 7 boots) | 53 PASS / 1 FAIL. The FAIL is the 30 s wait for the "relaunch suppressed" log line after *Restart now*. Re-checked on B: line logged at once, game quit. Treated as a timing flake |
| Usage stats, B boot 1 (share=false left in the cfg by an earlier run): install B + dependency A | `GET /dl/...?r=dependency` 302 + `?r=install` 302 counted, 0 POST |
| Usage stats, B boot 2 (cfg removed, share defaults to on): notice -> OK | one `POST /telemetry` 204 (sent=1) |
| Usage stats: static source `registry2.json` (services on 404 routes) | `POST /404/telemetry` 404 ignored (failed=1), install still OK |
| Usage stats: share turned off afterwards | no further POST |
| `./package.sh` + `--verify` | `dist/AoQModManager-2.0.0.zip`, sha256 `e785c5b5...`, no test marker |
| Repo name-scrub grep (the release acceptance check) (bin/obj/.git excluded) | clean with the git-aware grep. Plain grep only hits the ignored log `.buildlogs/wp6-headless.txt` (the harness plugin id) |

Note: `dev.sh deploy --fresh` keeps `aoq.modManager.cfg`. A fresh telemetry test has to delete that file first.
