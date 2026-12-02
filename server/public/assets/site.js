// Public mod list: reads /registry.json (the same list the Mod Manager uses) and lets people search, filter and
// download by hand. Registry text is only ever written with textContent, never as HTML.
"use strict";

const PLAT = { pcvr: "PC VR", quest: "Quest" };
const KIND_HELP = {
  plugin: "PC VR: put it in BepInEx/plugins/<mod name>/", patcher: "PC VR: put it in BepInEx/patchers/<mod name>/",
  asset: "PC VR: put it next to the mod's DLL", manager: "PC VR: put it in BepInEx/plugins/AoQModManager/",
  "quest-mod": "Quest: copy it to /sdcard/DCIM/AoQMods/mods/", "quest-modloader": "Quest: follow the mod loader's install guide",
};
let reg = null;
const filter = { q: "", plat: "", tag: "", beta: false, sort: "name" };

function h(tag, props, ...kids) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (v === undefined || v === null || v === false) continue;
    if (k === "class") el.className = v;
    else if (k.startsWith("on")) el.addEventListener(k.slice(2), v);
    else el.setAttribute(k, v === true ? "" : v);
  }
  for (const kid of kids.flat()) if (kid !== null && kid !== undefined && kid !== false) el.append(kid.nodeType ? kid : document.createTextNode(String(kid)));
  return el;
}
const $ = (id) => document.getElementById(id);
const strip = (s) => String(s || "").replace(/<[^>]*>/g, "");            // registry rich text -> plain text
const isBeta = (r) => r.channel === "beta" || /-/.test(String(r.version).split("+")[0]);
const safeUrl = (u) => (typeof u === "string" && /^https:\/\//i.test(u) ? u : null);
const fmtSize = (n) => (n >= 1048576 ? (n / 1048576).toFixed(1) + " MB" : n >= 1024 ? Math.round(n / 1024) + " KB" : n + " B");

function releasesOf(mod) {
  return (mod.releases || []).filter((r) => (filter.beta || !isBeta(r)) && (!filter.plat || (r.platforms && r.platforms[filter.plat])));
}
const platformsOf = (mod) => [...new Set((mod.releases || []).flatMap((r) => Object.keys(r.platforms || {})))].filter((p) => PLAT[p]);
const dlUrl = (mod, rel, plat, n, art) => (reg.services && reg.services.download ? `/dl/${encodeURIComponent(mod.id)}/${encodeURIComponent(rel.version)}/${plat}/${n}` : art.url);

function icon(mod) {
  const u = mod.icon && safeUrl(mod.icon.url);
  return u ? h("img", { class: "icon", src: u, alt: "", loading: "lazy", referrerpolicy: "no-referrer" }) : h("div", { class: "icon", "aria-hidden": "true" }, (mod.name || "?").trim().charAt(0).toUpperCase());
}

function fileRows(mod, rel) {
  const rows = [];
  for (const [plat, p] of Object.entries(rel.platforms || {})) {
    if (!PLAT[plat] || (filter.plat && plat !== filter.plat)) continue;
    (p.artifacts || []).forEach((a, n) => {
      if (!safeUrl(a.url)) return;
      const name = decodeURIComponent(a.url.split("/").pop().split("?")[0]) || "file";
      rows.push(h("div", { class: "file" },
        h("a", { class: "btn primary", href: dlUrl(mod, rel, plat, n, a), rel: "noopener" }, "Download " + name),
        h("span", { class: "badge plat" }, PLAT[plat]), h("span", { class: "muted" }, fmtSize(a.size || 0)),
        h("span", { class: "muted" }, a.instructions ? strip(a.instructions) : KIND_HELP[a.kind] || ""),
        h("span", { class: "sha" }, "SHA-256 " + a.sha256)));
    });
    const deps = (p.dependencies || []).filter((d) => d && d.id);
    if (deps.length) rows.push(h("div", { class: "note" }, "Needs: " + deps.map((d) => d.id + (d.version ? " " + d.version : "") + (d.optional ? " (optional)" : "")).join(", ")));
  }
  return rows;
}

function openDetail(mod) {
  const d = $("detail");
  const rels = releasesOf(mod);
  const links = mod.links || {};
  const body = h("div", { class: "d-body" },
    h("div", { class: "d-top" },
      h("div", { class: "mod-head" }, icon(mod), h("div", {}, h("h2", { id: "d-title" }, mod.name || mod.id), h("div", { class: "by" }, (mod.authors || []).join(", ")))),
      h("button", { class: "btn", onclick: () => d.close() }, "Close")),
    mod.deprecated ? h("p", { class: "note" }, "Deprecated: " + strip(mod.deprecated.message)) : null,
    h("p", { class: "desc" }, strip(mod.description || mod.summary)),
    h("div", { class: "btns" }, ["github", "homepage", "issues", "discord"].map((k) => (safeUrl(links[k]) ? h("a", { class: "btn", href: links[k], target: "_blank", rel: "noopener noreferrer" }, k === "github" ? "Source on GitHub" : k.charAt(0).toUpperCase() + k.slice(1)) : null))),
    h("h3", {}, "Downloads"),
    rels.length ? rels.map((r, i) => h("div", { class: "rel" },
      h("div", { class: "rel-head" }, h("b", {}, r.version), i === 0 ? h("span", { class: "badge" }, "latest") : null, isBeta(r) ? h("span", { class: "badge" }, "beta") : null, h("span", { class: "muted" }, r.date || "")),
      fileRows(mod, r),
      r.changelog ? h("details", {}, h("summary", { class: "muted" }, "What changed"), h("p", { class: "changelog" }, strip(r.changelog))) : null))
      : h("p", { class: "muted" }, "No version matches the filters."),
    h("p", { class: "muted" }, "Mod id: " + mod.id));
  d.replaceChildren(body);
  d.showModal();
}

function card(mod) {
  const rels = releasesOf(mod);
  const latest = rels[0];
  return h("article", { class: "mod" },
    h("div", { class: "mod-head" }, icon(mod), h("div", {}, h("h2", {}, mod.name || mod.id), h("div", { class: "by" }, (mod.authors || []).join(", ")))),
    h("p", { class: "summary" }, strip(mod.summary)),
    h("div", { class: "meta" }, platformsOf(mod).map((p) => h("span", { class: "badge plat" }, PLAT[p])),
      latest ? h("span", { class: "badge" }, "v" + latest.version) : null, latest && latest.date ? h("span", { class: "muted" }, latest.date) : null,
      (mod.tags || []).map((t) => h("span", { class: "chip static" }, t))),
    h("div", { class: "btns" }, h("button", { class: "btn primary", onclick: () => openDetail(mod) }, "Details and download")));
}

function render() {
  const q = filter.q.trim().toLowerCase();
  let mods = (reg.mods || []).filter((m) => {
    if (!releasesOf(m).length) return false;
    if (filter.tag && !(m.tags || []).includes(filter.tag)) return false;
    if (!q) return true;
    return [m.name, m.id, m.summary, m.description, ...(m.authors || []), ...(m.tags || [])].some((s) => String(s || "").toLowerCase().includes(q));
  });
  const newest = (m) => releasesOf(m)[0].date || "";
  mods.sort(filter.sort === "new" ? (a, b) => newest(b).localeCompare(newest(a)) || a.name.localeCompare(b.name) : (a, b) => String(a.name).localeCompare(String(b.name)));
  const total = (reg.mods || []).length;
  $("count").textContent = total === 0 ? "No mods are listed yet. Check back soon." : mods.length === total ? `${total} mod${total === 1 ? "" : "s"}` : `${mods.length} of ${total} mods`;
  $("list").replaceChildren(...mods.map(card));
  if (total && !mods.length) $("list").append(h("p", { class: "muted" }, "Nothing matches. Clear the search or the filters."));
}

function drawTags() {
  const tags = [...new Set((reg.mods || []).flatMap((m) => m.tags || []))].sort();
  $("tags").replaceChildren(...tags.map((t) => h("button", { class: "chip" + (filter.tag === t ? " on" : ""), "aria-pressed": filter.tag === t ? "true" : "false", onclick: () => { filter.tag = filter.tag === t ? "" : t; drawTags(); render(); } }, t)));
}

$("q").addEventListener("input", (e) => { filter.q = e.target.value; render(); });
$("sort").addEventListener("change", (e) => { filter.sort = e.target.value; render(); });
$("beta").addEventListener("change", (e) => { filter.beta = e.target.checked; render(); });
for (const b of document.querySelectorAll(".seg button")) b.addEventListener("click", () => {
  filter.plat = b.dataset.plat;
  for (const x of document.querySelectorAll(".seg button")) x.classList.toggle("on", x === b);
  render();
});
$("detail").addEventListener("click", (e) => { if (e.target === $("detail")) $("detail").close(); });

fetch("/registry.json").then((r) => { if (!r.ok) throw new Error("HTTP " + r.status); return r.json(); })
  .then((data) => { reg = data; drawTags(); render(); })
  .catch(() => { $("count").textContent = "The mod list could not be loaded. Try again in a minute."; });
