#!/usr/bin/env node
// Generate tests/fixtures/<scenario>/<name>*.json from scenarios/*.src.json with the real registry tool
// (server/scripts/fill-registry.mjs --from-dir tests/fixtures/_artifacts), so the fixtures exercise the same code path
// as the published registry. URLs use the placeholder __BASE__, which tests/fixture_server.py replaces with its own
// http://127.0.0.1:<port> when it serves a .json file; artifacts are served at __BASE__/a/<file>.
//
//   node tests/fixtures-src/gen-fixtures.mjs           (re)write the fixtures
//   node tests/fixtures-src/gen-fixtures.mjs --check   regenerate into a temp dir, compare byte for byte, exit 1 on a difference
import { execFileSync } from "node:child_process";
import { readFileSync, readdirSync, mkdtempSync, rmSync, existsSync, mkdirSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const HERE = dirname(fileURLToPath(import.meta.url));
const REPO = join(HERE, "..", "..");
const FILL = join(REPO, "server", "scripts", "fill-registry.mjs");
const FIX = join(REPO, "tests", "fixtures");
const ART = join(FIX, "_artifacts");
const check = process.argv.includes("--check");
const scenarios = JSON.parse(readFileSync(join(HERE, "scenarios.json"), "utf8")).scenarios;

const outRoot = check ? mkdtempSync(join(tmpdir(), "mmfix-")) : FIX;
let bad = 0;
try {
  for (const s of scenarios) {
    const out = join(outRoot, s.scenario);
    mkdirSync(out, { recursive: true });
    for (const r of s.registries) {
      const args = [FILL, "--src", join(HERE, "scenarios", r.src), "--out", out, "--name", r.name,
        "--from-dir", ART, "--base-url", "__BASE__", "--path-prefix", "a/", "--updated", "src",
        "--existing", join(out, "__none__.json"), "--allow-loopback"];
      if (r.validate === false) args.push("--no-validate");
      execFileSync(process.execPath, args, { stdio: ["ignore", "ignore", "inherit"] });
    }
    if (check) {
      const want = existsSync(join(FIX, s.scenario)) ? readdirSync(join(FIX, s.scenario)).filter((f) => f.endsWith(".json")).sort() : [];
      const got = readdirSync(out).filter((f) => f.endsWith(".json")).sort();
      if (want.join() !== got.join()) { console.log(`DIFFERS: ${s.scenario}: files ${want.join(" ")} vs ${got.join(" ")}`); bad++; continue; }
      for (const f of got) {
        if (!readFileSync(join(out, f)).equals(readFileSync(join(FIX, s.scenario, f)))) { console.log(`DIFFERS: ${s.scenario}/${f}`); bad++; }
      }
    }
  }
} finally {
  if (check) rmSync(outRoot, { recursive: true, force: true });
}
if (check) console.log(bad ? `registries: ${bad} difference(s)` : `registries: ${scenarios.length} scenarios reproduced byte-identical`);
else console.log(`wrote ${scenarios.length} scenarios to ${FIX}`);
process.exitCode = bad ? 1 : 0;
