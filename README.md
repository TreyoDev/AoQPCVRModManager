# AoQ Mod Manager

An in-game mod manager for **Attack on Quest** (PCVR) built with BepInEx 5. Version 2 is a full rewrite that adds an in-game mod browser, one-click installs and automatic updates.

## Features

- **In-game mod menu** accessible from the main menu via a "Mods" button (or `F5` on the desktop) — no desktop required
- **Browse** — install mods from the [AoQ mod list](https://aoqmods.treyo.dev) without leaving the game
  - Every mod on the default list has had its code reviewed before it was added
  - Dependencies are installed along with the mod
  - Downloads are HTTPS only and checked against their SHA-256
- **Updates** — see which of your mods are out of date and update one or all of them
  - Changes are applied the next time the game starts; "Restart now" relaunches the game for you
  - An update that fails to load is rolled back automatically
  - The mod manager updates itself the same way
- **Mods** — every installed mod gets a settings page built from its BepInEx config:
  - Toggles, sliders, numeric steppers and dropdowns
  - On-screen keyboard for `string` values
  - Colours, vectors and key binds
  - Config descriptions shown in-menu
- **Float** — detach the menu from your hand and place it anywhere with the grab bar under it; it follows you when you move with the stick and stays put when you walk in your room. **Dock** puts it back
- **Changes** — changes waiting for a restart, disabled mods, and rolling back the last update (mods are turned on and off on their page in **Mods**)
  - AoQ Mod Manager itself cannot be disabled
- **Custom mod menus** — mods can add their own tab with pages, lists, buttons and images through a single source file (see [For Mod Developers](#for-mod-developers))
- **Modded indicator** — optionally appends a "MODDED (N mods)" tag to the version text on the main menu
- **Close Game** button in the mod menu

## Requirements

- [BepInEx 5.4.x](https://github.com/BepInEx/BepInEx/releases) installed for Attack on Quest (PCVR)

## Installation

1. Download the latest `AoQModManager-<version>.zip` from the [Releases](https://github.com/Treyo1928/AoQPCVRModManager/releases) page
2. Extract it into your game folder (the folder with `AttackOnQuest.exe`). It adds three files:
   ```
   AttackOnQuest/BepInEx/plugins/AoQModManager/AoQModManager.dll
   AttackOnQuest/BepInEx/patchers/AoQModManager/AoQModManager.Preloader.dll
   AttackOnQuest/BepInEx/AoQModManager/bin/AoQModManager.Updater.dll
   ```
3. Launch the game — a "Mods" button will appear in the main menu

### Upgrading from 1.x

Version 1 can't update itself, so 2.0 has to be installed by hand once using the steps above. The old `BepInEx/plugins/AoQModManager.dll` is moved to `BepInEx/AoQModManager/backup/` on the first start. Every version after 2.0 shows up in the **Updates** tab.

## Configuration

A config file is created at `BepInEx/config/aoq.modManager.cfg` on first launch. Everything here can also be changed in-game under **Mods > Settings**.

| Key | Default | Description |
|-----|---------|-------------|
| `Display > ShowModdedText` | `true` | Show "MODDED" indicator on the main menu version text |
| `Display > ShowAllMods` | `true` | Show mods with no configurable settings in the list (greyed out) |
| `Display > DesktopKey` | `F5` | Keyboard key that opens the menu without a headset |
| `Display > PanelScale` | `1` | Size of the menu panel |
| `Display > PanelWidth` | `580` | Width of the menu panel in mm (480 to 800), applied the next time the menu opens |
| `Display > FloatScale` | `1` | Size of the menu while floating (0.4 to 3); also set by dragging the corner handle |
| `Display > FloatDistance` | `0.65` | How far in front of you the menu appears when you press Float, in metres |
| `Display > RememberFloating` | `true` | Keep the menu floating in the same place after a game restart |
| `Display > Haptics` | `true` | Controller vibration when hovering and clicking |
| `Display > ThumbstickScroll` | `true` | Scroll long pages with the thumbstick |
| `Updates > Sources` | `https://aoqmods.treyo.dev/registry.json` | Mod lists to browse and update from. The first one has the highest priority. |
| `Updates > Channel` | `Stable` | Set to `Beta` to also be offered beta versions |
| `Updates > CheckOnBoot` | `true` | Check for updates when the game starts |
| `Updates > CheckOnMenuOpen` | `true` | Check for updates when the menu is opened |
| `Updates > UpdateDisabledMods` | `false` | Also update mods that are currently disabled |
| `Updates > OfferRestart` | `true` | Ask to restart the game after an install or update |
| `Management > DisabledPluginsFolder` | `disabledPlugins` | Folder name (relative to BepInEx root) where disabled mods are stored. Renaming this migrates existing disabled mods automatically. |
| `Privacy > ShareAnonymousUsageStats` | `true` | Share anonymous usage stats (see below) |

## Privacy

The mod manager shares a small amount of anonymous usage stats with the mod list server so I can see what's actually being used: a random install ID, the mod manager version, game build, headset model, OS, BepInEx version and which listed mods are installed. You're told about this the first time you open the menu and can turn it off there or under **Settings > Privacy**, where you can also reset the install ID. Downloads through the mod list are counted per mod with no install ID attached. The exact payload is documented in [docs/TELEMETRY.md](docs/TELEMETRY.md).

## For Mod Developers

AoQ Mod Manager automatically discovers and displays the entries from your mod's BepInEx `Config`. No extra work needed — just use standard `Config.Bind()` calls and your settings will appear in the menu.

The description string you pass to `Config.Bind()` is shown in the menu below the config name.

If you want your own menu tab, copy [`Bridge/ModMenuBridge.cs`](Bridge/ModMenuBridge.cs) into your mod. It needs no reference to `AoQModManager.dll` and does nothing if the mod manager isn't installed. The API is documented in [docs/API.md](docs/API.md).

### Getting your mod on the list

The list at [aoqmods.treyo.dev](https://aoqmods.treyo.dev) is curated by hand. Publish your mod's source and a GitHub release, then ask in the modding Discord. Each new version is reviewed before it's offered as an update. You can also host your own list; the format is in [docs/REGISTRY.md](docs/REGISTRY.md) and the server code is in [`server/`](server/).

## Building from Source

Requires .NET Framework 4.6 and BepInEx 5 references. `./build.sh` builds every project with mono `msbuild` and `./package.sh` produces the release zip. See [docs/README.md](docs/README.md) for the details and the test setup.
