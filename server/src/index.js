// AoQ Mod Manager registry Worker (mods.treyo.dev).
//
// The registry itself is static: public/registry.json, registry-pcvr.json, registry-quest.json and img/* are generated
// by scripts/fill-registry.mjs and served from the ASSETS binding (a homelab copy of public/ behaves the same, minus
// the counters). The Worker adds:
//   * /health                      -> { ok, updated, mods } read from registry.json
//   * GET /dl/<id>/<version>/...   -> anonymous download counter, 302 to the artifact URL in registry.json (downloads.js)
//   * POST /telemetry              -> opt-out usage stats of the Mod Manager (telemetry.js, docs/TELEMETRY.md)
//   * GET /stats, /stats/view      -> token-protected aggregates for the owner (stats.js)
//   * the registry headers from public/_headers on responses it serves itself (Cloudflare applies _headers only to
//     assets it serves directly, not to env.ASSETS.fetch() results returned by a Worker)
//   * a daily cron that forgets installs not seen for RETENTION_DAYS
// The Worker never reads the caller's IP address (CF-Connecting-IP etc.) and never logs requests.
import { loadRegistry, resetRegistryCache } from "./registry.js";
import { handleDownload } from "./downloads.js";
import { handleTelemetry, prune } from "./telemetry.js";
import { handleStats, handleStatsPage } from "./stats.js";

export const REGISTRY_HEADERS = {
  "Content-Type": "application/json; charset=utf-8",
  "Cache-Control": "public, max-age=300",
  "Access-Control-Allow-Origin": "*",
  "X-Content-Type-Options": "nosniff",
};

const ALLOW = "GET, HEAD, OPTIONS";

/** Kept for the tests: /health shares the registry cache. */
export function resetHealthCache() { resetRegistryCache(); }

function isRegistryPath(pathname) {
  return /^\/registry[^/]*\.json$/.test(pathname);
}

function withHeaders(res, extra) {
  const h = new Headers(res.headers);
  for (const [k, v] of Object.entries(extra)) h.set(k, v);
  return new Response(res.body, { status: res.status, statusText: res.statusText, headers: h });
}

function json(status, obj, method, extra = {}) {
  const body = JSON.stringify(obj);
  return new Response(method === "HEAD" ? null : body, {
    status,
    headers: { ...REGISTRY_HEADERS, "Cache-Control": "no-store", ...extra },
  });
}

async function health(request, env, method) {
  const e = await loadRegistry(request, env);
  const body = e.error
    ? { ok: false, updated: null, mods: 0, error: e.error }
    : { ok: true, updated: typeof e.reg.updated === "string" ? e.reg.updated : null, mods: e.reg.mods.length };
  return json(body.ok ? 200 : 503, body, method);
}

function notAllowed(method, allow = ALLOW) {
  return new Response(method === "HEAD" ? null : "method not allowed\n", {
    status: 405,
    headers: { Allow: allow, "Content-Type": "text/plain; charset=utf-8", "X-Content-Type-Options": "nosniff" },
  });
}

export default {
  async fetch(request, env, ctx) {
    const method = request.method.toUpperCase();
    const url = new URL(request.url);
    const path = url.pathname;

    if (path === "/telemetry" || path === "/telemetry/") return handleTelemetry(request, env);
    if (method === "OPTIONS") {
      return new Response(null, {
        status: 204,
        headers: {
          "Access-Control-Allow-Origin": "*",
          "Access-Control-Allow-Methods": ALLOW,
          "Access-Control-Max-Age": "86400",
          Allow: ALLOW,
        },
      });
    }
    if (path.startsWith("/dl/")) return handleDownload(request, env, ctx, url, method);
    if (path === "/stats" || path === "/stats/" || path === "/stats.json") return handleStats(request, env, url, method);
    if (path === "/stats/view") return handleStatsPage(env, method);
    if (method !== "GET" && method !== "HEAD") return notAllowed(method);
    if (path === "/health" || path === "/health/") return health(request, env, method);

    let res;
    try {
      res = await env.ASSETS.fetch(request);
    } catch (e) {
      return new Response("asset error\n", { status: 502, headers: { "Content-Type": "text/plain; charset=utf-8" } });
    }
    if (res.status === 404) {
      return new Response(method === "HEAD" ? null : "not found\n", {
        status: 404,
        headers: { "Content-Type": "text/plain; charset=utf-8", "X-Content-Type-Options": "nosniff", "Cache-Control": "public, max-age=60" },
      });
    }
    if (isRegistryPath(path) && (res.ok || res.status === 304)) return withHeaders(res, REGISTRY_HEADERS);
    if (path.startsWith("/img/") && res.ok) {
      return withHeaders(res, { "Access-Control-Allow-Origin": "*", "X-Content-Type-Options": "nosniff" });
    }
    return res;
  },

  async scheduled(event, env, ctx) {
    const work = prune(env).catch(() => {});
    if (ctx && typeof ctx.waitUntil === "function") ctx.waitUntil(work);
    else await work;
  },
};
