#!/usr/bin/env node
// Validate AoQ Mod Manager registry files (schema v1, DESIGN.md §6.2).
//
//   node scripts/validate-registry.mjs [--allow-loopback] [--allow-external-deps] <registry.json> [...]
//
// Checks: schema, required fields, https-only URLs (no userinfo, no IP literals), sha256 format, unique mod ids,
// SemVer versions (newest first, no duplicates), SemVer ranges, channels, platforms and artifact kinds, install paths
// (no "..", absolute paths or drive letters; extension allowlist), and that dependency ids exist in the registry.
// Exit code 0 = valid, 1 = errors (printed one per line), 2 = usage/IO error.
//
// --allow-loopback: test fixtures only. Accepts http://127.0.0.1|localhost|[::1]:<port> and the fixture placeholder
// "__BASE__/" (replaced by the fixture server with its own http://127.0.0.1:<port>).
// --allow-external-deps: dependency ids may point outside this registry (e.g. a source that relies on another one).

import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

export const SCHEMA_VERSION = 1;
export const FIXTURE_BASE = "__BASE__";

const SEMVER_RE =
  /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*))*))?(?:\+([0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?$/;
const SHA256_RE = /^[0-9a-f]{64}$/;
const PRE_ID = "(?:0|[1-9]\\d*|\\d*[a-zA-Z-][0-9a-zA-Z-]*)";
const XR = "(?:\\*|x|X|0|[1-9]\\d*)";
const PARTIAL_RE = new RegExp(
  `^[vV]?${XR}(?:\\.${XR}(?:\\.${XR}(?:-${PRE_ID}(?:\\.${PRE_ID})*)?(?:\\+[0-9a-zA-Z-]+(?:\\.[0-9a-zA-Z-]+)*)?)?)?$`,
);

export const KINDS = {
  plugin: "pcvr",
  patcher: "pcvr",
  manager: "pcvr",
  asset: "pcvr",
  "quest-mod": "quest",
  "quest-modloader": "quest",
};
export const PLATFORMS = ["pcvr", "quest"];
export const CHANNELS = ["stable", "beta"];
export const SERVICE_KEYS = ["download", "telemetry"];
export const EXTENSIONS = [".dll", ".png", ".jpg", ".json", ".txt", ".md", ".bundle", ".assetbundle", ".so", ".cfg"];
const LINK_KEYS = ["github", "homepage", "issues", "discord"];

// ---------- SemVer ----------
export function parseSemVer(s) {
  if (typeof s !== "string") return null;
  const m = SEMVER_RE.exec(s);
  if (!m) return null;
  return { major: +m[1], minor: +m[2], patch: +m[3], pre: m[4] ? m[4].split(".") : [], build: m[5] || null };
}

function cmpIdent(a, b) {
  const an = /^\d+$/.test(a), bn = /^\d+$/.test(b);
  if (an && bn) return a.length !== b.length ? (a.length < b.length ? -1 : 1) : a < b ? -1 : a > b ? 1 : 0;
  if (an) return -1;
  if (bn) return 1;
  return a < b ? -1 : a > b ? 1 : 0;
}

export function compareSemVer(x, y) {
  const a = typeof x === "string" ? parseSemVer(x) : x;
  const b = typeof y === "string" ? parseSemVer(y) : y;
  if (!a || !b) throw new Error(`not a SemVer: ${!a ? x : y}`);
  for (const k of ["major", "minor", "patch"]) if (a[k] !== b[k]) return a[k] < b[k] ? -1 : 1;
  if (!a.pre.length || !b.pre.length) return a.pre.length === b.pre.length ? 0 : a.pre.length ? -1 : 1;
  for (let i = 0; i < Math.max(a.pre.length, b.pre.length); i++) {
    if (i >= a.pre.length) return -1;
    if (i >= b.pre.length) return 1;
    const c = cmpIdent(a.pre[i], b.pre[i]);
    if (c) return c;
  }
  return 0;
}

/** Syntax check of a version range (same grammar as Shared/SemVer.cs SemVerRange). */
export function isValidRange(r) {
  if (typeof r !== "string") return false;
  if (r.trim() === "") return true;
  for (const set of r.split("||")) {
    const norm = set.trim().replace(/(>=|<=|>|<|=|\^|~)\s+/g, "$1");
    if (norm === "") return false;
    for (const tok of norm.split(/\s+/)) {
      const m = /^(>=|<=|>|<|=|\^|~)?(.*)$/.exec(tok);
      if (!PARTIAL_RE.test(m[2])) return false;
    }
  }
  return true;
}

// ---------- URLs and paths ----------
function isIpLiteral(host) {
  return /^\[.*\]$/.test(host) || /^\d{1,3}(\.\d{1,3}){3}$/.test(host) || /^\d+$/.test(host) || /^0x[0-9a-f]+$/i.test(host);
}
const LOOPBACK = new Set(["127.0.0.1", "localhost", "[::1]"]);

/** Returns null if the URL is acceptable, else a reason. */
export function urlProblem(u, opts = {}) {
  if (typeof u !== "string" || u === "") return "missing URL";
  let s = u;
  if (opts.allowLoopback && s.startsWith(FIXTURE_BASE + "/")) s = "http://127.0.0.1:18700" + s.slice(FIXTURE_BASE.length);
  let url;
  try { url = new URL(s); } catch { return `not a URL: ${u}`; }
  if (url.username || url.password) return `URL with userinfo: ${u}`;
  if (/[\s\\]/.test(s)) return `URL with whitespace or backslash: ${u}`;
  const host = url.hostname.toLowerCase();
  if (opts.allowLoopback && url.protocol === "http:" && LOOPBACK.has(host) && url.port) return null;
  if (url.protocol !== "https:") return `not https: ${u}`;
  if (!host || isIpLiteral(host)) return `IP literal host: ${u}`;
  return null;
}

/** Returns null if the install path is acceptable, else a reason. `isFile` applies the extension allowlist. */
export function pathProblem(p, { isFile = true, allowEmpty = false } = {}) {
  if (p === undefined || p === null || p === "") return allowEmpty ? null : "missing path";
  if (typeof p !== "string") return "path is not a string";
  if (p.includes("\\")) return `backslash in path: ${p}`;
  if (p.startsWith("/") || /^[a-zA-Z]:/.test(p) || p.startsWith("~")) return `absolute path: ${p}`;
  if (/[\x00-\x1f:*?"<>|]/.test(p)) return `invalid character in path: ${p}`;
  const parts = (isFile ? p : p.replace(/\/$/, "")).split("/");
  if (parts.some((x) => x === ".." || x === ".")) return `"." or ".." in path: ${p}`;
  if (parts.some((x) => x === "")) return `empty segment in path: ${p}`;
  if (isFile) {
    const name = parts[parts.length - 1];
    if (!name) return `path names no file: ${p}`;
    const dot = name.lastIndexOf(".");
    const ext = dot > 0 ? name.slice(dot).toLowerCase() : "";
    if (!EXTENSIONS.includes(ext)) return `extension not allowed: ${p}`;
  }
  return null;
}

function isIsoTime(s) {
  return typeof s === "string" && /^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2}))?$/.test(s) && !isNaN(Date.parse(s));
}
const isStr = (s) => typeof s === "string" && s.trim() !== "";
const isObj = (o) => o !== null && typeof o === "object" && !Array.isArray(o);

// ---------- validator ----------
/**
 * Validate a parsed registry. Returns { errors: string[], warnings: string[] }.
 * opts: allowLoopback, allowExternalDeps, maxSchema (default 1).
 */
export function validateRegistry(reg, opts = {}) {
  const errors = [], warnings = [];
  const err = (where, msg) => errors.push(`${where}: ${msg}`);
  const warn = (where, msg) => warnings.push(`${where}: ${msg}`);
  const checkUrl = (where, u) => { const p = urlProblem(u, opts); if (p) err(where, p); };
  const checkImage = (where, img) => {
    if (!isObj(img)) return err(where, "image must be an object { url, sha256? }");
    checkUrl(where + ".url", img.url);
    if (img.sha256 !== undefined && !SHA256_RE.test(img.sha256)) err(where + ".sha256", "must be 64 lowercase hex characters");
  };

  if (!isObj(reg)) return { errors: ["registry: top level must be an object"], warnings };
  const maxSchema = opts.maxSchema ?? SCHEMA_VERSION;
  if (!Number.isInteger(reg.schema) || reg.schema < 1) err("schema", "must be a positive integer");
  else if (reg.schema > maxSchema) err("schema", `${reg.schema} is newer than this validator knows (${maxSchema})`);
  if (!isStr(reg.id)) err("id", "required string");
  else if (!/^[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}$/.test(reg.id)) err("id", `invalid source id "${reg.id}"`);
  if (!isStr(reg.name)) err("name", "required string");
  if (reg.homepage !== undefined) checkUrl("homepage", reg.homepage);
  if (!isIsoTime(reg.updated)) err("updated", "required ISO time");
  if (reg.services !== undefined) {
    // optional server features of this source (download counter, usage stats), see docs/REGISTRY.md "services".
    // A path ("/dl/...") is resolved against the list's own URL; an absolute URL must be https (the Mod Manager also
    // requires it to be on the same host as the list and ignores it otherwise).
    if (!isObj(reg.services)) err("services", "must be an object");
    else for (const [k, v] of Object.entries(reg.services)) {
      const w = "services." + k;
      if (!SERVICE_KEYS.includes(k)) { warn(w, `unknown service "${k}" (ignored by clients)`); continue; }
      if (!isStr(v)) { err(w, "must be a string"); continue; }
      if (k === "download" && !(v.includes("{id}") && v.includes("{version}"))) err(w, "needs the {id} and {version} placeholders");
      const filled = v.replace(/\{(id|version|platform|n|reason)\}/g, "x");
      if (/[{}]/.test(filled)) err(w, "unknown placeholder (allowed: {id} {version} {platform} {n} {reason})");
      else if (filled.startsWith("/")) { if (filled.startsWith("//") || /[\s\\]/.test(filled)) err(w, `bad path: ${v}`); }
      else checkUrl(w, filled);
    }
  }

  const buildIds = new Set();
  if (reg.gameBuilds !== undefined) {
    if (!Array.isArray(reg.gameBuilds)) err("gameBuilds", "must be an array");
    else reg.gameBuilds.forEach((b, i) => {
      const w = `gameBuilds[${i}]`;
      if (!isObj(b)) return err(w, "must be an object");
      if (!isStr(b.id)) err(w + ".id", "required string");
      else if (buildIds.has(b.id)) err(w + ".id", `duplicate game build id "${b.id}"`);
      else buildIds.add(b.id);
      if (!PLATFORMS.includes(b.platform)) err(w + ".platform", `must be one of ${PLATFORMS.join(", ")}`);
      if (b.match !== undefined) {
        if (!isObj(b.match)) err(w + ".match", "must be an object");
        else for (const k of ["assemblySha256", "libil2cppSha256"]) {
          const a = b.match[k];
          if (a === undefined) continue;
          if (!Array.isArray(a)) err(`${w}.match.${k}`, "must be an array");
          else a.forEach((h, j) => { if (!SHA256_RE.test(h)) err(`${w}.match.${k}[${j}]`, "must be 64 lowercase hex characters"); });
        }
        for (const k of ["hasType", "lacksType"]) {
          const a = b.match[k];
          if (a !== undefined && (!Array.isArray(a) || a.some((t) => !isStr(t)))) err(`${w}.match.${k}`, "must be an array of type names");
        }
      }
    });
  }

  if (!Array.isArray(reg.mods)) { err("mods", "required array"); return { errors, warnings }; }
  const ids = new Map();
  reg.mods.forEach((m, i) => {
    const w = `mods[${i}]`;
    if (!isObj(m)) return err(w, "must be an object");
    if (!isStr(m.id)) err(w + ".id", "required string");
    else if (ids.has(m.id)) err(w + ".id", `duplicate mod id "${m.id}" (also mods[${ids.get(m.id)}])`);
    else ids.set(m.id, i);
  });
  const known = new Set(ids.keys());

  reg.mods.forEach((m, i) => {
    if (!isObj(m)) return;
    const w = `mods[${i}](${m.id})`;
    if (!isStr(m.name)) err(w + ".name", "required string");
    if (!isStr(m.summary)) err(w + ".summary", "required string");
    else if (m.summary.length > 160) err(w + ".summary", `longer than 160 characters (${m.summary.length})`);
    if (m.description !== undefined && typeof m.description !== "string") err(w + ".description", "must be a string");
    if (!Array.isArray(m.authors) || !m.authors.length || m.authors.some((a) => !isStr(a))) err(w + ".authors", "required non-empty array of strings");
    if (m.tags !== undefined && (!Array.isArray(m.tags) || m.tags.some((t) => !isStr(t)))) err(w + ".tags", "must be an array of strings");
    if (m.links !== undefined) {
      if (!isObj(m.links)) err(w + ".links", "must be an object");
      else for (const [k, v] of Object.entries(m.links)) {
        if (!LINK_KEYS.includes(k)) warn(w + ".links", `unknown link "${k}"`);
        checkUrl(`${w}.links.${k}`, v);
      }
    }
    if (m.icon !== undefined) checkImage(w + ".icon", m.icon);
    if (m.images !== undefined) {
      if (!Array.isArray(m.images)) err(w + ".images", "must be an array");
      else m.images.forEach((img, j) => checkImage(`${w}.images[${j}]`, img));
    }
    if (m.private !== undefined && typeof m.private !== "boolean") err(w + ".private", "must be a boolean");
    if (m.deprecated !== undefined && (!isObj(m.deprecated) || !isStr(m.deprecated.message))) err(w + ".deprecated", "must be { message, replacedBy? }");

    if (!Array.isArray(m.releases) || !m.releases.length) return err(w + ".releases", "required non-empty array");
    let prev = null;
    const seen = new Set();
    m.releases.forEach((r, j) => {
      const rw = `${w}.releases[${j}]`;
      if (!isObj(r)) return err(rw, "must be an object");
      const v = parseSemVer(r.version);
      if (!v) err(rw + ".version", `not a SemVer: ${JSON.stringify(r.version)}`);
      else {
        if (seen.has(r.version)) err(rw + ".version", `duplicate version ${r.version}`);
        seen.add(r.version);
        if (prev && compareSemVer(v, prev) >= 0) err(rw + ".version", `releases must be newest first (${r.version} after ${prev.raw})`);
        prev = { ...v, raw: r.version };
      }
      if (r.date !== undefined && !isIsoTime(r.date)) err(rw + ".date", "must be an ISO date");
      if (r.channel !== undefined && !CHANNELS.includes(r.channel)) err(rw + ".channel", `must be one of ${CHANNELS.join(", ")}`);
      else if (v && v.pre.length && r.channel !== "beta") warn(rw + ".channel", `${r.version} is a prerelease version: clients treat it as beta whatever the channel says`);
      if (r.changelog !== undefined && typeof r.changelog !== "string") err(rw + ".changelog", "must be a string");
      if (r.requires !== undefined) {
        if (!isObj(r.requires)) err(rw + ".requires", "must be an object");
        else for (const [k, range] of Object.entries(r.requires)) {
          if (!["manager", "bepinex"].includes(k)) warn(rw + ".requires", `unknown requirement "${k}"`);
          if (!isValidRange(range)) err(`${rw}.requires.${k}`, `invalid version range ${JSON.stringify(range)}`);
        }
      }
      if (!isObj(r.platforms) || !Object.keys(r.platforms).length) return err(rw + ".platforms", "required object keyed by platform");
      for (const [plat, pr] of Object.entries(r.platforms)) {
        const pw = `${rw}.platforms.${plat}`;
        if (!PLATFORMS.includes(plat)) { err(pw, `unknown platform (use ${PLATFORMS.join(", ")})`); continue; }
        if (!isObj(pr)) { err(pw, "must be an object"); continue; }
        if (!Array.isArray(pr.games) || !pr.games.length || pr.games.some((g) => !isStr(g))) err(pw + ".games", 'required array of build id globs (["*"] = any)');
        else for (const g of pr.games) if (!g.includes("*") && buildIds.size && !buildIds.has(g)) warn(pw + ".games", `"${g}" is not a known game build id`);
        if (pr.installDir !== undefined) {
          const p = pathProblem(pr.installDir, { isFile: false });
          if (p || pr.installDir.includes("/")) err(pw + ".installDir", p || "must be a single folder name");
        }
        for (const [key, list, needVersion] of [["dependencies", pr.dependencies, true], ["conflicts", pr.conflicts, false]]) {
          if (list === undefined) continue;
          if (!Array.isArray(list)) { err(`${pw}.${key}`, "must be an array"); continue; }
          list.forEach((d, k) => {
            const dw = `${pw}.${key}[${k}]`;
            if (!isObj(d) || !isStr(d.id)) return err(dw, "must be { id, version? }");
            if (needVersion && d.version === undefined) err(dw + ".version", "required range");
            if (d.version !== undefined && !isValidRange(d.version)) err(dw + ".version", `invalid version range ${JSON.stringify(d.version)}`);
            if (key === "dependencies") {
              if (d.id === m.id) err(dw + ".id", "a mod cannot depend on itself");
              else if (!known.has(d.id)) {
                if (d.optional || opts.allowExternalDeps) warn(dw + ".id", `"${d.id}" is not in this registry`);
                else err(dw + ".id", `unknown dependency id "${d.id}" (not in this registry)`);
              }
              if (d.optional !== undefined && typeof d.optional !== "boolean") err(dw + ".optional", "must be a boolean");
            }
          });
        }
        if (!Array.isArray(pr.artifacts) || !pr.artifacts.length) { err(pw + ".artifacts", "required non-empty array"); continue; }
        pr.artifacts.forEach((a, k) => {
          const aw = `${pw}.artifacts[${k}]`;
          if (!isObj(a)) return err(aw, "must be an object");
          if (!(a.kind in KINDS)) err(aw + ".kind", `unknown kind "${a.kind}"`);
          else if (KINDS[a.kind] !== plat) err(aw + ".kind", `kind "${a.kind}" is not a ${plat} artifact`);
          const mode = a.installMode ?? "auto";
          if (!["auto", "manual"].includes(mode)) err(aw + ".installMode", "must be auto or manual");
          if (a.kind === "quest-modloader" && mode !== "manual") err(aw + ".installMode", "quest-modloader must be manual");
          if (mode === "manual" && !isStr(a.instructions)) warn(aw + ".instructions", "manual install without instructions");
          checkUrl(aw + ".url", a.url);
          if (!SHA256_RE.test(a.sha256 ?? "")) err(aw + ".sha256", "required, 64 lowercase hex characters");
          if (!Number.isInteger(a.size) || a.size <= 0) err(aw + ".size", "required positive integer (bytes)");
          const fmt = a.format ?? "file";
          if (!["file", "zip"].includes(fmt)) err(aw + ".format", "must be file or zip");
          if (fmt === "file") {
            if (mode === "auto") { const p = pathProblem(a.path, { isFile: true }); if (p) err(aw + ".path", p); }
            if (/\.cfg$/i.test(a.path ?? "")) warn(aw + ".path", ".cfg files are only written to config/ and only if missing");
          } else {
            if (a.strip !== undefined) { const p = pathProblem(a.strip, { isFile: false }); if (p) err(aw + ".strip", p); }
            if (a.path !== undefined) { const p = pathProblem(a.path, { isFile: false, allowEmpty: true }); if (p) err(aw + ".path", p); }
          }
          for (const t of ["file", "asset", "route"]) if (a[t] !== undefined) err(aw + "." + t, `template field "${t}" left in a generated registry (run fill-registry.mjs)`);
        });
      }
      for (const t of ["github", "track", "assets"]) if (r[t] !== undefined) err(rw + "." + t, `template field "${t}" left in a generated registry (run fill-registry.mjs)`);
    });
  });
  return { errors, warnings };
}

// ---------- CLI ----------
function main(argv) {
  const opts = { allowLoopback: false, allowExternalDeps: false };
  const files = [];
  for (const a of argv) {
    if (a === "--allow-loopback") opts.allowLoopback = true;
    else if (a === "--allow-external-deps") opts.allowExternalDeps = true;
    else if (a === "-h" || a === "--help") { console.log("usage: validate-registry.mjs [--allow-loopback] [--allow-external-deps] <registry.json> [...]"); return 0; }
    else files.push(a);
  }
  if (!files.length) { console.error("usage: validate-registry.mjs [--allow-loopback] [--allow-external-deps] <registry.json> [...]"); return 2; }
  let bad = 0;
  for (const f of files) {
    let reg;
    try { reg = JSON.parse(readFileSync(f, "utf8")); } catch (e) { console.error(`${f}: ${e.message}`); return 2; }
    const { errors, warnings } = validateRegistry(reg, opts);
    for (const w of warnings) console.log(`${f}: warning: ${w}`);
    for (const e of errors) console.log(`${f}: error: ${e}`);
    console.log(`${f}: ${errors.length ? "INVALID" : "ok"} (${(reg.mods || []).length} mods, ${errors.length} error(s), ${warnings.length} warning(s))`);
    if (errors.length) bad++;
  }
  return bad ? 1 : 0;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) process.exitCode = main(process.argv.slice(2));
