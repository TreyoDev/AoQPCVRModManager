# AoQ Mod Manager v2: download counts and usage stats

What the Mod Manager sends, when, where to, and what the server keeps. Code: `AoQModManager/Registry/Telemetry.cs`
(client), `server/src/downloads.js`, `server/src/telemetry.js`, `server/src/stats.js`, `server/migrations/` (server).

Both only go to a registry whose list has a `services` block (`docs/REGISTRY.md`, "Services") pointing at its own
host. The default registry, `https://aoqmods.treyo.dev/registry.json`, has one. A self-hosted static copy of a list has
none, or one whose paths answer 404: then nothing is counted or collected, and everything else works the same.

## 1. Download counter (always on, anonymous)

Before the manager downloads a mod (install, update, or a dependency installed along with it) it sends one request:

```
GET https://aoqmods.treyo.dev/dl/<mod id>/<version>/pcvr/<artifact index>?r=install|update|dependency
```

That is all it contains: which mod and version, and why. No install ID, no cookies, no other headers than the
standard Unity web request ones (`User-Agent: UnityPlayer/2019.4.9f1 (UnityWebRequest/1.0, libcurl/...)`). The server
adds 1 to a daily counter for that mod, version, platform and reason, and answers with a redirect to the file listed
in `registry.json`. The manager ignores the answer: it always downloads the `url` from the list and checks its SHA-256.
If the counter does not answer, the download goes on unchanged.

This is not affected by the setting below: it is the same information a plain download counter on GitHub gets.

## 2. Usage stats (opt-out)

Setting: Mod Manager > Settings > Privacy > **Share anonymous usage stats** (`[Privacy] ShareAnonymousUsageStats`
in `BepInEx/config/aoq.modManager.cfg`), on by default. **Reset install ID** makes a new random ID.

When: after an update check (5 s after the game starts, when the menu opens if the last check is older than 10 min,
or Check now), **at most once per game start and registry**, to every registry that was fetched in that check and has
`services.telemetry`. Nothing is ever sent before the one-time notice below was shown, and nothing at all while the
setting is off (turning it off takes effect at once).

One-time notice: the first time the Mod Manager panel is opened with the setting on, it shows "Anonymous usage stats"
with what is sent and two buttons, **OK** and **Turn off**. Nothing is sent before it is answered (closing it with X or
by closing the menu counts as OK); it is never shown again (`BepInEx/AoQModManager/telemetry.json`).

The request: `POST <registry host>/telemetry`, `Content-Type: application/json`, this body (example):

```json
{
  "schema": 1,
  "installId": "2b77eb8b-25d5-4b4b-8768-8abd862ec551",
  "manager": "2.0.0",
  "channel": "stable",
  "bepinex": "5.4.23.6",
  "game": { "build": "pcvr-public-0.5.0", "assemblySha256": "b12863dbf5e73d620f85bec147c465b41462238aa927b277a3c796d2a8ae46b0" },
  "headset": "Oculus Quest 2",
  "runtime": "OpenComposite",
  "os": "Windows",
  "mods": [ { "id": "aoq.mmfixture.a", "version": "1.1.0", "enabled": true } ]
}
```

| field | what | source |
|---|---|---|
| `installId` | a random UUID made on first start, kept in `BepInEx/AoQModManager/telemetry.json`; new one with Reset install ID | `Guid.NewGuid()` |
| `manager` | Mod Manager version | |
| `channel` | update channel, `stable` / `beta` | `Updates.Channel` |
| `bepinex` | BepInEx version | |
| `game.build` | the registry's game build id (`pcvr-public-0.5.0`, `pcvr-dev-0.5.0h`, `pcvr-dev-unknown`, ...) | `docs/REGISTRY.md` |
| `game.assemblySha256` | SHA-256 of `Assembly-CSharp.dll`: which build of the game (the same for everyone on that build) | |
| `headset` | the XR device model Unity reports (e.g. `Oculus Quest 2`, `Index`), null without VR; printable ASCII, max 64 chars | `XRDevice.model` |
| `runtime` | `OpenComposite` (OpenVR through OpenComposite/OpenXR, as UnRevive installs it), `OpenVR` (SteamVR), `Oculus`, `OpenXR`, `none`, `other` | `XRSettings.loadedDeviceName` |
| `os` | `Windows`, `Proton` (Wine under Steam), `Wine`, `other` | Wine's `wine_get_version` export, Steam compat env present (yes/no only) |
| `mods` | installed mods (loaded or disabled) **that this registry lists**: id, version, enabled. Mods it does not list are never named | |

Never sent: player or Steam names, Steam IDs, Photon IDs or room names, IP addresses (beyond the connection itself),
file paths, hardware IDs, other mods' names, settings, logs.

## 3. What the server keeps (`server/migrations/0001_init.sql`)

- `downloads`: day, mod id, version, platform, reason, count. Aggregates only, kept.
- `installs`: per install ID, its last report (the fields above, cut to size; unknown values become `other`),
  first and last day seen, number of reports. `install_mods`: that install's registry mods (only ids the registry
  lists are stored, whatever the client sends). `active_days`: which IDs reported on which day.
- Installs not seen for 400 days (`RETENTION_DAYS`) are deleted by a daily cron, with their mods and days.
- The Worker never reads or stores the caller's IP address or request headers, and Workers Logs are off
  (`[observability] enabled = false` in `wrangler.toml`). Cloudflare itself still sees the connection, as for any website.
- New install IDs are capped per day (`MAX_NEW_INSTALLS_PER_DAY`, 5000) against floods; known IDs always report.

## 4. Looking at the numbers

`GET https://aoqmods.treyo.dev/stats` with `Authorization: Bearer <STATS_TOKEN>` (or `?token=<STATS_TOKEN>`) returns JSON:
downloads (total, last 30 days, per mod and version, per day, per reason, per platform) and usage (installs ever,
active today / 7 / 30 days, new per day, and for installs seen in the last 30 days: per channel, Mod Manager version,
game build, game hash, headset, runtime, OS, BepInEx version, and installed registry mods with versions).
`https://aoqmods.treyo.dev/stats/view` is a small page that asks for the token and shows the same as tables. Install IDs
never leave the database. Without the `STATS_TOKEN` secret both routes are 404. Setup: `server/README.md`.
