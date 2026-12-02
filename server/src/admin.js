// /admin: the owner's panel (public/admin/, static) and its JSON API (/admin/api/...). The static files are public
// and useless on their own; every API request must carry the ADMIN_TOKEN (auth.js) or it gets a 401.
//
// The panel is where mods get onto the list by hand:
//   1. add a mod (hidden until it is listed),
//   2. add a release as a DRAFT: pick a GitHub release (or give https URLs), the Worker downloads each file and
//      records its SHA-256 and size,
//   3. review the code, then Approve: only approved releases of listed mods are served in /registry*.json.
// A release is never changed in place once approved: editing it turns it back into a draft.
// Nothing invalid is published: every change is applied to a copy first and checked with validate.js.
//
//   GET    /admin/api/state
//   PUT    /admin/api/meta                              { header: { id, name, homepage, services }, gameBuilds: [...] }
//   PUT    /admin/api/mods/<id>                         { doc: { name, summary, ... }, listed: bool }
//   DELETE /admin/api/mods/<id>
//   PUT    /admin/api/mods/<id>/releases/<version>      { doc: <release> }        saved as a draft
//   POST   /admin/api/mods/<id>/releases/<version>/approve | unapprove
//   DELETE /admin/api/mods/<id>/releases/<version>
//   POST   /admin/api/github/release                    { repo: "owner/name", track: "latest"|"prerelease"|"tag:<tag>" }
//   POST   /admin/api/hash                              { url }  ->  { sha256, size }
import { admin } from "./auth.js";
import { readRows, composeRegistry, resetRegistryCache, DEFAULT_SERVICES } from "./registry.js";
import { validateRegistry, parseSemVer, compareSemVer, urlProblem } from "./validate.js";

const ID_RE = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$/;
const MAX_BODY = 256 * 1024;
const MAX_ARTIFACT = 64 * 1024 * 1024;       // the Mod Manager's own per-download limit
const CHANGELOG_MAX = 4000;
const UA = "aoq-mods-registry (admin panel)";

const SECURITY = {
  "Cache-Control": "no-store",
  "X-Content-Type-Options": "nosniff",
  "X-Frame-Options": "DENY",
  "Referrer-Policy": "no-referrer",
  "Content-Security-Policy": "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' https: data:; form-action 'none'; frame-ancestors 'none'; base-uri 'none'",
};

const isObj = (o) => o !== null && typeof o === "object" && !Array.isArray(o);
const nowIso = () => new Date().toISOString().replace(/\.\d{3}Z$/, "Z");

function json(status, obj, method = "GET") {
  return new Response(method === "HEAD" ? null : JSON.stringify(obj), {
    status, headers: { ...SECURITY, "Content-Type": "application/json; charset=utf-8" },
  });
}
const fail = (status, error, extra = {}) => json(status, { ok: false, error, ...extra });

function notFound(method) {
  return new Response(method === "HEAD" ? null : "not found\n", {
    status: 404, headers: { "Content-Type": "text/plain; charset=utf-8", "X-Content-Type-Options": "nosniff", "Cache-Control": "no-store" },
  });
}

async function readJson(request) {
  if (!/^application\/json\b/i.test(request.headers.get("Content-Type") || "")) throw new Error("Content-Type must be application/json");
  const text = await request.text();
  if (text.length > MAX_BODY) throw new Error("request too large");
  const body = JSON.parse(text);
  if (!isObj(body)) throw new Error("the body must be a JSON object");
  return body;
}

// ---------- rows <-> checks ----------
const parse = (s, d) => { try { return JSON.parse(s); } catch { return d; } };

/** Errors of the public registry these rows would produce. */
function publishedErrors(rows) {
  const meta = new Map(rows.meta);
  meta.set("updated", nowIso());           // every commit stamps it
  return validateRegistry(composeRegistry(meta, rows.mods, rows.releases)).errors;
}

const CHECK_TOP = { schema: 1, id: "check", name: "check", updated: "2026-01-01T00:00:00Z" };
const MOD_AT = /^mods\[0\](\([^)]*\))?/;
const REL_AT = /^mods\[0\](\([^)]*\))?\.releases\[0\](\([^)]*\))?/;

/** Checks one mod's own fields (releases are checked separately). */
function modDocErrors(id, doc) {
  const { errors } = validateRegistry({ ...CHECK_TOP, mods: [{ id, ...doc, releases: [] }] }, { allowExternalDeps: true });
  return errors.filter((e) => MOD_AT.test(e) && !/\.releases: /.test(e)).map((e) => e.replace(MOD_AT, "").replace(/^\./, ""));
}

/** Checks one release on its own (dependencies may point at mods that are not public yet). */
function releaseErrors(id, modDoc, rel, gameBuilds) {
  const reg = { ...CHECK_TOP, gameBuilds, mods: [{ id, ...modDoc, releases: [rel] }] };
  const { errors, warnings } = validateRegistry(reg, { allowExternalDeps: true });
  const pick = (list) => list.filter((e) => REL_AT.test(e)).map((e) => e.replace(REL_AT, "").replace(/^\./, ""));
  return { errors: pick(errors), warnings: pick(warnings) };
}

function stateOf(rows, who, defaults) {
  const header = parse(rows.meta.get("header"), null);
  const relBy = new Map();
  for (const r of rows.releases) {
    if (!relBy.has(r.mod_id)) relBy.set(r.mod_id, []);
    relBy.get(r.mod_id).push({ version: r.version, approved: !!r.approved, doc: parse(r.doc, {}), created: r.created, updated: r.updated, approvedAt: r.approved_at, approvedBy: r.approved_by });
  }
  const cmp = (a, b) => (parseSemVer(a.version) && parseSemVer(b.version) ? compareSemVer(b.version, a.version) : 0);
  const mods = [...rows.mods].sort((a, b) => a.id.toLowerCase().localeCompare(b.id.toLowerCase())).map((m) => ({
    id: m.id, listed: !!m.listed, doc: parse(m.doc, {}), created: m.created, updated: m.updated,
    releases: (relBy.get(m.id) || []).sort(cmp),
  }));
  const pub = composeRegistry(rows.meta, rows.mods, rows.releases);
  const check = validateRegistry(pub);
  return {
    ok: true, me: who.email, initialised: rows.initialised,
    header: header || defaults.header, gameBuilds: parse(rows.meta.get("gameBuilds"), null) || defaults.gameBuilds,
    updated: rows.meta.get("updated") || null, mods,
    published: { mods: pub.mods.length, releases: pub.mods.reduce((n, m) => n + m.releases.length, 0), errors: check.errors, warnings: check.warnings },
  };
}
async function defaultsFromAssets(request, env) {
  const d = { header: { id: "treyo", name: "Treyo's AoQ mods", homepage: "", services: DEFAULT_SERVICES }, gameBuilds: [] };
  try {
    const res = await env.ASSETS.fetch(new Request(new URL("/registry.json", request.url)));
    if (res.ok) {
      const reg = await res.json();
      if (isObj(reg)) {
        d.header = { id: reg.id || d.header.id, name: reg.name || d.header.name, homepage: reg.homepage || "", services: isObj(reg.services) ? reg.services : DEFAULT_SERVICES };
        if (Array.isArray(reg.gameBuilds)) d.gameBuilds = reg.gameBuilds;
      }
    }
  } catch { /* defaults only */ }
  return d;
}

// ---------- writes ----------
function audit(db, who, action, target, detail) {
  return db.prepare("INSERT INTO registry_audit (at, actor, action, target, detail) VALUES (?1, ?2, ?3, ?4, ?5)")
    .bind(nowIso(), who.email, action, target, detail === undefined ? null : JSON.stringify(detail).slice(0, 2000));
}
const touch = (db) => db.prepare("INSERT INTO registry_meta (key, value) VALUES ('updated', ?1) ON CONFLICT (key) DO UPDATE SET value = ?1").bind(nowIso());

async function commit(db, stmts) {
  await db.batch([...stmts, touch(db)]);
  resetRegistryCache();
}

async function putMeta(db, who, rows, body) {
  const h = body.header;
  if (!isObj(h) || typeof h.id !== "string" || !h.id.trim() || typeof h.name !== "string" || !h.name.trim()) return fail(422, "header.id and header.name are required");
  if (!Array.isArray(body.gameBuilds)) return fail(422, "gameBuilds must be an array");
  const header = { id: h.id.trim(), name: h.name.trim() };
  if (typeof h.homepage === "string" && h.homepage.trim()) header.homepage = h.homepage.trim();
  if (isObj(h.services) && Object.keys(h.services).length) header.services = h.services;
  const next = { ...rows, meta: new Map(rows.meta) };
  next.meta.set("header", JSON.stringify(header));
  next.meta.set("gameBuilds", JSON.stringify(body.gameBuilds));
  const errors = publishedErrors(next);
  if (errors.length) return fail(422, "the list would be invalid", { errors });
  const up = "INSERT INTO registry_meta (key, value) VALUES (?1, ?2) ON CONFLICT (key) DO UPDATE SET value = ?2";
  await commit(db, [db.prepare(up).bind("header", next.meta.get("header")), db.prepare(up).bind("gameBuilds", next.meta.get("gameBuilds")),
    audit(db, who, rows.initialised ? "meta.update" : "meta.setup", header.id, { gameBuilds: body.gameBuilds.length })]);
  return json(200, { ok: true });
}

async function putMod(db, who, rows, id, body) {
  if (!ID_RE.test(id)) return fail(422, "bad mod id (letters, digits, . _ -)");
  if (!isObj(body.doc)) return fail(422, "doc is required");
  const doc = { ...body.doc };
  delete doc.id; delete doc.releases;
  const existing = rows.mods.find((m) => m.id.toLowerCase() === id.toLowerCase());
  if (existing && existing.id !== id) return fail(409, `a mod with this id already exists as "${existing.id}"`);
  const docErrors = modDocErrors(id, doc);
  if (docErrors.length) return fail(422, "the mod's fields are invalid", { errors: docErrors });
  const listed = body.listed === undefined ? (existing ? !!existing.listed : false) : !!body.listed;
  const t = nowIso();
  const row = { id, doc: JSON.stringify(doc), listed: listed ? 1 : 0, created: existing ? existing.created : t, updated: t };
  const next = { ...rows, mods: [...rows.mods.filter((m) => m.id !== id), row] };
  const errors = publishedErrors(next);
  if (errors.length) return fail(422, "the list would be invalid", { errors });
  await commit(db, [
    db.prepare("INSERT INTO registry_mods (id, id_lower, doc, listed, created, updated) VALUES (?1, ?2, ?3, ?4, ?5, ?5) " +
      "ON CONFLICT (id) DO UPDATE SET doc = ?3, listed = ?4, updated = ?5").bind(id, id.toLowerCase(), row.doc, row.listed, t),
    audit(db, who, existing ? "mod.update" : "mod.add", id, { listed, name: doc.name }),
  ]);
  return json(200, { ok: true });
}

async function deleteMod(db, who, rows, id) {
  if (!rows.mods.some((m) => m.id === id)) return fail(404, "no such mod");
  const next = { ...rows, mods: rows.mods.filter((m) => m.id !== id), releases: rows.releases.filter((r) => r.mod_id !== id) };
  const errors = publishedErrors(next);
  if (errors.length) return fail(422, "the list would be invalid (another mod depends on this one?)", { errors });
  await commit(db, [db.prepare("DELETE FROM registry_releases WHERE mod_id = ?1").bind(id), db.prepare("DELETE FROM registry_mods WHERE id = ?1").bind(id),
    audit(db, who, "mod.delete", id)]);
  return json(200, { ok: true });
}

async function putRelease(db, who, rows, id, version, body) {
  const mod = rows.mods.find((m) => m.id === id);
  if (!mod) return fail(404, "no such mod");
  if (!parseSemVer(version)) return fail(422, `"${version}" is not a SemVer version (1.2.3)`);
  if (!isObj(body.doc)) return fail(422, "doc is required");
  const doc = { ...body.doc, version };
  const check = releaseErrors(id, parse(mod.doc, {}), doc, parse(rows.meta.get("gameBuilds"), []));
  if (check.errors.length) return fail(422, "the release is invalid", { errors: check.errors, warnings: check.warnings });
  const existing = rows.releases.find((r) => r.mod_id === id && r.version === version);
  const t = nowIso();
  // saved as a draft: an approved release that is edited must be reviewed and approved again
  const next = { ...rows, releases: rows.releases.filter((r) => !(r.mod_id === id && r.version === version)) };
  const errors = publishedErrors(next);
  if (errors.length) return fail(422, "taking the approved release off the list would make the list invalid", { errors });
  await commit(db, [
    db.prepare("INSERT INTO registry_releases (mod_id, version, doc, approved, created, updated) VALUES (?1, ?2, ?3, 0, ?4, ?4) " +
      "ON CONFLICT (mod_id, version) DO UPDATE SET doc = ?3, approved = 0, updated = ?4, approved_at = NULL, approved_by = NULL").bind(id, version, JSON.stringify(doc), t),
    audit(db, who, existing ? "release.edit" : "release.add", `${id}@${version}`, { wasApproved: !!(existing && existing.approved) }),
  ]);
  return json(200, { ok: true, warnings: check.warnings });
}

async function setApproved(db, who, rows, id, version, approved) {
  const rel = rows.releases.find((r) => r.mod_id === id && r.version === version);
  if (!rel) return fail(404, "no such release");
  const next = { ...rows, releases: rows.releases.map((r) => (r === rel ? { ...r, approved: approved ? 1 : 0 } : r)) };
  const errors = publishedErrors(next);
  if (errors.length) return fail(422, "the list would be invalid", { errors });
  const t = nowIso();
  await commit(db, [
    db.prepare("UPDATE registry_releases SET approved = ?3, updated = ?4, approved_at = ?5, approved_by = ?6 WHERE mod_id = ?1 AND version = ?2")
      .bind(id, version, approved ? 1 : 0, t, approved ? t : null, approved ? who.email : null),
    audit(db, who, approved ? "release.approve" : "release.unapprove", `${id}@${version}`),
  ]);
  return json(200, { ok: true });
}

async function deleteRelease(db, who, rows, id, version) {
  if (!rows.releases.some((r) => r.mod_id === id && r.version === version)) return fail(404, "no such release");
  const next = { ...rows, releases: rows.releases.filter((r) => !(r.mod_id === id && r.version === version)) };
  const errors = publishedErrors(next);
  if (errors.length) return fail(422, "the list would be invalid", { errors });
  await commit(db, [db.prepare("DELETE FROM registry_releases WHERE mod_id = ?1 AND version = ?2").bind(id, version), audit(db, who, "release.delete", `${id}@${version}`)]);
  return json(200, { ok: true });
}

// ---------- GitHub + hashing ----------
async function githubRelease(env, body) {
  const repo = String(body.repo || "").trim().replace(/^https:\/\/github\.com\//i, "").replace(/\/+$/, "").replace(/\.git$/, "");
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) return fail(422, 'repo must be "owner/name"');
  const track = String(body.track || "latest").trim();
  let path;
  if (track === "latest") path = `/repos/${repo}/releases/latest`;
  else if (track === "prerelease") path = `/repos/${repo}/releases?per_page=20`;
  else if (track.startsWith("tag:") && track.length > 4) path = `/repos/${repo}/releases/tags/${encodeURIComponent(track.slice(4))}`;
  else return fail(422, "track must be latest, prerelease or tag:<tag>");
  const headers = { Accept: "application/vnd.github+json", "User-Agent": UA, "X-GitHub-Api-Version": "2022-11-28" };
  if (env.GITHUB_TOKEN) headers.Authorization = `Bearer ${env.GITHUB_TOKEN}`;
  const res = await fetch(`https://api.github.com${path}`, { headers });
  if (!res.ok) return fail(502, `GitHub answered HTTP ${res.status} for ${repo} (${track})` + (res.status === 403 || res.status === 429 ? ": rate limited, set the GITHUB_TOKEN secret" : ""));
  let gh = await res.json();
  if (Array.isArray(gh)) gh = gh.find((x) => x && !x.draft);
  if (!isObj(gh)) return fail(404, `${repo}: no published release`);
  const tag = String(gh.tag_name || "");
  const version = tag.replace(/^[vV]/, "");
  const text = typeof gh.body === "string" ? gh.body.replace(/\r\n/g, "\n").trim() : "";
  return json(200, {
    ok: true, repo, tag, version, validVersion: !!parseSemVer(version), prerelease: !!gh.prerelease,
    date: gh.published_at ? String(gh.published_at).slice(0, 10) : null,
    changelog: text.length > CHANGELOG_MAX ? text.slice(0, CHANGELOG_MAX - 1).trimEnd() + "…" : text,
    url: gh.html_url || null,
    assets: (Array.isArray(gh.assets) ? gh.assets : []).map((a) => ({ name: a.name, size: a.size, url: a.browser_download_url })),
  });
}

const hex = (buf) => [...new Uint8Array(buf)].map((b) => b.toString(16).padStart(2, "0")).join("");

/** Downloads `url` (https only, every redirect hop included) and returns its SHA-256 and size. */
export async function hashUrl(url, fetcher = fetch) {
  let current = url;
  let res;
  for (let hop = 0; ; hop++) {
    const problem = urlProblem(current);
    if (problem) throw new Error(problem);
    res = await fetcher(current, { headers: { Accept: "application/octet-stream", "User-Agent": UA }, redirect: "manual" });
    if (res.status < 300 || res.status >= 400) break;
    const loc = res.headers.get("Location");
    if (!loc || hop >= 5) throw new Error("too many redirects");
    current = new URL(loc, current).toString();
  }
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  const declared = Number(res.headers.get("Content-Length") || 0);
  if (declared > MAX_ARTIFACT) throw new Error(`larger than ${MAX_ARTIFACT} bytes`);
  if (typeof crypto.DigestStream === "function" && res.body) {
    // Workers: hash while streaming, so a large file is never held in memory
    const digest = new crypto.DigestStream("SHA-256");
    const writer = digest.getWriter();
    const reader = res.body.getReader();
    let size = 0;
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      size += value.byteLength;
      if (size > MAX_ARTIFACT) { await reader.cancel(); throw new Error(`larger than ${MAX_ARTIFACT} bytes`); }
      await writer.write(value);
    }
    await writer.close();
    return { sha256: hex(await digest.digest), size };
  }
  const buf = await res.arrayBuffer();
  if (buf.byteLength > MAX_ARTIFACT) throw new Error(`larger than ${MAX_ARTIFACT} bytes`);
  return { sha256: hex(await crypto.subtle.digest("SHA-256", buf)), size: buf.byteLength };
}

// ---------- router ----------
export async function handleAdmin(request, env, ctx, url, method) {
  const path = url.pathname;

  if (!path.startsWith("/admin/api/")) {
    if (method !== "GET" && method !== "HEAD") return notFound(method);
    if (path === "/admin") return new Response(null, { status: 302, headers: { Location: "/admin/", "Cache-Control": "no-store" } });
    let res;
    try { res = await env.ASSETS.fetch(request); } catch { return notFound(method); }
    if (res.status === 404) return notFound(method);
    const h = new Headers(res.headers);
    for (const [k, v] of Object.entries(SECURITY)) h.set(k, v);
    h.set("X-Robots-Tag", "noindex, nofollow");
    return new Response(res.body, { status: res.status, headers: h });
  }

  const who = await admin(request, env);
  if (!who) return fail(401, "unauthorized");
  if (!env.DB) return fail(503, "no database bound (DB)");
  const write = method !== "GET" && method !== "HEAD";
  if (write) {
    // cross-site forms can neither set a custom header nor send JSON without a preflight (which is never answered)
    if (request.headers.get("X-Admin") !== "1") return fail(403, "missing X-Admin header");
    const origin = request.headers.get("Origin");
    if (origin && origin !== url.origin) return fail(403, "cross-origin request");
  }
  const seg = path.slice("/admin/api/".length).split("/").filter(Boolean).map((s) => { try { return decodeURIComponent(s); } catch { return "\u0000"; } });
  try {
    if (seg[0] === "github" && seg[1] === "release" && seg.length === 2 && method === "POST") return await githubRelease(env, await readJson(request));
    if (seg[0] === "hash" && seg.length === 1 && method === "POST") {
      const body = await readJson(request);
      try { return json(200, { ok: true, url: body.url, ...(await hashUrl(String(body.url || ""))) }); }
      catch (e) { return fail(422, `could not hash ${body.url}: ${e.message}`); }
    }
    const rows = await readRows(env.DB);
    if (seg[0] === "state" && seg.length === 1 && !write) {
      const st = stateOf(rows, who, rows.initialised ? { header: null, gameBuilds: [] } : await defaultsFromAssets(request, env));
      const log = await env.DB.prepare("SELECT at, actor, action, target, detail FROM registry_audit ORDER BY id DESC LIMIT 100").all();
      return json(200, { ...st, audit: log.results || [] }, method);
    }
    if (seg[0] === "meta" && seg.length === 1 && method === "PUT") return await putMeta(env.DB, who, rows, await readJson(request));
    if (!rows.initialised && write) return fail(409, "set up the list first (Settings)");
    if (seg[0] === "mods" && seg.length === 2) {
      if (method === "PUT") return await putMod(env.DB, who, rows, seg[1], await readJson(request));
      if (method === "DELETE") return await deleteMod(env.DB, who, rows, seg[1]);
    }
    if (seg[0] === "mods" && seg[2] === "releases" && seg.length === 4) {
      if (method === "PUT") return await putRelease(env.DB, who, rows, seg[1], seg[3], await readJson(request));
      if (method === "DELETE") return await deleteRelease(env.DB, who, rows, seg[1], seg[3]);
    }
    if (seg[0] === "mods" && seg[2] === "releases" && seg.length === 5 && method === "POST" && (seg[4] === "approve" || seg[4] === "unapprove")) {
      return await setApproved(env.DB, who, rows, seg[1], seg[3], seg[4] === "approve");
    }
    return fail(404, "no such admin route");
  } catch (e) {
    return fail(e instanceof SyntaxError ? 400 : 500, String(e && e.message ? e.message : e));
  }
}
