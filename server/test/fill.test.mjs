// fill-registry.mjs: GitHub release templates with a mocked fetch, --from-dir, --keep, platform split, CLI.
import test from "node:test";
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdtempSync, writeFileSync, readFileSync, mkdirSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, dirname } from "node:path";
import { execFileSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import { fill, forPlatform, globToRegExp } from "../scripts/fill-registry.mjs";

const FILL = join(dirname(fileURLToPath(import.meta.url)), "..", "scripts", "fill-registry.mjs");
const sha = (b) => createHash("sha256").update(b).digest("hex");
const DLL = Buffer.from("MZ fake manager dll bytes");
const ZIP = Buffer.from("PK fake zip bytes, longer");

function fakeGitHub({ tag = "v2.1.0", prerelease = false, body = "  Fixed things.\r\n\r\nMore.  ", sizeLie = false } = {}) {
  const calls = [];
  const release = {
    tag_name: tag, prerelease, draft: false, published_at: "2026-11-20T10:00:00Z", body,
    assets: [
      { name: "AoQModManager.dll", size: sizeLie ? 1 : DLL.length, browser_download_url: "https://github.com/o/r/releases/download/" + tag + "/AoQModManager.dll" },
      { name: "ExampleMenu-2.1.0.zip", size: ZIP.length, browser_download_url: "https://github.com/o/r/releases/download/" + tag + "/ExampleMenu-2.1.0.zip" },
      { name: "notes.txt", size: 3, browser_download_url: "https://github.com/o/r/releases/download/" + tag + "/notes.txt" },
    ],
  };
  const fetch = async (url, init = {}) => {
    calls.push({ url, auth: init.headers && init.headers.Authorization });
    if (/^https:\/\/api\.github\.com\/repos\/[^/]+\/[^/]+\/releases\/latest$/.test(url)) return new Response(JSON.stringify(release), { status: 200 });
    if (url === "https://api.github.com/repos/o/r/releases?per_page=20") return new Response(JSON.stringify([{ ...release, draft: true, tag_name: "v9.9.9" }, release]), { status: 200 });
    if (url.endsWith("/AoQModManager.dll")) return new Response(DLL, { status: 200 });
    if (url.endsWith(".zip")) return new Response(ZIP, { status: 200 });
    return new Response("not found", { status: 404 });
  };
  return { fetch, calls };
}

function src(releases, extraMods = []) {
  return {
    schema: 1, id: "treyo", name: "T", updated: "2000-01-01T00:00:00Z",
    gameBuilds: [{ id: "pcvr-public-0.5.0", platform: "pcvr" }, { id: "quest-0.5.0", platform: "quest" }],
    mods: [{ id: "aoq.modManager", name: "MM", summary: "s", authors: ["T"], releases }, ...extraMods],
  };
}
const ghTpl = (extra = {}) => ({
  github: "o/r", track: "latest", assets: { manager: "AoQModManager.dll" }, requires: { bepinex: ">=5.4.21 <6" },
  platforms: { pcvr: { games: ["pcvr-*"], artifacts: [{ name: "manager", kind: "manager", format: "file", path: "AoQModManager.dll" }] } }, ...extra,
});

test("github template: url, sha256, size, version, date, changelog, channel", async () => {
  const gh = fakeGitHub();
  const { full } = await fill(src([ghTpl()]), { fetch: gh.fetch, now: new Date("2026-11-21T00:00:00.123Z"), token: "tok" });
  const r = full.mods[0].releases[0];
  assert.equal(r.version, "2.1.0");
  assert.equal(r.date, "2026-11-20");
  assert.equal(r.channel, "stable");
  assert.equal(r.changelog, "Fixed things.\n\nMore.");
  assert.equal(r.github, undefined);
  const a = r.platforms.pcvr.artifacts[0];
  assert.equal(a.url, "https://github.com/o/r/releases/download/v2.1.0/AoQModManager.dll");
  assert.equal(a.sha256, sha(DLL));
  assert.equal(a.size, DLL.length);
  assert.equal(a.name, undefined);
  assert.equal(full.updated, "2026-11-21T00:00:00Z");
  assert.ok(gh.calls.find((c) => c.url.includes("api.github.com")).auth === "Bearer tok");
});

test("glob assets, artifact-level asset, prerelease -> beta, drafts skipped", async () => {
  const gh = fakeGitHub({ prerelease: true });
  const tpl = ghTpl({ track: "prerelease" });
  tpl.platforms.pcvr.artifacts.push({ kind: "asset", format: "zip", asset: "ExampleMenu-*.zip" });
  const { full } = await fill(src([tpl]), { fetch: gh.fetch });
  const r = full.mods[0].releases[0];
  assert.equal(r.version, "2.1.0");
  assert.equal(r.channel, "beta");
  assert.equal(r.platforms.pcvr.artifacts[1].sha256, sha(ZIP));
  assert.equal(r.platforms.pcvr.artifacts[1].asset, undefined);
});

test("errors: ambiguous/missing asset, size mismatch, non-SemVer tag", async () => {
  const t1 = ghTpl({ assets: { manager: "*" } });
  await assert.rejects(fill(src([t1]), { fetch: fakeGitHub().fetch }), /matched 3 assets/);
  const t2 = ghTpl({ assets: { manager: "Missing.dll" } });
  await assert.rejects(fill(src([t2]), { fetch: fakeGitHub().fetch }), /matched 0 assets/);
  await assert.rejects(fill(src([ghTpl()]), { fetch: fakeGitHub({ sizeLie: true }).fetch }), /GitHub says 1/);
  await assert.rejects(fill(src([ghTpl()]), { fetch: fakeGitHub({ tag: "release-7" }).fetch }), /not a SemVer/);
});

test("--keep: older releases from the existing output are kept, newest first, capped", async () => {
  const old = (v) => ({ version: v, platforms: { pcvr: { games: ["*"], artifacts: [{ kind: "manager", format: "file", path: "AoQModManager.dll", url: "https://x.test/" + v, sha256: "c".repeat(64), size: 1 }] } } });
  const existing = { mods: [{ id: "aoq.modManager", releases: [old("2.0.1"), old("2.1.0"), old("2.0.0"), old("1.9.0")] }] };
  const { full } = await fill(src([ghTpl()]), { fetch: fakeGitHub().fetch, existing, keep: 3 });
  assert.deepEqual(full.mods[0].releases.map((r) => r.version), ["2.1.0", "2.0.1", "2.0.0"]);
  assert.equal(full.mods[0].releases[0].platforms.pcvr.artifacts[0].sha256, sha(DLL), "the fresh 2.1.0 wins over the old copy");
});

test("--from-dir fills files and images; routes and prefix; deterministic", async () => {
  const dir = mkdtempSync(join(tmpdir(), "fill-"));
  try {
    mkdirSync(join(dir, "img"));
    writeFileSync(join(dir, "A-1.0.0.dll"), "AAAA");
    writeFileSync(join(dir, "img", "a.png"), "PNG!");
    const s = src([{ version: "1.0.0", platforms: { pcvr: { games: ["*"], artifacts: [{ kind: "manager", format: "file", path: "AoQModManager.dll", file: "A-1.0.0.dll", route: "badhash" }] } } }]);
    s.mods[0].icon = { file: "img/a.png" };
    const opts = { fromDir: dir, baseUrl: "__BASE__", pathPrefix: "a/", updated: "src", allowLoopback: true };
    const one = await fill(s, opts);
    const a = one.full.mods[0].releases[0].platforms.pcvr.artifacts[0];
    assert.equal(a.url, "__BASE__/badhash/a/A-1.0.0.dll");
    assert.equal(a.sha256, sha("AAAA"));
    assert.equal(a.size, 4);
    assert.equal(a.file, undefined);
    assert.equal(a.route, undefined);
    assert.deepEqual(one.full.mods[0].icon, { url: "__BASE__/a/img/a.png", sha256: sha("PNG!") });
    assert.equal(one.full.updated, "2000-01-01T00:00:00Z");
    const two = await fill(s, opts);
    assert.equal(JSON.stringify(one), JSON.stringify(two));
    await assert.rejects(fill(s, { ...opts, allowLoopback: false }), /registry is invalid[\s\S]*not a URL: __BASE__/);
    const esc = src([{ version: "1.0.0", platforms: { pcvr: { games: ["*"], artifacts: [{ kind: "manager", format: "file", path: "x.dll", file: "../etc/passwd" }] } } }]);
    await assert.rejects(fill(esc, opts), /bad file path/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test("platform split keeps only that platform", () => {
  const reg = {
    schema: 1, gameBuilds: [{ id: "p", platform: "pcvr" }, { id: "q", platform: "quest" }],
    mods: [
      { id: "both", releases: [{ version: "1.0.0", platforms: { pcvr: { x: 1 }, quest: { y: 1 } } }] },
      { id: "questonly", releases: [{ version: "1.0.0", platforms: { quest: { y: 1 } } }] },
    ],
  };
  const p = forPlatform(reg, "pcvr");
  assert.deepEqual(p.gameBuilds.map((b) => b.id), ["p"]);
  assert.deepEqual(p.mods.map((m) => m.id), ["both"]);
  assert.deepEqual(Object.keys(p.mods[0].releases[0].platforms), ["pcvr"]);
  assert.deepEqual(forPlatform(reg, "quest").mods.map((m) => m.id), ["both", "questonly"]);
  assert.ok(globToRegExp("ExampleMenu-*.zip").test("ExampleMenu-2.1.0.zip"));
  assert.ok(!globToRegExp("a.dll").test("aXdll"));
});

test("CLI writes the three files and refuses an invalid result", () => {
  const dir = mkdtempSync(join(tmpdir(), "fillcli-"));
  try {
    writeFileSync(join(dir, "f.dll"), "F");
    const s = src([{ version: "1.0.0", platforms: { pcvr: { games: ["*"], artifacts: [{ kind: "manager", format: "file", path: "AoQModManager.dll", file: "f.dll" }] } } }]);
    writeFileSync(join(dir, "src.json"), JSON.stringify(s));
    const out = join(dir, "out");
    execFileSync(process.execPath, [FILL, "--src", join(dir, "src.json"), "--out", out, "--from-dir", dir, "--base-url", "https://mirror.example.org/files", "--updated", "src"], { stdio: "pipe" });
    const full = JSON.parse(readFileSync(join(out, "registry.json"), "utf8"));
    assert.equal(full.mods[0].releases[0].platforms.pcvr.artifacts[0].url, "https://mirror.example.org/files/f.dll");
    assert.equal(JSON.parse(readFileSync(join(out, "registry-quest.json"), "utf8")).mods.length, 0);
    assert.equal(JSON.parse(readFileSync(join(out, "registry-pcvr.json"), "utf8")).mods.length, 1);
    assert.throws(() => execFileSync(process.execPath, [FILL, "--src", join(dir, "src.json"), "--out", out, "--from-dir", dir, "--base-url", "http://mirror.example.org"], { stdio: "pipe" }), /not https/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test("the shipped registry.src.json and public/ files are consistent", async () => {
  const root = join(dirname(fileURLToPath(import.meta.url)), "..");
  const s = JSON.parse(readFileSync(join(root, "registry.src.json"), "utf8"));
  const gh = fakeGitHub({ tag: "v2.0.0" });
  const { full, pcvr } = await fill(s, { fetch: gh.fetch });
  assert.equal(full.mods[0].id, "aoq.modManager");
  assert.equal(pcvr.mods[0].releases[0].platforms.pcvr.artifacts[0].sha256, sha(DLL));
  const { validateRegistry } = await import("../scripts/validate-registry.mjs");
  for (const f of ["registry.json", "registry-pcvr.json", "registry-quest.json"])
    assert.deepEqual(validateRegistry(JSON.parse(readFileSync(join(root, "public", f), "utf8"))).errors, [], f);
});
