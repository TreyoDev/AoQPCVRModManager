# AoQ Mod Manager v2: status (2026-11-08)

Branch `v2`, nothing committed. Release package: `dist/AoQModManager-2.0.0.zip` (+ `.sha256`). Test logs:
`tests/WP1-TESTS.md` ... `tests/WP8-TESTS.md` and `tests/CHROME-TESTS.md`. Screenshots: `docs/screenshots/`.

## What works (tested headless on public 0.5.0 and dev 0.5.0h)

- Opening: the **Mods** button in the game menu (the only button the manager adds there; child menus open from
  inside the manager), F5 on the desktop, child-menu hotkeys, `Actions.OpenModManager`. Panel chrome: **< Back**,
  **Game Menu** (back to the game's left-hand menu) and **Close Menu** (closes everything). It closes cleanly when the game menu closes, on a scene change
  and on focus loss. The leaderboard board is closed while the panel is open.
- Home: Mods (sortable, remembered; a mod opens straight to its settings with the manager's Enabled switch on top),
  Updates, Browse, Manage, Settings, Close Game (red, bottom-left, asks first).
- Widgets and popups: toggles, triggers (confirm, hold, repeat, cooldown), steppers, sliders, dropdowns, text with an
  on-screen keyboard, colours, vectors, key binds, tables, lists, text blocks, images, icons, header images, links;
  numpad, keyboard, option lists, colour picker, key capture, confirm, info, toasts. Long text is cut off with an
  ellipsis and scrolls on hover.
- Menu API (`Bridge/ModMenuBridge.cs`): a large third-party child menu (27 mods, 422 rows, 9 tabs, two views, player
  and titan lists) runs through it. Host-only rows are greyed on a client in a 2-player room.
- Registry: check on boot / Check now (one conditional GET), Updates, Browse with icons, mod details, install with
  dependencies in one transaction, update all, pins and several sources, cancel, SHA-256 checked at download and again
  at apply, `http://` and redirects to http refused, zip-slip refused, staged changes applied by the preloader at the
  next start, boot verification, roll back, automatic rollback of a manager update that does not start twice, and a
  working manager self-update (2.0.0 -> 2.0.1 in the test).
- Manage: enable/disable (folder-aware), v1 cleanup (the old `plugins/AoQModManager.dll` is moved aside).
- Coexists with UnRevive and a 27-mod third-party pack; no exceptions or errors in any run.

## Not verified (needs Windows, a headset, or a case no test produced)

- **Restart now** outside test builds: the Steam relaunch (`steam://rungameid/<id>`) and the plain exe relaunch, with
  the new wait-until-the-game-has-exited script. Test builds only quit.
- Real Windows file locking when a loaded patcher is replaced (only Wine was tested).
- Anything that needs real VR: laser hover and drag, thumbstick scrolling feel, haptics, readability, the game's menu
  button closing a popup on the dev 0.5.0h rig.
- Built but not exercised: refusal of a `manager` artifact from another mod id, a bridge with API version > 1, the
  throttle for a DynamicPages callback that throws, the 8 MB image cap, the restart-prompt dedupe.
- The real registry server: `wrangler dev`/Cloudflare behaviour, a real GitHub API fill.

## What you need to test by hand (short)

1. On Windows/Steam: install the release zip over Mod Manager 1.x, start the game, open **Mods**. Check the old
   `plugins/AoQModManager.dll` was moved to `BepInEx/AoQModManager/backup/`.
2. In VR: open/close from the game menu and with the left menu button, scroll a long page with the thumbstick, use a
   slider, the keyboard and a dropdown, open a child menu (a list tab in a room with a friend).
3. With a registry that has an update (or `tests/fixtures` served over https): Update -> **Restart now**. The game
   must close and start again by itself (from Steam when launched from Steam), and the update must be applied.
4. Close Game -> confirm -> Quit game. Close Menu and Game Menu in the title bar.
5. The first time you open it: the usage-stats notice (OK is highlighted, Turn off is the plain button). After that:
   Settings > Privacy > *Share anonymous usage stats*. Stats only arrive once the server is deployed
   (`server/README.md`).

## Setting up the registry server

- Format, rules and the client's behaviour: `docs/REGISTRY.md`.
- Server code and how to run it: `server/README.md`. Edit `server/registry.src.json`, fill it from GitHub releases
  with `server/scripts/fill-registry.mjs`, validate with `server/scripts/validate-registry.mjs`, then deploy by hand with
  `npx wrangler deploy` (Worker on `mods.treyo.dev`); `curl https://mods.treyo.dev/health` checks it. Any static
  HTTPS host works too (see "Homelab mirror"); http is refused by the Mod Manager.
- The default source is `https://mods.treyo.dev/registry.json`; until it is deployed the Updates page shows the
  source as offline. Users can add sources in Mods > Settings (`Updates.Sources`, first = highest priority).
- The manager's own registry entry needs only `AoQModManager.dll` (kind `manager`): the preloader and the updater
  core are embedded in it and installed by the manager itself.
- Nothing was deployed or uploaded.

## Changes made in the integration pass (uncommitted)

- Review fixes: shared-folder updates/uninstalls, manager-artifact guard, hotkeys while
  a popup is open, core replaced only after boot-ok, state saved after an automatic rollback, `.old-<txid>` cleanup,
  relaunch script, bridge API check, DynamicPages throttle, image download cap + cache prune.
- Row icons and page header images are now drawn; one restart prompt at a time.
- Deleted the v1 files `ModMenuManager.cs` and `modsmenu/`; the root `README.md` now describes v2.
- New test probe `tests/probes/_MMLongProbe`, registry integration scripts `tests/scripts/integ-r*.txt`.
- Chrome pass: Mods-only game-menu button, Close Menu / Game Menu, danger-styled Close Game, Mods sort, per-mod page
  with the manager's Enabled switch, the retired "private" flag of the API and registry is accepted and ignored, "Open Mod Manager"
  hidden from the manager's own settings.
- UX follow-up (tests/MM-UXFIX-TESTS.md): readable names + sections for the manager's settings (Advanced section behind
  "Show advanced settings", Check-for-updates button hidden), humanized labels for raw config keys, Show + Sort in one row,
  1-line page descriptions, compact stepper ("±0.05"), SOLO / HOST n/m status, HOST/MP badges only where they explain
  something, Manage lists only what needs attention, "< Mod Manager" tab inside child menus, reopen returns to the last
  page, "Load this mod" / "About" on the mod page, OK highlighted in the usage-stats notice.

## Final integration (2026-11-08, after the hand-test feedback pass)

- `./build.sh --test --unit`: 0 warnings, MMUnit 64/64. `server/`: `npm test` 43/43.
- Headless with the manager, 27 third-party mods and UnRevive. Public on A, plus a 2-player room with B; dev 0.5.0h
  on H.
  - The game menu has only the *Mods* button. All five home tabs draw (Mods, Browse, Updates, Manage, Settings).
  - A child menu with 11 tabs works: tab pager, toggles, triggers, text fields with the keyboard (physical keys
    type; OK applies), key rows.
  - Opening a mod goes straight to its page: *Load this mod* (MANAGER), then *About this mod*, then the settings. A
    text field there edits through the keyboard.
  - *Game Menu* returns to the game's menu, *Close Menu* closes, and reopening returns to the last page.
  - 2-player room: the child menu's player list shows both players on both sides.
  - 0 exceptions and 0 errors on every instance.
- Registry suite (`tests/scripts/wp6-headless.sh`, 7 boots): 53 PASS, 1 FAIL. The failing check waits 30 s for
  `TEST BUILD: relaunch suppressed` after *Restart now*. Checked again on its own on another instance: the line was
  logged at once and the game quit, so this looks like a timing flake. The next boot applied the staged transaction
  as expected.
- Usage stats against the `stats` fixture:
  - Share on: the one-time notice, then OK, then one `POST /telemetry` 204.
  - A static source: `POST` 404, ignored.
  - Share off: no POST, but `/dl/<id>/<version>/pcvr/0?r=install|dependency` 302 is still counted.
- `./package.sh`: `dist/AoQModManager-2.0.0.zip` (sha256 `e785c5b5...`, `--verify` OK, no test marker), copied with
  its `.sha256` to the third-party package's `dist/public`.
- The repo name-scrub grep (the release acceptance check, excluding bin/obj/.git) is clean with the git-aware grep.
  Plain grep finds only the ignored, regenerated log `.buildlogs/wp6-headless.txt`, which contains the test
  harness's plugin id.
