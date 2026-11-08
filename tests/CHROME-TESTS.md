# Chrome pass (navigation, chrome, home pages, repo hygiene): tests

Build: `./build.sh --test --unit` PASS (plugin, shim, core, probes, fixtures; MMUnit 64/64). `server`: `node --test
test/validate.test.mjs test/fill.test.mjs` 21/21.
Headless (public 0.5.0, instance A, `tests/scripts/chrome-a.txt`, MM v2 + `_MMProbe` + UnRevive, 2 boots; boot 1 died
right after the Close Game popup opened with no exception and no quit logged (gamescope parent killed, no OOM): the
whole script passed on boot 2 with Close Game moved to the end).

| test | result |
|---|---|
| Game menu: only `ModManagerButton`; `_MMProbe` asks for a shortcut, `MM_Shortcut_*` not found, log "child menu(s) asked for a game-menu shortcut: not added" | PASS |
| Title bar: `MM_GameMenu` "Game Menu", `MM_Close` "Close Menu"; Close Game is `Tabs/MM_CloseGame` (bottom-left) | PASS |
| From the game menu: Game Menu -> `open=False gameMenu=True interactMenu=on` | PASS |
| From the game menu: Close Menu -> `open=False gameMenu=False`, `menuOpen=0` | PASS |
| From gameplay (F5 opened the game menu too): Game Menu -> `open=False gameMenu=True`, `menuOpen=1` | PASS |
| Close Game: confirm popup "Quit Attack on Quest to the desktop now? ..." with Keep playing / Quit game; Keep playing -> still open | PASS (screenshot `docs/screenshots/close-game-confirm.png`) |
| Close Game look: dark-red filled button with a bright edge and white text, rule above it; Close Menu / Game Menu neutral grey | PASS (by eye, screenshots) |
| Mods sort: Name A-Z, Name Z-A (order reversed), Recently installed/updated (MM Probe, AoQ Mod Manager, UnRevive); back to A-Z; `Display.ModsSort` written to the cfg | PASS (`docs/screenshots/mods-list.png`) |
| Mods filter: All / With menu / Updates / Disabled | PASS |
| Mod row opens the mod page directly: `MOD MANAGER` header, `MM_ModEnabled` (toggle, MANAGER badge, ON), Details, separator, "UnRevive settings", then the mod's own rows | PASS (`docs/screenshots/mod-page.png`) |
| Enabled off -> confirm -> Cancel: stays ON | PASS |
| Enabled off -> Disable (staged, shim present) -> OFF + "Disabled: takes effect when the game restarts."; on again -> staged change cancelled, ON, no pending row | PASS |
| Details -> details view (`details:aoq.unrevive`), Back x2 to the list | PASS |
| Settings page: no OpenModManager and no ModsSort rows; the retired private-features setting is gone; DesktopKey present | PASS |
| No exceptions in LogOutput.log | PASS |
| Repo scrub: `grep -ri` for the third-party pack name and for the retired private-features wording over the repo (without bin/obj/.buildlogs/dist) | 0 hits, except `tests/scripts/mmw-b.txt` (added meanwhile by the widgets pass, left to that pass; moved out of the repo in the follow-up pass) |

Not verified headless (built only, after the last boot): the Settings page no longer repeats `Updates.Sources` as a raw
text row under the sources editor; unique `MM_OpenMenu_<menuId>` names when a mod has several menus; the shorter
breadcrumb on deep pages (drops "MOD MANAGER" so the mod name stays readable). VR: laser feel of the new buttons.
