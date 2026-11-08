#!/usr/bin/env node
// Generate the AoQ Mod Manager registry from registry.src.json (DESIGN.md §8). Node 18+, no dependencies.
//
//   node scripts/fill-registry.mjs [--src registry.src.json] [--out public] [--name registry] [--keep 5]
//        [--from-dir <dir> --base-url <url> [--path-prefix <p>]] [--updated <iso>|src] [--existing <file>]
//        [--allow-loopback] [--allow-external-deps] [--no-validate] [--dry-run]
//
// Writes <out>/<name>.json (every platform), <name>-pcvr.json and <name>-quest.json (one platform each).
//
// registry.src.json has the registry schema (§6.2) plus template forms that this script resolves:
//   * GitHub release:  a release object { "github": "owner/repo", "track": "latest" | "prerelease" | "tag:<tag>",
//       "assets": { "<artifact name or path>": "<asset name or glob>" }, "channel"?, "requires"?, "platforms": {...} }
//     whose artifacts omit url/sha256/size (they may carry "name" as the key into "assets", or "asset" directly).
//     The script reads the GitHub API (GITHUB_TOKEN optional), downloads each named asset, computes SHA-256 + size,
//     takes the version from the tag (leading "v" dropped), the date from published_at and the changelog from the
//     release body (trimmed). A prerelease always gets channel "beta". Older releases of the same mod already in the
//     existing output are kept (newest first, --keep N in total).
//   * Local file (--from-dir): an artifact or image with "file": "<path under --from-dir>" (and optionally
//     "route": "<prefix>", e.g. a fixture-server failure route) gets url = <base-url>/<route>/<path-prefix><file>,
//     sha256 and size from the file. Used for test fixtures and homelab mirrors.
//   * Anything else passes through unchanged (and must already be complete).
// The result is validated with validate-registry.mjs (https only etc.) unless --no-validate.
//
// --updated: the "updated" time. Default: now. "src" = keep the source file's value (reproducible fixture builds).

import { createHash } from "node:crypto";
import { readFileSync, writeFileSync, renameSync, existsSync, mkdirSync, statSync } from "node:fs";
import { join, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { validateRegistry, compareSemVer, parseSemVer } from "./validate-registry.mjs";

const TOP_ORDER = ["schema", "id", "name", "homepage", "updated", "services", "gameBuilds", "mods"];
const UA = "aoq-mods-fill-registry/1.0 (+https://mods.treyo.dev)";
const CHANGELOG_MAX = 4000;
const ARTIFACT_TEMPLATE_FIELDS = ["file", "route", "asset", "name"];

const isObj = (o) => o !== null && typeof o === "object" && !Array.isArray(o);
const clone = (o) => JSON.parse(JSON.stringify(o));
const sha256 = (buf) => createHash("sha256").update(buf).digest("hex");

export function globToRegExp(glob) {
  return new RegExp("^" + glob.replace(/[.+^${}()|[\]\\]/g, "\\$&").replace(/\*/g, ".*").replace(/\?/g, ".") + "$");
}

function ordered(obj, order) {
  const out = {};
  for (const k of order) if (k in obj) out[k] = obj[k];
  for (const k of Object.keys(obj)) if (!(k in out)) out[k] = obj[k];
  return out;
}

function joinUrl(...parts) {
  const ps = parts.filter((p) => p !== undefined && p !== null && p !== "");
  return ps.map((p, i) => (i === 0 ? String(p).replace(/\/+$/, "") : String(p).replace(/^\/+/, ""))).join("/");
}

function setFilled(a, url, hash, size, withSize = true) {
  const out = {};
  for (const [k, v] of Object.entries(a)) if (!ARTIFACT_TEMPLATE_FIELDS.includes(k) || (k === "name" && !withSize)) out[k] = v;
  out.url = url;
  out.sha256 = hash;
  if (withSize) out.size = size;
  return out;
}

// ---------- local files ----------
function localFile(ctx, rel, where) {
  if (!ctx.fromDir) throw new Error(`${where}: "file" needs --from-dir`);
  if (!ctx.baseUrl) throw new Error(`${where}: "file" needs --base-url`);
  if (typeof rel !== "string" || rel.startsWith("/") || rel.split(/[\\/]/).includes("..")) throw new Error(`${where}: bad file path ${rel}`);
  const root = resolve(ctx.fromDir);
  const p = resolve(root, rel);
  if (!(p + sep).startsWith(root + sep)) throw new Error(`${where}: file outside --from-dir: ${rel}`);
  if (!existsSync(p) || !statSync(p).isFile()) throw new Error(`${where}: no such file ${p}`);
  const buf = readFileSync(p);
  return { hash: sha256(buf), size: buf.length };
}

function localUrl(ctx, a) {
  return joinUrl(ctx.baseUrl, a.route, (ctx.pathPrefix || "") + a.file);
}

function fillImage(ctx, img, where) {
  if (!isObj(img) || img.file === undefined) return img;
  const { hash } = localFile(ctx, img.file, where);
  return setFilled(img, localUrl(ctx, img), hash, 0, false);
}

// ---------- GitHub ----------
async function ghJson(ctx, path) {
  const headers = { Accept: "application/vnd.github+json", "User-Agent": UA, "X-GitHub-Api-Version": "2022-11-28" };
  if (ctx.token) headers.Authorization = `Bearer ${ctx.token}`;
  const res = await ctx.fetch(`https://api.github.com${path}`, { headers });
  if (!res.ok) throw new Error(`GitHub API ${path}: HTTP ${res.status}`);
  return res.json();
}

async function ghRelease(ctx, repo, track) {
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) throw new Error(`bad github repo "${repo}" (owner/repo)`);
  track = track || "latest";
  if (track === "latest") return ghJson(ctx, `/repos/${repo}/releases/latest`);
  if (track.startsWith("tag:")) return ghJson(ctx, `/repos/${repo}/releases/tags/${encodeURIComponent(track.slice(4))}`);
  if (track === "prerelease") {
    const list = await ghJson(ctx, `/repos/${repo}/releases?per_page=20`);
    const r = (Array.isArray(list) ? list : []).find((x) => !x.draft);
    if (!r) throw new Error(`${repo}: no published release`);
    return r;
  }
  throw new Error(`unknown track "${track}" (latest | prerelease | tag:<tag>)`);
}

async function download(ctx, url) {
  const key = url;
  if (ctx.downloads.has(key)) return ctx.downloads.get(key);
  const res = await ctx.fetch(url, { headers: { Accept: "application/octet-stream", "User-Agent": UA }, redirect: "follow" });
  if (!res.ok) throw new Error(`download ${url}: HTTP ${res.status}`);
  const buf = Buffer.from(await res.arrayBuffer());
  const out = { hash: sha256(buf), size: buf.length };
  ctx.downloads.set(key, out);
  return out;
}

async function fillGithubRelease(ctx, tpl, where) {
  const gh = await ghRelease(ctx, tpl.github, tpl.track);
  const tag = String(gh.tag_name || "");
  const version = tag.replace(/^[vV]/, "");
  if (!parseSemVer(version)) throw new Error(`${where}: tag "${tag}" of ${tpl.github} is not a SemVer version`);
  const assets = Array.isArray(gh.assets) ? gh.assets : [];
  const rel = {};
  for (const [k, v] of Object.entries(tpl)) if (!["github", "track", "assets"].includes(k)) rel[k] = v;
  rel.version = version;
  if (gh.published_at) rel.date = String(gh.published_at).slice(0, 10);
  if (gh.prerelease) rel.channel = "beta";
  else if (!rel.channel) rel.channel = "stable";
  const body = typeof gh.body === "string" ? gh.body.replace(/\r\n/g, "\n").trim() : "";
  if (body && rel.changelog === undefined) rel.changelog = body.length > CHANGELOG_MAX ? body.slice(0, CHANGELOG_MAX - 1).trimEnd() + "…" : body;
  const ordRel = ordered(rel, ["version", "date", "channel", "changelog", "requires", "platforms"]);
  for (const [plat, pr] of Object.entries(ordRel.platforms || {})) {
    if (!isObj(pr) || !Array.isArray(pr.artifacts)) continue;
    const arts = [];
    for (let i = 0; i < pr.artifacts.length; i++) {
      const a = pr.artifacts[i];
      const aw = `${where}.platforms.${plat}.artifacts[${i}]`;
      if (a.url && a.sha256 && a.size) { arts.push(a); continue; }
      const pattern = a.asset ?? (tpl.assets || {})[a.name] ?? (tpl.assets || {})[a.path];
      if (!pattern) throw new Error(`${aw}: no asset name (set "asset", or "assets": { "${a.name || a.path}": "<name or glob>" })`);
      const re = globToRegExp(pattern);
      const hits = assets.filter((x) => re.test(x.name));
      if (hits.length !== 1) throw new Error(`${aw}: asset "${pattern}" matched ${hits.length} assets of ${tpl.github} ${tag} (${assets.map((x) => x.name).join(", ") || "none"})`);
      const asset = hits[0];
      const url = asset.browser_download_url;
      const { hash, size } = await download(ctx, url);
      if (Number.isInteger(asset.size) && asset.size !== size) throw new Error(`${aw}: ${asset.name} is ${size} bytes, GitHub says ${asset.size}`);
      arts.push(setFilled(a, url, hash, size));
    }
    pr.artifacts = arts;
  }
  return ordRel;
}

function fillLocalRelease(ctx, rel, where) {
  const out = clone(rel);
  for (const [plat, pr] of Object.entries(out.platforms || {})) {
    if (!isObj(pr) || !Array.isArray(pr.artifacts)) continue;
    pr.artifacts = pr.artifacts.map((a, i) => {
      if (!isObj(a) || a.file === undefined) return a;
      const { hash, size } = localFile(ctx, a.file, `${where}.platforms.${plat}.artifacts[${i}]`);
      return setFilled(a, localUrl(ctx, a), hash, size);
    });
  }
  return out;
}

// ---------- platform split ----------
export function forPlatform(reg, plat) {
  const out = clone(reg);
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

// ---------- main entry ----------
/**
 * src: parsed registry.src.json. opts: { fromDir, baseUrl, pathPrefix, keep=5, existing (parsed registry or null),
 *   fetch=globalThis.fetch, token, updated ("src" | ISO string | undefined=now), now (Date), validate=true,
 *   allowLoopback, allowExternalDeps }.
 * Returns { full, pcvr, quest, warnings }. Throws on any error.
 */
export async function fill(src, opts = {}) {
  if (!isObj(src)) throw new Error("source registry must be an object");
  const ctx = {
    fromDir: opts.fromDir,
    baseUrl: opts.baseUrl,
    pathPrefix: opts.pathPrefix || "",
    fetch: opts.fetch || globalThis.fetch,
    token: opts.token,
    downloads: new Map(),
  };
  const keep = Number.isInteger(opts.keep) && opts.keep > 0 ? opts.keep : 5;
  const existingMods = new Map(((opts.existing && opts.existing.mods) || []).map((m) => [m.id, m]));
  const reg = clone(src);
  for (const k of Object.keys(reg)) if (k.startsWith("$comment")) delete reg[k];   // $comment, $comment_services, ...
  if (opts.updated === "src") {
    if (typeof src.updated !== "string") throw new Error('--updated src: the source has no "updated"');
  } else reg.updated = typeof opts.updated === "string" ? opts.updated : (opts.now || new Date()).toISOString().replace(/\.\d{3}Z$/, "Z");

  const mods = [];
  for (let i = 0; i < (reg.mods || []).length; i++) {
    const m = reg.mods[i];
    const w = `mods[${i}](${m && m.id})`;
    if (!isObj(m)) throw new Error(`${w}: must be an object`);
    delete m.$comment;
    if (m.icon) m.icon = fillImage(ctx, m.icon, w + ".icon");
    if (Array.isArray(m.images)) m.images = m.images.map((img, j) => fillImage(ctx, img, `${w}.images[${j}]`));
    const releases = [];
    let tracked = false;
    for (let j = 0; j < (m.releases || []).length; j++) {
      const r = m.releases[j];
      const rw = `${w}.releases[${j}]`;
      if (isObj(r) && r.github) { tracked = true; releases.push(await fillGithubRelease(ctx, r, rw)); }
      else releases.push(fillLocalRelease(ctx, r, rw));
    }
    const merged = [];
    const seen = new Set();
    const old = tracked && existingMods.has(m.id) ? existingMods.get(m.id).releases || [] : [];
    for (const r of [...releases, ...old]) {
      if (!isObj(r) || seen.has(r.version)) continue;
      seen.add(r.version);
      merged.push(r);
    }
    merged.sort((a, b) => (parseSemVer(a.version) && parseSemVer(b.version) ? compareSemVer(b.version, a.version) : 0));
    m.releases = tracked ? merged.slice(0, keep) : merged;
    mods.push(m);
  }
  reg.mods = mods;
  const full = ordered(reg, TOP_ORDER);
  const out = { full, pcvr: forPlatform(full, "pcvr"), quest: forPlatform(full, "quest"), warnings: [] };
  if (opts.validate !== false) {
    for (const [k, r] of [["full", out.full], ["pcvr", out.pcvr], ["quest", out.quest]]) {
      const { errors, warnings } = validateRegistry(r, { allowLoopback: opts.allowLoopback, allowExternalDeps: opts.allowExternalDeps || k !== "full" });
      if (k === "full") out.warnings.push(...warnings);
      if (errors.length) throw new Error(`generated ${k} registry is invalid:\n  ` + errors.join("\n  "));
    }
  }
  return out;
}

function writeAtomic(file, text) {
  const tmp = `${file}.tmp-${process.pid}`;
  writeFileSync(tmp, text);
  renameSync(tmp, file);
}

export const serialize = (reg) => JSON.stringify(reg, null, 2) + "\n";

function parseArgs(argv) {
  const o = { src: "registry.src.json", out: "public", name: "registry", keep: 5, validate: true };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    const val = () => { if (i + 1 >= argv.length) throw new Error(`${a} needs a value`); return argv[++i]; };
    switch (a) {
      case "--src": o.src = val(); break;
      case "--out": o.out = val(); break;
      case "--name": o.name = val(); break;
      case "--keep": o.keep = parseInt(val(), 10); break;
      case "--from-dir": o.fromDir = val(); break;
      case "--base-url": o.baseUrl = val(); break;
      case "--path-prefix": o.pathPrefix = val(); break;
      case "--updated": o.updated = val(); break;
      case "--existing": o.existingFile = val(); break;
      case "--allow-loopback": o.allowLoopback = true; break;
      case "--allow-external-deps": o.allowExternalDeps = true; break;
      case "--no-validate": o.validate = false; break;
      case "--dry-run": o.dryRun = true; break;
      case "-h": case "--help": o.help = true; break;
      default: throw new Error(`unknown argument ${a}`);
    }
  }
  if (!/^[\w.-]+$/.test(o.name)) throw new Error(`bad --name ${o.name}`);
  return o;
}

async function main(argv) {
  let o;
  try { o = parseArgs(argv); } catch (e) { console.error(`fill-registry: ${e.message}`); return 2; }
  if (o.help) { console.log(readFileSync(fileURLToPath(import.meta.url), "utf8").split("\n").slice(1, 26).map((l) => l.replace(/^\/\/ ?/, "")).join("\n")); return 0; }
  const src = JSON.parse(readFileSync(o.src, "utf8"));
  const existingFile = o.existingFile || join(o.out, `${o.name}.json`);
  let existing = null;
  if (existsSync(existingFile)) { try { existing = JSON.parse(readFileSync(existingFile, "utf8")); } catch { existing = null; } }
  const res = await fill(src, { ...o, existing, token: process.env.GITHUB_TOKEN || undefined });
  for (const w of res.warnings) console.log(`warning: ${w}`);
  const files = [[`${o.name}.json`, res.full], [`${o.name}-pcvr.json`, res.pcvr], [`${o.name}-quest.json`, res.quest]];
  if (o.dryRun) { for (const [f, r] of files) console.log(`${f}: ${r.mods.length} mods (dry run, not written)`); return 0; }
  mkdirSync(o.out, { recursive: true });
  for (const [f, r] of files) { writeAtomic(join(o.out, f), serialize(r)); console.log(`wrote ${join(o.out, f)} (${r.mods.length} mods)`); }
  return 0;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  main(process.argv.slice(2)).then((c) => { process.exitCode = c; }, (e) => { console.error(`fill-registry: ${e.message}`); process.exitCode = 1; });
}
