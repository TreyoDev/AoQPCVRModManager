# WP2 tests: panel host, navigation, core widgets

Headless, instance A (public 0.5.0), test build, two boots. Scripts: `tests/scripts/wp2-a.txt`, `wp2-b.txt`,
`wp2-c.txt` (boot 1) and `wp2-d.txt` (boot 2). Probe: `call AoQModManager.TestHooks Probe 500` registers the
"MM Probe" child menu (Widgets, Gates, Rows with 500 rows, a sub page), with a shortcut button and hotkey F4.
Both boots ended with `unityExceptions=0`. Boot 2 had `unityErrors=0`, `bepErrors=0` and no warnings from the
Mod Manager except the expected TEST BUILD and offline-registry lines. The instance was released after each boot.

| test | result |
|---|---|
| Subsystems / services | `Host=ok UI=ok Bridge=ok Registry=ok Install=ok Home=ok`, `nav=1`, 10 core widget factories |
| Game-menu injection | `ModManagerButton` above ExitMenu (0.12 -> 0.16 after the shortcut was added); `MM_Shortcut_aoq_modManager_probe` at 0.12; ExitMenu stays at 0.08; Rewards 0.16 -> 0.20; MenuFront scale y 0.34 -> 0.38, pos y 0.22 -> 0.24 (one slot per button, relative) |
| `click ModManagerButton` + `ui MM_` | panel open on the home Mods page; tabs MM_Tab_Mods/Updates/Browse/Manage/Settings, MM_Menu_aoq_modManager_probe, MM_CloseGame, MM_Close; InteractMenu hidden |
| `menu close` underneath | panel closes softly (`lastClose=game menu closed`); InteractMenu active again; `menu open` shows it |
| F5 from gameplay | opens the game menu and the panel (`openedGameMenu=True`); F5 again closes both (`menuOpen=0`) |
| Child-menu hotkey F4 / shortcut button | open the probe menu; F4 again closes |
| Leaderboard board | `active Leaderboards on`, F5: board inactive (`boardsClosed=1`); after close it stays inactive |
| Toggles (switch, checkbox, ON/OFF pair) | each click sets the probe bool True |
| Trigger run / confirm | run = 1; confirm: first click 0 runs, footer "Click again to confirm", second click 1 |
| Hold-to-activate | plain click: 0 runs, footer hint; held 1.7 s: 1 run (fill bar in screenshot `wp2-holdfill`) |
| Hold-to-repeat | held 1.5 s: 15 runs (0.45 s delay, 0.1 s interval); none after release |
| Cooldown | second click within 3 s ignored (1 run); button shows the seconds left, disabled |
| Returned text / coroutine | footer "probe says hi 2"; coroutine row shows a spinner, disabled, `ProbeCoDone=1` after 1 s |
| Throwing callback | 2 clicks: 2 throws, footer "Error: probe failure 1", exactly one log warning, no Unity exception |
| Stepper | minus 5 -> 4; holding plus repeats to the clamp 10; float step ±0.1 -> ±0.01 via `_step`: 1.00 -> 1.11 |
| Cycle | next Easy -> Normal; prev twice wraps to Hard; enum Full -> Name |
| Status / Progress / Indicator / ReadOnly | live values (frame counter, %, cycling level, 42) |
| Separator, spacer, sub page | rendered; `MM_Probe Sub` pushes `widgets>sub`, `MM_Back` pops it |
| List | select Item 3 -> actions Ping / Host Thing under it; Ping runs (1); click again deselects |
| Placeholders | Text kind without WP3: value shown as text; Unknown kind: "needs a newer Mod Manager (gizmo)" |
| Gates, single player | HOST allowed, MP ONLY greyed, SP allowed, ReadOnly greyed; hover footer shows "MP ONLY: ..." / WhyNot; EnabledWhen enabled and When-row shown after toggling the condition |
| Gates, ShowAdvanced | the Advanced row appears, live |
| Gates, in a room as master (`photon create`) | MP allowed, SP ONLY greyed, HOST allowed |
| Focus loss | closes, InteractMenu restored (`lastClose=focus lost`) |
| 500-row page | 501 rows, 14.8 m of content, 8-9 live views; pager "1-7 of 501", "493-501 of 501" at the end |
| Thumbstick scroll | laser on the panel: `ovraxis PrimaryThumbstick 0 -1 RTouch 20` scrolls 173 mm; laser off the panel (`Hover off`): no scroll |
| Pager | MM_PageNext +216 mm, MM_PagePrev back |
| Virtualization / memory | 100 scroll steps (50 stick bursts + 50 pager clicks): views stay 9, views created stay 42; the instance's memory scope went from 1467 MB to 1399 MB |
| Description | collapsed 47 mm, click expands to 69 mm, click collapses again |
| Click on a recycled view | trigger held on Row 3, list scrolled to Row 303, release+click on the held object: no run (0) |
| OpenModManager (bool-as-button) | set true: resets to false and opens the panel |
| Back / Close | MM_Back from a child menu goes to the home Mods page; MM_Close closes and restores InteractMenu |
| Release build | `build.sh --core` passes (TestHooks excluded) |

Screenshots taken (harness shots folder, `A-wp2-*.png`): gamemenu, home, widgets1-3, confirm, holdfill,
error, list, gates-sp, gates-mp, rows, rows-end, desc, scale. Three were checked by eye: widgets2 (title, tabs with
steppers, cycle, footer error), gates-sp (badges, greyed rows, footer reason) and gamemenu. The
gamemenu shot does not show InteractMenu from the flat camera, so the button layout above was checked by positions.

## Not verified

- Non-master client gating (HOST ONLY greyed): only one instance letter was available, so no host+join run.
- Instance H smoke (dev rig open, grapples blocked): not run, H was not one of my letters.
- Press guard with a view rebound to another row while the trigger is down. The recycled view was inactive at the
  click, so the click was dropped by Unity, not by the guard.
- PanelScale live: `localScale` is printed with 3 decimals (0.001 for both 1.0 and 1.3). Flat placement keeps the
  apparent size, so a screenshot can't show it either.
- Real laser hover feel, haptics, real-headset placement, scrollbar click-at-position with a real laser.
