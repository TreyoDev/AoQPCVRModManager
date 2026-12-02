# AoQ Mod Manager v2: registries, updates and installs

How the Mod Manager finds, downloads and installs mods. For mod authors who publish a registry entry and for anyone
who hosts a registry. The server side (Cloudflare Worker, `fill-registry.mjs`, validator) is in `server/README.md`.

## Sources

`BepInEx/config/aoq.modManager.cfg`, section `[Updates]`:

| key | default | meaning |
|---|---|---|
| `Sources` | `https://aoqmods.treyo.dev/registry.json` | registry URLs separated by `;`, the first one has the highest priority |
| `CheckOnBoot` / `CheckOnMenuOpen` | true / true | check 5 s after the game starts / when the menu opens |
| `MinCheckIntervalMinutes` | 10 | menu-open checks are skipped if the last check is newer |
| `Channel` | Stable | "Update channel" in Settings: `Beta` also offers beta releases (see Channels) |
| `UpdateDisabledMods` | false | whether Update All includes disabled mods |
| `ShowIncompatible` | false | Browse also lists mods not marked for this game build |
| `OfferRestart` | true | offer "Restart now" after an update is downloaded |

`[Actions] CheckForUpdatesNow` is a button (bool that resets itself).

`[Privacy]`: `ShareAnonymousUsageStats` (default true, "Share anonymous usage stats" in Settings) and the
`ResetInstallId` button. What they do, exactly: `docs/TELEMETRY.md`.

Rules:
- **HTTPS only** for lists, downloads, images and every redirect hop. `http://`, other schemes, `user:pass@` and IP
  addresses are rejected before any request, and the error names the URL.
- **No signing.** Each download is checked against the SHA-256 in the list, after the download and again right before
  it is applied. A source is a trust root: the manager never switches where a mod comes from on its own.
- Lists are fetched with a 15 s timeout, at most 2 MB, with `If-None-Match` / `If-Modified-Since` (a 304 uses the
  cached copy). The last good copy is kept in `BepInEx/AoQModManager/cache/registry/`; an offline or broken source
  shows its error and its cached list ("offline, cached list from 2 h ago"), the other sources are unaffected.

## Schema (version 1)

Top level: `schema` (int, 1), `id` (short source id, shown as "from treyo"), `name`, `homepage`, `updated`,
`services` (optional, see below), `gameBuilds[]`, `mods[]`. Unknown fields are ignored. A list with a higher `schema` is refused with "this list needs
a newer Mod Manager"; the manager's own update is still found through other sources.

`gameBuilds[]`: `id`, `platform` (`pcvr`/`quest`), `label`, `match` with `assemblySha256[]` (SHA-256 of
`AttackOnQuest_Data/Managed/Assembly-CSharp.dll`), `hasType[]`, `lacksType[]`, `libil2cppSha256[]` (Quest).
The manager hashes its `Assembly-CSharp.dll` once (cached by size + mtime). No hash match: `pcvr-dev-unknown` when the
game has the `PlayerMovement` type (dev builds), else `pcvr-unknown`.

`mods[]`:

| field | | |
|---|---|---|
| `id` | required | the BepInEx plugin GUID for `plugin`/`manager` artifacts (so manual installs match), else `<author>.<name>` |
| `name`, `summary` | required | summary max 160 characters |
| `description` | | rich text, max 8000 characters |
| `authors[]`, `tags[]` | | |
| `links` | | `github`, `homepage`, `issues`, `discord` (https) |
| `icon`, `images[]` | | `{ "url", "caption"?, "sha256"? }` |
| `private` | | retired: accepted and ignored by the client |
| `deprecated` | | `{ "message", "replacedBy"? }` |
| `releases[]` | required | any order (sorted by version) |

Release: `version` (SemVer), `date`, `channel` (`stable`/`beta`), `changelog`, `requires` (`manager`, `bepinex`
ranges), `platforms.pcvr` / `platforms.quest`:
`games[]` (build id globs, `*` wildcard, missing = any), `dependencies[]` (`id`, `version` range, `optional`),
`conflicts[]` (`id`, `version`?), `installDir` (folder name, default: the main DLL's name), `artifacts[]`.

Artifact: `kind`, `url`, `sha256` (64 hex), `size` (bytes, must match the download), `format` (`file`/`zip`), `path`
(file: target relative to the kind's root; default: the URL's file name), `strip` (zip: prefix removed from entry
names; entries outside it are skipped), `installMode` (`auto`/`manual`), `instructions` (manual).

| kind | installs to |
|---|---|
| `plugin`, `asset` | `BepInEx/plugins/<installDir>/` (or `<DisabledPluginsFolder>/<installDir>/` while the mod is disabled) |
| `patcher` | `BepInEx/patchers/<installDir>/` |
| `manager` | `BepInEx/plugins/AoQModManager/` |
| `quest-mod`, `quest-modloader` | Quest client only (ignored by PC VR; the modloader is always manual) |

Allowed file types: `.dll .png .jpg .json .txt .md .bundle .assetbundle .so`; `.cfg` only into `config/` and never
over an existing file. Paths with `..`, absolute paths, drive letters or `:` are refused; a zip with one bad entry is
refused as a whole (max 256 files, 128 MB unpacked, 64 MB per download).

Ranges (`requires`, `dependencies`): `>= > <= < =`, `^1.2`, `~1.2.3`, `1.x`, `*`, space = AND, `||` = OR.

Rich text written by a registry is sanitised: only `<b> <i> <u> <s> <color=#hex|name> <size=80%..120%> <br>` survive.

## Services (optional): download counter and usage stats

```json
"services": { "download": "/dl/{id}/{version}/{platform}/{n}?r={reason}", "telemetry": "/telemetry" }
```

Only for a list served by the registry Worker (`server/`), which implements both. A value is a path, resolved
against the list's own URL, or an absolute https URL on the **same scheme, host and port as the list**; anything else
is ignored with a warning (so a copy of the list on another host never reports to the original server, and a list
can't send usage stats to a third party). A static host simply leaves `services` out.

- `download`: before downloading a mod the manager GETs this URL once (placeholders `{id}` `{version}` `{platform}`
  (`pcvr`), `{n}` (index of the mod's first artifact in `artifacts[]`), `{reason}` (`install`, `update` or
  `dependency`)) and ignores the answer (the Worker counts it and answers 302 to the artifact URL). The artifact itself
  is always downloaded from the `url` in the list and checked against its SHA-256. A 404, an error or no answer at all
  changes nothing. Always on: it carries no identifier.
- `telemetry`: where the opt-out usage stats are POSTed (at most once per game start and source). See
  `docs/TELEMETRY.md` for the exact payload and the setting that turns it off.

## Channels

A release is **beta** when it has `"channel": "beta"` or a prerelease version (`1.2.0-beta.1`; such a version is beta
whatever `channel` says, and the validator warns about `"stable"` on one). `fill-registry.mjs` marks GitHub prereleases
as beta (`"track": "prerelease"` follows the newest release including prereleases; list it next to a `"track":
"latest"` entry to offer both). The **Update channel** setting (`Updates.Channel`): **Stable** offers stable releases
only; **Beta** offers both, so the newest of either wins. Beta releases carry a **BETA** badge in Updates and Browse
and "(beta)" in the detail view and the version list. Switching back to Stable never downgrades: a newer installed beta
shows "ahead of source" until a newer stable release exists.

## Which version is offered

- A mod updates from the source it was installed from (recorded in `state.json`), or from the source you pinned in its
  detail view ("Get updates from ..."), or, for a manually installed mod, from the highest-priority source that lists it.
  Higher versions in other sources are shown as information only.
- Which version is installed is told by the plugin file's SHA-256, not by the number the DLL declares: first the
  install record in `state.json` (the file is still the one the manager installed), then any release of the list whose
  plugin file (`format: file`) has the same hash, which covers manual installs. Only a file with an unknown hash falls
  back to its declared `BepInPlugin` version. So a release whose DLL forgot to bump its version is not offered again.
- The newest release of the chosen source that is allowed by the channel, marked for this game build (`games`), and
  whose `requires.manager` / `requires.bepinex` are met. "ahead of source" when your version is newer; Update and Update
  All never downgrade. Versions... installs any listed version (older ones behind a confirm).
- Installing a mod not marked for this game build is possible behind a confirm ("not marked for Dev 0.5.0h").

## Dependencies

Resolved transitively with the chosen source per id. Already installed and in range: nothing to do. Too old: its
update joins the same install. Disabled: it is enabled (the confirm says so). Missing from every source: the install is
blocked and names the id. Conflicts and cycles block. `requires.manager` above the running manager: "Update AoQ Mod
Manager first".

## Download, stage, apply

1. Every install/update is one **transaction**: the mod plus everything its plan needs, all-or-nothing. Update All
   makes one transaction per mod, so one failure doesn't block the others.
2. Files are downloaded to `BepInEx/AoQModManager/staging/<txid>/dl/`, checked (size, SHA-256), zips are unpacked,
   and `manifest.json` is written last. Anything without a manifest is junk and is removed at the next start.
3. Nothing changes while the game runs. At the next start the preloader patcher
   (`BepInEx/patchers/AoQModManager/AoQModManager.Preloader.dll`, which loads `BepInEx/AoQModManager/bin/AoQModManager.Updater.dll`)
   applies every ready transaction before any plugin is loaded: it re-checks every hash, moves the old files to
   `backup/<txid>/`, moves the new ones in, and restores everything if a step fails. Loaded patchers are renamed aside
   (`*.old-<txid>`, deleted on a later start); if that is refused the transaction waits ("Preloader update waiting for a
   restart") and is retried at every start.
4. After the start the manager checks that every updated plugin loaded with the new version, else it offers
   **Roll back**. A Mod Manager update that does not start twice is rolled back automatically.
5. **Restart now** (optional, never forced) quits and relaunches the game: through `steam://rungameid/<id>` when the
   game was started from Steam, else the game exe with its original arguments.

Log: `BepInEx/AoQModManager/updater.log` and the BepInEx log (source `AoQMM.Updater`). Results of the last apply are
shown in the Updates tab and as a toast.

## Data folder (`BepInEx/AoQModManager/`)

`state.json` (registry installs with file hashes, source pins, disabled-folder name, game-assembly hash cache),
`telemetry.json` (the random install ID for the usage stats and whether the one-time notice was shown),
`cache/registry/`, `cache/img/`, `staging/`, `backup/` (last 3 transactions), `history/` (last 20 manifests),
`pending-verify.json`, `boot-ok.json`, `last-apply.json`, `updater.log`, `relaunch.cmd`.

## Test builds

`./build.sh --test` builds a flavour for the headless test harness: `http://` to `127.0.0.1` / `localhost` / `[::1]`
is accepted while the TestHarness plugin is loaded (logged as `TEST BUILD: loopback http allowed`), LeaderboardRedirector
is refused as an install, Restart now only quits, and `TestHooks` exist (`UpdateState`, `Inventory`, `ForceGameBuild`,
`AllowLoopback`, `Update`, `Install`, `Plan`, `Page`, `Telemetry`, `TelemetryPayload`, `TelemetryServices`, ...).
`package.sh` refuses to package such a build. The fixture server (`tests/fixture_server.py`) implements `/dl/...` and
`POST /telemetry` like the Worker and logs the posted body; scenario `stats` has both, its `registry2.json` points them
at 404 routes (a static host).
