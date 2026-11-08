# WP8 tests: hosting, fixtures, test infrastructure (2026-11-07)

| test | result |
|---|---|
| `cd server && node --test test/*.test.mjs` (worker 7, validate 11, fill 8, fixtures 1) | PASS 27/27 |
| Worker: registry headers on /registry*.json (also 304), HEAD, 405 + Allow for POST/PUT/DELETE/PATCH, OPTIONS preflight, /health {ok,updated,mods} (503 when registry.json is missing), plain 404, CORS on /img | PASS |
| validator rejects http/ftp/file/protocol-relative URLs, userinfo, IP literals; bad sha256 (case, length, hex) and sizes; duplicate ids; non-SemVer, duplicate or misordered versions; bad ranges; wrong kind/platform/channel; schema 2; quest-modloader auto; `..`/absolute/drive/backslash/extension paths; unknown dependency ids (optional = warning); leftover template fields | PASS |
| validator accepts loopback http and `__BASE__` only with `--allow-loopback`; non-loopback http is still rejected | PASS |
| fill: GitHub template with a mocked fetch (sha256, size, tag v2.1.0 -> 2.1.0, date, trimmed changelog, Bearer token, prerelease -> beta, drafts skipped, glob assets); ambiguous/missing asset, size mismatch, non-SemVer tag refused; `--keep 3` merges older releases newest first; `--from-dir` with route + prefix, deterministic, path escape refused; platform split; CLI writes 3 files and refuses http | PASS |
| `fill-registry.mjs --from-dir` reproduces the fixture hashes: `gen-fixtures.mjs --check` (10 scenarios, 12 registries, 36 JSON files byte-identical) | PASS |
| `tests/fixtures-src/build-fixtures.sh --check`: 12 artifacts rebuilt byte-identical (deterministic DLLs, zips, png) | PASS |
| `bin/Release/_MMFixtureA.dll` (the build.sh output) == `_artifacts/MMFixtureA-1.0.0.dll` | PASS |
| fixture builds: 4 projects, 0 warnings | PASS |
| `tests/scripts/wp8-fixture-routes.sh F` (curl against 127.0.0.1:18705): 31 checks. Unknown/`_artifacts` scenario refused; bound to 127.0.0.1 only; `__BASE__` replaced; ETag + If-None-Match/If-Modified-Since -> 304; HEAD; artifact hash = registry; badhash same size and different hash; truncate -> curl rc 18; flaky 500,500,200 and /flaky/1/; _reset; slow/1 >= 1 s; slow throttle (6.4 s for 4.6 KB); redirect-http -> `http://redirect-target.invalid/...`; redirect followed -> 200; 404 route; traversal (`..`, `%2e%2e`) and hidden files -> 404; POST -> 405; request log lines incl. `304 0 inm=1`; scenario switch, log cleared; `fixture stop` and `dev.sh stop X` close the port | PASS |
| `tests/scripts/wp8-deploy-checks.sh F` (no boot): 20 checks. With v2: plugin, shim and core in their places, v1 DLL removed, data root kept, `--fresh` wipes data root + disabledPlugins, a foreign patcher removed, UnRevive patcher kept | PASS |
| lbr_check refuses a staged `LeaderboardRedirector.dll` stub (staging tx removed, other tx kept), `leaderboardredirector.dll.part`, a backup copy, the GUID inside `Innocent.dll`, a staged stub with `.teststub` (via `start`, which refuses before launching), one in `disabledPlugins/` | PASS |
| deploy without v2 restores v1 exactly: `diff -rq` of `plugins/` against the base game = only TestHarness; `patchers/` identical; no `BepInEx/AoQModManager/` or `disabledPlugins/`; `aoq.modManager.cfg` = base (absent); a missing v1 DLL is restored by a plain deploy | PASS |
| `tools/verify-infra.sh F C` after the dev.sh change | PASS (VERIFY OK; screenshots F-verify-menu and C-verify-mp-join viewed: main menu and the MP scene) |
| `bash -n tools/dev.sh`; F and C released; no fixture server left running | PASS |

Not run or not verifiable here:
- `wrangler dev` / real Cloudflare behaviour of `_headers` and `not_found_handling` (wrangler is not installed; never deployed).
- A real GitHub API fill: only a mocked fetch was used.
- The fixtures used by the Mod Manager in-game (WP5/WP6 tests).
- Python 3.14 was used; the server sticks to the stdlib, so it should work on 3.8 or newer, but no older version was tried.
