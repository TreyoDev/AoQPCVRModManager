// The admin panel API (/admin), the ADMIN_TOKEN check and the D1-backed registry, against the real migrations.
import test from "node:test";
import assert from "node:assert/strict";
import { webcrypto } from "node:crypto";
import worker, { resetHealthCache } from "../src/index.js";
import { hashUrl } from "../src/admin.js";
import { validateRegistry } from "../src/validate.js";
import { fakeD1 } from "./helpers/d1-fake.mjs";

const TOKEN = "test-admin-token-0123456789", ORIGIN = "https://aoqmods.treyo.dev";
const STATIC = { schema: 1, id: "treyo", name: "Static", updated: "2026-11-07T00:00:00Z", gameBuilds: [{ id: "pcvr-public-0.5.0", platform: "pcvr", label: "Public", match: {} }, { id: "quest-0.5.0", platform: "quest", label: "Quest", match: {} }], mods: [] };
function assets() {
  return { async fetch(req) {
    const p = new URL(req.url).pathname;
    if (p === "/registry.json") return new Response(JSON.stringify(STATIC));
    if (p === "/admin/" || p === "/admin/admin.js") return new Response("PANEL " + p, { headers: { "Content-Type": "text/html" } });
    return new Response("nope", { status: 404 });
  } };
}
const mkEnv = (extra = {}) => { resetHealthCache(); return { ASSETS: assets(), DB: fakeD1(), ADMIN_TOKEN: TOKEN, ...extra }; };
async function call(env, method, path, body, headers = {}) {
  const h = { Authorization: "Bearer " + TOKEN, ...headers };
  if (method !== "GET" && !("X-Admin" in h)) h["X-Admin"] = "1";
  if (body !== undefined) h["Content-Type"] = "application/json";
  for (const k of Object.keys(h)) if (h[k] === null) delete h[k];
  const res = await worker.fetch(new Request(ORIGIN + path, { method, headers: h, body: body === undefined ? undefined : JSON.stringify(body) }), env);
  let data = null;
  const text = await res.text();
  try { data = JSON.parse(text); } catch { data = text; }
  return { res, data };
}
const pub = async (env, path = "/registry.json", headers = {}) => {
  const res = await worker.fetch(new Request(ORIGIN + path, { headers }), env);
  return { res, reg: res.status === 200 ? await res.json() : null };
};
const SHA = "a".repeat(64);
const pcArt = (v) => ({ kind: "plugin", format: "file", path: "Fly.dll", url: `https://github.com/o/fly/releases/download/v${v}/Fly.dll`, sha256: SHA, size: 100 });
const rel = (v, platforms) => ({ date: "2026-11-10", channel: "stable", platforms: platforms || { pcvr: { games: ["pcvr-*"], artifacts: [pcArt(v)] } } });
const header = { id: "treyo", name: "Treyo's AoQ mods", homepage: "https://github.com/Treyo1928", services: { download: "/dl/{id}/{version}/{platform}/{n}?r={reason}", telemetry: "/telemetry" } };
async function setup(env) {
  assert.equal((await call(env, "PUT", "/admin/api/meta", { header, gameBuilds: STATIC.gameBuilds })).res.status, 200);
  assert.equal((await call(env, "PUT", "/admin/api/mods/treyo.fly", { doc: { name: "Fly", summary: "Fly around.", authors: ["Treyo"], tags: ["movement"] }, listed: true })).res.status, 200);
}

test("/admin/api is 401 without the right token, and nothing is written", async () => {
  const env = mkEnv();
  const bad = { none: null, empty: "", noScheme: TOKEN, wrong: "Bearer " + TOKEN + "x", prefix: "Bearer " + TOKEN.slice(0, -1), basic: "Basic " + TOKEN, lower: "bearer " + TOKEN };
  for (const [name, a] of Object.entries(bad)) {
    assert.equal((await call(env, "GET", "/admin/api/state", undefined, { Authorization: a })).res.status, 401, name);
    assert.equal((await call(env, "PUT", "/admin/api/meta", { header, gameBuilds: [] }, { Authorization: a })).res.status, 401, name);
  }
  assert.equal(env.DB.raw.prepare("SELECT COUNT(*) AS n FROM registry_meta").get().n, 0);
  assert.equal((await call(env, "GET", "/admin/api/state")).res.status, 200);
  // the token is never taken from the URL or a cookie
  assert.equal((await worker.fetch(new Request(ORIGIN + "/admin/api/state?token=" + TOKEN, { headers: { Cookie: "token=" + TOKEN } }), env)).status, 401);
});

test("/admin/api is closed while ADMIN_TOKEN is unset or too short", async () => {
  for (const t of [undefined, "", "short"]) {
    const env = mkEnv({ ADMIN_TOKEN: t });
    assert.equal((await call(env, "GET", "/admin/api/state", undefined, { Authorization: "Bearer " + (t || "") })).res.status, 401, String(t));
  }
});

test("the panel's static files are public, with a strict CSP and no caching", async () => {
  const env = mkEnv();
  const { res, data } = await call(env, "GET", "/admin/", undefined, { Authorization: null });
  assert.equal(res.status, 200);
  assert.match(data, /PANEL/);
  assert.match(res.headers.get("Content-Security-Policy"), /default-src 'none'/);
  assert.equal(res.headers.get("Cache-Control"), "no-store");
  assert.match(res.headers.get("X-Robots-Tag"), /noindex/);
  assert.equal((await call(env, "GET", "/admin")).res.status, 302);
  assert.equal((await call(env, "GET", "/admin/nope.js")).res.status, 404);
});

test("writes need the X-Admin header, a same-origin Origin and JSON", async () => {
  const env = mkEnv();
  assert.equal((await call(env, "PUT", "/admin/api/meta", { header, gameBuilds: [] }, { "X-Admin": null })).res.status, 403);
  assert.equal((await call(env, "PUT", "/admin/api/meta", { header, gameBuilds: [] }, { Origin: "https://evil.example" })).res.status, 403);
  assert.equal((await call(env, "PUT", "/admin/api/meta", { header, gameBuilds: [] }, { Origin: ORIGIN })).res.status, 200);
});

test("static registry until set up; then drafts stay private and approval publishes", async () => {
  const env = mkEnv();
  assert.equal((await pub(env)).reg.name, "Static");
  let st = (await call(env, "GET", "/admin/api/state")).data;
  assert.equal(st.initialised, false);
  assert.equal(st.header.id, "treyo");                       // defaults come from the static file
  assert.equal(st.gameBuilds.length, 2);
  assert.equal((await call(env, "PUT", "/admin/api/mods/treyo.fly", { doc: { name: "Fly", summary: "x" } })).res.status, 409);   // not set up yet

  await setup(env);
  let r = await pub(env);
  assert.equal(r.reg.name, "Treyo's AoQ mods");
  assert.deepEqual(r.reg.mods, []);                          // listed, but nothing approved
  assert.equal((await pub(env, "/health")).reg.source, "d1");

  assert.equal((await call(env, "PUT", "/admin/api/mods/treyo.fly/releases/1.0.0", { doc: rel("1.0.0") })).res.status, 200);
  assert.deepEqual((await pub(env)).reg.mods, []);           // a draft is not served
  assert.equal((await worker.fetch(new Request(ORIGIN + "/dl/treyo.fly/1.0.0/pcvr/0"), env)).status, 404);

  assert.equal((await call(env, "POST", "/admin/api/mods/treyo.fly/releases/1.0.0/approve")).res.status, 200);
  r = await pub(env);
  assert.equal(r.reg.mods.length, 1);
  assert.equal(r.reg.mods[0].releases[0].version, "1.0.0");
  assert.deepEqual(validateRegistry(r.reg).errors, []);
  assert.equal(r.res.headers.get("Cache-Control"), "public, max-age=300");
  const etag = r.res.headers.get("ETag");
  assert.equal((await pub(env, "/registry.json", { "If-None-Match": etag })).res.status, 304);
  const dl = await worker.fetch(new Request(ORIGIN + "/dl/treyo.fly/1.0.0/pcvr/0?r=install"), env);
  assert.equal(dl.status, 302);
  assert.equal(dl.headers.get("Location"), pcArt("1.0.0").url);

  // a second version: newest first once approved, and the ETag changes
  await call(env, "PUT", "/admin/api/mods/treyo.fly/releases/1.1.0", { doc: rel("1.1.0") });
  assert.equal((await pub(env)).reg.mods[0].releases.length, 1);
  await call(env, "POST", "/admin/api/mods/treyo.fly/releases/1.1.0/approve");
  r = await pub(env);
  assert.deepEqual(r.reg.mods[0].releases.map((x) => x.version), ["1.1.0", "1.0.0"]);
  assert.notEqual(r.res.headers.get("ETag"), etag);
  assert.equal((await pub(env, "/registry.json", { "If-None-Match": etag })).res.status, 200);

  // editing an approved release makes it a draft again
  assert.equal((await call(env, "PUT", "/admin/api/mods/treyo.fly/releases/1.1.0", { doc: rel("1.1.0") })).res.status, 200);
  assert.deepEqual((await pub(env)).reg.mods[0].releases.map((x) => x.version), ["1.0.0"]);

  // hiding the mod removes it; the audit log names the admin
  await call(env, "PUT", "/admin/api/mods/treyo.fly", { doc: { name: "Fly", summary: "Fly around.", authors: ["Treyo"] }, listed: false });
  assert.deepEqual((await pub(env)).reg.mods, []);
  st = (await call(env, "GET", "/admin/api/state")).data;
  assert.equal(st.mods[0].releases.length, 2);
  assert.ok(st.audit.length >= 6);
  assert.ok(st.audit.every((a) => a.actor === "admin"));
  assert.ok(st.audit.some((a) => a.action === "release.approve" && a.target === "treyo.fly@1.1.0"));
});

test("PC VR and Quest from the same endpoint, split per platform", async () => {
  const env = mkEnv();
  await setup(env);
  const questArt = { kind: "quest-mod", format: "file", path: "libfly.so", url: "https://github.com/o/fly/releases/download/v2.0.0/libfly.so", sha256: SHA, size: 5 };
  await call(env, "PUT", "/admin/api/mods/treyo.fly/releases/2.0.0", { doc: rel("2.0.0", { pcvr: { games: ["pcvr-*"], artifacts: [pcArt("2.0.0")] }, quest: { games: ["quest-*"], artifacts: [questArt] } }) });
  await call(env, "POST", "/admin/api/mods/treyo.fly/releases/2.0.0/approve");
  await call(env, "PUT", "/admin/api/mods/treyo.pconly", { doc: { name: "PC only", summary: "x", authors: ["Treyo"] }, listed: true });
  await call(env, "PUT", "/admin/api/mods/treyo.pconly/releases/1.0.0", { doc: rel("1.0.0") });
  await call(env, "POST", "/admin/api/mods/treyo.pconly/releases/1.0.0/approve");
  const all = (await pub(env)).reg, pc = (await pub(env, "/registry-pcvr.json")).reg, quest = (await pub(env, "/registry-quest.json")).reg;
  assert.deepEqual(Object.keys(all.mods.find((m) => m.id === "treyo.fly").releases[0].platforms).sort(), ["pcvr", "quest"]);
  assert.deepEqual(pc.mods.map((m) => m.id), ["treyo.fly", "treyo.pconly"]);
  assert.deepEqual(quest.mods.map((m) => m.id), ["treyo.fly"]);
  assert.deepEqual(Object.keys(quest.mods[0].releases[0].platforms), ["quest"]);
  assert.deepEqual(quest.gameBuilds.map((b) => b.id), ["quest-0.5.0"]);
  assert.equal((await worker.fetch(new Request(ORIGIN + "/dl/treyo.fly/2.0.0/quest/0"), env)).headers.get("Location"), questArt.url);
  assert.equal((await pub(env, "/registry-other.json")).res.status, 404);
});

test("nothing invalid is saved or published", async () => {
  const env = mkEnv();
  await setup(env);
  const bad = (doc) => call(env, "PUT", "/admin/api/mods/treyo.fly/releases/1.0.0", { doc });
  const cases = {
    http: rel("1.0.0", { pcvr: { artifacts: [{ ...pcArt("1.0.0"), url: "http://example.com/Fly.dll" }] } }),
    noHash: rel("1.0.0", { pcvr: { artifacts: [{ ...pcArt("1.0.0"), sha256: "" }] } }),
    traversal: rel("1.0.0", { pcvr: { artifacts: [{ ...pcArt("1.0.0"), path: "../../evil.dll" }] } }),
    exe: rel("1.0.0", { pcvr: { artifacts: [{ ...pcArt("1.0.0"), path: "evil.exe" }] } }),
    questKindOnPc: rel("1.0.0", { pcvr: { artifacts: [{ ...pcArt("1.0.0"), kind: "quest-mod" }] } }),
  };
  for (const [name, doc] of Object.entries(cases)) {
    const { res, data } = await bad(doc);
    assert.equal(res.status, 422, name);
    assert.ok(data.errors.length, name);
  }
  assert.equal((await call(env, "PUT", "/admin/api/mods/treyo.fly/releases/not-a-version", { doc: rel("1.0.0") })).res.status, 422);
  assert.equal((await call(env, "PUT", "/admin/api/mods/bad id!", { doc: { name: "x", summary: "x" } })).res.status, 422);
  assert.equal((await call(env, "PUT", "/admin/api/mods/treyo.nosummary", { doc: { name: "x", authors: ["Treyo"] } })).res.status, 422);
  assert.equal((await call(env, "PUT", "/admin/api/mods/TREYO.FLY", { doc: { name: "x", summary: "x", authors: ["Treyo"] } })).res.status, 409);   // ids are unique ignoring case
  assert.equal(env.DB.raw.prepare("SELECT COUNT(*) AS n FROM registry_releases").get().n, 0);

  // a release that depends on a mod which is not public cannot be approved, and that mod cannot be deleted later
  const dep = rel("1.0.0"); dep.platforms.pcvr.dependencies = [{ id: "treyo.lib", version: ">=1.0.0" }];
  assert.equal((await bad(dep)).res.status, 200);                                  // fine as a draft
  assert.equal((await call(env, "POST", "/admin/api/mods/treyo.fly/releases/1.0.0/approve")).res.status, 422);
  await call(env, "PUT", "/admin/api/mods/treyo.lib", { doc: { name: "Lib", summary: "x", authors: ["Treyo"] }, listed: true });
  await call(env, "PUT", "/admin/api/mods/treyo.lib/releases/1.0.0", { doc: rel("1.0.0") });
  await call(env, "POST", "/admin/api/mods/treyo.lib/releases/1.0.0/approve");
  assert.equal((await call(env, "POST", "/admin/api/mods/treyo.fly/releases/1.0.0/approve")).res.status, 200);
  assert.equal((await call(env, "DELETE", "/admin/api/mods/treyo.lib")).res.status, 422);
  assert.equal((await call(env, "DELETE", "/admin/api/mods/treyo.fly")).res.status, 200);
  assert.equal((await call(env, "DELETE", "/admin/api/mods/treyo.lib")).res.status, 200);
});

test("hashUrl: SHA-256 and size, https on every hop", async () => {
  const bytes = new TextEncoder().encode("hello mod");
  const want = Buffer.from(await webcrypto.subtle.digest("SHA-256", bytes)).toString("hex");
  const net = async (url) => {
    if (url === "https://github.com/o/r/releases/download/v1/a.dll") return new Response(null, { status: 302, headers: { Location: "https://objects.example.com/a.dll" } });
    if (url === "https://objects.example.com/a.dll") return new Response(bytes);
    if (url === "https://down.example.com/x") return new Response(null, { status: 302, headers: { Location: "http://plain.example.com/x" } });
    return new Response("no", { status: 404 });
  };
  assert.deepEqual(await hashUrl("https://github.com/o/r/releases/download/v1/a.dll", net), { sha256: want, size: bytes.length });
  await assert.rejects(hashUrl("https://down.example.com/x", net), /not https/);
  await assert.rejects(hashUrl("http://example.com/x", net), /not https/);
  await assert.rejects(hashUrl("https://10.0.0.1/x", net), /IP literal/);
  await assert.rejects(hashUrl("https://objects.example.com/missing", net), /HTTP 404/);
});

test("a database error is a 503, never the static list", async () => {
  const env = mkEnv();
  await setup(env);
  resetHealthCache();
  env.DB.batch = async () => { throw new Error("D1_ERROR: boom"); };
  assert.equal((await pub(env)).res.status, 503);
});
