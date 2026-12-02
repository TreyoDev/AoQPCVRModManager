// validate-registry.mjs: accepts the spec example shape, rejects the classic mistakes.
import test from "node:test";
import assert from "node:assert/strict";
import { validateRegistry, isValidRange, compareSemVer, urlProblem, pathProblem } from "../scripts/validate-registry.mjs";

const H = "a".repeat(64);
function good() {
  return {
    schema: 1, id: "treyo", name: "Treyo's AoQ mods", updated: "2026-11-07T18:00:00Z",
    gameBuilds: [{ id: "pcvr-public-0.5.0", platform: "pcvr", match: { assemblySha256: ["b".repeat(64)], lacksType: ["PlayerMovement"] } }],
    mods: [
      { id: "aoq.modManager", name: "AoQ Mod Manager", summary: "x", authors: ["Treyo"],
        releases: [{ version: "2.0.0", date: "2026-11-20", channel: "stable", requires: { bepinex: ">=5.4.21 <6" },
          platforms: { pcvr: { games: ["pcvr-*"], artifacts: [{ kind: "manager", format: "file", path: "AoQModManager.dll", url: "https://example.com/m.dll", sha256: H, size: 10 }] } } }] },
      { id: "example.aoq.menu", name: "Example Menu", summary: "y", authors: ["Treyo"],
        releases: [
          { version: "2.1.0-beta.1", channel: "beta", platforms: { pcvr: { games: ["pcvr-public-0.5.0"], dependencies: [{ id: "aoq.modManager", version: "^2" }],
            artifacts: [{ kind: "plugin", format: "zip", strip: "BepInEx/plugins/ExampleMenu/", url: "https://example.com/d.zip", sha256: H, size: 5 }] } } },
          { version: "2.0.0", platforms: { pcvr: { games: ["*"], artifacts: [{ kind: "plugin", format: "file", path: "ExampleMenu.dll", url: "https://example.com/d.dll", sha256: H, size: 5 }] } } },
        ] },
      { id: "q", name: "Q", summary: "q", authors: ["T"], releases: [{ version: "1.0.0", platforms: { quest: { games: ["quest-0.5.0"],
        artifacts: [{ kind: "quest-modloader", installMode: "manual", instructions: "repack", url: "https://example.com/l.so", sha256: H, size: 1, format: "file", path: "libmodloader.so" }] } } }] },
    ],
  };
}
const errs = (r, o) => validateRegistry(r, o).errors;
const art = (r) => r.mods[0].releases[0].platforms.pcvr.artifacts[0];

test("a valid registry passes", () => assert.deepEqual(errs(good()), []));

test("rejects http and other non-https URLs", () => {
  for (const u of ["http://example.com/m.dll", "ftp://example.com/m.dll", "file:///c:/m.dll", "//example.com/m.dll", "https://user:pw@example.com/m.dll", "https://1.2.3.4/m.dll", "https://[::1]/m.dll"]) {
    const r = good(); art(r).url = u;
    assert.ok(errs(r).some((e) => e.includes(".url")), u);
  }
  const r = good(); r.mods[0].icon = { url: "http://example.com/i.png" };
  assert.ok(errs(r).some((e) => e.includes("icon.url")));
});

test("loopback http only with --allow-loopback (fixtures)", () => {
  const r = good(); art(r).url = "http://127.0.0.1:18700/a/m.dll";
  assert.ok(errs(r).length);
  assert.deepEqual(errs(r, { allowLoopback: true }), []);
  art(r).url = "__BASE__/a/m.dll";
  assert.ok(errs(r).length);
  assert.deepEqual(errs(r, { allowLoopback: true }), []);
  art(r).url = "http://example.com:18700/a/m.dll";
  assert.ok(errs(r, { allowLoopback: true }).length, "non-loopback http stays rejected");
});

test("rejects bad hashes and sizes", () => {
  for (const h of ["", "abc", "A".repeat(64), "g".repeat(64), "a".repeat(63), "a".repeat(65), undefined]) {
    const r = good(); art(r).sha256 = h;
    assert.ok(errs(r).some((e) => e.includes(".sha256")), String(h));
  }
  for (const s of [0, -1, 1.5, "10", undefined]) {
    const r = good(); art(r).size = s;
    assert.ok(errs(r).some((e) => e.includes(".size")), String(s));
  }
});

test("rejects duplicate mod ids", () => {
  const r = good(); r.mods.push({ ...r.mods[0] });
  assert.ok(errs(r).some((e) => e.includes('duplicate mod id "aoq.modManager"')));
});

test("rejects bad versions, duplicates and wrong order", () => {
  let r = good(); r.mods[0].releases[0].version = "2.0";
  assert.ok(errs(r).some((e) => e.includes("not a SemVer")));
  r = good(); r.mods[1].releases.reverse();
  assert.ok(errs(r).some((e) => e.includes("newest first")));
  r = good(); r.mods[1].releases[1].version = "2.1.0-beta.1";
  assert.ok(errs(r).some((e) => e.includes("duplicate version")));
});

test("rejects unknown dependency ids unless optional or external allowed", () => {
  const r = good(); r.mods[1].releases[0].platforms.pcvr.dependencies[0].id = "nope";
  assert.ok(errs(r).some((e) => e.includes('unknown dependency id "nope"')));
  assert.deepEqual(errs(r, { allowExternalDeps: true }), []);
  r.mods[1].releases[0].platforms.pcvr.dependencies[0].optional = true;
  assert.deepEqual(errs(r), []);
});

test("rejects bad ranges, kinds, platforms, channels, schema", () => {
  let r = good(); r.mods[0].releases[0].requires.bepinex = ">=5.4.21 <<6";
  assert.ok(errs(r).some((e) => e.includes("requires.bepinex")));
  r = good(); art(r).kind = "quest-mod";
  assert.ok(errs(r).some((e) => e.includes("not a pcvr artifact")));
  r = good(); art(r).kind = "exe";
  assert.ok(errs(r).some((e) => e.includes('unknown kind "exe"')));
  r = good(); r.mods[0].releases[0].platforms = { switch: {} };
  assert.ok(errs(r).some((e) => e.includes("unknown platform")));
  r = good(); r.mods[0].releases[0].channel = "nightly";
  assert.ok(errs(r).some((e) => e.includes(".channel")));
  r = good(); r.schema = 2;
  assert.ok(errs(r).some((e) => e.startsWith("schema:")));
  r = good(); r.mods[2].releases[0].platforms.quest.artifacts[0].installMode = "auto";
  assert.ok(errs(r).some((e) => e.includes("quest-modloader must be manual")));
});

test("rejects escaping or odd install paths", () => {
  for (const p of ["../x.dll", "a/../../x.dll", "/abs/x.dll", "C:/x.dll", "C:x.dll", "a\\x.dll", "x.exe", "x", "a//x.dll", "./x.dll"]) {
    const r = good(); art(r).path = p;
    assert.ok(errs(r).some((e) => e.includes(".path")), p);
  }
  const r = good(); r.mods[1].releases[0].platforms.pcvr.artifacts[0].strip = "../BepInEx/";
  assert.ok(errs(r).some((e) => e.includes(".strip")));
  const r2 = good(); r2.mods[1].releases[0].platforms.pcvr.installDir = "a/b";
  assert.ok(errs(r2).some((e) => e.includes(".installDir")));
});

test("rejects leftover template fields and long summaries", () => {
  let r = good(); art(r).file = "x.dll";
  assert.ok(errs(r).some((e) => e.includes('template field "file"')));
  r = good(); r.mods[0].releases[0].github = "o/r";
  assert.ok(errs(r).some((e) => e.includes('template field "github"')));
  r = good(); r.mods[0].summary = "x".repeat(161);
  assert.ok(errs(r).some((e) => e.includes("160")));
});

test("range grammar matches Shared/SemVer.cs", () => {
  for (const ok of ["", "*", "x", ">=1.2.3", ">= 1.2.3", "^2", "~1.2", "1.x", "1.2.*", ">=5.4.21 <6", "1.0.0 || >=2.0.0-beta.1", "=1.0.0", "<1.2", "v1.2.3"])
    assert.ok(isValidRange(ok), ok);
  for (const bad of ["<<1", ">=", "1.2.3.4.5", "abc", "1 ||", ">=1.0.0 <", "^01.2.3"]) assert.ok(!isValidRange(bad), bad);
  assert.equal(compareSemVer("1.0.0-alpha", "1.0.0-alpha.1"), -1);
  assert.equal(compareSemVer("1.0.0-rc.1", "1.0.0"), -1);
  assert.equal(compareSemVer("1.10.0", "1.9.0"), 1);
  assert.equal(urlProblem("https://aoqmods.treyo.dev/registry.json"), null);
  assert.equal(pathProblem("img/a.png"), null);
});

test("services: paths or https URLs with known placeholders", () => {
  let r = good(); r.services = { download: "/dl/{id}/{version}/{platform}/{n}?r={reason}", telemetry: "/telemetry" };
  assert.deepEqual(errs(r), []);
  r.services = { download: "https://aoqmods.treyo.dev/dl/{id}/{version}", telemetry: "https://aoqmods.treyo.dev/telemetry" };
  assert.deepEqual(errs(r), []);
  for (const [k, v, frag] of [["download", "/dl/{id}", "{version}"], ["download", "/dl/{id}/{version}/{steamid}", "placeholder"],
    ["telemetry", "http://example.com/t", "not https"], ["telemetry", "//evil.example/t", "bad path"], ["telemetry", 5, "string"]]) {
    r = good(); r.services = { [k]: v };
    assert.ok(errs(r).some((e) => e.startsWith("services." + k) && e.includes(frag)), `${k}=${v}`);
  }
  r = good(); r.services = { analytics: "/a" };
  assert.deepEqual(errs(r), []);
  assert.ok(validateRegistry(r).warnings.some((w) => w.includes("unknown service")));
  r = good(); r.services = "x";
  assert.ok(errs(r).some((e) => e.startsWith("services")));
});

test("a prerelease version on the stable channel is a warning (clients treat it as beta)", () => {
  const r = good(); r.mods[1].releases[0].channel = "stable";
  assert.deepEqual(errs(r), []);
  assert.ok(validateRegistry(r).warnings.some((w) => w.includes("prerelease")));
  assert.ok(!validateRegistry(good()).warnings.some((w) => w.includes("prerelease")));
});
