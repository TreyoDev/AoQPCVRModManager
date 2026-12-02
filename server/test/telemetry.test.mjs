// /dl download counter, POST /telemetry, /stats and the retention cron, against the real migrations (node:sqlite).
import test from "node:test";
import assert from "node:assert/strict";
import worker, { resetHealthCache } from "../src/index.js";
import { normalize, prune } from "../src/telemetry.js";
import { parseDlPath } from "../src/downloads.js";
import { fakeD1 } from "./helpers/d1-fake.mjs";

const art = (u) => ({ kind: "plugin", url: u, sha256: "a".repeat(64), size: 1, format: "file", path: "X.dll" });
const REG = {
  schema: 1, id: "t", name: "T", updated: "2026-11-07T00:00:00Z",
  services: { download: "/dl/{id}/{version}/{platform}/{n}?r={reason}", telemetry: "/telemetry" },
  mods: [
    { id: "treyo.fly", releases: [
      { version: "1.1.0", platforms: { pcvr: { artifacts: [art("https://github.com/o/fly/releases/download/v1.1.0/Fly.dll"), art("https://github.com/o/fly/releases/download/v1.1.0/Fly.png")] } } },
      { version: "1.0.0", platforms: { pcvr: { artifacts: [art("https://github.com/o/fly/releases/download/v1.0.0/Fly.dll")] } } }] },
    { id: "aoq.modManager", releases: [{ version: "2.0.0", platforms: { pcvr: { artifacts: [art("https://github.com/o/mm/releases/download/v2.0.0/AoQModManager.dll")] } } }] },
    { id: "bad.http", releases: [{ version: "1.0.0", platforms: { pcvr: { artifacts: [art("http://example.com/x.dll")] } } }] },
  ],
};
function assets() {
  return { async fetch(req) {
    const p = new URL(req.url).pathname;
    return p === "/registry.json" ? new Response(JSON.stringify(REG), { status: 200 }) : new Response("nope", { status: 404 });
  } };
}
const IID = "0f8fad5b-d9cb-469f-a165-70867728950e";
const mkEnv = (extra = {}) => { resetHealthCache(); return { ASSETS: assets(), DB: fakeD1(), STATS_TOKEN: "s3cret-token", ...extra }; };
const req = (path, init) => new Request("https://aoqmods.treyo.dev" + path, init);
const post = (body, headers = {}) => req("/telemetry", { method: "POST", headers: { "Content-Type": "application/json", ...headers }, body: typeof body === "string" ? body : JSON.stringify(body) });
const report = (over = {}) => ({
  schema: 1, installId: IID, manager: "2.0.0", channel: "stable", bepinex: "5.4.21",
  game: { build: "pcvr-public-0.5.0", assemblySha256: "b12863dbf5e73d620f85bec147c465b41462238aa927b277a3c796d2a8ae46b0" },
  headset: "Oculus Quest 2", runtime: "OpenComposite", os: "Proton",
  mods: [{ id: "treyo.fly", version: "1.1.0", enabled: true }, { id: "aoq.modManager", version: "2.0.0", enabled: true }, { id: "MyPrivateMod", version: "0.1.0" }],
  ...over,
});
const dump = (env) => {
  const db = env.DB.raw;
  return JSON.stringify(["downloads", "installs", "install_mods", "active_days"].map((t) => db.prepare(`SELECT * FROM ${t}`).all()));
};

test("/dl counts and redirects to the listed artifact", async () => {
  const env = mkEnv();
  const waits = [];
  const ctx = { waitUntil: (p) => waits.push(p) };
  let res = await worker.fetch(req("/dl/treyo.fly/1.1.0/pcvr/0?r=install"), env, ctx);
  assert.equal(res.status, 302);
  assert.equal(res.headers.get("Location"), "https://github.com/o/fly/releases/download/v1.1.0/Fly.dll");
  assert.equal(res.headers.get("Cache-Control"), "no-store");
  await Promise.all(waits);
  res = await worker.fetch(req("/dl/treyo.fly/1.1.0/pcvr/1?r=update"), env);
  assert.equal(res.headers.get("Location"), "https://github.com/o/fly/releases/download/v1.1.0/Fly.png");
  res = await worker.fetch(req("/dl/TREYO.FLY/1.1.0"), env);          // defaults pcvr/0, ids are case-insensitive
  assert.equal(res.status, 302);
  const rows = env.DB.raw.prepare("SELECT mod_id, version, platform, reason, count FROM downloads ORDER BY reason").all().map((r) => ({ ...r }));
  assert.deepEqual(rows, [
    { mod_id: "treyo.fly", version: "1.1.0", platform: "pcvr", reason: "install", count: 1 },
    { mod_id: "treyo.fly", version: "1.1.0", platform: "pcvr", reason: "other", count: 1 },
    { mod_id: "treyo.fly", version: "1.1.0", platform: "pcvr", reason: "update", count: 1 },
  ]);
  res = await worker.fetch(req("/dl/treyo.fly/1.1.0/pcvr/0?r=install"), env);
  assert.equal(env.DB.raw.prepare("SELECT count FROM downloads WHERE reason='install'").get().count, 2);
});

test("/dl: HEAD does not count; unknown, non-https and malformed paths are 404 without a count", async () => {
  const env = mkEnv();
  let res = await worker.fetch(req("/dl/treyo.fly/1.0.0", { method: "HEAD" }), env);
  assert.equal(res.status, 302);
  for (const p of ["/dl/treyo.fly/9.9.9", "/dl/nope/1.0.0", "/dl/treyo.fly/1.1.0/pcvr/5", "/dl/treyo.fly/1.1.0/quest/0", "/dl/bad.http/1.0.0",
    "/dl/treyo.fly", "/dl/../x/1.0.0", "/dl/treyo.fly/1.1.0/pcvr/0/extra/x", "/dl/%E0%A4%A/1.0.0"]) {
    res = await worker.fetch(req(p), env);
    assert.equal(res.status, 404, p);
    assert.equal(res.headers.get("Location"), null, p);
  }
  res = await worker.fetch(req("/dl/treyo.fly/1.1.0", { method: "POST", body: "x" }), env);
  assert.equal(res.status, 405);
  assert.equal(env.DB.raw.prepare("SELECT COUNT(*) AS n FROM downloads").get().n, 0);
});

test("/dl works without a database (redirect only)", async () => {
  resetHealthCache();
  const res = await worker.fetch(req("/dl/treyo.fly/1.1.0"), { ASSETS: assets() });
  assert.equal(res.status, 302);
});

test("parseDlPath: reason whitelist", () => {
  assert.equal(parseDlPath(new URL("https://x/dl/a/1.0.0?r=evil")).reason, "other");
  assert.equal(parseDlPath(new URL("https://x/dl/a/1.0.0?r=dependency")).reason, "dependency");
});

test("POST /telemetry stores the report, drops unlisted mods, never the IP", async () => {
  const env = mkEnv();
  const res = await worker.fetch(post(report(), { "CF-Connecting-IP": "203.0.113.77", "X-Forwarded-For": "198.51.100.9", "User-Agent": "UnityPlayer/2019.4.9f1" }), env);
  assert.equal(res.status, 204);
  const i = { ...env.DB.raw.prepare("SELECT * FROM installs").get() };
  assert.equal(i.install_id, IID);
  assert.equal(i.manager, "2.0.0"); assert.equal(i.channel, "stable"); assert.equal(i.runtime, "OpenComposite"); assert.equal(i.os, "Proton");
  assert.equal(i.headset, "Oculus Quest 2"); assert.equal(i.game_build, "pcvr-public-0.5.0"); assert.equal(i.reports, 1);
  const mods = env.DB.raw.prepare("SELECT mod_id, version, enabled FROM install_mods ORDER BY mod_id").all().map((r) => ({ ...r }));
  assert.deepEqual(mods, [{ mod_id: "aoq.modManager", version: "2.0.0", enabled: 1 }, { mod_id: "treyo.fly", version: "1.1.0", enabled: 1 }]);
  const all = dump(env);
  for (const leak of ["203.0.113.77", "198.51.100.9", "UnityPlayer", "MyPrivateMod"]) assert.ok(!all.includes(leak), leak);
});

test("a second report updates the same install and replaces its mods; one active day per day", async () => {
  const env = mkEnv();
  await worker.fetch(post(report()), env);
  const res = await worker.fetch(post(report({ channel: "beta", mods: [{ id: "treyo.fly", version: "1.0.0", enabled: false }] })), env);
  assert.equal(res.status, 204);
  const db = env.DB.raw;
  assert.equal(db.prepare("SELECT reports FROM installs").get().reports, 2);
  assert.equal(db.prepare("SELECT channel FROM installs").get().channel, "beta");
  assert.deepEqual({ ...db.prepare("SELECT mod_id, version, enabled FROM install_mods").get() }, { mod_id: "treyo.fly", version: "1.0.0", enabled: 0 });
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM active_days").get().n, 1);
});

test("/telemetry rejects bad input", async () => {
  const env = mkEnv();
  const cases = [
    [req("/telemetry"), 405],
    [req("/telemetry", { method: "POST", headers: { "Content-Type": "text/plain" }, body: "{}" }), 415],
    [post("{not json"), 400],
    [post(report({ schema: 2 })), 400],
    [post(report({ installId: "steam:76561198000000000" })), 400],
    [post(report({ installId: undefined })), 400],
    [post("x".repeat(17 * 1024)), 413],
  ];
  for (const [r, want] of cases) assert.equal((await worker.fetch(r, env)).status, want);
  assert.equal(env.DB.raw.prepare("SELECT COUNT(*) AS n FROM installs").get().n, 0);
});

test("normalize: cuts strings, whitelists enums, ignores unknown fields", () => {
  const { report: r } = normalize(report({ headset: "  <script>alert(1)</script>\u0000" + "x".repeat(200), runtime: "SteamVR-ish", os: "Linux", channel: "nightly",
    steamId: "76561198000000000", name: "Player", path: "C:\\Users\\me", game: { build: "PCVR PUBLIC", assemblySha256: "nothex" } }), () => null);
  assert.equal(r.headset.length, 64);
  assert.equal(r.runtime, "other"); assert.equal(r.os, "other"); assert.equal(r.channel, null);
  assert.equal(r.gameBuild, null); assert.equal(r.gameHash, null);
  assert.deepEqual(r.mods, []);
  assert.ok(!JSON.stringify(r).includes("76561198000000000") && !JSON.stringify(r).includes("Users"));
});

test("new installs per day are capped", async () => {
  const env = mkEnv({ MAX_NEW_INSTALLS_PER_DAY: "1" });
  assert.equal((await worker.fetch(post(report()), env)).status, 204);
  assert.equal((await worker.fetch(post(report({ installId: "1f8fad5b-d9cb-469f-a165-70867728950e" })), env)).status, 429);
  assert.equal((await worker.fetch(post(report()), env)).status, 204, "a known install still reports");
});

test("without a database /telemetry accepts and stores nothing", async () => {
  resetHealthCache();
  assert.equal((await worker.fetch(post(report()), { ASSETS: assets() })).status, 204);
});

test("/stats needs the token and returns aggregates only", async () => {
  const env = mkEnv();
  await worker.fetch(post(report()), env);
  await worker.fetch(post(report({ installId: "2f8fad5b-d9cb-469f-a165-70867728950e", runtime: "OpenVR", os: "Windows", channel: "beta", headset: "Valve Index" })), env);
  await worker.fetch(req("/dl/treyo.fly/1.1.0/pcvr/0?r=install"), env);
  await worker.fetch(req("/dl/treyo.fly/1.0.0/pcvr/0?r=update"), env);
  assert.equal((await worker.fetch(req("/stats"), env)).status, 401);
  assert.equal((await worker.fetch(req("/stats?token=wrong"), env)).status, 401);
  assert.equal((await worker.fetch(req("/stats", { headers: { Authorization: "Bearer s3cret-tokenX" } }), env)).status, 401);
  let res = await worker.fetch(req("/stats", { headers: { Authorization: "Bearer s3cret-token" } }), env);
  assert.equal(res.status, 200);
  assert.equal(res.headers.get("Cache-Control"), "no-store");
  const text = await res.text();
  assert.ok(!text.includes(IID), "install ids never leave the database");
  const s = JSON.parse(text);
  assert.equal(s.downloads.total, 2);
  assert.deepEqual(s.downloads.byMod[0], { id: "treyo.fly", total: 2, last30d: 2, versions: { "1.1.0": 1, "1.0.0": 1 } });
  assert.deepEqual(s.downloads.byReason, { install: 1, update: 1 });
  assert.equal(s.usage.total, 2); assert.equal(s.usage.active1d, 2); assert.equal(s.usage.active30d, 2);
  assert.deepEqual(s.usage.channel, { beta: 1, stable: 1 });
  assert.deepEqual(s.usage.runtime, { OpenComposite: 1, OpenVR: 1 });
  assert.equal(s.usage.mods.find((m) => m.id === "treyo.fly").installs, 2);
  assert.equal(s.usage.gameHashes[0].n, 2);
  res = await worker.fetch(req("/stats?token=s3cret-token"), env);
  assert.equal(res.status, 200);
});

test("/stats and /stats/view are 404 without STATS_TOKEN; the page is static HTML with a CSP", async () => {
  const env = mkEnv({ STATS_TOKEN: undefined });
  assert.equal((await worker.fetch(req("/stats?token=x"), env)).status, 404);
  assert.equal((await worker.fetch(req("/stats/view"), env)).status, 404);
  const res = await worker.fetch(req("/stats/view"), mkEnv());
  assert.equal(res.status, 200);
  assert.match(res.headers.get("Content-Type"), /text\/html/);
  assert.match(res.headers.get("Content-Security-Policy"), /default-src 'none'/);
  const html = await res.text();
  assert.ok(!html.includes("innerHTML"), "reported strings are inserted with textContent only");
});

test("cron prune forgets old installs, keeps download counts", async () => {
  const env = mkEnv();
  await worker.fetch(post(report()), env);
  await worker.fetch(req("/dl/treyo.fly/1.1.0"), env);
  env.DB.raw.exec("UPDATE installs SET last_day = '2020-01-01'; UPDATE active_days SET day = '2020-01-01'");
  const waits = [];
  await worker.scheduled({}, env, { waitUntil: (p) => waits.push(p) });
  await Promise.all(waits);
  await prune(env);   // idempotent
  const db = env.DB.raw;
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM installs").get().n, 0);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM install_mods").get().n, 0);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM active_days").get().n, 0);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM downloads").get().n, 1);
});

test("registry routes still work next to the new ones; POST elsewhere is 405", async () => {
  const env = mkEnv();
  assert.equal((await worker.fetch(req("/health"), env)).status, 200);
  const res = await worker.fetch(req("/registry.json", { method: "POST", body: "x" }), env);
  assert.equal(res.status, 405);
});
