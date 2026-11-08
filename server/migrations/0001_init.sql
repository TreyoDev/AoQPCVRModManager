-- AoQ Mod Manager registry stats (D1). What is stored and why: ../../docs/TELEMETRY.md.
-- No IP addresses, names, Steam/Photon ids or paths are ever written here.

-- Anonymous download counter: one row per UTC day, mod, version, platform and reason, incremented by GET /dl/...
CREATE TABLE IF NOT EXISTS downloads (
  day      TEXT    NOT NULL,              -- YYYY-MM-DD (UTC)
  mod_id   TEXT    NOT NULL,
  version  TEXT    NOT NULL,
  platform TEXT    NOT NULL,              -- pcvr | quest
  reason   TEXT    NOT NULL,              -- install | update | dependency | other
  count    INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY (day, mod_id, version, platform, reason)
);

-- Opt-out usage stats (POST /telemetry): the last report of each random install id.
CREATE TABLE IF NOT EXISTS installs (
  install_id TEXT    PRIMARY KEY,         -- random UUID made by the Mod Manager; the user can reset it
  first_day  TEXT    NOT NULL,
  last_day   TEXT    NOT NULL,
  reports    INTEGER NOT NULL DEFAULT 0,
  manager    TEXT,                        -- Mod Manager version
  channel    TEXT,                        -- stable | beta
  bepinex    TEXT,
  game_build TEXT,                        -- registry game build id, e.g. pcvr-public-0.5.0
  game_hash  TEXT,                        -- SHA-256 of Assembly-CSharp.dll (identifies the build, not the player)
  headset    TEXT,
  runtime    TEXT,                        -- OpenComposite | OpenVR | Oculus | none | other
  os         TEXT                         -- Windows | Proton | Wine
);
CREATE INDEX IF NOT EXISTS installs_last_day ON installs (last_day);
CREATE INDEX IF NOT EXISTS installs_first_day ON installs (first_day);

-- Registry mods installed at the last report of an install (replaced on every report).
CREATE TABLE IF NOT EXISTS install_mods (
  install_id TEXT    NOT NULL,
  mod_id     TEXT    NOT NULL,
  version    TEXT    NOT NULL,
  enabled    INTEGER NOT NULL DEFAULT 1,
  PRIMARY KEY (install_id, mod_id)
);

-- Which installs reported on which day (daily / weekly / monthly active counts).
CREATE TABLE IF NOT EXISTS active_days (
  day        TEXT NOT NULL,
  install_id TEXT NOT NULL,
  PRIMARY KEY (day, install_id)
);
