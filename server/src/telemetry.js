// POST /telemetry: the opt-out usage stats of the Mod Manager (exact payload: docs/TELEMETRY.md).
//
// Accepts application/json up to 16 KB. Every field is checked and cut to size; unknown fields are dropped; only mod
// ids that this registry lists are kept (so a client can never make the server store the name of a private mod).
// Stored: installs (last report per random install id), install_mods (its registry mods), active_days. The request's
// IP address and headers are never read or stored. Answers 204 (also when no database is bound: nothing is stored).
import { loadRegistry } from "./registry.js";
import { utcDay } from "./downloads.js";

export const MAX_BODY = 16 * 1024;
export const MAX_MODS = 300;
const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const HEX64_RE = /^[0-9a-f]{64}$/;
const VERSION_RE = /^[0-9A-Za-z][0-9A-Za-z.+-]{0,63}$/;
const BUILD_RE = /^[a-z0-9][a-z0-9.*_-]{0,63}$/;
export const RUNTIMES = ["OpenComposite", "OpenVR", "Oculus", "OpenXR", "none", "other"];
export const OSES = ["Windows", "Proton", "Wine", "other"];

function reply(status, body = null, extra = {}) {
  return new Response(body === null ? null : body + "\n", {
    status,
    headers: { "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff", ...extra },
  });
}

/** Printable ASCII only, trimmed, at most `max` chars; null when empty or not a string. */
export function clean(s, max) {
  if (typeof s !== "string") return null;
  const t = s.replace(/[^\x20-\x7e]/g, "").replace(/\s+/g, " ").trim().slice(0, max);
  return t === "" ? null : t;
}

const oneOf = (v, list, fallback) => {
  if (typeof v !== "string") return fallback;
  const hit = list.find((x) => x.toLowerCase() === v.toLowerCase());
  return hit || fallback;
};

/** Validates a report; returns { report } or { error }. `listed(id)` returns the registry's own id or null. */
export function normalize(body, listed) {
  if (!body || typeof body !== "object" || Array.isArray(body)) return { error: "not an object" };
  if (body.schema !== 1) return { error: "unknown schema" };
  const installId = typeof body.installId === "string" ? body.installId.toLowerCase() : "";
  if (!UUID_RE.test(installId)) return { error: "bad installId" };
  const game = body.game && typeof body.game === "object" ? body.game : {};
  const build = clean(game.build, 64);
  const hash = typeof game.assemblySha256 === "string" ? game.assemblySha256.toLowerCase() : null;
  const ver = (v) => (typeof v === "string" && VERSION_RE.test(v) ? v : null);
  const mods = [];
  const seen = new Set();
  if (Array.isArray(body.mods)) {
    for (const m of body.mods.slice(0, MAX_MODS)) {
      if (!m || typeof m !== "object" || typeof m.id !== "string") continue;
      const id = listed(m.id);
      const v = ver(m.version);
      if (!id || !v || seen.has(id.toLowerCase())) continue;
      seen.add(id.toLowerCase());
      mods.push({ id, version: v, enabled: m.enabled === false ? 0 : 1 });
    }
  }
  return {
    report: {
      installId,
      manager: ver(body.manager),
      channel: oneOf(body.channel, ["stable", "beta"], null),
      bepinex: ver(body.bepinex),
      gameBuild: build && BUILD_RE.test(build) ? build : null,
      gameHash: hash && HEX64_RE.test(hash) ? hash : null,
      headset: clean(body.headset, 64),
      runtime: oneOf(body.runtime, RUNTIMES, body.runtime == null ? null : "other"),
      os: oneOf(body.os, OSES, body.os == null ? null : "other"),
      mods,
    },
  };
}

const UPSERT_INSTALL =
  "INSERT INTO installs (install_id, first_day, last_day, reports, manager, channel, bepinex, game_build, game_hash, headset, runtime, os) " +
  "VALUES (?1, ?2, ?2, 1, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10) ON CONFLICT (install_id) DO UPDATE SET last_day = excluded.last_day, " +
  "reports = installs.reports + 1, manager = excluded.manager, channel = excluded.channel, bepinex = excluded.bepinex, " +
  "game_build = excluded.game_build, game_hash = excluded.game_hash, headset = excluded.headset, runtime = excluded.runtime, os = excluded.os";

export async function store(db, r, day, maxNewPerDay) {
  const known = await db.prepare("SELECT 1 AS x FROM installs WHERE install_id = ?1").bind(r.installId).first();
  if (!known && maxNewPerDay > 0) {
    const row = await db.prepare("SELECT COUNT(*) AS n FROM installs WHERE first_day = ?1").bind(day).first();
    if (row && row.n >= maxNewPerDay) return false;
  }
  const stmts = [
    db.prepare(UPSERT_INSTALL).bind(r.installId, day, r.manager, r.channel, r.bepinex, r.gameBuild, r.gameHash, r.headset, r.runtime, r.os),
    db.prepare("DELETE FROM install_mods WHERE install_id = ?1").bind(r.installId),
    ...r.mods.map((m) => db.prepare("INSERT INTO install_mods (install_id, mod_id, version, enabled) VALUES (?1, ?2, ?3, ?4)").bind(r.installId, m.id, m.version, m.enabled)),
    db.prepare("INSERT OR IGNORE INTO active_days (day, install_id) VALUES (?1, ?2)").bind(day, r.installId),
  ];
  await db.batch(stmts);
  return true;
}

export async function handleTelemetry(request, env) {
  if (request.method.toUpperCase() !== "POST") return reply(405, "method not allowed", { Allow: "POST" });
  const ct = request.headers.get("Content-Type") || "";
  if (!/^application\/json\b/i.test(ct)) return reply(415, "application/json only");
  const len = Number(request.headers.get("Content-Length") || "0");
  if (len > MAX_BODY) return reply(413, "too large");
  let raw;
  try { raw = await request.text(); } catch { return reply(400, "unreadable body"); }
  if (raw.length > MAX_BODY) return reply(413, "too large");
  let body;
  try { body = JSON.parse(raw); } catch { return reply(400, "not JSON"); }

  const entry = await loadRegistry(request, env);
  const listed = (id) => {
    const m = entry.byId && entry.byId.get(String(id).toLowerCase());
    return m ? m.id : null;
  };
  const { report, error } = normalize(body, listed);
  if (error) return reply(400, error);
  if (!env.DB) return reply(204);
  try {
    const ok = await store(env.DB, report, utcDay(), Number(env.MAX_NEW_INSTALLS_PER_DAY || "5000"));
    if (!ok) return reply(429, "busy, try another day");
  } catch {
    return reply(503, "not stored");
  }
  return reply(204);
}

/** Cron: forget installs not seen for RETENTION_DAYS (default 400). Download counts are aggregates and stay. */
export async function prune(env, now = new Date()) {
  if (!env.DB) return;
  const days = Math.max(30, Number(env.RETENTION_DAYS || "400"));
  const cutoff = utcDay(new Date(now.getTime() - days * 86400_000));
  await env.DB.batch([
    env.DB.prepare("DELETE FROM install_mods WHERE install_id IN (SELECT install_id FROM installs WHERE last_day < ?1)").bind(cutoff),
    env.DB.prepare("DELETE FROM installs WHERE last_day < ?1").bind(cutoff),
    env.DB.prepare("DELETE FROM active_days WHERE day < ?1").bind(cutoff),
  ]);
}
