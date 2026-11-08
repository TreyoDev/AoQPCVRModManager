# AoQ Mod Manager 2

An in-game mod manager for **Attack on Quest** (PCVR, BepInEx 5). Version 2 replaces the 1.x menu.

## Features

- **Mods**: every installed mod with a settings page built from its BepInEx config (toggles, sliders, steppers,
  dropdowns, text with an on-screen keyboard, colours, vectors, key binds; `*Now` / "Button:" bools become buttons).
  Mods that use the menu API (`ModMenuBridge.cs`) get their own tab with pages, lists, actions and images.
- **Updates / Browse**: mods from registries (default `https://mods.treyo.dev/registry.json`, more can be added).
  Downloads are https only and checked against their SHA-256; updates are staged and applied by a small preloader
  the next time the game starts, with automatic rollback when an update does not load. "Restart now" relaunches
  the game (through Steam when it was started from Steam).
- **Manage**: enable / disable mods (applied at the next start), roll back the last update.
- **Settings**: panel size, haptics, thumbstick scrolling, desktop key (F5), registry sources and update checks.
- The leaderboard board closes while the menu is open; a "MODDED" tag can be shown on the main menu.

Screenshots: `docs/screenshots/`.

## Install

Extract `AoQModManager-<version>.zip` into the game folder (the folder with `AttackOnQuest.exe`). It contains:
```
BepInEx/plugins/AoQModManager/AoQModManager.dll
BepInEx/patchers/AoQModManager/AoQModManager.Preloader.dll
BepInEx/AoQModManager/bin/AoQModManager.Updater.dll
```
Delete the old 1.x `BepInEx/plugins/AoQModManager.dll` if it is still there (2.x also moves it aside on its first start).
Open the menu with the **Mods** button in the game menu, or F5 on the desktop.

## For mod developers

- Nothing to do for a settings page: use `Config.Bind()`.
- For a custom menu, copy `Bridge/ModMenuBridge.cs` into your mod (no assembly reference needed): `docs/API.md`.
- Registry format and hosting: `docs/REGISTRY.md`, server code in `server/`.
- Building and testing the manager itself: `docs/README.md`.
