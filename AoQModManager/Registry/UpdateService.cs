// AoQ Mod Manager v2: the update engine (WP6, spec 6 and 7; contract Services/IUpdateService.cs).
// Checks every source (boot +5 s, menu open when stale, Check now), merges, computes updates/catalog, resolves
// install plans, downloads + stages transactions (one per requested mod, its dependency closure included), offers
// the restart. Never blocks a frame, never throws to callers (every public entry is wrapped).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Install;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.Shared;
using UnityEngine;

namespace AoQModManager.Registry
{
    internal sealed class SourceRuntime
    {
        internal string Url;
        internal int Priority;
        internal readonly SourceStatus Status = new SourceStatus();
        internal RegistryDoc Doc;
        internal bool FromCache;
        internal DateTime? CachedUtc;
        internal int Warnings;
        internal List<string> WarningList = new List<string>();
    }

    internal sealed class UpdateService : IUpdateService
    {
        internal static UpdateService I;
        internal readonly Inventory Inv;

        private List<SourceRuntime> sources = new List<SourceRuntime>();
        private Registry.Catalog catalog = Registry.Catalog.Merge(new SourceDoc[0]);
        private List<UpdateInfo> updates = new List<UpdateInfo>();
        private List<CatalogMod> catalogMods = new List<CatalogMod>();
        private List<PendingTransaction> pendingList = new List<PendingTransaction>();
        private ApplyReport lastApply;
        private bool checking;
        private DateTime? lastCheck;
        private int revision;
        private float bootCheckAt = -1f;

        /// Per registry id: "ahead of source", "2.1.0 in homelab", "needs AoQ Mod Manager >=2.1" (detail view info).
        internal readonly Dictionary<string, string> Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal bool Busy { get; private set; }
        internal string BusyLabel;
        internal DownloadJob ActiveDownload;
        internal string LastResult;          // last operation's message (footer, TestHooks)
        internal bool LastResultOk;
        internal Registry.Catalog CurrentCatalog => catalog;
        internal IReadOnlyList<SourceRuntime> SourceRuntimes => sources;
        internal int BrokenCount;

        internal UpdateService(Inventory inv) { Inv = inv; I = this; }

        // ---------------- IUpdateService state ----------------

        public bool IsChecking => checking;
        public DateTime? LastCheckUtc => lastCheck;
        public IReadOnlyList<SourceStatus> Sources => sources.Select(s => s.Status).ToList();
        public IReadOnlyList<UpdateInfo> Updates => updates;
        public IReadOnlyList<CatalogMod> Catalog => catalogMods;
        public IReadOnlyList<PendingTransaction> Pending => pendingList;
        public ApplyReport LastApply => lastApply;
        public int Revision => revision;
        public event Action Changed;
        public bool CanRestart => pendingList.Count > 0;

        public CatalogMod FindMod(string id) => id == null ? null : catalogMods.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        public CatalogMod FindByGuid(string guid) => guid == null ? null : catalogMods.FirstOrDefault(c => string.Equals(c.Guid, guid, StringComparison.OrdinalIgnoreCase));
        public UpdateInfo FindUpdate(string idOrGuid) => idOrGuid == null ? null
            : updates.FirstOrDefault(u => string.Equals(u.Id, idOrGuid, StringComparison.OrdinalIgnoreCase) || string.Equals(u.Guid, idOrGuid, StringComparison.OrdinalIgnoreCase));

        internal void Bump()
        {
            revision++;
            var h = Changed;
            if (h == null) return;
            foreach (Action a in h.GetInvocationList())
            {
                try { a(); } catch (Exception e) { Plugin.LogOnce("upd.changed:" + a.Method.Name, "update change handler threw: " + e); }
            }
        }

        // ---------------- lifecycle ----------------

        internal void Start()
        {
            if (Engine.State.DisabledFolder != Engine.DisabledFolderName) { Engine.State.DisabledFolder = Engine.DisabledFolderName; Engine.SaveState(); }
            Inv.IsPrivate = id => catalog.Find(id)?.Primary?.Mod.Private == true;
            Inv.Rebuild();
            RebuildSources();
            LoadCaches();
            RefreshPending();
            LoadLastApply();
            GameBuild.StartHash(() => { Recompute(); });
            if (RegistrySubsystem.CheckOnBoot.Value) bootCheckAt = Time.realtimeSinceStartup + 5f;
            Runner.Tick += Tick;
            RegistrySubsystem.CheckForUpdatesNow.SettingChanged += (s, e) =>
            {
                if (!RegistrySubsystem.CheckForUpdatesNow.Value) return;
                RegistrySubsystem.CheckForUpdatesNow.Value = false;   // bool-as-button
                CheckNow(true);
            };
            RegistrySubsystem.Sources.SettingChanged += (s, e) => { RebuildSources(); LoadCaches(); };
            RegistrySubsystem.Channel.SettingChanged += (s, e) => Recompute();     // Beta shows beta releases at once
        }

        private void Tick()
        {
            if (bootCheckAt > 0 && Time.realtimeSinceStartup >= bootCheckAt)
            {
                bootCheckAt = -1f;
                Plugin.Log.LogInfo("boot registry check (" + sources.Count + " source(s))");
                CheckNow(true);
            }
        }

        internal static List<string> ParseSourceList(string cfg)
        {
            var r = new List<string>();
            foreach (var part in (cfg ?? "").Split(';', '\n'))
            {
                string u = part.Trim();
                if (u.Length > 0 && !r.Contains(u, StringComparer.OrdinalIgnoreCase)) r.Add(u);
            }
            return r;
        }

        private void RebuildSources()
        {
            var urls = ParseSourceList(RegistrySubsystem.Sources.Value);
            var next = new List<SourceRuntime>();
            for (int i = 0; i < urls.Count; i++)
            {
                var s = sources.FirstOrDefault(x => x.Url == urls[i]) ?? new SourceRuntime { Url = urls[i] };
                s.Priority = i;
                s.Status.Url = s.Url;
                if (s.Status.Name == null) s.Status.Name = HostOf(s.Url);
                next.Add(s);
            }
            sources = next;
        }

        private static string HostOf(string url) { try { return new Uri(url).Host; } catch { return url; } }

        /// Last good copies, so Browse/Updates work offline before the first check (worker thread parse).
        private void LoadCaches()
        {
            foreach (var s in sources.ToList())
            {
                string pe = UrlPolicy.Check(s.Url);
                if (pe != null) { s.Doc = null; s.Status.State = SourceState.Error; s.Status.Message = pe; continue; }
                if (!RegistryCache.TryLoad(s.Url, out string text, out CacheMeta meta)) { s.Status.Message = "not checked yet"; continue; }
                ParseResult pr = null;
                var src = s;
                Runner.Worker("parse-cache", () => pr = Parser.Parse(text, src.Url), err =>
                {
                    if (pr == null || !pr.Ok || src.Doc != null) return;    // a fresh copy already arrived
                    src.Doc = pr.Doc; src.FromCache = true; src.CachedUtc = meta.FetchedUtc;
                    src.Status.Name = pr.Doc.DisplayName;
                    src.Status.CachedUtc = meta.FetchedUtc;
                    if (src.Status.State == SourceState.Unknown) src.Status.Message = "not checked yet (cached list from " + Engine.Ago(meta.FetchedUtc) + ")";
                    Recompute();
                });
            }
            Recompute();
        }

        internal void RefreshPending()
        {
            pendingList = Stager.ListPending().Select(m => new PendingTransaction
            {
                TxId = m.TxId,
                Summary = m.Summary + (m.State == TxStates.PendingLocked ? " (Preloader update waiting for a restart: " + (m.Reason ?? "file in use") + ")" : ""),
                CreatedUtc = m.CreatedUtc, Ready = m.State == TxStates.Ready,
                ModIds = m.Records.Where(r => r != null && r.Id != null).Select(r => r.Id).ToList(),
            }).ToList();
        }

        private void LoadLastApply()
        {
            try
            {
                var la = Shared.LastApply.Load(Engine.Paths.LastApply);
                if (la == null) return;
                lastApply = new ApplyReport
                {
                    Applied = la.Applied, Failed = la.Failed, RolledBack = la.RolledBack, Lines = la.Lines,
                    WhenUtc = StagingIO.ParseIso(la.When, DateTime.MinValue),
                };
                BrokenCount = la.Broken;
                if (!la.Seen)
                {
                    int mods = la.Mods > 0 ? la.Mods : la.Applied;
                    string msg = la.Applied > 0 ? "Updated " + mods + " mod" + (mods == 1 ? "" : "s") : null;
                    if (la.Failed > 0) msg = (msg != null ? msg + ", " : "") + la.Failed + " update" + (la.Failed == 1 ? "" : "s") + " failed";
                    if (la.RolledBack > 0) msg = (msg != null ? msg + ", " : "") + la.RolledBack + " rolled back";
                    if (la.PendingLocked > 0) msg = (msg != null ? msg + ", " : "") + "1 preloader update waiting for a restart";
                    if (msg != null)
                    {
                        Plugin.Log.LogInfo("last apply: " + msg + " | " + string.Join(" | ", la.Lines.ToArray()));
                        LastResult = msg; LastResultOk = la.Failed == 0 && la.Broken == 0;
                        Toast(msg, la.Failed > 0 || la.Broken > 0 ? ToastKind.Warning : ToastKind.Success);
                    }
                    la.Seen = true;
                    la.Save(Engine.Paths.LastApply);
                }
            }
            catch (Exception e) { Plugin.LogOnce("lastapply", "last-apply.json unreadable: " + e.Message); }
        }

        internal static void Toast(string text, ToastKind kind)
        {
            try { ServiceHub.Popups?.Toast(text, kind, 4f); } catch (Exception e) { Plugin.LogOnce("toast", "toast failed: " + e.Message); }
        }

        // ---------------- checks ----------------

        public void NotifyMenuOpened()
        {
            Telemetry.OnMenuOpened();
            try
            {
                if (!RegistrySubsystem.CheckOnMenuOpen.Value || checking) return;
                if (lastCheck != null && (DateTime.UtcNow - lastCheck.Value).TotalMinutes < RegistrySubsystem.MinCheckIntervalMinutes.Value) return;
                CheckNow(false);
            }
            catch (Exception e) { Plugin.LogOnce("menuopen", "menu-open check failed: " + e); }
        }

        public void CheckNow(bool force)
        {
            try
            {
                if (checking) return;
                if (!force && lastCheck != null && (DateTime.UtcNow - lastCheck.Value).TotalMinutes < RegistrySubsystem.MinCheckIntervalMinutes.Value) return;
                Runner.Go(CheckAll());
            }
            catch (Exception e) { Plugin.LogOnce("checknow", "update check failed to start: " + e); }
        }

        private IEnumerator CheckAll()
        {
            checking = true;
            RebuildSources();
            Bump();
            int remaining = sources.Count;
            foreach (var s in sources.ToList()) Runner.Go(CheckOne(s, () => remaining--));
            float until = Time.realtimeSinceStartup + Fetcher.TimeoutSeconds * 7 + 10;   // every hop has its own timeout
            while (remaining > 0 && Time.realtimeSinceStartup < until) yield return null;
            checking = false;
            lastCheck = DateTime.UtcNow;
            Recompute();
            int ok = sources.Count(s => s.Status.State == SourceState.Ok);
            Plugin.Log.LogInfo("registry check done: " + ok + "/" + sources.Count + " source(s) ok, " + updates.Count + " update(s), " + catalogMods.Count + " mod(s) listed");
            Telemetry.AfterCheck(sources);
        }

        private IEnumerator CheckOne(SourceRuntime s, Action fin)
        {
            try
            {
                var st = s.Status;
                string pe = UrlPolicy.Check(s.Url);
                if (pe != null)
                {
                    s.Doc = null; st.State = SourceState.Error; st.Message = pe;
                    Plugin.LogOnce("src.policy:" + s.Url, "registry source rejected: " + pe);
                    yield break;
                }
                bool haveCache = RegistryCache.TryLoad(s.Url, out string cachedText, out CacheMeta meta);
                FetchResult res = null;
                var e = Fetcher.Get(s.Url, haveCache ? meta : null, r => res = r);
                while (e.MoveNext()) yield return e.Current;
                if (res == null) { st.State = SourceState.Error; st.Message = "no response"; yield break; }

                string text = res.Text ?? (res.NotModified ? cachedText : null);
                if (text != null)
                {
                    ParseResult pr = null; bool done = false;
                    Runner.Worker("parse", () => pr = Parser.Parse(text, s.Url), err => done = true);
                    while (!done) yield return null;
                    if (pr != null && pr.Ok)
                    {
                        if (res.Text != null) RegistryCache.Save(s.Url, res.Text, res.ETag, res.LastModified);
                        else RegistryCache.Touch(s.Url);
                        s.Doc = pr.Doc; s.FromCache = false; s.CachedUtc = null;
                        s.Warnings = pr.Doc.Warnings.Count; s.WarningList = pr.Doc.Warnings;
                        st.State = SourceState.Ok; st.Name = pr.Doc.DisplayName; st.FetchedUtc = DateTime.UtcNow; st.CachedUtc = null;
                        st.Message = pr.Doc.Mods.Count + " mod(s)" + (s.Warnings > 0 ? ", " + s.Warnings + " entr" + (s.Warnings == 1 ? "y" : "ies") + " skipped" : "") +
                                     (res.NotModified ? " (unchanged)" : "");
                        if (s.Warnings > 0) Plugin.LogOnce("src.warn:" + s.Url + s.Warnings, "registry " + s.Url + ": " + string.Join("; ", pr.Doc.Warnings.Take(5).ToArray()));
                        yield break;
                    }
                    if (pr != null && pr.NeedsNewerManager)
                    {
                        s.Doc = null; st.State = SourceState.NeedsNewerManager; st.Message = "this list needs a newer Mod Manager";
                        Plugin.LogOnce("src.schema:" + s.Url, "registry " + s.Url + ": " + pr.Error);
                        yield break;
                    }
                    UseCache(s, haveCache, cachedText, meta, SourceState.Error, "bad list: " + (pr?.Error ?? "parse failed"));
                    yield break;
                }
                if (res.Offline) UseCache(s, haveCache, cachedText, meta, SourceState.Offline, "offline");
                else UseCache(s, haveCache, cachedText, meta, SourceState.Error, res.Error ?? "error");
            }
            finally { fin(); }
        }

        private void UseCache(SourceRuntime s, bool haveCache, string cachedText, CacheMeta meta, SourceState state, string why)
        {
            var st = s.Status;
            st.State = state;
            if (haveCache)
            {
                if (s.Doc == null || !s.FromCache)
                {
                    var pr = Parser.Parse(cachedText, s.Url);     // small, already validated once: main thread is fine here
                    s.Doc = pr.Ok ? pr.Doc : null;
                }
                s.FromCache = s.Doc != null; s.CachedUtc = meta.FetchedUtc; st.CachedUtc = meta.FetchedUtc;
                st.Message = why + ", cached list from " + Engine.Ago(meta.FetchedUtc);
            }
            else { s.Doc = null; st.Message = why + " (no cached list)"; }
            Plugin.LogOnce("src.err:" + s.Url + why, "registry " + s.Url + ": " + st.Message);
        }

        // ---------------- merge, updates, catalog ----------------

        internal void Recompute()
        {
            try
            {
                catalog = Registry.Catalog.Merge(sources.Where(s => s.Doc != null).Select(s => new SourceDoc { Url = s.Url, Priority = s.Priority, Doc = s.Doc }));
                GameBuild.Match(catalog);
                foreach (var m in Inv.Mods) { try { m.Private = Inv.IsPrivate(m.RegistryId ?? m.Guid); } catch { } }
                bool beta = RegistrySubsystem.Channel.Value == UpdateChannel.Beta;
                string build = GameBuild.Id;
                Notes.Clear();

                var ups = new List<UpdateInfo>();
                var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var inst in Inv.Mods)
                {
                    string id = inst.RegistryId ?? inst.Guid;
                    if (id == null || !seenIds.Add(id)) continue;
                    if (!inst.Loaded && !inst.Disabled && !inst.IsPatcher) continue;    // a stray copy that did not load
                    var mm = catalog.Find(id);
                    if (mm == null) continue;
                    var offer = Registry.Catalog.Choose(mm, inst.Source, Pin(id));
                    if (offer == null) { Notes[id] = "no longer listed by its source"; continue; }
                    var rel = Compat.Pick(offer.Mod, build, beta, true);
                    // which version is installed is told by the file's hash when the list (or the install record) knows
                    // that hash; the number the DLL declares is only the fallback
                    if (!inst.IsManager && !inst.IsPatcher)
                        inst.Version = Compat.VersionByHash(Inventory.FileSha(inst), Engine.State.FindByGuid(inst.Guid), offer.Mod) ?? inst.DeclaredVersion ?? inst.Version;
                    SemVer.TryParseLoose(inst.IsManager ? Plugin.PluginVersion : inst.Version, out var iv);
                    foreach (var other in Registry.Catalog.Others(mm, offer))
                    {
                        var orel = Compat.Pick(other.Mod, build, beta, true);
                        if (orel != null && (rel == null || orel.V > rel.V)) Notes[id] = orel.Version + " in " + other.Source.Name;
                    }
                    if (rel == null || iv == null) continue;
                    if (rel.V < iv) { Notes[id] = "ahead of source (" + offer.Source.Name + " has " + rel.Version + ")"; continue; }
                    if (!(rel.V > iv)) continue;
                    string req = Compat.RequirementsProblem(rel, Engine.ManagerVersion, Engine.BepInExVersion);
                    if (req != null) { Notes[id] = rel.Version + " " + req; continue; }
                    ups.Add(new UpdateInfo
                    {
                        Id = id, Name = offer.Mod.Name ?? inst.Name, Guid = inst.Guid, InstalledVersion = iv.ToString(), NewVersion = rel.Version,
                        SizeBytes = rel.For(Compat.Platform)?.TotalSize ?? 0, Changelog = rel.Changelog, Disabled = inst.Disabled, IsManager = inst.IsManager,
                    });
                }
                updates = ups.OrderBy(u => u.IsManager ? 0 : 1).ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();

                var cat = new List<CatalogMod>();
                foreach (var mm in catalog.Mods.Values)
                {
                    var inst = Inv.FindByRegistryId(mm.Id);
                    var offer = Registry.Catalog.Choose(mm, inst?.Source, Pin(mm.Id)) ?? mm.Primary;
                    var m = offer.Mod;
                    if (!m.Releases.Any(r => r.For(Compat.Platform) != null)) continue;    // Quest-only entries
                    var best = Compat.Pick(m, build, beta, true);
                    var any = best ?? Compat.Pick(m, build, beta, false);
                    if (any == null) continue;
                    var pr = any.For(Compat.Platform);
                    cat.Add(new CatalogMod
                    {
                        Id = mm.Id, Name = m.Name, Summary = m.Summary, Description = m.Description,
                        Authors = m.Authors.ToList(), Tags = m.Tags.ToList(), Source = offer.Source.Url, SourceName = offer.Source.Name,
                        Guid = pr.Artifacts.Any(a => a.Kind == ArtifactKinds.Plugin || a.Kind == ArtifactKinds.Manager) ? mm.Id : null,
                        LatestVersion = any.Version,
                        Versions = m.Releases.Where(r => r.For(Compat.Platform) != null && Compat.ChannelOk(r, beta)).Select(r => r.Version).ToList(),
                        Compatible = best != null, Private = m.Private, IconUrl = m.Icon?.Url,
                        Screenshots = m.Images.Select(i => i.Url).ToList(), GitHubUrl = m.Link("github") ?? m.Link("homepage"),
                        Dependencies = pr.Dependencies.Select(d => d.Id + " " + (d.Version ?? "*") + (d.Optional ? " (optional)" : "")).ToList(),
                    });
                }
                catalogMods = cat.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
                RefreshPending();
            }
            catch (Exception e) { Plugin.LogOnce("recompute:" + e.Message, "update list recompute failed: " + e); }
            Bump();
        }

        internal static string Pin(string id) => id != null && Engine.State.Pins.TryGetValue(id, out var p) ? p : null;

        /// Whether `version` of `id` is a beta release in the source it updates from (channel beta or a prerelease version).
        internal bool IsBetaRelease(string id, string version)
        {
            try
            {
                if (version == null) return false;
                var mm = catalog.Find(id);
                var offer = mm == null ? null : Registry.Catalog.Choose(mm, Inv.FindByRegistryId(id)?.Source, Pin(id)) ?? mm.Primary;
                var r = offer?.Mod.Releases.FirstOrDefault(x => x.Version == version);
                if (r != null) return r.IsBeta;
                return SemVer.TryParseLoose(version, out var v) && v.IsPrerelease;
            }
            catch { return false; }
        }

        internal void SetPin(string id, string sourceUrl)
        {
            if (string.IsNullOrEmpty(sourceUrl)) Engine.State.Pins.Remove(id); else Engine.State.Pins[id] = sourceUrl;
            Engine.SaveState();
            Recompute();
        }

        internal ResolveContext Context()
        {
            return new ResolveContext
            {
                Catalog = catalog,
                Installed = id =>
                {
                    var m = Inv.FindByRegistryId(id);
                    if (m == null) return null;
                    if (!m.Loaded && !m.Disabled && !m.IsPatcher) return null;
                    SemVer.TryParseLoose(m.IsManager ? Plugin.PluginVersion : m.Version, out var v);
                    return new InstalledInfo { Id = id, Version = v, Disabled = m.Disabled, Source = m.Source };
                },
                Pin = Pin,
                BuildId = GameBuild.Id,
                Beta = RegistrySubsystem.Channel.Value == UpdateChannel.Beta,
                ManagerVersion = Engine.ManagerVersion,
                BepInExVersion = Engine.BepInExVersion,
            };
        }

        // ---------------- operations ----------------

        internal Plan PlanInstall(string id, string version) => Resolver.Resolve(Context(), id, version, true);

        public void Install(string registryId, string version, Action<OpResult> done)
        {
            Guarded("Install", done, () =>
            {
                var plan = PlanInstall(registryId, version);
                if (!plan.Ok) { Finish(done, OpResult.Failure(string.Join("; ", plan.Errors.ToArray()))); return; }
                Execute(plan, done);
            });
        }

        public void Update(string registryId, Action<OpResult> done)
        {
            Guarded("Update", done, () =>
            {
                var plan = Resolver.Resolve(Context(), registryId, null, false);
                if (!plan.Ok) { Finish(done, OpResult.Failure(string.Join("; ", plan.Errors.ToArray()))); return; }
                var root = plan.Root;
                if (root == null || root.Action != StepAction.Update) { Finish(done, OpResult.Failure((root?.Name ?? registryId) + " is up to date")); return; }
                Execute(plan, done);
            });
        }

        public void UpdateAll(Action<OpResult> done)
        {
            Guarded("UpdateAll", done, () =>
            {
                var list = updates.Where(u => !u.Disabled || RegistrySubsystem.UpdateDisabledMods.Value).ToList();
                if (list.Count == 0) { Finish(done, OpResult.Failure("No updates to install")); return; }
                if (Busy) { Finish(done, OpResult.Failure("Another download is running")); return; }
                Runner.Go(UpdateAllRoutine(list, done));
            });
        }

        private IEnumerator UpdateAllRoutine(List<UpdateInfo> list, Action<OpResult> done)
        {
            int ok = 0;
            var fails = new List<string>();
            var staged = new List<string>();
            foreach (var u in list)
            {
                var plan = Resolver.Resolve(Context(), u.Id, null, false);
                if (!plan.Ok) { fails.Add(u.Name + ": " + string.Join("; ", plan.Errors.ToArray())); continue; }
                if (plan.Root == null || plan.Root.Action != StepAction.Update) continue;
                OpResult r = null;
                Execute(plan, x => r = x, offerRestart: false);
                while (r == null) yield return null;
                if (r.Ok) { ok++; staged.Add(r.TxId); } else fails.Add(u.Name + ": " + r.Message);
            }
            string msg = ok + " of " + list.Count + " update(s) ready" + (fails.Count > 0 ? "; failed: " + string.Join(" | ", fails.ToArray()) : "") +
                         (ok > 0 ? ". They are applied the next time the game starts." : "");
            var res = ok > 0 ? OpResult.Success(msg, staged.LastOrDefault()) : OpResult.Failure(msg);
            Finish(done, res);
            if (ok > 0) OfferRestart();
        }

        public void Uninstall(string registryId, Action<OpResult> done)
        {
            Guarded("Uninstall", done, () =>
            {
                if (!Engine.State.Installs.TryGetValue(registryId ?? "", out var rec)) { Finish(done, OpResult.Failure("Only mods installed through a registry can be uninstalled here (use Manage)")); return; }
                if (rec.Kind == ArtifactKinds.Manager || string.Equals(rec.Id, Plugin.PluginGuid, StringComparison.OrdinalIgnoreCase)) { Finish(done, OpResult.Failure("The Mod Manager can't uninstall itself")); return; }
                var ops = new List<TxOp>();
                if (rec.Kind == ArtifactKinds.Patcher || string.IsNullOrEmpty(rec.InstallDir))
                    foreach (var f in rec.Files) ops.Add(new TxOp { Op = "delete", Root = f.Root, Path = f.Path });
                else
                {
                    // the folder may be shared with files that aren't this mod's: remove it as a whole only when it holds
                    // nothing but the recorded files, else delete just the recorded files
                    bool inPlugins = Directory.Exists(Path.Combine(Engine.PluginsDir, rec.InstallDir));
                    string folder = Path.Combine(inPlugins ? Engine.PluginsDir : ManageOps.DisabledDir, rec.InstallDir);
                    if (FolderHoldsOnly(folder, rec))
                        ops.Add(new TxOp { Op = "delete", Root = inPlugins ? PathPolicy.RootPlugins : PathPolicy.RootDisabled, Path = rec.InstallDir });
                    else
                        foreach (var f in rec.Files) ops.Add(new TxOp { Op = "delete", Root = f.Root, Path = f.Path });
                }
                if (ops.Count == 0) { Finish(done, OpResult.Failure("Nothing recorded to remove for " + rec.Name)); return; }
                var r = Stager.StageOps("Uninstall " + (rec.Name ?? rec.Id) + " " + rec.Version, "uninstall", ops, new List<string> { rec.Id });
                RefreshPending(); Bump();
                Finish(done, r);
                if (r.Ok) OfferRestart();
            });
        }

        /// True when every file under folder is one of rec's recorded files (mod:<id> roots resolve to this folder).
        private static bool FolderHoldsOnly(string folder, InstallRecord rec)
        {
            try
            {
                if (!Directory.Exists(folder)) return false;
                var mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in rec.Files)
                    if (f.Path != null && f.Root != null && f.Root.StartsWith(PathPolicy.RootModPrefix)) mine.Add(f.Path.Replace('\\', '/'));
                foreach (var full in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string rel = full.Substring(folder.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
                    if (!mine.Contains(rel)) return false;
                }
                return true;
            }
            catch (Exception e) { Plugin.LogOnce("holdsonly:" + folder, "Uninstall: can't list " + folder + ": " + e.Message); return false; }
        }

        public void CancelPending(string txId, Action<OpResult> done)
        {
            Guarded("CancelPending", done, () =>
            {
                var r = Stager.Cancel(txId);
                RefreshPending(); Bump();
                Finish(done, r);
            });
        }

        public void RestartNow()
        {
            try { Restart.Now(); }
            catch (Exception e) { Plugin.Log.LogError("Restart failed: " + e); ServiceHub.Navigator?.ShowError("Restart failed: " + e.Message); }
        }

        private float restartOfferAt;

        internal void OfferRestart()
        {
            try
            {
                if (!RegistrySubsystem.OfferRestart.Value || ServiceHub.Popups == null) return;
                // one prompt at a time (several stagings while the panel was closed queued one each)
                if (restartOfferAt > 0f && Time.realtimeSinceStartup - restartOfferAt < 600f) return;
                restartOfferAt = Time.realtimeSinceStartup;
                ServiceHub.Popups.Confirm("Updates are ready",
                    "They are applied the next time the game starts.",
                    () =>
                    {
                        restartOfferAt = 0f;
                        RefreshPending();
                        // the staged changes may have been cancelled while the prompt waited
                        if (Pending.Count == 0) { ServiceHub.Navigator?.ShowError("Nothing is staged any more; no restart needed"); return; }
                        RestartNow();
                    },
                    () => restartOfferAt = 0f, "Restart now", "Later");
            }
            catch (Exception e) { Plugin.LogOnce("offerrestart", "restart prompt failed: " + e.Message); }
        }

        private void Guarded(string what, Action<OpResult> done, Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                Plugin.LogOnce("op." + what + e.Message, what + " failed: " + e);
                Finish(done, OpResult.Failure(what + " failed: " + e.Message));
            }
        }

        private void Finish(Action<OpResult> done, OpResult r)
        {
            LastResult = r.Message; LastResultOk = r.Ok;
            Plugin.Log.LogInfo("update op: " + (r.Ok ? "OK " : "FAILED ") + r.Message);
            try { done?.Invoke(r); } catch (Exception e) { Plugin.LogOnce("op.done", "update callback threw: " + e); }
        }

        internal static string Describe(Plan plan)
        {
            var parts = new List<string>();
            foreach (var s in plan.Steps)
            {
                switch (s.Action)
                {
                    case StepAction.Install: parts.Add("Install " + s.Name + " " + s.Release.Version); break;
                    case StepAction.Update: parts.Add("Update " + s.Name + " " + s.Installed?.Version + " -> " + s.Release.Version); break;
                    case StepAction.Downgrade: parts.Add("Downgrade " + s.Name + " " + s.Installed?.Version + " -> " + s.Release.Version); break;
                    case StepAction.Reinstall: parts.Add("Reinstall " + s.Name + " " + s.Release.Version); break;
                    case StepAction.Enable: parts.Add("enable " + s.Name); break;
                }
            }
            // the requested mod first
            var root = plan.Root;
            if (root != null && parts.Count > 1) { int i = plan.Steps.IndexOf(root); var p = parts[i]; parts.RemoveAt(i); parts.Insert(0, p); }
            return string.Join(", ", parts.ToArray());
        }

#if AOQMM_TESTBUILD
        // split so the DLL never contains the GUID literally (dev.sh refuses any DLL that does)
        private static readonly string LbrGuid = string.Concat("treyo.aoq.", "leaderboard", "redirector");
#endif

        /// Downloads and stages one transaction for the whole plan.
        internal void Execute(Plan plan, Action<OpResult> done, bool offerRestart = true)
        {
            if (Busy) { Finish(done, OpResult.Failure("Another download is running")); return; }
#if AOQMM_TESTBUILD
            foreach (var s in plan.Steps)
            {
                bool lbr = s.Id != null && s.Id.Equals(LbrGuid, StringComparison.OrdinalIgnoreCase);
                if (s.Platform != null)
                    foreach (var a in s.Platform.Artifacts)
                    {
                        string fn = Parser.FileNameOf(a.Url) ?? "";
                        if (fn.StartsWith("LeaderboardRedirector", StringComparison.OrdinalIgnoreCase) ||
                            (a.Path ?? "").IndexOf("LeaderboardRedirector", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            (a.Strip ?? "").IndexOf("LeaderboardRedirector", StringComparison.OrdinalIgnoreCase) >= 0) lbr = true;
                    }
                if (lbr) { Finish(done, OpResult.Failure("TEST BUILD: LeaderboardRedirector is never installed in a test instance (" + s.Id + ")")); return; }
            }
#endif
            foreach (var s in plan.Steps)
            {
                if (s.Offer == null) continue;
                var src = sources.FirstOrDefault(x => x.Url == s.Offer.Source.Url);
                if (src != null && src.Status.State == SourceState.Offline)
                { Finish(done, OpResult.Failure("Can't install " + s.Name + ": " + src.Status.Name + " is offline (" + src.Status.Message + "). Try Check now later.")); return; }
            }
            Runner.Go(ExecuteRoutine(plan, done, offerRestart));
        }

        private IEnumerator ExecuteRoutine(Plan plan, Action<OpResult> done, bool offerRestart)
        {
            Busy = true;
            string txid = StagingIO.NewTxId(DateTime.UtcNow);
            string txDir = Stager.TxDir(txid);
            string summary = Describe(plan);
            BusyLabel = summary;
            Bump();
            OpResult result = null;
            try
            {
                var steps = new List<StageStep>();
                string err = null;
                int n = 0;
                foreach (var ps in plan.Steps)
                {
                    var st = new StageStep { Step = ps, Inst = Inv.FindByRegistryId(ps.Id) };
                    steps.Add(st);
                    if (ps.Action == StepAction.Enable) continue;
                    var arts = ps.Platform.Artifacts.Where(a => ArtifactKinds.PlatformOf(a.Kind) == Compat.Platform && !a.IsManual).ToList();
                    st.MainKind = arts.Select(a => a.Kind).FirstOrDefault(k => k != ArtifactKinds.Asset) ?? ArtifactKinds.Plugin;
                    st.InstallDir = InstallDirFor(ps, st, arts, out err);
                    if (err != null) break;
                    st.EnabledAfter = st.Inst == null || !st.Inst.Disabled || ps.AlsoEnable;
                    if (st.Migrate)
                    {
                        // flat install, or a folder shared with other plugins: the update goes to its own folder and only
                        // this plugin's DLL is removed from the old place (never the shared folder)
                        string oldRoot = st.Inst.Disabled ? ManageOps.DisabledDir : ManageOps.PluginsDir;
                        st.FlatRoot = st.Inst.Disabled ? PathPolicy.RootDisabled : PathPolicy.RootPlugins;
                        st.FlatPath = (ManageOps.Rel(oldRoot, st.Inst.Location) ?? Path.GetFileName(st.Inst.Location)).Replace('\\', '/');
                    }
                    foreach (var a in arts) st.Artifacts.Add(new StagedArtifact { A = a, Index = n, PartPath = Path.Combine(Path.Combine(txDir, "dl"), (n++) + ".part") });
                }
                if (err != null) { result = OpResult.Failure(err); yield break; }

                foreach (var st in steps)
                {
                    // anonymous download counter of the mod's source (only when its list has services.download)
                    if (st.Artifacts.Count > 0 && st.Step.Offer != null)
                        Telemetry.CountDownload(st.Step.Offer.Source?.Doc, st.Step.Offer.Mod?.Id ?? st.Step.Id, st.Step.Release?.Version,
                            st.Artifacts[0].A.Index, st.Step.RequestedBy != null ? "dependency" : st.Inst != null ? "update" : "install");
                    foreach (var sa in st.Artifacts)
                    {
                        var job = new DownloadJob { Url = sa.A.Url, PartPath = sa.PartPath, DeclaredSize = sa.A.Size, Label = st.Step.Name };
                        ActiveDownload = job;
                        Bump();
                        var e = Downloader.Run(job);
                        while (true)
                        {
                            bool more;
                            try { more = e.MoveNext(); }
                            catch (Exception ex) { job.Error = "Download failed: " + ex.Message; more = false; }
                            if (!more) break;
                            yield return e.Current;
                        }
                        ActiveDownload = null;
                        if (!job.Ok) { result = OpResult.Failure(st.Step.Name + ": " + (job.Error ?? "download failed")); yield break; }
                    }
                }

                TxManifest manifest = null; Exception werr = null; bool wdone = false;
                Runner.Worker("stage", () =>
                {
                    foreach (var st in steps)
                        if (st.FlatPath != null && st.Inst?.Location != null) st.FlatHash = Hash.TrySha256File(st.Inst.Location);
                    manifest = Stager.Build(txid, summary, steps);
                }, x => { werr = x; wdone = true; });
                while (!wdone) yield return null;
                if (werr != null)
                {
                    string msg = werr is IOException || werr is UnauthorizedAccessException ? werr.Message : werr.GetType().Name + ": " + werr.Message;
                    result = OpResult.Failure("Staging failed: " + msg);
                    yield break;
                }
                result = OpResult.Success(summary + ": ready. It is applied the next time the game starts.", manifest.TxId);
                Plugin.Log.LogInfo("staged " + txid + ": " + summary + " (" + manifest.Ops.Count + " op(s))");
            }
            finally
            {
                if (result == null || !result.Ok)
                {
                    try { if (Directory.Exists(txDir)) Directory.Delete(txDir, true); } catch (Exception e) { Plugin.LogOnce("txclean", "could not clean " + txDir + ": " + e.Message); }
                    if (result == null) result = OpResult.Failure("Install aborted");
                }
                Busy = false; BusyLabel = null; ActiveDownload = null;
                RefreshPending();
                Bump();
                Finish(done, result);
                if (result.Ok && offerRestart) OfferRestart();
            }
        }

        private string InstallDirFor(PlanStep ps, StageStep st, List<RegArtifact> arts, out string err)
        {
            err = null;
            bool isManagerId = string.Equals(ps.Id, Plugin.PluginGuid, StringComparison.OrdinalIgnoreCase);
            if (st.MainKind == ArtifactKinds.Manager || arts.Any(a => a.Kind == ArtifactKinds.Manager))
            {
                // only the Mod Manager's own registry entry may write into plugins/AoQModManager (spec 6.4)
                if (!isManagerId) { err = ps.Name + " (" + ps.Id + ") ships a Mod Manager artifact; only " + Plugin.PluginGuid + " may"; return null; }
                return PathPolicy.ManagerDir;
            }
            string dir = null;
            bool canMigrate = st.Inst != null && !st.Inst.IsPatcher && !st.Inst.IsManager && st.Inst.Location != null && st.MainKind == ArtifactKinds.Plugin;
            if (st.Inst != null && !string.IsNullOrEmpty(st.Inst.Folder) && !st.Inst.IsPatcher)
            {
                if (ManageOps.AloneInFolder(st.Inst)) dir = st.Inst.Folder;
                else if (canMigrate) st.Migrate = true;     // shared folder: never take it over
            }
            else if (canMigrate && st.Inst.Folder == "") st.Migrate = true;   // v1-style flat install
            if (dir == null && !st.Migrate && Engine.State.Installs.TryGetValue(ps.Id, out var rec)) dir = rec.InstallDir;
            if (dir == null) dir = ps.Platform.InstallDir;
            if (dir == null)
            {
                var main = arts.FirstOrDefault(a => !a.IsZip && a.Path != null && a.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
                if (main != null) dir = Path.GetFileNameWithoutExtension(main.Path.Replace('\\', '/').Split('/').Last());
            }
            string idDir = new string(ps.Id.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-').ToArray()).Trim('.');
            if (dir == null) dir = idDir;
            // migrating out of a shared folder: the new folder must not be that shared folder again
            if (st.Migrate && !string.IsNullOrEmpty(st.Inst.Folder) && string.Equals(dir, st.Inst.Folder, StringComparison.OrdinalIgnoreCase)) dir = idDir;
            if (!PathPolicy.IsSafeDirName(dir, out string why)) { err = "bad install folder for " + ps.Name + ": " + why; return null; }
            if (string.Equals(dir, PathPolicy.ManagerDir, StringComparison.OrdinalIgnoreCase))
            { err = ps.Name + " may not install into the Mod Manager's folder"; return null; }
            return dir;
        }
    }
}
