# WP5 tests (Home: auto config, Mods, Manage, Settings, legacy compat)

Build: isolated copy of WP1 + WP4 Bridge + WP5 (other packages were mid-edit), test flavour, 0 warnings. Later the
full tree (`./build.sh --test --core`) built AoQModManager with 0 warnings (MMUnit failed in WP6's PolicyTests.cs).
Headless runs on instance D: `_MMLegacyProbe` (tests/probes), `_GuardProbe`, `_LeaderboardStub`, TestHarness,
UnRevive. There was no WP2 renderer in the build, so everything went through `AoQModManager.TestHooks`
(Home/TestHooks.Home.cs). 3 boots.

| test | result |
|---|---|
| Boot: `AoQ Mod Manager 2.0.0`, TEST BUILD warning, BepInEx `Skipping [AoQ Mod Manager 0.1.0] because a newer version exists`, 6 subsystems ok | PASS |
| v1 cleanup: plugins/AoQModManager.dll (v1) moved to `AoQModManager/backup/v1-<time>/` on the first v2 boot, log line | PASS |
| Home tabs: mods, updates/browse (placeholders), manage, settings | PASS |
| `_MMLegacyProbe` auto config (41 rows): toggle; int/long/byte with type limits; int and float ranges; ShowRangeAsPercent; AcceptableValueList<int/string>; enum = choice; [Flags] = flags; `*Key`/`*Hotkey` name strings = KeyBindName; KeyboardShortcut = keybind; Color; Vector2/3/4; Quaternion = Euler vector; custom TomlTypeConverter type = text field; sections = headers | PASS (`DumpPage`) |
| KeyCode entries | FAILED on boot (mapped to choice, the enum branch came first). Fixed. The fix was checked offline (mono harness on the built DLL with real BepInEx ConfigEntries: KeyCode -> KeyBind, other enums -> Choice), not in a boot |
| ConfigurationManagerAttributes: Browsable=false hidden, ReadOnly flag (blocked "Read only"), DispName, Order, Category, IsAdvanced (hidden unless ShowAdvanced), Description override | PASS |
| Bool-as-button: `Actions.DoThing`, `ResetNow` (*Now), `A button:` and `Button:` descriptions, tag `"button"` are triggers; each fired once (`Counts`: 1 each) | PASS |
| `Actions.Mislabelled` (never reset by the mod) is a trigger, still true 1 s after the click, becomes a Toggle (shows ON) and logs one line | PASS |
| `NotAButton` and `StartsTrueNow` (default true) stay toggles | PASS |
| UnRevive `RecenterNow` is a trigger (rule: description); not clicked | PASS |
| Boot log lists rule 2-4 matches once per plugin | PASS |
| MODDED text `AoQMM v2.0.0 \| MODDED (6 mods)` (TMP text through the hook) | PASS. The screenshot shows no readable DevVersion text, so it is not used as evidence |
| Third-party config page built and every getter read repeatedly; its cfg sha256 the same after boot, after the page reads and after stop (111f6ed5...): the manager never writes a config it only displays | PASS |
| Mods page: manager first, mods without settings/menu hidden (ShowAllMods off), the disabled v1 DLL shows a DISABLED badge | PASS |
| Settings page: Sources editor rows, Reset blocked when already the default, manager config; Actions.OpenModManager / CheckForUpdatesNow are triggers | PASS |
| Staged disable (fake shim + core files present): manifest `{"kind":"manage","ops":[{"op":"move","root":"plugins","path":"_MMLegacyProbe","toRoot":"disabled","to":"_MMLegacyProbe"}]}`, Manage shows Cancel, Cancel removes the transaction | PASS (writing the manifest only; the WP6 core apply was not run) |
| Immediate disable of a folder mod (no shim): folder moved to disabledPlugins/_MMLegacyProbe while loaded (Wine), DISABLED+RESTART badges; after stop/boot not loaded (`type not found`), listed as disabled | PASS |
| Disabled-folder rename live (`set ...DisabledPluginsFolder.Value disabledMods` and back): contents moved both ways, old folder removed | PASS |
| Enable the folder mod: back in plugins/_MMLegacyProbe/ | PASS (on disk; loading after a restart not booted) |
| v1 flat disabled DLL `disabledPlugins/_Template.dll` listed and enabled to plugins/_Template.dll | PASS (on disk) |
| unityExceptions / unityErrors / bepErrors | 0 / 0 / 0 on every boot |
| Close Game yes path (`HomeMenu.QuitGame`): log line and OnApplicationQuit fired | PARTIAL: `pgrep` still found instance processes 120 s later; dev.sh exit detection not confirmed |

Unverified (needs the WP2/WP3 renderer and popups in a boot): screenshot of the probe page with real widgets,
`click MM_*` on rows, the Close Game confirm popup (cancel path and `MM_Confirm_Yes`), the Sources list/keyboard
widgets, the mod detail view through the navigator, the staged ops applied by the WP6 Updater core, Roll back last
update, and duplicate-GUID cleanup (no duplicate set up).
