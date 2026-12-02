# aoqmods.treyo.dev: the AoQ mod list and Mod Manager registry

One Worker at `https://aoqmods.treyo.dev` for PC VR and Quest:

| path | content |
|---|---|
| `/` | the public mod list page: search, platform and tag filters, manual downloads (`public/index.html`, `public/assets/`) |
| `/registry.json` | every mod, every platform (the Mod Manager's default source) |
| `/registry-pcvr.json`, `/registry-quest.json` | one platform each |
| `/admin/` | the owner's panel; its API (`/admin/api/*`) needs the `ADMIN_TOKEN` (below) |
| `/dl/...`, `/telemetry`, `/stats`, `/stats/view`, `/health` | download counter, usage stats, health |

The list lives in the D1 database and is edited only in the panel. Only **listed** mods and their **approved**
releases are served. `public/registry*.json` (made by `npm run fill` from `registry.src.json`) are only served while
the D1 list was never set up, and on a static homelab copy.

## The admin panel

`https://aoqmods.treyo.dev/admin/`. Adding a mod or a version:

1. **Add a mod** (id = its BepInEx GUID). It starts hidden.
2. **New version**: give the GitHub repo and release (latest, prerelease or `tag:v1.2.3`), press *Load from GitHub*,
   then *Download and hash every file*. The Worker downloads each file and records its SHA-256 and size. *New version
   (same layout as X)* keeps the previous release's files and settings and matches the new files by name.
   Quest files go under the *Quest* platform of the same release (kinds `quest-mod`, `quest-modloader`).
3. **Save as draft**. Drafts are never served.
4. Review the code, then **Approve**. Editing an approved release turns it back into a draft.

Every change is checked with the registry validator before it is saved, and written to the change log. `#mod/<id>` and `#mod/<id>/review/<version>` in the URL open a mod or a review directly.

### The admin token

Same as the leaderboard server: the panel signs in with the Worker's `ADMIN_TOKEN` secret.

```bash
ADMIN_TOKEN=$(openssl rand -hex 32); echo "$ADMIN_TOKEN"   # save it in a password manager
printf %s "$ADMIN_TOKEN" | npx wrangler secret put ADMIN_TOKEN
```

The token stays in your browser (session only, or kept if you tick *Remember on this device*) and is sent only to
this server's `/admin/api/*` routes as `Authorization: Bearer <token>`. The panel page itself is public, but does
nothing without the token. Without the secret (or with one shorter than 16 characters) the API is closed for everyone.
To change the token, run the two lines again; old sign-ins stop working at once.

The same API works from the shell:

```bash
T="Authorization: Bearer $ADMIN_TOKEN"
curl -s -H "$T" https://aoqmods.treyo.dev/admin/api/state | jq '.mods[].id'
```

Local panel work: `.dev.vars` with `ADMIN_TOKEN=local-admin-token`, `npm run migrate:local`, `npm run dev`, then
`http://localhost:8787/admin/`.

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

## Static registry files (homelab copies; not used by the deployed Worker once the panel is set up)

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
npx wrangler deploy         # Worker "aoq-mods" on the custom domain aoqmods.treyo.dev (treyo.dev must be on the account)
curl -s https://aoqmods.treyo.dev/health     # {"ok":true,"updated":"...","mods":N}
```

Checklist, in order: (1) `wrangler d1 create aoq-mods` and paste the printed `database_id` over the
`00000000-...` placeholder in `wrangler.toml`; (2) `npm run migrate:remote`; (3) `wrangler secret put STATS_TOKEN`;
(4) `npm run fill && npm run validate` so `public/registry*.json` are current; (5) `wrangler deploy`; (6) the
`/health` curl above and one `curl -sI https://aoqmods.treyo.dev/dl/<id>/<version>` (expect a 302 to the listed URL).

### Viewing the stats

Open `https://aoqmods.treyo.dev/stats/view` and enter the token (or `curl -H "Authorization: Bearer <token>"
https://aoqmods.treyo.dev/stats`). It shows aggregates only (install ids never leave the database): downloads in total and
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
