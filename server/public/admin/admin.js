// Admin panel for the AoQ mod list. Plain DOM, no dependencies. Server data is only ever written with textContent /
// value (never innerHTML). Every call goes to /admin/api/* on this origin with the
// admin token as a Bearer header. The token lives only in this browser (sessionStorage, or localStorage if
// "Remember" is ticked).
"use strict";

const KINDS = { pcvr: ["plugin", "patcher", "asset", "manager"], quest: ["quest-mod", "quest-modloader"] };
const PLATFORM_LABEL = { pcvr: "PC VR", quest: "Quest" };
const TOKEN_KEY = "aoqmods-admin-token";
let token = sessionStorage.getItem(TOKEN_KEY) || localStorage.getItem(TOKEN_KEY) || "";
let state = null;
let view = { tab: "mods", mod: null, form: null };

// ---------- helpers ----------
function h(tag, props, ...kids) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (v === undefined || v === null || v === false) continue;
    if (k === "class") el.className = v;
    else if (k.startsWith("on")) el.addEventListener(k.slice(2), v);
    else if (k === "value") el.value = v;
    else if (k === "checked" || k === "disabled" || k === "hidden") el[k] = !!v;
    else el.setAttribute(k, v === true ? "" : v);
  }
  for (const kid of kids.flat()) if (kid !== null && kid !== undefined && kid !== false) el.append(kid.nodeType ? kid : document.createTextNode(String(kid)));
  return el;
}
const $ = (id) => document.getElementById(id);
const field = (label, input, hint) => h("div", {}, h("label", {}, label), input, hint ? h("div", { class: "muted small" }, hint) : null);
const csv = (s) => String(s || "").split(",").map((x) => x.trim()).filter(Boolean);

function notice(text, kind) {
  const n = $("notice");
  n.hidden = !text;
  n.className = kind || "";
  n.textContent = text || "";
  if (text) n.scrollIntoView({ block: "nearest" });
}
function problem(res) {
  let t = res.error || "failed";
  if (res.errors && res.errors.length) t += "\n- " + res.errors.join("\n- ");
  return t;
}

async function api(method, path, body) {
  const init = { method, headers: { Authorization: "Bearer " + token }, credentials: "omit" };
  if (method !== "GET") init.headers["X-Admin"] = "1";
  if (body !== undefined) { init.headers["Content-Type"] = "application/json"; init.body = JSON.stringify(body); }
  let res;
  try { res = await fetch("/admin/api/" + path, init); } catch (e) { return { ok: false, error: "network error: " + e.message }; }
  let data;
  if (res.status === 401) { signOut(); return { ok: false, error: "Wrong admin token." }; }
  try { data = await res.json(); } catch { data = { ok: false, error: "HTTP " + res.status + "" }; }
  return data;
}
const enc = encodeURIComponent;

async function reload(keepNotice) {
  const s = await api("GET", "state");
  if (!s.ok) { notice(problem(s), "bad"); $("status").textContent = token ? "not loaded" : "signed out"; return false; }
  state = s;
  signedIn(true);
  if (!keepNotice) notice("");
  if (!state.initialised) view.tab = "settings";
  render();
  return true;
}

// ---------- sign in ----------
function signedIn(yes) {
  $("signin").hidden = yes;
  $("main").hidden = !yes;
  $("signout").hidden = !yes;
  for (const t of ["mods", "settings", "log"]) $("nav-" + t).hidden = !yes;
}
function signOut() {
  token = "";
  state = null;
  sessionStorage.removeItem(TOKEN_KEY);
  localStorage.removeItem(TOKEN_KEY);
  $("main").replaceChildren();
  $("status").textContent = "signed out";
  signedIn(false);
}

async function act(promise, done) {
  const res = await promise;
  if (!res.ok) { notice(problem(res), "bad"); return false; }
  await reload(true);
  notice(done + (res.warnings && res.warnings.length ? "\nWarnings:\n- " + res.warnings.join("\n- ") : ""), "ok");
  return true;
}

// ---------- render ----------
let first = true;
function render() {
  if (first) { first = false; fromHash(); }
  toHash();
  const p = state.published;
  $("status").textContent = `public: ${p.mods} mod(s), ${p.releases} release(s)` + (state.updated ? ` · changed ${state.updated}` : "");
  for (const t of ["mods", "settings", "log"]) $("nav-" + t).classList.toggle("on", view.tab === t);
  const main = $("main");
  main.replaceChildren();
  main.className = view.tab === "mods" ? "" : "single";
  if (p.errors.length) main.append(h("div", { class: "card" }, h("b", {}, "The public list has problems:"), h("pre", {}, p.errors.join("\n"))));
  if (view.tab === "settings") main.append(settingsCard());
  else if (view.tab === "log") main.append(logCard());
  else { main.append(modListCard(), modPane()); }
}

function modListCard() {
  const box = h("div", { class: "card modlist" }, h("h2", {}, "Mods"));
  for (const m of state.mods) {
    const approved = m.releases.filter((r) => r.approved).length, drafts = m.releases.length - approved;
    box.append(h("button", { class: view.mod === m.id ? "on" : "", onclick: () => { view.mod = m.id; view.form = null; notice(""); render(); } },
      m.doc.name || m.id,
      h("span", { class: "badge " + (m.listed && approved ? "ok" : "warn") }, m.listed ? (approved ? "public" : "no approved release") : "hidden"),
      drafts ? h("span", { class: "badge warn" }, drafts + " draft" + (drafts > 1 ? "s" : "")) : null,
      h("div", { class: "muted small mono" }, m.id)));
  }
  if (!state.mods.length) box.append(h("p", { class: "muted" }, "No mods yet."));
  box.append(h("div", { class: "actions" }, h("button", { class: "primary", onclick: () => { view.mod = "+new"; view.form = null; notice(""); render(); } }, "Add a mod")));
  return box;
}

function modPane() {
  if (view.mod === "+new") return modEditor(null);
  const mod = state.mods.find((m) => m.id === view.mod);
  if (!mod) return h("div", { class: "card muted" }, "Pick a mod on the left, or add one.");
  return h("div", {}, modEditor(mod), releasesCard(mod), view.form ? releaseForm(mod) : null);
}

function modEditor(mod) {
  const d = mod ? mod.doc : {};
  const links = d.links || {};
  const f = {
    id: h("input", { value: mod ? mod.id : "", disabled: !!mod, placeholder: "the BepInEx plugin GUID, e.g. treyo.aoq.example" }),
    name: h("input", { value: d.name || "" }),
    summary: h("input", { value: d.summary || "", maxlength: "160" }),
    description: h("textarea", { value: d.description || "" }),
    authors: h("input", { value: (d.authors || []).join(", ") }),
    tags: h("input", { value: (d.tags || []).join(", ") }),
    github: h("input", { value: links.github || "", placeholder: "https://github.com/owner/repo" }),
    homepage: h("input", { value: links.homepage || "" }),
    issues: h("input", { value: links.issues || "" }),
    discord: h("input", { value: links.discord || "" }),
    icon: h("input", { value: (d.icon && d.icon.url) || "", placeholder: "https://… (png or jpg)" }),
    listed: h("input", { type: "checkbox", checked: mod ? mod.listed : false }),
  };
  const save = async () => {
    const id = f.id.value.trim();
    const doc = { ...d, name: f.name.value.trim(), summary: f.summary.value.trim() };
    const set = (k, v) => { if (v && (!Array.isArray(v) || v.length)) doc[k] = v; else delete doc[k]; };
    set("description", f.description.value.trim());
    set("authors", csv(f.authors.value));
    set("tags", csv(f.tags.value));
    const l = {};
    for (const k of ["github", "homepage", "issues", "discord"]) if (f[k].value.trim()) l[k] = f[k].value.trim();
    set("links", Object.keys(l).length ? l : null);
    set("icon", f.icon.value.trim() ? { ...(d.icon || {}), url: f.icon.value.trim() } : null);
    if (await act(api("PUT", "mods/" + enc(id), { doc, listed: f.listed.checked }), mod ? "Saved." : "Mod added. It stays hidden until you tick “Show in the public list” and approve a release.")) { view.mod = id; render(); }
  };
  return h("div", { class: "card" },
    h("h2", {}, mod ? "Mod: " + (d.name || mod.id) : "Add a mod"),
    h("div", { class: "row" }, field("Id", f.id, mod ? null : "Must equal the plugin's GUID so manual installs are matched. Cannot be changed later."), field("Name", f.name)),
    field("Summary", f.summary, "One line, at most 160 characters."),
    field("Description", f.description),
    h("div", { class: "row" }, field("Authors", f.authors, "Comma-separated"), field("Tags", f.tags, "Comma-separated")),
    h("div", { class: "row" }, field("GitHub", f.github), field("Homepage", f.homepage)),
    h("div", { class: "row" }, field("Issues", f.issues), field("Discord", f.discord)),
    field("Icon URL", f.icon),
    h("label", { class: "inline" }, f.listed, "Show in the public list (needs at least one approved release)"),
    h("div", { class: "actions" },
      h("button", { class: "primary", onclick: save }, mod ? "Save" : "Add"),
      mod ? h("button", { class: "danger", onclick: async () => {
        if (confirm(`Delete ${mod.id} and all of its releases from the list?`) && await act(api("DELETE", "mods/" + enc(mod.id)), "Deleted.")) { view.mod = null; render(); }
      } }, "Delete mod") : null));
}

function releasesCard(mod) {
  const rows = mod.releases.map((r) => {
    const plats = Object.keys(r.doc.platforms || {}).map((p) => PLATFORM_LABEL[p] || p).join(", ");
    const base = "mods/" + enc(mod.id) + "/releases/" + enc(r.version);
    return h("tr", {},
      h("td", {}, h("b", {}, r.version), r.doc.channel === "beta" ? h("span", { class: "badge" }, "beta") : null, h("div", { class: "muted small" }, r.doc.date || "")),
      h("td", {}, plats || "none"),
      h("td", {}, r.approved ? h("span", { class: "badge ok" }, "approved") : h("span", { class: "badge warn" }, "draft"),
        r.approved ? h("div", { class: "muted small" }, `${r.approvedBy || ""} ${r.approvedAt || ""}`) : null),
      h("td", {}, h("div", { class: "actions" },
        h("button", { onclick: () => { view.form = { mode: "review", version: r.version }; render(); } }, "Review"),
        r.approved
          ? h("button", { onclick: () => act(api("POST", base + "/unapprove"), `${r.version} is a draft again (no longer served).`) }, "Unapprove")
          : h("button", { class: "primary", onclick: () => { if (confirm(`Publish ${mod.id} ${r.version}? Players' Mod Managers will offer it.`)) act(api("POST", base + "/approve"), `${r.version} approved and published.`); } }, "Approve"),
        h("button", { onclick: () => { view.form = { mode: "edit", from: r.doc, version: r.version }; render(); } }, "Edit"),
        h("button", { class: "danger", onclick: () => { if (confirm(`Delete release ${r.version}?`)) act(api("DELETE", base), "Release deleted."); } }, "Delete"))));
  });
  const newest = mod.releases[0];
  return h("div", { class: "card" }, h("h2", {}, "Releases"),
    rows.length ? h("table", {}, h("thead", {}, h("tr", {}, h("th", {}, "Version"), h("th", {}, "Platforms"), h("th", {}, "Status"), h("th", {}, ""))), h("tbody", {}, rows))
      : h("p", { class: "muted" }, "No releases yet."),
    h("div", { class: "actions" },
      h("button", { class: "primary", onclick: () => { view.form = { mode: "new", from: newest ? newest.doc : null }; render(); } },
        newest ? "New version (same layout as " + newest.version + ")" : "Add the first release"),
      newest ? h("button", { onclick: () => { view.form = { mode: "new", from: null }; render(); } }, "New version from scratch") : null));
}

// ---------- release form ----------
function blankArtifact(plat) { return { kind: KINDS[plat][0], format: "file", url: "", path: "", sha256: "", size: 0 }; }

function releaseForm(mod) {
  if (view.form.mode === "review") return reviewCard(mod);
  const editing = view.form.mode === "edit";
  const src = view.form.from ? JSON.parse(JSON.stringify(view.form.from)) : { channel: "stable", platforms: { pcvr: { games: ["pcvr-*"], artifacts: [blankArtifact("pcvr")] } } };
  // working copy: a new version keeps the layout but must get fresh files and hashes
  const model = { version: editing ? view.form.version : "", date: editing ? src.date || "" : new Date().toISOString().slice(0, 10), channel: src.channel || "stable",
    changelog: editing ? src.changelog || "" : "", requires: src.requires || {}, platforms: src.platforms || {} };
  const oldVersion = !editing && view.form.from ? view.form.from.version : null;
  if (!editing) for (const p of Object.values(model.platforms)) for (const a of p.artifacts || []) { a._oldUrl = a.url; a.url = ""; a.sha256 = ""; a.size = 0; }   // never re-publish the old file by accident
  let gh = null;

  const card = h("div", { class: "card" });
  const f = {
    repo: h("input", { value: ((mod.doc.links || {}).github || "").replace(/^https:\/\/github\.com\//i, ""), placeholder: "owner/repo" }),
    track: h("input", { value: "latest", placeholder: "latest, prerelease or tag:v1.2.3" }),
    version: h("input", { value: model.version, disabled: editing, placeholder: "1.2.3" }),
    date: h("input", { value: model.date, placeholder: "YYYY-MM-DD" }),
    channel: h("select", {}, h("option", { value: "stable" }, "stable"), h("option", { value: "beta" }, "beta")),
    changelog: h("textarea", { value: model.changelog }),
    manager: h("input", { value: model.requires.manager || "", placeholder: "e.g. >=2.0.0 (empty = any)" }),
    bepinex: h("input", { value: model.requires.bepinex || "", placeholder: "e.g. >=5.4.21 <6 (PC VR)" }),
  };
  f.channel.value = model.channel;
  const ghInfo = h("div", { class: "muted small" });
  const platBox = h("div", {});
  const out = h("textarea", { style: "min-height:220px" });
  const advanced = h("details", {}, h("summary", {}, "The release as JSON (edit by hand if a field is missing above)"), out,
    h("div", { class: "actions" }, h("button", { onclick: () => { try { adopt(JSON.parse(out.value)); notice("JSON applied to the form.", "ok"); } catch (e) { notice("Not valid JSON: " + e.message, "bad"); } } }, "Apply JSON to the form")));

  function adopt(doc) {
    model.platforms = doc.platforms || {}; model.requires = doc.requires || {};
    if (!editing && doc.version) f.version.value = doc.version;
    f.date.value = doc.date || ""; f.channel.value = doc.channel || "stable"; f.changelog.value = doc.changelog || "";
    f.manager.value = model.requires.manager || ""; f.bepinex.value = model.requires.bepinex || "";
    drawPlatforms();
  }
  function build() {
    const doc = { version: f.version.value.trim() };
    if (f.date.value.trim()) doc.date = f.date.value.trim();
    doc.channel = f.channel.value;
    if (f.changelog.value.trim()) doc.changelog = f.changelog.value.trim();
    const req = {};
    if (f.manager.value.trim()) req.manager = f.manager.value.trim();
    if (f.bepinex.value.trim()) req.bepinex = f.bepinex.value.trim();
    if (Object.keys(req).length) doc.requires = req;
    doc.platforms = {};
    for (const [plat, p] of Object.entries(model.platforms)) {
      const q = {};
      if (p.games && p.games.length) q.games = p.games;
      if (p.dependencies && p.dependencies.length) q.dependencies = p.dependencies;
      if (p.conflicts && p.conflicts.length) q.conflicts = p.conflicts;
      if (p.installDir) q.installDir = p.installDir;
      q.artifacts = (p.artifacts || []).map((a) => {
        const o = {};
        for (const [k, v] of Object.entries(a)) if (!k.startsWith("_") && v !== "" && v !== undefined && v !== null) o[k] = v;
        if (o.format === "file") delete o.strip;
        return o;
      });
      doc.platforms[plat] = q;
    }
    return doc;
  }
  const refresh = () => { out.value = JSON.stringify(build(), null, 2); };

  function assetPicker(a, urlInput) {
    if (!gh || !gh.assets.length) return null;
    const sel = h("select", { onchange: () => { if (sel.value) { a.url = sel.value; urlInput.value = sel.value; a.sha256 = ""; a.size = 0; drawPlatforms(); } } },
      h("option", { value: "" }, "pick a file of " + gh.tag + "…"), gh.assets.map((x) => h("option", { value: x.url }, `${x.name} (${x.size} bytes)`)));
    return sel;
  }
  function artifactBox(plat, p, a, i) {
    const url = h("input", { value: a.url || "", placeholder: "https://… the file players download", onchange: () => { a.url = url.value.trim(); a.sha256 = ""; a.size = 0; drawPlatforms(); } });
    const kind = h("select", { onchange: () => { a.kind = kind.value; refresh(); } }, KINDS[plat].map((k) => h("option", { value: k }, k)));
    kind.value = a.kind;
    const format = h("select", { onchange: () => { a.format = format.value; drawPlatforms(); } }, h("option", { value: "file" }, "single file"), h("option", { value: "zip" }, "zip"));
    format.value = a.format || "file";
    const path = h("input", { value: a.path || "", placeholder: a.format === "zip" ? "(optional) sub-folder" : "file name after install, e.g. MyMod.dll", onchange: () => { a.path = path.value.trim(); refresh(); } });
    const strip = h("input", { value: a.strip || "", placeholder: "prefix inside the zip to drop, e.g. BepInEx/plugins/MyMod/", onchange: () => { a.strip = strip.value.trim(); refresh(); } });
    const manual = h("input", { type: "checkbox", checked: a.installMode === "manual", onchange: () => { a.installMode = manual.checked ? "manual" : ""; drawPlatforms(); } });
    const instructions = h("input", { value: a.instructions || "", placeholder: "what the player must do by hand", onchange: () => { a.instructions = instructions.value.trim(); refresh(); } });
    const hashed = a.sha256 ? h("span", { class: "badge ok" }, "hashed") : h("span", { class: "badge bad" }, "not hashed");
    return h("div", { class: "art" },
      h("div", { class: "row" }, field("Kind", kind), field("Format", format), field(a.format === "zip" ? "Install sub-folder" : "Install as", path)),
      a.format === "zip" ? field("Strip", strip) : null,
      field("File URL", url, a._oldUrl && !a.url ? "Previous version: " + a._oldUrl : null), assetPicker(a, url),
      plat === "quest" ? h("label", { class: "inline" }, manual, "Manual install (the player follows instructions)") : null,
      a.installMode === "manual" ? field("Instructions", instructions) : null,
      h("div", { class: "actions" }, hashed, a.sha256 ? h("span", { class: "mono muted" }, `${a.sha256} · ${a.size} bytes`) : null,
        h("button", { onclick: async () => { await hashOne(a); drawPlatforms(); } }, a.sha256 ? "Hash again" : "Download and hash"),
        h("button", { class: "danger", onclick: () => { p.artifacts.splice(i, 1); drawPlatforms(); } }, "Remove file")));
  }
  async function hashOne(a) {
    if (!a.url) { notice("Give the file URL first.", "bad"); return false; }
    notice("Downloading " + a.url + " …");
    const res = await api("POST", "hash", { url: a.url });
    if (!res.ok) { notice(problem(res), "bad"); return false; }
    a.sha256 = res.sha256; a.size = res.size;
    notice(`Hashed: ${res.size} bytes.`, "ok");
    return true;
  }
  function drawPlatforms() {
    platBox.replaceChildren();
    for (const plat of ["pcvr", "quest"]) {
      const p = model.platforms[plat];
      const on = h("input", { type: "checkbox", checked: !!p, onchange: () => {
        if (on.checked) model.platforms[plat] = { games: [plat + "-*"], artifacts: [blankArtifact(plat)] }; else delete model.platforms[plat];
        drawPlatforms();
      } });
      const box = h("div", {}, h("h3", {}, h("label", { class: "inline" }, on, PLATFORM_LABEL[plat])));
      if (p) {
        const games = h("input", { value: (p.games || []).join(", "), onchange: () => { p.games = csv(games.value); refresh(); } });
        const dir = h("input", { value: p.installDir || "", placeholder: "default: the main file's name", onchange: () => { p.installDir = dir.value.trim(); refresh(); } });
        const deps = h("input", { value: (p.dependencies || []).map((d) => d.id + (d.version ? " " + d.version : "") + (d.optional ? " ?" : "")).join(", "),
          placeholder: "aoq.modManager >=2.0.0, other.mod ? (trailing ? = optional)", onchange: () => {
            p.dependencies = csv(deps.value).map((t) => { const optional = /\s\?$/.test(t); const [id, ...rest] = t.replace(/\s\?$/, "").split(/\s+/); const d = { id }; if (rest.length) d.version = rest.join(" "); if (optional) d.optional = true; return d; });
            refresh();
          } });
        const builds = state.gameBuilds.filter((b) => b.platform === plat).map((b) => b.id).join(", ");
        box.append(h("div", { class: "row" }, field("Game builds", games, "Globs, comma-separated. Known: " + (builds || "none")), field("Install folder", dir)), field("Needs these mods", deps));
        (p.artifacts || []).forEach((a, i) => box.append(artifactBox(plat, p, a, i)));
        box.append(h("button", { onclick: () => { (p.artifacts = p.artifacts || []).push(blankArtifact(plat)); drawPlatforms(); } }, "Add a file"));
      }
      platBox.append(box);
    }
    refresh();
  }

  async function fetchGithub() {
    notice("Asking GitHub …");
    const res = await api("POST", "github/release", { repo: f.repo.value.trim(), track: f.track.value.trim() || "latest" });
    if (!res.ok) { notice(problem(res), "bad"); return; }
    gh = res;
    if (!editing) f.version.value = res.version;
    if (res.date) f.date.value = res.date;
    f.channel.value = res.prerelease ? "beta" : "stable";
    if (res.changelog) f.changelog.value = res.changelog;
    // keep the previous layout: match each file to the asset with the same name (the version number may differ)
    let matched = 0, total = 0;
    for (const p of Object.values(model.platforms)) for (const a of p.artifacts || []) {
      total++;
      const old = decodeURIComponent(String(a._oldUrl || a.url || "").split("/").pop() || "");
      const want = [old, oldVersion ? old.split(oldVersion).join(res.version) : null].filter(Boolean);
      const hit = res.assets.find((x) => want.includes(x.name)) || (res.assets.length === 1 && total === 1 ? res.assets[0] : null);
      if (hit) { a.url = hit.url; a.sha256 = ""; a.size = 0; matched++; }
    }
    ghInfo.textContent = `${res.repo} ${res.tag}` + (res.prerelease ? " (prerelease)" : "") + `, ${res.assets.length} file(s): ${res.assets.map((x) => x.name).join(", ") || "none"}`;
    drawPlatforms();
    notice(`${res.repo} ${res.tag} loaded. ${matched} of ${total} file(s) matched by name` + (res.validVersion ? "." : `. The tag "${res.tag}" is not a SemVer version: type the version by hand.`) + " Next: Download and hash every file, then save the draft.", "ok");
  }
  async function hashAll() {
    for (const p of Object.values(model.platforms)) for (const a of p.artifacts || []) if (!a.sha256 && !(await hashOne(a))) { drawPlatforms(); return; }
    drawPlatforms();
    notice("Every file is hashed.", "ok");
  }
  async function save() {
    let doc;
    try { doc = JSON.parse(out.value); } catch (e) { notice("The JSON below is not valid: " + e.message, "bad"); return; }
    const version = editing ? view.form.version : String(doc.version || "").trim();
    if (!version) { notice("Give the version.", "bad"); return; }
    if (!editing && mod.releases.some((r) => r.version === version)) { notice(`Release ${version} already exists. Use Edit on it.`, "bad"); return; }
    if (await act(api("PUT", "mods/" + enc(mod.id) + "/releases/" + enc(version), { doc }), `Draft ${version} saved. Review the code, then press Approve to publish it.`)) { view.form = null; render(); }
  }

  for (const el of Object.values(f)) el.addEventListener("change", refresh);
  card.append(...[
    h("h2", {}, editing ? `Edit release ${view.form.version}` : "New release"),
    editing ? h("p", { class: "muted" }, "Saving turns this release back into a draft: it is not served again until you approve it.") : null,
    h("h3", {}, "1. From a GitHub release (optional)"),
    h("div", { class: "row" }, field("Repository", f.repo), field("Which release", f.track, "latest, prerelease, or tag:v1.2.3")),
    h("div", { class: "actions" }, h("button", { onclick: fetchGithub }, "Load from GitHub"), ghInfo),
    h("h3", {}, "2. Details"),
    h("div", { class: "row" }, field("Version", f.version), field("Date", f.date), field("Channel", f.channel)),
    field("Changelog", f.changelog),
    h("div", { class: "row" }, field("Needs Mod Manager", f.manager), field("Needs BepInEx", f.bepinex)),
    h("h3", {}, "3. Files per platform"), platBox,
    h("div", { class: "actions" }, h("button", { onclick: hashAll }, "Download and hash every file")),
    advanced,
    h("div", { class: "actions" }, h("button", { class: "primary", onclick: save }, "Save as draft"), h("button", { onclick: () => { view.form = null; render(); } }, "Cancel"))].filter(Boolean));
  drawPlatforms();
  return card;
}

function reviewCard(mod) {
  const r = mod.releases.find((x) => x.version === view.form.version);
  if (!r) return null;
  const files = [];
  for (const [plat, p] of Object.entries(r.doc.platforms || {})) for (const a of p.artifacts || []) {
    files.push(h("tr", {}, h("td", {}, PLATFORM_LABEL[plat] || plat), h("td", {}, a.kind), h("td", {}, h("a", { href: a.url, target: "_blank", rel: "noopener noreferrer" }, a.url)),
      h("td", { class: "mono" }, a.sha256, h("div", { class: "muted" }, a.size + " bytes"))));
  }
  const gh = (mod.doc.links || {}).github;
  return h("div", { class: "card" }, h("h2", {}, `Review ${mod.id} ${r.version}`),
    h("p", {}, r.approved ? `Approved by ${r.approvedBy || "?"} at ${r.approvedAt || "?"}.` : "Draft: not served to players."),
    gh ? h("p", {}, "Source: ", h("a", { href: gh, target: "_blank", rel: "noopener noreferrer" }, gh)) : null,
    h("table", {}, h("thead", {}, h("tr", {}, h("th", {}, "Platform"), h("th", {}, "Kind"), h("th", {}, "File"), h("th", {}, "SHA-256 recorded when it was hashed"))), h("tbody", {}, files)),
    h("p", { class: "muted small" }, "Players only ever install a file whose SHA-256 matches the one recorded here, so approve the exact file you reviewed."),
    h("pre", {}, JSON.stringify(r.doc, null, 2)),
    h("div", { class: "actions" }, h("button", { onclick: () => { view.form = null; render(); } }, "Close")));
}

// ---------- settings + log ----------
function settingsCard() {
  const hd = state.header || {};
  const f = {
    id: h("input", { value: hd.id || "" }), name: h("input", { value: hd.name || "" }), homepage: h("input", { value: hd.homepage || "" }),
    services: h("input", { type: "checkbox", checked: !!(hd.services && Object.keys(hd.services).length) }),
    builds: h("textarea", { style: "min-height:260px", value: JSON.stringify(state.gameBuilds || [], null, 2) }),
  };
  const save = async () => {
    let gameBuilds;
    try { gameBuilds = JSON.parse(f.builds.value); } catch (e) { notice("Game builds: not valid JSON: " + e.message, "bad"); return; }
    const header = { id: f.id.value.trim(), name: f.name.value.trim(), homepage: f.homepage.value.trim() };
    if (f.services.checked) header.services = { download: "/dl/{id}/{version}/{platform}/{n}?r={reason}", telemetry: "/telemetry" };
    if (await act(api("PUT", "meta", { header, gameBuilds }), "Settings saved.")) { view.tab = "mods"; render(); }
  };
  return h("div", { class: "card" }, h("h2", {}, state.initialised ? "Settings" : "Set up the list"),
    state.initialised ? null : h("p", {}, "The list is not set up in the database yet, so the server still serves the static registry.json. Check the values below (taken from that file) and save: from then on the list comes from this panel."),
    h("div", { class: "row" }, field("Source id", f.id, "Shown in the Mod Manager as “from <id>”."), field("Name", f.name), field("Homepage", f.homepage)),
    h("label", { class: "inline" }, f.services, "Download counter and usage stats on this server"),
    field("Game builds (JSON)", f.builds, "One entry per game build, PC VR and Quest. Releases name the builds they support with globs such as pcvr-* or quest-*."),
    h("div", { class: "actions" }, h("button", { class: "primary", onclick: save }, "Save")));
}

function logCard() {
  return h("div", { class: "card" }, h("h2", {}, "Change log (last 100)"),
    h("table", {}, h("thead", {}, h("tr", {}, h("th", {}, "When"), h("th", {}, "Who"), h("th", {}, "What"), h("th", {}, "Target"), h("th", {}, "Detail"))),
      h("tbody", {}, state.audit.map((a) => h("tr", {}, h("td", {}, a.at), h("td", {}, a.actor), h("td", {}, a.action), h("td", { class: "mono" }, a.target), h("td", { class: "mono" }, a.detail || ""))))));
}

// Deep links: #mod/<id>, #mod/<id>/new, #mod/<id>/review/<version> (so a review can be bookmarked or shared with yourself).
function fromHash() {
  const p = location.hash.replace(/^#/, "").split("/").map(decodeURIComponent);
  if (p[0] !== "mod" || !p[1]) return;
  view.tab = "mods"; view.mod = p[1];
  const mod = state && state.mods.find((m) => m.id === p[1]);
  if (p[2] === "new") view.form = { mode: "new", from: mod && mod.releases[0] ? mod.releases[0].doc : null };
  else if (p[2] === "review" && p[3]) view.form = { mode: "review", version: p[3] };
}
function toHash() {
  let h = "";
  if (view.tab === "mods" && view.mod && view.mod !== "+new") {
    h = "#mod/" + enc(view.mod);
    if (view.form && view.form.mode === "new") h += "/new";
    else if (view.form && view.form.mode === "review") h += "/review/" + enc(view.form.version);
  }
  if (location.hash !== h) history.replaceState(null, "", location.pathname + h);
}

for (const t of ["mods", "settings", "log"]) $("nav-" + t).addEventListener("click", () => { view.tab = t; view.form = null; notice(""); if (state) render(); });
$("signin-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  token = $("token").value.trim();
  if (!token) return;
  const remember = $("remember").checked;
  if (!(await reload())) return;
  (remember ? localStorage : sessionStorage).setItem(TOKEN_KEY, token);
  $("token").value = "";
});
$("signout").addEventListener("click", () => { signOut(); notice(""); });
if (token) reload(); else signOut();
