# mods.treyo.dev: the AoQ Mod Manager registry

The registry is a set of static JSON files that the in-game Mod Manager v2 downloads over HTTPS:

| file | content |
|---|---|
| `public/registry.json` | every mod, every platform (the default source `https://mods.treyo.dev/registry.json`) |
| `public/registry-pcvr.json` | PCVR releases only |
| `public/registry-quest.json` | Quest releases only (for a future Quest client) |
| `public/img/*` | icons and screenshots referenced by the registry (optional) |

The schema is `docs/REGISTRY.md` in this repo. Clients ignore unknown fields. Every artifact carries a SHA-256
that the client checks after downloading and again before installing; there is no signing, so whoever controls a
source controls what it installs. Keep the Cloudflare account and the GitHub releases safe.

The Worker also keeps two kinds of stats in a D1 database (details and the exact payload: `docs/TELEMETRY.md`):
- an anonymous **download counter**: `GET /dl/<id>/<version>/<platform>/<n>?r=<reason>` adds 1 per day, mod,
  version, platform and reason and answers 302 to the artifact URL from `registry.json` (unknown = 404, never an open
  redirect). The Mod Manager calls it once per mod it downloads because `registry.src.json` has
  `"services": { "download": "/dl/{id}/{version}/{platform}/{n}?r={reason}", ... }`.
- opt-out **usage stats**: `POST /telemetry` (random install ID, Mod Manager version, channel, game build, headset,
  runtime, OS, installed registry mods). No IP addresses are stored; only mod ids this registry lists are kept.
- `GET /stats` (JSON) and `GET /stats/view` (a small page) show the totals, protected by the `STATS_TOKEN` secret.

Nothing in this folder deploys or uploads anything on its own. The test suite and the fill/validate scripts only
read files and, for `fill`, call the GitHub API.

## Editing the registry

1. Edit `registry.src.json`. It uses the registry schema, plus a template form for GitHub releases:
   ```json
   { "github": "Treyo1928/AoQPCVRModManager", "track": "latest",
     "assets": { "manager": "AoQModManager.dll" },
     "requires": { "bepinex": ">=5.4.21 <6" },
     "platforms": { "pcvr": { "games": ["pcvr-*"],
       "artifacts": [ { "name": "manager", "kind": "manager", "format": "file", "path": "AoQModManager.dll" } ] } } }
   ```
   `track` is `latest` (the newest non-prerelease), `prerelease` (the newest release, prereleases included; these get
   channel `beta`) or `tag:v2.1.0`. `assets` maps an artifact's `name` (or `path`) to a release asset name or glob such as
   `ExampleMenu-*.zip`; an artifact can say `"asset": "..."` directly instead. Releases written out in full
   (`url`, `sha256`, `size`) pass through unchanged.
2. Run `npm run fill` (Node 18 or newer, no `npm install` needed). For each GitHub template, it:
   - reads the release from the GitHub API, downloads every named asset and computes its SHA-256 and size
   - takes the version from the tag (`v2.1.0` becomes `2.1.0`), the date from the release and the changelog from the
     release notes
   - keeps up to 5 releases per mod, so older versions stay installable (`--keep N` changes that)

   It writes the three `public/registry*.json` files and refuses to write an invalid result. Set `GITHUB_TOKEN` if you
   hit the API rate limit.
3. Run `npm run validate` and `npm test`.
4. Deploy (below). The Mod Manager caches the list with ETag and `max-age=300`, so clients see a change within about
   5 minutes of their next check.

A mod's `id` is its BepInEx plugin GUID for `plugin` and `manager` artifacts, so mods that users installed by hand
are matched. Never list LeaderboardRedirector or any other mod whose author has not agreed to it.

`validate-registry.mjs` checks:
- https-only URLs, with no userinfo and no IP literals
- 64-hex SHA-256 values and positive sizes
- unique mod ids
- SemVer versions, newest first with no duplicates, and valid version ranges
- channels (a prerelease version on `stable` is a warning: clients treat it as beta), platforms and artifact kinds
- `services`: a path or https URL, only the `{id} {version} {platform} {n} {reason}` placeholders
- install paths (no `..`, absolute paths or drive letters; extension allowlist)
- dependency ids that exist in the registry

`--allow-loopback` exists only for the test fixtures.

## Deploying to Cloudflare (by hand)

```bash
cd server
npm install                 # only for wrangler
npx wrangler login
# once: the database for the counters, then put the printed database_id into wrangler.toml ([[d1_databases]])
npx wrangler d1 create aoq-mods
npm run migrate:remote      # creates the tables (migrations/); run again after adding a migration
# once: the token for /stats (any long random string, e.g. `openssl rand -hex 24`)
npx wrangler secret put STATS_TOKEN
npx wrangler deploy         # Worker "aoq-mods" on the custom domain mods.treyo.dev (treyo.dev must be on the account)
curl -s https://mods.treyo.dev/health     # {"ok":true,"updated":"...","mods":N}
```

Checklist, in order: (1) `wrangler d1 create aoq-mods` and paste the printed `database_id` over the
`00000000-...` placeholder in `wrangler.toml`; (2) `npm run migrate:remote`; (3) `wrangler secret put STATS_TOKEN`;
(4) `npm run fill && npm run validate` so `public/registry*.json` are current; (5) `wrangler deploy`; (6) the
`/health` curl above and one `curl -sI https://mods.treyo.dev/dl/<id>/<version>` (expect a 302 to the listed URL).

### Viewing the stats

Open `https://mods.treyo.dev/stats/view` and enter the token (or `curl -H "Authorization: Bearer <token>"
https://mods.treyo.dev/stats`). It shows aggregates only (install ids never leave the database): downloads in total and
in the last 30 days, per mod and per version (from `/dl`, counted whether or not the player shares usage stats), active installs today / 7 days /
30 days and per day, and breakdowns by manager version, update channel, game build, headset, runtime, OS and BepInEx
version, plus which listed mods are installed (installs seen in the last 30 days). Without the D1 binding the Worker still serves the registry and the `/dl` redirects,
it just counts nothing; without `STATS_TOKEN`, `/stats` is 404.

`src/index.js` serves `public/` from the assets binding and adds:
- `/health`, `/dl/...` (`src/downloads.js`), `POST /telemetry` (`src/telemetry.js`), `/stats`, `/stats/view` (`src/stats.js`)
- GET/HEAD only everywhere else (405 otherwise)
- the registry headers on every response it serves itself (`public/_headers` covers assets that Cloudflare serves directly)
- a daily cron (`[triggers]` in `wrangler.toml`) that deletes installs not seen for `RETENTION_DAYS` (400)

Workers Logs are off on purpose (`[observability] enabled = false`): request logs would contain IP addresses.

Locally: `npm run migrate:local` once, `.dev.vars` with `STATS_TOKEN=...`, then `npm run dev` (wrangler dev, local
D1). `curl localhost:8787/dl/<id>/<version>`, `curl -X POST -H 'Content-Type: application/json' --data @report.json
localhost:8787/telemetry`, `curl 'localhost:8787/stats?token=...'`; `curl 'localhost:8787/__scheduled?cron=17+3+*+*+*'`
runs the cron.

### GitHub Action (optional)

`.github/workflows/registry.yml` runs `npm test` and `npm run validate` on every push/PR touching `server/`, and on a
push to `master` (or by hand) applies the D1 migrations and deploys, **only if** the repository has the secrets
`CLOUDFLARE_API_TOKEN` (Workers Scripts Edit, D1 Edit, Workers Routes/custom domains for treyo.dev) and
`CLOUDFLARE_ACCOUNT_ID`. Without them it only tests. It deploys what is committed: run `npm run fill` locally and
commit `public/` first. `STATS_TOKEN` is set once by hand (above) and survives deploys.

## Homelab mirror

Serve `public/` with any static HTTPS server and add the source URL in the Mod Manager settings
(`Updates.Sources`, first = highest priority). HTTPS is required: the Mod Manager rejects `http://`.
There are no counters or stats on a static host. The `services` paths in a copied list point at your host, where
they answer 404 (or 405 for the POST), which the Mod Manager ignores; better, drop `services` from your own
`registry.src.json` so nothing is requested at all. A list never makes the Mod Manager report to another host.
Reproduce `_headers` like this:

```nginx
location ~ ^/registry[^/]*\.json$ {
    default_type application/json;
    charset utf-8;
    add_header Cache-Control "public, max-age=300" always;
    add_header Access-Control-Allow-Origin "*" always;
    add_header X-Content-Type-Options nosniff always;
    etag on;
}
location /img/ { add_header Cache-Control "public, max-age=86400"; add_header X-Content-Type-Options nosniff; }
location / { limit_except GET HEAD { deny all; } }
```

```caddy
mods.example.org {
    root * /srv/aoq-mods/public
    @registry path_regexp ^/registry[^/]*\.json$
    header @registry Content-Type "application/json; charset=utf-8"
    header @registry Cache-Control "public, max-age=300"
    header @registry Access-Control-Allow-Origin "*"
    header X-Content-Type-Options nosniff
    @notget not method GET HEAD
    respond @notget 405
    file_server
}
```

To host the mod files yourself as well, put them in a folder and let the script fill URLs and hashes from it:

```bash
node scripts/fill-registry.mjs --src my.src.json --out public --from-dir /srv/aoq-mods/files \
    --base-url https://mods.example.org/files
```

Artifacts in `my.src.json` then say `"file": "<path under --from-dir>"` instead of `url`/`sha256`/`size`. The test
fixtures are built the same way (`tests/fixtures-src/gen-fixtures.mjs`).

## Tests

`npm test` runs `node --test test/*.test.mjs`. Node 22 and newer no longer accept a bare directory
(`node --test server/test`). The tests cover:
- `worker.test.mjs`: the fetch handler with a fake ASSETS binding (headers, 304, 405, OPTIONS, `/health`, 404)
- `telemetry.test.mjs`: `/dl` (count + redirect, HEAD, 404s, no open redirect, no DB), `POST /telemetry` (storage,
  unlisted mods and IP headers never stored, validation, flood cap), `/stats` (token, aggregates only, no install ids),
  `/stats/view`, the retention cron. It runs the Worker's SQL against the real `migrations/` in Node's built-in
  SQLite (`test/helpers/d1-fake.mjs`, Node 22.5+)
- `fill.test.mjs`: GitHub templates with a mocked `fetch` (hash and size, tag, date, changelog, prerelease to beta,
  globs, ambiguous or missing assets, size mismatch, `--keep`), `--from-dir`, the platform split and the CLI
- `validate.test.mjs`: http URLs, bad hashes and sizes, duplicate ids, versions and order, ranges, kinds, platforms,
  paths, unknown dependency ids, leftover template fields
- `fixtures.test.mjs`: the checked-in `tests/fixtures/` reproduce byte for byte from their sources
