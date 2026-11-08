// GET /dl/<modId>/<version>[/<platform>[/<artifact>]][?r=install|update|dependency]
//
// The anonymous download counter. The Mod Manager calls this once per mod it downloads (registry "services.download"
// template), then fetches the artifact URL from the list itself. Answers 302 to the artifact URL listed in
// public/registry.json (never anywhere else: unknown mod/version/artifact = 404, no open redirect) after adding 1 to
// downloads(day, mod, version, platform, reason). Nothing about the caller is read or stored: no IP, no headers,
// no identifiers in the path. HEAD answers the same redirect without counting.
import { loadRegistry, findArtifact } from "./registry.js";

const ID_RE = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$/;
const VERSION_RE = /^[0-9A-Za-z][0-9A-Za-z.+-]{0,63}$/;
const PLATFORMS = new Set(["pcvr", "quest"]);
const REASONS = new Set(["install", "update", "dependency"]);

export const COUNT_SQL =
  "INSERT INTO downloads (day, mod_id, version, platform, reason, count) VALUES (?1, ?2, ?3, ?4, ?5, 1) " +
  "ON CONFLICT (day, mod_id, version, platform, reason) DO UPDATE SET count = count + 1";

export const utcDay = (d = new Date()) => d.toISOString().slice(0, 10);

function text(status, body, method, extra = {}) {
  return new Response(method === "HEAD" ? null : body + "\n", {
    status,
    headers: { "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff", ...extra },
  });
}

/** Parses the /dl/ path; returns { id, version, platform, n, reason } or null. */
export function parseDlPath(url) {
  const parts = url.pathname.slice("/dl/".length).split("/");
  if (parts.length < 2 || parts.length > 4) return null;
  let seg;
  try { seg = parts.map((p) => decodeURIComponent(p)); } catch { return null; }
  const [id, version, platform = "pcvr", nStr = "0"] = seg;
  if (!ID_RE.test(id) || !VERSION_RE.test(version) || !PLATFORMS.has(platform) || !/^\d{1,2}$/.test(nStr)) return null;
  const r = url.searchParams.get("r");
  return { id, version, platform, n: Number(nStr), reason: REASONS.has(r) ? r : "other" };
}

export async function handleDownload(request, env, ctx, url, method) {
  if (method !== "GET" && method !== "HEAD") return text(405, "method not allowed", method, { Allow: "GET, HEAD" });
  const p = parseDlPath(url);
  if (!p) return text(404, "not found", method);
  const entry = await loadRegistry(request, env);
  if (entry.error) return text(503, "registry unavailable", method);
  const hit = findArtifact(entry, p.id, p.version, p.platform, p.n);
  if (!hit || !/^https:\/\//i.test(hit.art.url)) return text(404, "not found", method);

  if (method === "GET" && env.DB) {
    const work = env.DB.prepare(COUNT_SQL).bind(utcDay(), hit.mod.id, hit.rel.version, p.platform, p.reason).run().catch(() => {});
    if (ctx && typeof ctx.waitUntil === "function") ctx.waitUntil(work);
    else await work;
  }
  return new Response(null, {
    status: 302,
    headers: { Location: hit.art.url, "Cache-Control": "no-store", "Referrer-Policy": "no-referrer", "X-Content-Type-Options": "nosniff" },
  });
}
