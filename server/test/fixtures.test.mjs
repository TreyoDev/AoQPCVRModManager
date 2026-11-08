// The checked-in test fixtures (tests/fixtures/) are exactly what fill-registry.mjs --from-dir produces from
// tests/fixtures-src/scenarios/*.src.json and tests/fixtures/_artifacts/ (hashes, sizes, URLs: byte-identical).
import test from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { existsSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";

const REPO = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const GEN = join(REPO, "tests", "fixtures-src", "gen-fixtures.mjs");

test("fixtures reproduce byte-identical", { skip: !existsSync(join(REPO, "tests", "fixtures", "_artifacts")) && "no fixture artifacts" }, () => {
  const out = execFileSync(process.execPath, [GEN, "--check"], { encoding: "utf8" });
  assert.match(out, /reproduced byte-identical/);
});
