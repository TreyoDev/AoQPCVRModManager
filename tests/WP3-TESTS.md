# WP3 tests: advanced widgets and popups

Build: `./build.sh --test` (0 warnings), release `./build.sh --core` (0 warnings).
Headless, instance A, public 0.5.0, deploy `AoQModManager` (test build) + `tests/probes/_MMProbe`.
Scripts: `tests/scripts/wp3-a.txt` (run A), `tests/scripts/wp3-b.txt` (run B). Probe page: `call AoQModManager.TestHooks UiProbe`
(menu `wp3`, tabs Inputs / Values / Text, values via `UiValues` / `get AoQModManager.TestHooks.Ui*`).
Both runs: unityExceptions=0, unityErrors=0, bepErrors=0. A released after each run.
Screenshots (harness shots folder): `A-wp3-*.png`, `A-wp3b-*.png`. All were checked in contact sheets.

| test | result |
|---|---|
| numpad `MM_Num_1 2 Dot 5 OK` on `MM_Exact_numpad` | UiExact = 12.5 |
| numpad 25 on a 0..20 range | value red, hint "Out of range", `MM_Num_OK` not interactable (click refused), Cancel keeps 12.5 |
| numpad from a slider row (`MM_Speed_numpad`, 3) | 3 |
| slider `SetSlider MM_Speed_slider 0.5` (1..40, step 0.5) / `MM_Speed_plus` | 20.5 / 21 |
| log-scale slider 0.5 (1..40), int slider 0.7 (0..10) | 6.32 / 7 |
| keyboard Shift A B C Space 1 | "Abc 1" (shift is one-shot) |
| presets: `MM_Preset_TITAN`, `MM_Preset_SCOUT` | text set, max-length counter 5/12, chips readable (run B, after widening them) |
| validator: typing "bad" | "BAD is not allowed" in red, `MM_Key_OK` not interactable; Back then OK saves "ba" |
| password field | shows `**`; Escape on the flat screen cancels the keyboard |
| dropdown `MM_Difficulty_dropdown` then `MM_Opt_Hard` | UiChoice = 2 |
| 30 options: `MM_Opts_Filter`, keyboard "25" on top of the dropdown | 1 option shown, `MM_Opt_Opt-25` picks index 24 |
| flags checklist Water + Air, `MM_Opts_OK` | Fire, Water, Air |
| colour: swatch 12 (mod swatch), H +, A -, V slider 0.5 | #800075F2 (h 305, s 100, v 50, a 95) |
| colour hex via the Hex keyboard: 00FF0080, OK | #00FF0080 saved |
| vector: x +, y numpad 3, z numpad 9 out of range (OK disabled), capture | (0.5, 3, 0), then (1, 2, 3) |
| key picker (VR path): `MM_KeyGroup_Function`, `MM_Opt_F9` | UiKey = F9 |
| key capture (KeyBindName) with `key F9` | "F9" |
| shortcut capture: hold LeftControl + `key H` | run A "LeftControl" (bug: modifier taken as the key); fixed, run B "H + LeftControl" |
| capture of a modifier alone (`key LeftShift`) | LeftShift (counts at its release) |
| controller capture with `ovr One LTouch` | "LTouch:One" |
| key picker "None (off)" on a key-name bind | "" |
| string list: add "delta", Item0 down, Item2 remove, Item1 up | alpha,beta,gamma,delta / beta,alpha,gamma,delta / beta,alpha,delta / alpha,beta,delta |
| table: click `MM_Scores_Col_Score` (asc), `MM_Scores_Row0_Bump`, click again (desc) | Mikasa (lowest) bumped 5 -> 105; screenshot shows descending order with arrows |
| marquee: `Hover MM_LongToggle`, offset read 0.87 s apart | 21.0 then 47.0 mm (30 mm/s); screenshot shows the scrolled label |
| text block (maxLines 3): `MM_Scroller_next`, then thumbstick while hovered | 0 -> 23.6 -> end (159); run A: the panel list also moved 17 mm after the block reached its end; changed so a hovered block keeps the stick; run B panelScroll stays 0 |
| text block height | run A showed a partial 4th line; line height now measured with TMP; run B shows exactly 3 lines |
| info popup: `MM_HasInfo_info`, `MM_Info_Down` | scrolls 232 of 275 mm, Close works |
| confirm trigger: No, then Yes | not run after No, run once after Yes |
| link https: confirm Yes | "TEST BUILD: would open https://example.com/docs" (test builds never open a browser) |
| link http | row greyed with red "invalid link", not clickable |
| images: file (aspect), resource, Texture2D, missing | 2 decoded + 1 mod sprite, missing = placeholder, exactly one warning in the log (shared by the probe's same missing file) |
| _MMProbe "More" page (bridge-built colour, vector, key, image rows) | rendered by WP3 widgets (screenshots) |
| toast on the open panel | shown above the footer |
| menu button (`ovr Start LTouch`) with a popup open | popup closed, game menu and panel stay open (menuOpen=1) |
| `menu close` with a popup open | popup closed first (log order), then the panel (soft close) |
| confirm requested while the panel is closed | waits (pending=1) and shows when the panel opens; Yes runs it |
| popup churn: 15x numpad, 15x keyboard, 15x colour open/cancel | open=0, managed heap 47.0 -> 48.3 -> 47.5 MB, no leftover popup objects |
| toast with the panel closed (head-locked canvas) | FAILED in run B: canvas existed (CenterEyeAnchor, layer 0, 0.77 m) but nothing was visible in the shot. Fixed afterwards (the Canvas is now switched to world space before it is placed and sized), not re-run |

Not verified headless: slider drag with a real laser (click-at-position and `SetSlider` cover the logic), haptics,
real-headset readability. Changes made after run B, not re-run (2-boot limit): the head-locked toast fix, popup/toast
requests from worker threads (queued for the main thread), Confirm/Info text measured in `Prepare` (main thread),
the wider placeholder for missing images.

## Hand-test fixes, mm-widgets (items 2, 9/18, 11), 2026-11-08, instance B, public 0.5.0

Scripts: `tests/scripts/mmw-a.txt`, `mmw-b.txt`, `mmw-c.txt` (3 boots: the 2-boot budget was exceeded by one because
boots 1-2 showed that the real blades are re-posed by the game every frame, so the ghost needed free blade copies).
Screenshots: `docs/screenshots/ghost-blade-before-after.png`, `docs/screenshots/description-pinned.png`
(raw: the test environment's `testenv/shots/B-mmw*.png`).

| test | result |
|---|---|
| Item 2 diagnosis (`RenderInfo`): blades are `Mobile/Diffuse` q2000 on layer 2 with a HighlightPlus `HighlightEffect` (overlay 0.5, highlighted); HighlightPlus draws from `OnRenderObject` (after the world-space UI, which never writes depth); our panel is layer 0 (main camera), the game's own menus are drawn by a depth-cleared `UI Camera` (layer 5) | cause found |
| Item 2: panel depth occluder (`UI/Occluder.cs`, rounded-rect mesh 2 units behind the panel, `Hidden/Internal-Colored` ZWrite On, Geometry queue); `Occluder show` moves it in front: solid panel-coloured quad, so it renders | PASS |
| Item 2: blade copy behind the panel (`GhostBlade 0 20 30`) + one in front (`GhostBlade -40 -70 -80`): occluder off = translucent grey band over the rows (the ghost); on = gone, the blade in front unchanged, UI unchanged (pixel diff only along the hidden blade + a fading toast) | PASS |
| Item 11: (i) on every row with a tooltip or info (round icon, was a bold italic "i" that read as "/"); `click "MM_Short tip_info"` -> card "Short tip", viewport moves to y=90 (198 mm high), no row hidden | PASS |
| Item 11: long text (`Long tip`, a toggle row: (i) only) -> card capped at 120 mm, body scrolls (0/341), `MM_DescDown` -> 78/341; stick scroll uses the same `TextFx.ScrollArea` as text blocks | PASS |
| Item 11: hover another row while pinned -> footer previews it, the card stays | PASS |
| Item 11: click the name (`MM_Typed_label`) pins; same name again unpins (viewport back to 46/242); `MM_No desc_label` -> "This row has no description."; `MM_DescClose` unpins; Info + tooltip both shown (`MM_InfoRow_info`) | PASS |
| Items 9/18: keyboard popup typing with physical keys (harness `key`, polled fallback when `Input.inputString` is empty): Shift+H, I, Space, 5, 6, Backspace, Enter -> `Hi 5` applied; Esc cancels (value unchanged); laser keys Clear, A, OK -> `a` | PASS |
| Items 9/18: API page (`_MMProbe`, `TextField("Cfg text", ConfigEntry<string>)`): keyboard opens from the row, `key B`, Enter -> `ProbeText = SCOUTb` live, no restart | PASS |
| Child-menu API page text row (a third-party menu's `TextField`): covered by the integration tests outside this repo (the run-C attempt never scrolled the row into view: use `Reveal`) | moved |
| `!errors` in all three runs; Mem: gc 43-58 MB | no exceptions |

Not verified headless: the real VR case (right blade poking behind the left-hand menu), the laser line/cursor still
drawing on the panel with the occluder (they sit in front of it, should be fine), physical typing via
`Input.inputString` on a real keyboard (the harness only injects GetKeyDown), thumbstick scrolling of the card.
