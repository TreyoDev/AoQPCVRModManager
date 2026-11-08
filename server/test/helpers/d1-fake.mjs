// A D1 binding (prepare/bind/first/all/run, batch) over Node's built-in SQLite (node:sqlite, Node 22.5+), with the
// real migrations applied. Good enough to run the Worker's SQL unchanged in plain `node --test`.
import { DatabaseSync } from "node:sqlite";
import { readFileSync, readdirSync } from "node:fs";

const MIGRATIONS = new URL("../../migrations/", import.meta.url);

export function fakeD1() {
  const db = new DatabaseSync(":memory:");
  for (const f of readdirSync(MIGRATIONS).filter((f) => f.endsWith(".sql")).sort()) db.exec(readFileSync(new URL(f, MIGRATIONS), "utf8"));
  const norm = (a) => (a === undefined ? null : typeof a === "boolean" ? (a ? 1 : 0) : a);
  class Stmt {
    constructor(sql, args = []) { this.sql = sql; this.args = args; }
    bind(...args) { return new Stmt(this.sql, args.map(norm)); }
    _exec() {
      const s = db.prepare(this.sql);
      return /^\s*(SELECT|WITH)/i.test(this.sql) ? { rows: s.all(...this.args) } : { info: s.run(...this.args) };
    }
    async first(col) {
      const r = this._exec().rows || [];
      if (!r.length) return null;
      return col ? r[0][col] : { ...r[0] };
    }
    async all() { return { results: (this._exec().rows || []).map((r) => ({ ...r })), success: true }; }
    async run() { const x = this._exec(); return { success: true, meta: { changes: x.info ? Number(x.info.changes) : 0 } }; }
  }
  return {
    raw: db,
    prepare: (sql) => new Stmt(sql),
    async batch(stmts) {
      db.exec("BEGIN");
      try {
        const out = [];
        for (const s of stmts) {      // synchronous: no other query can interleave with the transaction
          const x = s._exec();
          out.push(x.rows ? { results: x.rows.map((r) => ({ ...r })), success: true } : { success: true, meta: { changes: Number(x.info.changes) } });
        }
        db.exec("COMMIT");
        return out;
      } catch (e) { db.exec("ROLLBACK"); throw e; }
    },
  };
}
