// GET /stats       the aggregated numbers as JSON (token: "Authorization: Bearer <STATS_TOKEN>" or ?token=<STATS_TOKEN>)
// GET /stats/view  a small HTML page that asks for the token and shows /stats as tables
//
// STATS_TOKEN is a Worker secret (`npx wrangler secret put STATS_TOKEN`). Without it both routes answer 404.
// Only aggregates are returned: install ids never leave the database.
import { utcDay } from "./downloads.js";

const NO_STORE = { "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff", "X-Robots-Tag": "noindex", "Referrer-Policy": "no-referrer" };
const BREAKDOWNS = ["manager", "channel", "game_build", "headset", "runtime", "os", "bepinex"];   // fixed column names

function plain(status, body, extra = {}) {
  return new Response(body + "\n", { status, headers: { "Content-Type": "text/plain; charset=utf-8", ...NO_STORE, ...extra } });
}

function sameBytes(a, b) {
  const enc = new TextEncoder();
  const x = enc.encode(a), y = enc.encode(b);
  let diff = x.length ^ y.length;
  for (let i = 0; i < Math.max(x.length, y.length); i++) diff |= (x[i] ?? 0) ^ (y[i] ?? 0);
  return diff === 0;
}

export function authorized(request, url, env) {
  if (!env.STATS_TOKEN) return false;
  const h = request.headers.get("Authorization") || "";
  const got = h.startsWith("Bearer ") ? h.slice(7) : url.searchParams.get("token") || "";
  return got !== "" && sameBytes(got, String(env.STATS_TOKEN));
}

const daysAgo = (now, n) => utcDay(new Date(now.getTime() - n * 86400_000));
const all = async (db, sql, ...args) => (await db.prepare(sql).bind(...args).all()).results || [];
const one = async (db, sql, ...args) => (await db.prepare(sql).bind(...args).first()) || {};

export async function collect(db, now = new Date()) {
  const today = utcDay(now), d7 = daysAgo(now, 6), d30 = daysAgo(now, 29);
  const out = { generated: now.toISOString().replace(/\.\d{3}Z$/, "Z"), window: { from30: d30, today } };

  // downloads (anonymous counter)
  const total = await one(db, "SELECT COALESCE(SUM(count), 0) AS n FROM downloads");
  const last30 = await one(db, "SELECT COALESCE(SUM(count), 0) AS n FROM downloads WHERE day >= ?1", d30);
  const byVer = await all(db, "SELECT mod_id, version, SUM(count) AS n FROM downloads GROUP BY mod_id, version");
  const byMod30 = await all(db, "SELECT mod_id, SUM(count) AS n FROM downloads WHERE day >= ?1 GROUP BY mod_id", d30);
  const mods = new Map();
  for (const r of byVer) {
    const m = mods.get(r.mod_id) || { id: r.mod_id, total: 0, last30d: 0, versions: {} };
    m.total += r.n; m.versions[r.version] = r.n;
    mods.set(r.mod_id, m);
  }
  for (const r of byMod30) if (mods.has(r.mod_id)) mods.get(r.mod_id).last30d = r.n;
  out.downloads = {
    total: total.n || 0,
    last30d: last30.n || 0,
    byMod: [...mods.values()].sort((a, b) => b.total - a.total || a.id.localeCompare(b.id)),
    byReason: Object.fromEntries((await all(db, "SELECT reason, SUM(count) AS n FROM downloads GROUP BY reason ORDER BY n DESC")).map((r) => [r.reason, r.n])),
    byPlatform: Object.fromEntries((await all(db, "SELECT platform, SUM(count) AS n FROM downloads GROUP BY platform ORDER BY n DESC")).map((r) => [r.platform, r.n])),
    byDay: await all(db, "SELECT day, SUM(count) AS n FROM downloads WHERE day >= ?1 GROUP BY day ORDER BY day", d30),
  };

  // usage stats (opt-out)
  const ins = { total: (await one(db, "SELECT COUNT(*) AS n FROM installs")).n || 0 };
  ins.active1d = (await one(db, "SELECT COUNT(*) AS n FROM active_days WHERE day = ?1", today)).n || 0;
  ins.active7d = (await one(db, "SELECT COUNT(DISTINCT install_id) AS n FROM active_days WHERE day >= ?1", d7)).n || 0;
  ins.active30d = (await one(db, "SELECT COUNT(DISTINCT install_id) AS n FROM active_days WHERE day >= ?1", d30)).n || 0;
  ins.newByDay = await all(db, "SELECT first_day AS day, COUNT(*) AS n FROM installs WHERE first_day >= ?1 GROUP BY first_day ORDER BY first_day", d30);
  ins.activeByDay = await all(db, "SELECT day, COUNT(*) AS n FROM active_days WHERE day >= ?1 GROUP BY day ORDER BY day", d30);
  ins.note = "breakdowns and mods: installs seen in the last 30 days";
  for (const col of BREAKDOWNS) {
    const rows = await all(db, `SELECT ${col} AS v, COUNT(*) AS n FROM installs WHERE last_day >= ?1 GROUP BY ${col} ORDER BY n DESC LIMIT 50`, d30);
    ins[col.replace(/_(\w)/g, (_, c) => c.toUpperCase())] = Object.fromEntries(rows.map((r) => [r.v === null ? "(unknown)" : String(r.v), r.n]));
  }
  ins.gameHashes = await all(db, "SELECT game_build AS build, game_hash AS hash, COUNT(*) AS n FROM installs WHERE last_day >= ?1 AND game_hash IS NOT NULL GROUP BY game_build, game_hash ORDER BY n DESC LIMIT 50", d30);
  const im = await all(db,
    "SELECT m.mod_id AS id, m.version AS version, SUM(m.enabled) AS enabled, COUNT(*) AS n FROM install_mods m JOIN installs i ON i.install_id = m.install_id " +
    "WHERE i.last_day >= ?1 GROUP BY m.mod_id, m.version", d30);
  const im2 = new Map();
  for (const r of im) {
    const m = im2.get(r.id) || { id: r.id, installs: 0, enabled: 0, versions: {} };
    m.installs += r.n; m.enabled += r.enabled || 0; m.versions[r.version] = r.n;
    im2.set(r.id, m);
  }
  ins.mods = [...im2.values()].sort((a, b) => b.installs - a.installs || a.id.localeCompare(b.id));
  out.usage = ins;
  return out;
}

export async function handleStats(request, env, url, method) {
  if (!env.STATS_TOKEN) return plain(404, "not found");
  if (method !== "GET" && method !== "HEAD") return plain(405, "method not allowed", { Allow: "GET, HEAD" });
  if (!authorized(request, url, env)) return plain(401, "token required", { "WWW-Authenticate": "Bearer" });
  if (!env.DB) return plain(503, "no database bound");
  let body;
  try { body = JSON.stringify(await collect(env.DB), null, 2); }
  catch (e) { return plain(500, "query failed"); }
  return new Response(method === "HEAD" ? null : body + "\n", { status: 200, headers: { "Content-Type": "application/json; charset=utf-8", ...NO_STORE } });
}

// Everything the page shows comes from /stats and is inserted with textContent only (reported strings such as the
// headset name are client-supplied).
const PAGE = `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex"><title>AoQ Mod Manager stats</title>
<style>
body{font:14px/1.4 system-ui,sans-serif;margin:24px;max-width:1100px;color:#222;background:#fafafa}
h1{font-size:20px}h2{font-size:16px;margin:24px 0 6px}section{display:inline-block;vertical-align:top;margin:0 24px 12px 0}
table{border-collapse:collapse;background:#fff}td,th{border:1px solid #ddd;padding:3px 8px;text-align:left}td.n{text-align:right}
.big{display:inline-block;margin:0 18px 8px 0;padding:8px 12px;background:#fff;border:1px solid #ddd}.big b{display:block;font-size:20px}
#err{color:#b00}form{margin-bottom:16px}
</style></head><body>
<h1>AoQ Mod Manager stats</h1>
<form id="f"><input id="t" type="password" placeholder="stats token" autocomplete="off" size="40"> <button>Show</button> <span id="err"></span></form>
<div id="out"></div>
<script>
(function(){
var out=document.getElementById('out'),err=document.getElementById('err'),inp=document.getElementById('t');
var q=new URLSearchParams(location.search);
inp.value=q.get('token')||sessionStorage.getItem('aoqStatsToken')||'';
if(q.get('token'))history.replaceState(null,'',location.pathname);
function el(tag,txt,cls){var e=document.createElement(tag);if(txt!==undefined)e.textContent=String(txt);if(cls)e.className=cls;return e;}
function big(label,v){var d=el('div',undefined,'big');d.appendChild(el('b',v));d.appendChild(document.createTextNode(label));out.appendChild(d);}
function table(title,head,rows){var s=el('section');s.appendChild(el('h2',title));var t=el('table'),tr=el('tr');
head.forEach(function(h){tr.appendChild(el('th',h));});t.appendChild(tr);
rows.forEach(function(r){var tr=el('tr');r.forEach(function(c){tr.appendChild(el('td',c,typeof c==='number'?'n':''));});t.appendChild(tr);});
if(!rows.length){var e=el('tr');e.appendChild(el('td','none'));t.appendChild(e);}s.appendChild(t);out.appendChild(s);}
function obj(title,o){table(title,['value','installs'],Object.keys(o||{}).map(function(k){return [k,o[k]];}));}
function vers(v){return Object.keys(v||{}).map(function(k){return k+': '+v[k];}).join(', ');}
function show(s){out.textContent='';var d=s.downloads,u=s.usage;
big('downloads (all time)',d.total);big('downloads (30 days)',d.last30d);big('installs reporting (all time)',u.total);
big('active today',u.active1d);big('active 7 days',u.active7d);big('active 30 days',u.active30d);
table('Downloads per mod',['mod','total','30 days','per version'],d.byMod.map(function(m){return [m.id,m.total,m.last30d,vers(m.versions)];}));
table('Downloads per day (30 days)',['day','downloads'],d.byDay.map(function(r){return [r.day,r.n];}));
obj('Download reason',d.byReason);
table('Installed registry mods (30 days)',['mod','installs','enabled','per version'],u.mods.map(function(m){return [m.id,m.installs,m.enabled,vers(m.versions)];}));
obj('Update channel',u.channel);obj('Mod Manager',u.manager);obj('Game build',u.gameBuild);obj('Headset',u.headset);
obj('Runtime',u.runtime);obj('OS',u.os);obj('BepInEx',u.bepinex);
table('Game builds by hash',['build','hash','installs'],u.gameHashes.map(function(r){return [r.build||'(unknown)',r.hash,r.n];}));
table('New installs per day',['day','installs'],u.newByDay.map(function(r){return [r.day,r.n];}));
out.appendChild(el('p','Generated '+s.generated+'. '+u.note+'.'));}
function load(){err.textContent='';var tok=inp.value.trim();if(!tok)return;sessionStorage.setItem('aoqStatsToken',tok);
fetch('/stats',{headers:{Authorization:'Bearer '+tok},cache:'no-store'}).then(function(r){
if(!r.ok)throw new Error(r.status===401?'wrong token':'HTTP '+r.status);return r.json();}).then(show).catch(function(e){err.textContent=e.message;});}
document.getElementById('f').addEventListener('submit',function(e){e.preventDefault();load();});
load();
})();
</script></body></html>
`;

export function handleStatsPage(env, method) {
  if (!env.STATS_TOKEN) return plain(404, "not found");
  if (method !== "GET" && method !== "HEAD") return plain(405, "method not allowed", { Allow: "GET, HEAD" });
  return new Response(method === "HEAD" ? null : PAGE, {
    status: 200,
    headers: {
      "Content-Type": "text/html; charset=utf-8", ...NO_STORE,
      "Content-Security-Policy": "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
    },
  });
}
