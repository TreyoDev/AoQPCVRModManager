# AoQ Mod Manager v2: developer notes

The design contract is `../AoQPCVRModManager-v2-design/DESIGN.md` (the spec). This file covers how the code is
built, tested and split between work packages. User-facing docs: `API.md` (WP4), `REGISTRY.md` (WP6),
`MIGRATION.md`.

## Layout

```
Directory.Build.props / .targets   shared build settings for every project in the repo (see the comments inside)
build.sh                           build everything, PASS/FAIL per project (--test, --unit, --core)
package.sh                         clean release zip into dist/, refuses test builds (--verify PATH... to check files)
Shared/                            Unity-free code linked into the plugin, the Updater core and the unit runner
  Json.cs SemVer.cs Hash.cs        (WP1)   StagingModel.cs ZipReader.cs PathPolicy.cs (WP6)
AoQModManager/                     the plugin (GUID aoq.modManager, version from <AoQMMVersion> in Directory.Build.props)
  Plugin.cs                        config + subsystem lifecycle
  Model/                           MenuDef PageDef EntryDef (+ kind specs) EntryKind EntryFlags ImageRef Gates MenuRegistry
  Services/                        contracts between packages: ManagerSubsystem ServiceHub INavigator IWidgetFactory
                                   (IWidget, WidgetContext, WidgetCatalog) IPopupHost IUpdateService IInventory
  Host/ UI/ Bridge/ Home/ Registry/ Install/   one subsystem each (see "Ownership")
  TestHooks.cs                     test builds only; partial class, each package adds TestHooks.<Area>.cs
AoQModManager.Preloader/           the shim (BepInEx patcher), refs BepInEx.Preloader + Mono.Cecil, no Shared/
AoQModManager.Updater/             the core, loaded from bytes by the shim; mscorlib/System/System.Core + Shared/
Bridge/ModMenuBridge.cs            the public API file mod authors copy (never compiled into the plugin)
tests/unit/                        MMUnit (net46 console, mono): Runner.cs + one *Tests.cs per area
tests/probes, tests/fixtures-src   probe/fixture plugins; build.sh builds every csproj found there
```

## Build

```
./build.sh                 release flavour, outputs in <Project>/bin/Release/
./build.sh --test --unit   test flavour (what headless runs deploy) + unit tests
./package.sh               dist/AoQModManager-<version>.zip (+ .sha256); clean Package configuration
```

- Game references come from `<repo>/gameref/` (git-ignored folder or symlink to a public 0.5.0 install with
  BepInEx), or from `AoQGameDir` (msbuild property, env var for `build.sh`, or the git-ignored `AoQGameDir.local.props`).
  All references are `Private=false`; nothing game-side is copied to `bin/`.
- Projects pick their reference set with `<AoQMMRefs>`: `Game` (default: game, Unity, TMP, Photon, BepInEx,
  HarmonyX), `Preloader` (BepInEx, BepInEx.Preloader, Mono.Cecil) or `None` (BCL only).
- Copy into a game after the build only with `-p:AoQDeployDir=<game root>` (to `BepInEx/<AoQMMDeploySubdir>`).
  Nothing is copied by default (v1's hard-coded `C:\` path is what created the stray `C:` folder in the repo).
- The plugin embeds the shim and the core byte-for-byte (built first through ProjectReference) as
  `AoQModManager.Embedded.AoQModManager.Preloader.dll` and `AoQModManager.Embedded.AoQModManager.Updater.dll`
  (constants in `Install/InstallSubsystem.cs`), for self-heal (spec 7.6).
- `BuildInfo.Version` / `BuildInfo.TestBuild` are generated per project (namespaces in `<AoQMMBuildInfoNamespace>`).

### Test flavour

`build.sh --test` passes `-p:AoQMMTestBuild=true`: `AOQMM_TESTBUILD` is defined and every assembly carries
`[assembly: AssemblyMetadata("AoQMM.TestBuild","true")]`. Test and release flavours use separate `obj/` folders
but the same `bin/Release/`, so `dev.sh deploy X <repo>/AoQModManager` always takes the last build. The plugin logs
`TEST BUILD: ...` as a warning at boot. Put every test-only behaviour under `#if AOQMM_TESTBUILD`.

`package.sh` always rebuilds clean in the `Package` configuration without the flag and refuses any DLL whose
custom-attribute blob holds the marker (also catches a test-built shim/core embedded in the plugin). Check any
file with `./package.sh --verify PATH...`.

## Headless tests

Through the headless harness's `dev.sh` (outside this repo; the shell scripts take its path in `AOQ_DEV_SH`).
`dev.sh deploy X` accepts the `bin/Release` or `bin/Package` output of any project in this repo (a project folder
resolves to its `bin/Release`), e.g.

```
tools/dev.sh deploy A ../AoQPCVRModManager/AoQModManager ../AoQPCVRModManager/tests/probes/_MMProbe
```

It deploys into `plugins/<project folder>/` like any mod; the LeaderboardRedirector guard applies unchanged, and the
repo root, source folders and the stray `C:` folder are refused. Placing the shim into `patchers/` and the v1/v2 swap
are WP8's `dev.sh` additions (spec 11.4).

Unit tests: `./build.sh --unit` or `mono tests/unit/bin/Release/MMUnit.exe [filter]` (exit code = failures). A test
is any static method with `[Test]`; use `Assert.*` and `Tmp.NewDir()` from `Runner.cs`. MMUnit compiles
`Shared/*.cs`, `AoQModManager/Registry/Core/**` and `AoQModManager.Updater/**` from source, so those must stay free of
UnityEngine/BepInEx.

## Lifecycle and subsystems

`Plugin.Awake`: bind the core config (v1 keys `Display.ShowModdedText`, `Display.ShowAllMods`,
`Management.DisabledPluginsFolder`, `Management.ModRefreshInterval` with v1 defaults and descriptions, plus
`Display.ShowAdvanced` used by `Model/Gates.cs`), then for every subsystem `Bind(Config)`,
create the single `DontDestroyOnLoad` object `AoQModManager` (`Plugin.HostObject`), then every `Init(HostObject)`.
`Plugin.Start` (chainloader finished): every `Start()`. A subsystem that throws is logged once and skipped for the
session; the rest keep running.

Order: Host, UI, Bridge, Registry, Install, Home. Services are published in `Services/ServiceHub` during `Init`;
consumers must accept `null` (a package missing or failed). Widget factories go into `WidgetCatalog` during `Init`.
Menus go into `Model/MenuRegistry` (Bridge). Use `Plugin.LogOnce(key, message)` for "log the first
failure only".

## Ownership (spec section 12)

| package | files |
|---|---|
| WP1 | Directory.Build.*, build.sh, package.sh, the csproj files, AoQModManager.sln, Plugin.cs, Model/*, Services/*, Shared/{Json,SemVer,Hash}.cs, TestHooks.cs, tests/unit/{MMUnit.csproj,Runner.cs,JsonTests.cs,SemVerTests.cs,HashTests.cs}, docs/README.md |
| WP2 | Host/* (HostSubsystem.cs: Display.DesktopKey, PanelScale, Haptics, ThumbstickScroll, FlatScreenPlacement, Actions.OpenModManager already bound), UI/{Panel,Theme,Navigator,RowLayout,RowPool,Naming,Feedback}, core widgets |
| WP3 | UI/UiSubsystem.cs, UI/Popups/*, advanced widgets, UI/TextFx.cs, UI/Images.cs |
| WP4 | Bridge/ModMenuBridge.cs, AoQModManager/Bridge/*, docs/API.md, probes |
| WP5 | Home/* (except the WP6 pages), Install/ManageOps.cs, _MMLegacyProbe |
| WP6 | Registry/* (RegistrySubsystem.cs: every Updates.* key + Actions.CheckForUpdatesNow already bound), Install/* (except ManageOps.cs), Shared/{StagingModel,ZipReader,PathPolicy}.cs, AoQModManager.Preloader/*.cs, AoQModManager.Updater/*.cs, Home/{Updates,Browse,ModDetail}Page.cs, docs/REGISTRY.md |
| WP8 | server/*, tests/fixture_server.py, tests/fixtures*, tests/scripts, dev.sh additions of spec 11.4 |

## Shared code reference (WP1)

- `Json`: `Parse`, `TryParse`, `ParseObject`, `Write(value, indent, asciiOnly)`, `Quote`, typed getters
  (`GetString/GetBool/GetInt/GetLong/GetDouble/GetObject/GetArray/GetStrings`, never throw). Values: null, bool,
  string, long, double, `List<object>`, `Dictionary<string, object>` (insertion order kept). Strict RFC 8259, depth
  cap 128, culture-invariant, NaN/Infinity written as null, lone surrogates escaped.
- `SemVer`: `Parse/TryParse` (strict 2.0.0), `ParseLoose/TryParseLoose` (`v` prefix, 1-4 parts; a 4th part is
  `Revision`, compared after Patch and hidden when 0), `FromSystemVersion`, full precedence, operators, `Release`.
- `SemVerRange`: `Parse/TryParse`, `IsSatisfiedBy(v, includePrerelease)`, `MaxSatisfying`, `Normalized`. Syntax:
  `= > >= < <= ^ ~ ~>`, x-ranges and partials, space = AND, `||` = OR; npm prerelease rule. No hyphen ranges.
- `Hash`: `Sha256Hex(bytes|string|stream)`, `Sha256File`, `TrySha256File`, `IsSha256Hex`, `HexEquals`; `Sha256Stream`
  for incremental download hashing.
