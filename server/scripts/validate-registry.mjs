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
import { validateRegistry } from "../src/validate.js";

// The checks themselves live in src/validate.js (shared with the Worker).
export * from "../src/validate.js";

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
