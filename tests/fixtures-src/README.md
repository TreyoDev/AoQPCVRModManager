# Mod Manager v2 test fixtures (WP8)

`build-fixtures.sh` builds the fixture plugins at the versions the scenarios need into `../fixtures/_artifacts/`
and makes the icons, zips and the dummy `.so` (`make-assets.py`). It then generates `../fixtures/<scenario>/registry*.json`
from `scenarios/*.src.json` with the real registry tool, `server/scripts/fill-registry.mjs --from-dir` (`gen-fixtures.mjs`).
`build-fixtures.sh --check` rebuilds everything in a temp dir and compares it byte for byte; the DLLs are
deterministic (no PDB). `--registries` regenerates only the JSON after you edit a scenario.

The registries use the URL placeholder `__BASE__`. `tests/fixture_server.py` replaces it with `http://127.0.0.1:<port>`
and serves the artifacts at `<base>/a/<file>`. Loopback http is accepted only by test builds of the manager
(`AOQMM_TESTBUILD`), and only while the TestHarness is loaded.

## Plugins (`./build.sh` builds each at its default version into `<dir>/bin/Release/`)

| folder | GUID / id | default | other builds | notes |
|---|---|---|---|---|
| `_MMFixtureA` | `aoq.mmfixture.a` | 1.0.0 | 0.9.0 1.1.0 1.2.0 | one setting `General.FixtureFlag`; logs `MMFixtureA <ver> loaded` |
| `_MMFixtureB` | `aoq.mmfixture.b` | 1.0.0 | | `[BepInDependency(a, "1.1.0")]`: BepInEx skips it while A < 1.1.0 |
| `_MMFixturePatcher` | `aoq.mmfixture.patcher` (package id) | 1.0.0 | | preloader patcher, logs `MMFixturePatcher 1.0.0 initialized` |
| `_MMBrokenManager` | `aoq.modManager` | 2.99.0 | | throws in Awake. Never deploy it by hand |

`bin/Release/_MMFixtureA.dll` is byte-identical to `_artifacts/MMFixtureA-1.0.0.dll`, so an installed A 1.0.0 matches
the registry hash. To install it: `dev.sh deploy X <repo>/AoQModManager <repo>/tests/fixtures-src/_MMFixtureA`.
It lands in `plugins/_MMFixtureA/`, which is also A's `installDir`.

## Scenarios (`dev.sh fixture X start <scenario>`)

| scenario | files | content |
|---|---|---|
| `basic` | registry | A 1.1.0 + 1.0.0 (install 1.0.0 first: 1.1.0 is the update); B 1.0.0 depends on A >= 1.1.0; icons |
| `two-sources` | registry, registry2 | registry = basic (source id `fixture-main`); registry2 = `fixture-alt` with A 1.2.0 only |
| `downgrade` | registry | only A 0.9.0, older than the installed 1.0.0 |
| `badhash` | registry | A 1.1.0 at `/badhash/...`: right size, wrong bytes |
| `truncate` | registry | A 1.1.0 at `/truncate/...`: connection closed after half the body |
| `patcher` | registry | `aoq.mmfixture.patcher` 1.0.0, kind `patcher`, installDir `_MMFixturePatcher` |
| `incompatible` | registry | A 1.1.0 only for `pcvr-dev-*` (A 1.0.0 for `pcvr-*`); B 1.0.0 requires manager >= 9.0.0 (no deps); a quest-only mod |
| `broken-manager` | registry | `aoq.modManager` 2.99.0 (`_MMBrokenManager`, kind `manager`, path `AoQModManager.dll`) |
| `schema-too-new` | registry, registry2 | registry: schema 2 (must be refused); registry2: schema 1 with A 1.1.0 + 1.0.0 |
| `zip` | registry | A 1.1.0 as a zip (`strip: BepInEx/plugins/_MMFixtureA/`, deflate DLL + stored README.txt); `aoq.mmfixture.zipslip` 1.0.0, a zip with a `../../../` entry and an `.exe`: the whole package must be refused |

Every scenario also has `<name>-pcvr.json` and `<name>-quest.json` (the per-platform split). All of them share the
same `gameBuilds`: public 0.5.0 (`b12863db...`) and dev 0.5.0h (`f217787b...`). Any failure route works on any path,
for example `<base>/flaky/registry.json`, `<base>/slow/20/registry.json` (beyond the 15 s timeout) or
`<base>/redirect-http/registry.json`.

Artifact hashes (first 12 hex): A 0.9.0 f2000e3c513f, 1.0.0 e2261a1c14ec, 1.1.0 4a450037b725, 1.2.0 50cc1fdffe90,
B 37f2656f6cc5, patcher 9d23283f963a, broken manager 6ea8a0a3209f, A zip e77e8895d835.
