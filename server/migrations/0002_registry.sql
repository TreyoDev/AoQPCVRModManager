-- The registry itself (what /registry.json serves), edited only through the Access-protected admin panel (/admin).
-- A mod is public when it is listed AND has at least one approved release; only approved releases are served.

-- Top-level fields: 'header' = JSON { id, name, homepage, services }, 'gameBuilds' = JSON array, 'updated' = ISO time.
-- No 'header' row = the registry was never set up here: the Worker then serves the static public/registry*.json.
CREATE TABLE IF NOT EXISTS registry_meta (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS registry_mods (
  id       TEXT PRIMARY KEY,             -- BepInEx GUID / registry id, as written
  id_lower TEXT NOT NULL UNIQUE,         -- ids are unique ignoring case
  doc      TEXT NOT NULL,                -- JSON: name, summary, description, authors, tags, links, icon, images, deprecated
  listed   INTEGER NOT NULL DEFAULT 0,   -- 0 = hidden from the public list (new mods start hidden)
  created  TEXT NOT NULL,
  updated  TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS registry_releases (
  mod_id      TEXT NOT NULL,
  version     TEXT NOT NULL,             -- SemVer
  doc         TEXT NOT NULL,             -- JSON: the release object of docs/REGISTRY.md (with version)
  approved    INTEGER NOT NULL DEFAULT 0,-- 0 = draft (not served), 1 = reviewed and published
  created     TEXT NOT NULL,
  updated     TEXT NOT NULL,
  approved_at TEXT,
  approved_by TEXT,
  PRIMARY KEY (mod_id, version)
);

-- Who changed what in the panel (the Access login's email).
CREATE TABLE IF NOT EXISTS registry_audit (
  id     INTEGER PRIMARY KEY AUTOINCREMENT,
  at     TEXT NOT NULL,
  actor  TEXT NOT NULL,
  action TEXT NOT NULL,
  target TEXT NOT NULL,
  detail TEXT
);
