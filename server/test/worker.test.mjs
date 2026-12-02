// Worker fetch handler against a fake ASSETS binding.
import test from "node:test";
import assert from "node:assert/strict";
import worker, { REGISTRY_HEADERS, resetHealthCache } from "../src/index.js";

function fakeAssets(files) {
  const calls = [];
  return {
    calls,
    async fetch(req) {
      const url = new URL(req.url);
      calls.push(url.pathname);
      if (!(url.pathname in files)) return new Response("nope", { status: 404 });
      const f = files[url.pathname];
      const inm = req.headers.get("If-None-Match");
      if (inm && inm === '"v1"') return new Response(null, { status: 304, headers: { ETag: '"v1"' } });
      return new Response(req.method === "HEAD" ? null : f, { status: 200, headers: { "Content-Type": "application/octet-stream", ETag: '"v1"' } });
    },
  };
}
const REG = JSON.stringify({ schema: 1, id: "t", name: "T", updated: "2026-11-07T00:00:00Z", mods: [{ id: "a" }, { id: "b" }] });
const env = () => ({ ASSETS: fakeAssets({ "/registry.json": REG, "/registry-pcvr.json": REG, "/img/x.png": "PNG" }) });
const req = (path, init) => new Request("https://aoqmods.treyo.dev" + path, init);

test("GET /registry.json gets the registry headers", async () => {
  const res = await worker.fetch(req("/registry.json"), env());
  assert.equal(res.status, 200);
  for (const [k, v] of Object.entries(REGISTRY_HEADERS)) assert.equal(res.headers.get(k), v, k);
  assert.equal(JSON.parse(await res.text()).id, "t");
});

test("registry-pcvr.json too, and 304 keeps them", async () => {
  const e = env();
  let res = await worker.fetch(req("/registry-pcvr.json"), e);
  assert.equal(res.headers.get("Content-Type"), REGISTRY_HEADERS["Content-Type"]);
  res = await worker.fetch(req("/registry.json", { headers: { "If-None-Match": '"v1"' } }), e);
  assert.equal(res.status, 304);
  assert.equal(res.headers.get("Cache-Control"), "public, max-age=300");
});

test("HEAD works, other methods are 405 with Allow", async () => {
  let res = await worker.fetch(req("/registry.json", { method: "HEAD" }), env());
  assert.equal(res.status, 200);
  for (const m of ["POST", "PUT", "DELETE", "PATCH"]) {
    res = await worker.fetch(req("/registry.json", { method: m, body: m === "GET" ? undefined : "x" }), env());
    assert.equal(res.status, 405, m);
    assert.match(res.headers.get("Allow"), /GET/);
  }
});

test("OPTIONS answers the CORS preflight", async () => {
  const res = await worker.fetch(req("/registry.json", { method: "OPTIONS" }), env());
  assert.equal(res.status, 204);
  assert.equal(res.headers.get("Access-Control-Allow-Origin"), "*");
});

test("/health reports updated and the mod count", async () => {
  resetHealthCache();
  const res = await worker.fetch(req("/health"), env());
  assert.equal(res.status, 200);
  assert.deepEqual(await res.json(), { ok: true, updated: "2026-11-07T00:00:00Z", mods: 2, source: "static" });
  assert.equal(res.headers.get("Cache-Control"), "no-store");
  const head = await worker.fetch(req("/health", { method: "HEAD" }), env());
  assert.equal(head.status, 200);
  assert.equal(await head.text(), "");
});

test("/health is 503 when registry.json is missing", async () => {
  resetHealthCache();
  const res = await worker.fetch(req("/health"), { ASSETS: fakeAssets({}) });
  assert.equal(res.status, 503);
  assert.equal((await res.json()).ok, false);
  resetHealthCache();
});

test("unknown path is a plain 404, images get CORS", async () => {
  let res = await worker.fetch(req("/nothing-here"), env());
  assert.equal(res.status, 404);
  res = await worker.fetch(req("/img/x.png"), env());
  assert.equal(res.status, 200);
  assert.equal(res.headers.get("Access-Control-Allow-Origin"), "*");
});
