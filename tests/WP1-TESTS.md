# WP1 tests (foundation and contracts), 2026-11-07

| test | result |
|---|---|
| `./build.sh` (release): plugin + shim + core + MMUnit, 0 warnings | PASS |
| `./build.sh --test`: every assembly carries the marker (`build.sh` checks it), TestHooks + TEST BUILD log only in this flavour (string check: present in bin/Release test build, absent from bin/Package) | PASS |
| switching flavours both ways rebuilds correctly (release after test = no marker; test after release = marker) | PASS |
| unit `mono tests/unit/bin/Release/MMUnit.exe`: 28 tests (Json 12: scalars, long/double split and overflow, number round trips incl. float/decimal/NaN, culture independence, all escapes, unicode incl. surrogate pairs, lone surrogates and asciiOnly, object order, duplicates, typed getters, BOM, 31 invalid inputs with line numbers, depth cap, 5000-item document; SemVer 13: strict/loose parsing, semver.org precedence list in every pair, numeric/alphanumeric/huge ids, build metadata, comparators, AND/OR, caret/tilde incl. 0.x, x-ranges and partials, prerelease rule + includePrerelease, range errors, helpers; Hash 3: NIST vectors, streaming = one-shot = file, hex helpers) | PASS (28/0) |
| `AOQMM_PACKAGE_FORCE_TESTBUILD=1 ./package.sh` refuses (all 3 DLLs reported, exit 1, nothing in dist/) | PASS |
| `./package.sh --verify AoQModManager/bin/Release` on a test build: REFUSED, exit 1 | PASS |
| `./package.sh`: clean Package build, embedded shim/core present, `dist/AoQModManager-2.0.0.zip` (plugin, patcher shim, core under BepInEx/AoQModManager/bin) + .sha256, `--verify` on the zip OK | PASS |
| dev.sh deploy, dry run on instance A (no game start, 15 checks): repo project dir, explicit `bin/Release`, `bin/Package`, together with job-root mods by name and path; refused: repo root, `docs/`, `Shared/`, stray `C:` folder (read only), `/tmp`, a sibling folder outside both roots, a `LeaderboardRedirector.dll` name and a DLL holding the LBR GUID inside the repo; TESTSTUB stand-in still allowed; `bash -n` OK; A released, its plugins/ left with TestHarness only, temp files removed | PASS (15/0) |

Not run (no instance letters for WP1 game runs this time; for the integrator, first headless boot):
- boot the empty plugin: log shows `AoQ Mod Manager 2.0.0` and the `TEST BUILD` warning, BepInEx skips the v1
  `plugins/AoQModManager.dll` ("newer version exists"), no errors, `call AoQModManager.TestHooks Subsystems` = all ok.
- `tools/verify-infra.sh` after the dev.sh change (boots 2 instances, ~10 min).
