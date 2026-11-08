// The registry as the Worker sees it: public/registry.json (every platform) read through the ASSETS binding and kept
// for 60 s per isolate. Used by /health, by /dl/... (the real artifact URL) and by /telemetry (only mod ids that this
// registry lists are stored).

const TTL_MS = 60_000;
let cache = null; // { at, reg, error }

export function resetRegistryCache() { cache = null; }

/** Returns { reg } or { error } (never throws). */
export async function loadRegistry(request, env) {
  const now = Date.now();
  if (cache && now - cache.at <= TTL_MS) return cache;
  let entry;
  try {
    const res = await env.ASSETS.fetch(new Request(new URL("/registry.json", request.url), { method: "GET" }));
    if (!res.ok) throw new Error(`registry.json: HTTP ${res.status}`);
    const reg = await res.json();
    if (!reg || typeof reg !== "object" || !Array.isArray(reg.mods)) throw new Error("registry.json: no mods array");
    const byId = new Map();
    for (const m of reg.mods) if (m && typeof m.id === "string") byId.set(m.id.toLowerCase(), m);
    entry = { at: now, reg, byId };
  } catch (e) {
    entry = { at: now, error: String(e && e.message ? e.message : e) };
  }
  cache = entry;
  return entry;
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
