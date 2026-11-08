# MM-UXFIX: UX walkthrough follow-up (2026-11-08, instances A + C, public 0.5.0, test build)

Two headless boots on A (solo, then host) + one on C (client in A's room), with the manager and five third-party
mods (one child-menu mod, four mods without labels of their own). Screenshots: the harness's `testenv/shots/A-mmf*.png`,
`A-mmf2-*.png`, `C-mmf-titans-client.png`. Scripts were one-offs (not kept).

| test | result |
|---|---|
| Build: `./build.sh --test --unit` | PASS, 0 warnings, MMUnit 64/64 |
| Settings: every manager entry has a display name + section; order Display, Controls, Privacy, (registry sources editor), Updates, Advanced (DumpPage settings) | PASS: e.g. "Show 'MODDED' in the main menu", "Panel size", "Keyboard key to open", "Laser haptics", "Minutes between checks", "Update disabled mods too" |
| Settings: `CheckForUpdatesNow` hidden (Updates > Check now exists), `DisabledPluginsFolder` / `ModRefreshInterval` in "Advanced" with units, hidden (incl. the header) unless "Show advanced settings" | PASS (flags=Advanced, hidden) |
| Auto config pages of mods without labels: CamelCase split, trailing `Now` dropped on bool-as-buttons; row names keep the raw key | PASS: `FlareColour` -> "Flare Colour" (row MM_FlareColour), `MassiveHiNow` -> "Massive Hi" (button), `DesktopKey` -> "Desktop Key" |
| Mod page of a mod that also has a child menu: hint row under its settings header pointing at Open menu | PASS (MM_MenuHint) |
| Mod page: manager switch reads "Load this mod" (MANAGER badge), button "About this mod / About", version in the page title ("Mods / <mod> v1.0.0") | PASS (A-mmf-modpage) |
| Navigation buttons (Open a mod, About, Open menu) don't write "Done: ..." in the footer | PASS (footer = hover hint after Open and after About) |
| Mods list: Show + Sort in one row, dropdowns only (MM_Filter_dropdown, MM_Sort_dropdown, 5 sort options); page description 1 line (click expands) | PASS: 6 mods on the first screen instead of 5 (A-mmf2-mods) |
| Stepper: step chip "±0.05" (was ±0.0500000007); compact controls, long labels shrink/wrap to 2 lines ("Crawler Down Factor") | PASS (A-mmf-titans-solo) |
| Title bar status: short forms SOLO / HOST n/m / CLIENT n/m, left-aligned, `isTextOverflowing=False` | PASS ("SOLO"). In a room only a child menu's own status line was read ("CLIENT  2/4", its own wording); the manager's HOST/CLIENT short form is code-checked only. Note: every headless shot has the untracked hand's grey blade at screen centre, right over the old right-aligned badge position: that is what cut "SINGLE-PLAYE" in the earlier shots |
| Badges: no HOST badge in single player (Summon rows), no MP badge on MP-only rows in a room, MP ONLY offline, HOST ONLY for a client | PASS (A solo "Summon Titan|Run", A host "Steal Host|Run", A solo "Steal Host|MP ONLY", C client "TP All Titans to Me|HOST ONLY") |
| Manage: only "Waiting for a restart", "Disabled", duplicates, "Updates" (rollback, refresh); no second list of every mod | PASS |
| Child menu: "< Mod Manager" tab on top of the child's tabs (MM_Home) returns to the last home tab | PASS (State: menu=home page=manage) |
| Reopen (F5) returns to the last menu/page of this session | PASS (closed on a child menu page, reopened there: menu=<child> page=Titans) |
| Tab column: one font size with ellipsis ("... Titan Kill an...") | PASS (A-mmf-modsview). The "n/m" tab pager needs more tabs than one column holds: not exercised (5 mod tabs deployed) |
| Usage-stats notice: OK is the highlighted button, Turn off plain; text says "Settings > Privacy > ..." | PASS (A-mmf-notice) |
| Pinned description card: body capped at 58 mm (was 96) | not checked headless (the pin step named the wrong row); constant change only |
| `!errors` in all runs | no exceptions |
| Repo scrub: third-party pack name / retired private-feature wording | 0 hits outside git-ignored files (`.buildlogs/` logs, which print the harness plugin GUID) |
