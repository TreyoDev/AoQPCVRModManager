// The registry as the Worker serves it. Two sources:
//   * D1 (registry_meta / registry_mods / registry_releases, edited in the admin panel): used as soon as the
//     'header' row exists. Only listed mods and their approved releases are public.
//   * static public/registry.json through the ASSETS binding: only while the D1 registry was never set up (or no DB
//     is bound), e.g. a homelab copy. A D1 error is an error (503), never a silent fall back to the static file.
// Kept for 60 s per isolate; the admin API resets it after every change. Used by /registry*.json, /health, /dl/...
// (the real artifact URL) and /telemetry (only mod ids that this registry lists are stored).
import { parseSemVer, compareSemVer } from "./validate.js";

const TTL_MS = 60_000;
let cache = null; // { at, reg, byId, source, bodies } | { at, error }

export function resetRegistryCache() { cache = null; }

const isObj = (o) => o !== null && typeof o === "object" && !Array.isArray(o);
export const PLATFORMS = ["pcvr", "quest"];
export const serialize = (reg) => JSON.stringify(reg, null, 2) + "\n";
export const DEFAULT_SERVICES = { download: "/dl/{id}/{version}/{platform}/{n}?r={reason}", telemetry: "/telemetry" };

/** A copy of `reg` with only `plat`: its game builds, and the releases (and mods) that have that platform. */
export function forPlatform(reg, plat) {
  const out = JSON.parse(JSON.stringify(reg));
  if (Array.isArray(out.gameBuilds)) out.gameBuilds = out.gameBuilds.filter((b) => b.platform === plat);
  out.mods = (out.mods || [])
    .map((m) => {
      const releases = (m.releases || [])
        .filter((r) => isObj(r.platforms) && isObj(r.platforms[plat]))
        .map((r) => ({ ...r, platforms: { [plat]: r.platforms[plat] } }));
      return releases.length ? { ...m, releases } : null;
    })
    .filter(Boolean);
  return out;
}

const parse = (s, fallback) => { try { return JSON.parse(s); } catch { return fallback; } };
const newestFirst = (a, b) => (parseSemVer(a.version) && parseSemVer(b.version) ? compareSemVer(b.version, a.version) : 0);

/**
 * Builds the public registry from rows. meta: Map key -> value text; mods: [{ id, doc, listed }];
 * releases: [{ mod_id, version, doc, approved }]. Hidden mods, drafts and mods without an approved release are left out.
 */
export function composeRegistry(meta, mods, releases) {
  const header = parse(meta.get("header"), {}) || {};
  const reg = { schema: 1, id: header.id || "registry", name: header.name || "Registry" };
  if (header.homepage) reg.homepage = header.homepage;
  reg.updated = meta.get("updated") || null;
  if (isObj(header.services) && Object.keys(header.services).length) reg.services = header.services;
  reg.gameBuilds = parse(meta.get("gameBuilds"), []) || [];
  const byMod = new Map();
  for (const r of releases) {
    if (!r.approved) continue;
    const doc = parse(r.doc, null);
    if (!isObj(doc)) continue;
    if (!byMod.has(r.mod_id)) byMod.set(r.mod_id, []);
    byMod.get(r.mod_id).push({ ...doc, version: r.version });
  }
  reg.mods = [];
  for (const m of [...mods].sort((a, b) => a.id.toLowerCase().localeCompare(b.id.toLowerCase()))) {
    if (!m.listed || !byMod.has(m.id)) continue;
    const doc = parse(m.doc, {}) || {};
    delete doc.id; delete doc.releases;
    reg.mods.push({ id: m.id, ...doc, releases: byMod.get(m.id).sort(newestFirst) });
  }
  if (!reg.updated) delete reg.updated;
  return reg;
}

/** Every registry row (the admin panel's view). Returns null when the D1 registry was never set up. */
export async function readRows(db) {
  const [metaRes, modsRes, relRes] = await db.batch([
    db.prepare("SELECT key, value FROM registry_meta"),
    db.prepare("SELECT id, doc, listed, created, updated FROM registry_mods"),
    db.prepare("SELECT mod_id, version, doc, approved, created, updated, approved_at, approved_by FROM registry_releases"),
  ]);
  const meta = new Map((metaRes.results || []).map((r) => [r.key, r.value]));
  return { meta, mods: modsRes.results || [], releases: relRes.results || [], initialised: meta.has("header") };
}

function index(reg, source) {
  const byId = new Map();
  for (const m of reg.mods) if (m && typeof m.id === "string") byId.set(m.id.toLowerCase(), m);
  return { at: Date.now(), reg, byId, source, bodies: new Map() };
}

/** Returns { reg, byId, source: "d1" | "static" } or { error } (never throws). */
export async function loadRegistry(request, env) {
  const now = Date.now();
  if (cache && now - cache.at <= TTL_MS) return cache;
  let entry;
  try {
    let rows = null;
    if (env.DB) {
      try { rows = await readRows(env.DB); }
      catch (e) {
        // "no such table": the 0002 migration was not applied yet, which is the same as "never set up"
        if (!/no such table/i.test(String(e && e.message))) throw new Error("registry database: " + (e && e.message ? e.message : e));
      }
    }
    if (rows && rows.initialised) entry = index(composeRegistry(rows.meta, rows.mods, rows.releases), "d1");
    else {
      const res = await env.ASSETS.fetch(new Request(new URL("/registry.json", request.url), { method: "GET" }));
      if (!res.ok) throw new Error(`registry.json: HTTP ${res.status}`);
      const reg = await res.json();
      if (!reg || typeof reg !== "object" || !Array.isArray(reg.mods)) throw new Error("registry.json: no mods array");
      entry = index(reg, "static");
    }
  } catch (e) {
    entry = { at: now, error: String(e && e.message ? e.message : e) };
  }
  cache = entry;
  return entry;
}

async function sha256Hex(text) {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(d)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

/** The served text and ETag of /registry.json ("all"), -pcvr or -quest for a D1 entry (made once per cache entry). */
export async function registryBody(entry, variant) {
  if (entry.bodies.has(variant)) return entry.bodies.get(variant);
  const text = serialize(variant === "all" ? entry.reg : forPlatform(entry.reg, variant));
  const out = { text, etag: `"${(await sha256Hex(text)).slice(0, 32)}"` };
  entry.bodies.set(variant, out);
  return out;
}

/** The artifact `n` of `platform` in release `version` of mod `id`, or null. */
export function findArtifact(entry, id, version, platform, n) {
  if (!entry || !entry.byId) return null;
  const mod = entry.byId.get(String(id).toLowerCase());
  if (!mod || !Array.isArray(mod.releases)) return null;
  const rel = mod.releases.find((r) => r && r.version === version);
  if (!rel || !rel.platforms || typeof rel.platforms !== "object") return null;
  const pr = rel.platforms[platform];
  if (!pr || !Array.isArray(pr.artifacts)) return null;
  const art = pr.artifacts[n];
  if (!art || typeof art.url !== "string") return null;
  return { mod, rel, art };
}
