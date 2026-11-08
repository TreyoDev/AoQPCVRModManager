# WP4 Menu API: test record (2026-11-07)

**Build under test.** The shared tree did not compile while other packages were still working in it, so WP4 was built
in an isolated copy holding only WP1 and WP4 (other packages' new files removed, Home stub restored). It was built in
the test and release versions, 0 warnings each. The test build was deployed as a temporary plugin folder
`_MMHostWP4` (now removed); BepInEx loaded it as AoQ Mod Manager 2.0.0.

**Probes.**
- `tests/probes/_MMProbe` (GUID `zz.aoqmm.probe`, loads after the manager): every entry type and modifier.
- `tests/probes/_MMProbeEarly` (GUID `aaa.aoqmm.probe.early`, loads before the manager, compiled with C# 7.3).

**Scripts.** `tests/probes/_MMProbe/wp4-boot1.txt` (301 lines) and `wp4-boot2.txt`.

**Where.** Instance B (public 0.5.0), 2 boots, released at the end.

Because there was no panel host (WP2) in this build, entries were driven through the model with
`TestHooks.Bridge*`, which works like a widget: `Set` then `OnChanged`, trigger variants, list actions. Results were
checked with `get _MMProbe.Plugin.*`.

| test | result |
|---|---|
| Release build: no TestHooks, no TEST BUILD string; probes compile with 0 warnings (Early with C# 7.3) | PASS |
| v1 `plugins/AoQModManager.dll` skipped ("newer version exists (AoQ Mod Manager 2.0.0)") | PASS |
| Probe loaded before the manager: log `attached to _MMProbeEarly (8 queued)`. It was not present in `Awake` and was present in `Start` | PASS |
| Probe loaded after the manager: `attached to _MMProbe (0 queued)`, attached before its `Awake` (`AwakePresent=yes`) | PASS |
| Each attached assembly resolved to its plugin GUID (`guid=zz.aoqmm.probe`, `aaa.aoqmm.probe.early`) | PASS |
| All 9 pages registered with the right entry counts. Every kind maps to the right `EntryKind` (Header ... Table, Flags for a `[Flags]` enum, Setting through the mapper) | PASS |
| Modifiers seen in the model: Tip, Info, Icon (file resolved to `plugins/_MMProbe/probe.png`, exists), Badge colour, Style, Confirm (popup and inline), HoldToRepeat, HoldToActivate, Cooldown, Inputs, Unit, StepChoices, LogScale, OptionText, Presets, MaxLength, Validate, Password, Layout, separator, Swatches, alpha, Range, Capture, Id, OnChanged, MaxItems, ItemIcon, Sortable, MaxRows | PASS |
| Menu-level settings: Description, Icon (resource), Shortcut `Probe@50`, Hotkey F4, NamePrefix `MMP_`, Status `PROBE 0`, ViewSwitch, HideAutoConfig, page HeaderImage, SubPage target marked `{sub}` | PASS |
| Every kind driven, and the mod's state changed: toggle (cfg and func), trigger action / text (`hi #1` returned) / coroutine (`CoDone=1`) / bool-as-button (fired once, reset to False), repeat, int and float (cfg and func, clamped 99 to 10 and 0 to 1), enum (cfg and func), flags `Head, Legs`, choice (cfg string, func index), text, validator (`too short` / ok), string list, colour (cfg and func), vector (cfg and func, capture 7,8,9), Vector2, KeyCode, KeyboardShortcut, key name, controller bind, `Setting(double)`, `Setting(ranged int)`, `Setting(AsButton bool)` shown as a trigger that fires, list action (Pick; `Only B` hidden on Alpha, runs on Bravo), table row action (Ann 3 to 4), OnChanged counter | PASS |
| Gates: MasterOnly allowed offline, InRoomOnly blocked "MP ONLY", OfflineOnly allowed, ReadOnly blocked, `EnabledWhen` blocked with its reason and then allowed, `When` hidden and then visible, Advanced hidden | PASS |
| Throwing callbacks (trigger run twice, status getter twice, setter, coroutine step): exactly one warning per entry, `LastError` set, `FailureCount` 2, `unityExceptions=0`, `unityErrors=0`, `bepErrors=0` | PASS |
| `Raw("fancy99")` with api 99: an Unknown placeholder entry, one log line "needs a newer Mod Manager" | PASS |
| Modifiers applied after registration (`LateTip`: Tip and Private) show up after re-reading; an entry added later appears on the page | PASS |
| DynamicPages: built once at attach (rev 0, 1 page); after `Bump` it rebuilds (2 pages) and entries of the new pages work (`DynClicks=1`); no rebuild without a change; a throwing build keeps the pages, logs one warning and is retried after the next change; 40 bump+rebuild cycles end at rev 42 / 42 builds / 1 page (nothing kept from old builds; the bridge queue is null after attach) | PASS |
| Without a panel host: Open logs once "panel host is not available"; Close and Refresh do nothing; Toast is logged; IsOpen=False, OpenMenuId=null, no errors | PASS |
| AutoConfigHints: AsButton gives `button=True`, HideInAutoConfig gives `hidden=True`; `Actions.ProbeButton` is not explicit (rules 2-4 are WP5's) | PASS |
| Boot 2 without the v2 manager (v1 0.1.0 loaded): both probes load, `Present=False`, `HostApi=0`, every control, query and late modifier is a silent no-op, `unityExceptions=0`, no errors | PASS |

Not verified:

| item | why |
|---|---|
| `ui MM_` lists the probe rows; `click` on the real widgets; footer error shown in red; Events/OnOpen/OnClose fired by a real open | needs WP2's panel host and navigator, which were not in this build. The bridge side of these (ShowError call, navigator watch) is in place |
| Instance H (dev 0.5.0h) | not one of this package's instance letters. The bridge uses no game types, so the expected risk is low |
| Image decoding and placeholder rendering | WP3 (UI/Images.cs) |
