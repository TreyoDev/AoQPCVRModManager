// AoQ Mod Manager v2: ModMenuBridge host (WP4, spec 4.1).
//
// Finds the type AoQMM.ModMenu in every loaded assembly (now, on AppDomain.AssemblyLoad, at Start and once 5 s later)
// and calls its `private static int __AoQMMAttach(Func<object, object> host, int hostApi)`. The mod's queue is replayed,
// later calls go straight through. Each client gets its own sink, so the owner of every message is known.
//
// Messages (op): menu, page, entry -> Model (MenuRegistry); control -> navigator/popups/hints; query -> a value.
// Dictionaries are kept by reference: the bridge bumps "rev" on every modifier, and the host re-reads
//   - entries received this frame at LateUpdate (fluent modifiers right after registration),
//   - every bridge menu/page/entry once a second (rev compare, cheap),
//   - an entry whenever the UI calls EntryDef.Resync (before binding a row and at its 4 Hz refresh).
// DynamicPages: MenuDef.PagesRevision/RebuildPages are installed; the host builds once at attach and re-checks the
// revision 4x/s while that menu is shown (the navigator may call EnsurePagesBuilt too, it is idempotent).
// Menu OnOpen/OnClose and ModMenu.Events are fired from a per-frame watch of INavigator (IsOpen, CurrentMenu).
// Main thread only. Nothing here throws into a mod or into Unity.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using AoQModManager.Model;
using AoQModManager.Services;
using BepInEx;
using UnityEngine;

namespace AoQModManager.Bridge
{
    /// Host-side state of one bridge menu.
    internal sealed class BridgeMenu
    {
        internal readonly BridgeClient Client;
        internal readonly MenuDef Menu;
        internal IDictionary<string, object> Wire;
        internal int SeenRev;
        internal Action OnOpen, OnClose;
        internal Action DynBuild;
        internal bool NeedsInitialBuild = true;
        internal List<PageDef> Rebuilding;          // non-null while a DynamicPages build runs
        internal int Rebuilds;
        internal bool StructureDirty;

        internal BridgeMenu(BridgeClient c, MenuDef m, IDictionary<string, object> wire)
        {
            Client = c; Menu = m; Wire = wire; SeenRev = WireReader.Rev(wire);
        }
    }

    internal static class BridgeHost
    {
        internal const int ApiVersion = 1;
        internal const string BridgeTypeName = "AoQMM.ModMenu";
        internal const string AttachMethodName = "__AoQMMAttach";

        private static readonly HashSet<Assembly> scanned = new HashSet<Assembly>();
        private static readonly List<Assembly> offThread = new List<Assembly>();
        private static readonly List<BridgeClient> clients = new List<BridgeClient>();
        private static readonly Dictionary<string, BridgeMenu> menus = new Dictionary<string, BridgeMenu>(StringComparer.Ordinal);
        private static readonly List<EntryDef> pendingResync = new List<EntryDef>();
        private static readonly List<BridgeMenu> pendingMenus = new List<BridgeMenu>();
        private static readonly List<EventSub> events = new List<EventSub>();
        private static readonly ConditionalPageRevs pageRevs = new ConditionalPageRevs();
        private static int mainThread = -1;
        private static bool started, lateRescanDone, structureChanged;
        private static float startTime, nextScan, nextDyn;
        private static bool wasOpen;
        private static string shownMenuId;

        private sealed class EventSub
        {
            internal BridgeClient Client;
            internal Action<string> Opened;
            internal Action Closed;
        }

        /// PageDef -> last read rev (weak keys: rebuilt dynamic pages are collected with their PageDef).
        private sealed class ConditionalPageRevs
        {
            private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PageDef, StrongBox> t =
                new System.Runtime.CompilerServices.ConditionalWeakTable<PageDef, StrongBox>();
            internal sealed class StrongBox { internal int Value; }
            internal int Get(PageDef p) => t.TryGetValue(p, out var b) ? b.Value : int.MinValue;
            internal void Set(PageDef p, int v) => t.GetOrCreateValue(p).Value = v;
        }

        internal static IReadOnlyList<BridgeClient> Clients => clients;
        internal static IEnumerable<BridgeMenu> Menus => menus.Values;
        internal static BridgeMenu FindMenu(string id) => id != null && menus.TryGetValue(id, out var s) ? s : null;
        internal static int EventSubscribers => events.Count;

        // ------------------------------------------------------------------ lifecycle

        internal static void Start(GameObject host)
        {
            if (started) return;
            started = true;
            mainThread = Thread.CurrentThread.ManagedThreadId;
            startTime = Time.realtimeSinceStartup;
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            ScanAll();
            if (host != null && host.GetComponent<Runner>() == null) host.AddComponent<Runner>();
        }

        /// Plugin.Start: every plugin is loaded. Rescan (missed events), resolve plugin GUIDs, apply pending reads.
        internal static void OnPluginsLoaded()
        {
            ScanAll();
            foreach (var c in clients) if (c.PluginGuid == null) ResolvePlugin(c);
            foreach (var st in menus.Values)
                if (st.Menu.OwnerPluginGuid == null && st.Client.PluginGuid != null) st.Menu.OwnerPluginGuid = st.Client.PluginGuid;
            Flush();
            Plugin.Log.LogInfo("Bridge: " + clients.Count + " mod(s) with ModMenuBridge attached, " + menus.Count + " menu(s)");
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs e)
        {
            try
            {
                if (Thread.CurrentThread.ManagedThreadId != mainThread)
                {
                    lock (offThread) offThread.Add(e.LoadedAssembly);   // attach on the main thread (next frame)
                    return;
                }
                TryAttach(e.LoadedAssembly);
            }
            catch { }
        }

        internal static void ScanAll()
        {
            Assembly[] all;
            try { all = AppDomain.CurrentDomain.GetAssemblies(); } catch { return; }
            foreach (var a in all) TryAttach(a);
        }

        private static void TryAttach(Assembly asm)
        {
            if (asm == null) return;
            if (!scanned.Add(asm)) return;
            string name = "?";
            try
            {
                if (asm.IsDynamic || asm == typeof(BridgeHost).Assembly) return;
                name = asm.GetName().Name;
                Type t;
                try { t = asm.GetType(BridgeTypeName, false); } catch { return; }
                if (t == null) return;
                var m = t.GetMethod(AttachMethodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null,
                    new[] { typeof(Func<object, object>), typeof(int) }, null);
                if (m == null || m.ReturnType != typeof(int))
                {
                    Plugin.LogOnce("bridge:noattach:" + name, name + ": has " + BridgeTypeName + " but no compatible " +
                                                               AttachMethodName + " (modified bridge copy?); not attached");
                    return;
                }
                var c = new BridgeClient(asm);
                ResolvePlugin(c);
                c.Sink = o => SafeReceive(c, o);
                clients.Add(c);
                int n = (int)m.Invoke(null, new object[] { c.Sink, ApiVersion });
                c.Replayed = n;
                Plugin.Log.LogInfo("attached to " + c.Name + " (" + n + " queued)" +
                                   (c.PluginGuid != null ? " plugin " + c.PluginGuid : ""));
            }
            catch (Exception e)
            {
                Plugin.LogOnce("bridge:attachex:" + name, "attaching to " + name + " failed: " + WireReader.Unwrap(e).Message);
            }
        }

        private static void ResolvePlugin(BridgeClient c)
        {
            Type[] types;
            try { types = c.Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types; }
            catch { return; }
            if (types == null) return;
            foreach (var t in types)
            {
                if (t == null) continue;
                try
                {
                    var a = t.GetCustomAttributes(typeof(BepInPlugin), false);
                    if (a.Length == 0) continue;
                    var p = (BepInPlugin)a[0];
                    c.PluginGuid = p.GUID;
                    c.PluginName = p.Name;
                    return;
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ receive

        private static object SafeReceive(BridgeClient c, object o)
        {
            try { return Receive(c, o); }
            catch (Exception e)
            {
                Plugin.LogOnce("bridge:recv:" + c.Name + ":" + e.GetType().Name,
                    c.DisplayName + ": bridge message failed: " + e.GetType().Name + ": " + e.Message + " (logged once)");
                return null;
            }
        }

        private static object Receive(BridgeClient c, object o)
        {
            var d = o as IDictionary<string, object>;
            if (d == null) return null;
            string op = WireReader.Str(d, "op");
            if (op != "query") c.Received++;
            int api = WireReader.Int(d, "api", ApiVersion);
            if (api > ApiVersion)
            {
                // a later, breaking bridge: never read its messages with v1 rules (spec 4.x versioning)
                if (op == "query") return null;
                Plugin.LogOnce("bridge:api:" + c.Name, c.DisplayName + ": built with bridge API " + api + ", this Mod Manager supports " +
                                                         ApiVersion + "; its menu is not shown (update the Mod Manager)");
                if (op == "menu") NewerApiPlaceholder(c, d, api);
                return null;
            }
            switch (op)
            {
                case "menu": OnMenu(c, d); return null;
                case "page": OnPage(c, d); return null;
                case "entry": OnEntry(c, d); return null;
                case "control": return OnControl(c, d);
                case "query": return OnQuery(d);
                default:
                    Plugin.LogOnce("bridge:op:" + c.Name + ":" + op, c.DisplayName + ": unknown bridge op '" + op +
                                                                    "' (newer bridge?) ignored");
                    return null;
            }
        }

        private static readonly HashSet<string> placeholderMenus = new HashSet<string>();

        /// A menu from a newer bridge API: one page with a single status row instead of misread entries.
        private static void NewerApiPlaceholder(BridgeClient c, IDictionary<string, object> d, int api)
        {
            string id = WireReader.Str(d, "menu");
            if (string.IsNullOrEmpty(id) || id == MenuDef.HomeId || menus.ContainsKey(id) || !placeholderMenus.Add(id)) return;
            if (MenuRegistry.Find(id) != null) return;
            var m = new MenuDef(id, WireReader.Str(d, "title") ?? id)
            {
                Origin = EntryOrigin.Bridge, OwnerAssembly = c.Assembly, OwnerLocation = c.Location, OwnerPluginGuid = c.PluginGuid,
            };
            var page = new PageDef("main", m.Title);
            string text = c.DisplayName + " needs a newer Mod Manager (bridge API " + api + ", this one supports " + ApiVersion + ").";
            page.Add(new EntryDef(EntryKind.Status, "Needs a newer Mod Manager") { Status = new StatusSpec { Value = () => text } });
            m.AddPage(page);
            MenuRegistry.Register(m);
        }

        private static void OnMenu(BridgeClient c, IDictionary<string, object> d)
        {
            string id = WireReader.Str(d, "menu");
            if (string.IsNullOrEmpty(id) || id == MenuDef.HomeId)
            {
                Plugin.LogOnce("bridge:menuid:" + c.Name + ":" + id, c.DisplayName + ": invalid menu id '" + id + "' ignored");
                return;
            }
            if (menus.TryGetValue(id, out var st))
            {
                if (st.Client != c)
                {
                    Plugin.LogOnce("bridge:dupmenu:" + id + ":" + c.Name, c.DisplayName + ": menu id '" + id +
                        "' is already registered by " + st.Client.DisplayName + "; ignored");
                    return;
                }
                st.Wire = d;
                st.Menu.Wire = d;
                st.SeenRev = WireReader.Rev(d);
                WireReader.ReadMenu(st);
                MenuRegistry.Bump();
                return;
            }
            var m = new MenuDef(id, WireReader.Str(d, "title") ?? id)
            {
                Origin = EntryOrigin.Bridge,
                OwnerAssembly = c.Assembly,
                OwnerLocation = c.Location,
                OwnerPluginGuid = c.PluginGuid,
                Wire = d,
            };
            st = new BridgeMenu(c, m, d);
            WireReader.ReadMenu(st);
            menus[id] = st;
            pendingMenus.Add(st);
            MenuRegistry.Register(m);
        }

        private static BridgeMenu OwnedMenu(BridgeClient c, IDictionary<string, object> d, string what)
        {
            string id = WireReader.Str(d, "menu");
            if (id != null && menus.TryGetValue(id, out var st) && st.Client == c) return st;
            Plugin.LogOnce("bridge:orphan:" + c.Name + ":" + id, c.DisplayName + ": " + what + " for menu '" + id +
                                                               "' that it does not own; ignored");
            return null;
        }

        private static PageDef FindIn(List<PageDef> pages, string id)
        {
            foreach (var p in pages) if (p.Id == id) return p;
            return null;
        }

        private static PageDef NewPage(BridgeMenu st, string id, IDictionary<string, object> d)
        {
            var p = new PageDef(id, id) { Origin = EntryOrigin.Bridge, Wire = d, Menu = st.Menu };
            if (d != null) { WireReader.ReadPage(p, d, st.Client); pageRevs.Set(p, WireReader.Rev(d)); }
            return p;
        }

        private static void OnPage(BridgeClient c, IDictionary<string, object> d)
        {
            var st = OwnedMenu(c, d, "page");
            if (st == null) return;
            string pid = WireReader.Str(d, "page") ?? "page";
            if (st.Rebuilding != null)
            {
                var rp = FindIn(st.Rebuilding, pid);
                if (rp == null) st.Rebuilding.Add(NewPage(st, pid, d));
                else { rp.Wire = d; WireReader.ReadPage(rp, d, c); pageRevs.Set(rp, WireReader.Rev(d)); }
                return;
            }
            if (WireReader.Bool(d, "dyn")) return;   // a stray dynamic message outside a build: ignore
            var p = st.Menu.FindPage(pid);
            if (p == null) st.Menu.AddPage(NewPage(st, pid, d));
            else if (!ReferenceEquals(p.Wire, d)) { p.Wire = d; WireReader.ReadPage(p, d, c); pageRevs.Set(p, WireReader.Rev(d)); }
            st.StructureDirty = true;
            structureChanged = true;
        }

        private static void OnEntry(BridgeClient c, IDictionary<string, object> d)
        {
            var st = OwnedMenu(c, d, "entry");
            if (st == null) return;
            string pid = WireReader.Str(d, "page") ?? "page";
            PageDef p;
            if (st.Rebuilding != null)
            {
                p = FindIn(st.Rebuilding, pid);
                if (p == null) { p = NewPage(st, pid, null); st.Rebuilding.Add(p); }
                p.Add(WireReader.CreateEntry(d, c));
                return;
            }
            if (WireReader.Bool(d, "dyn")) return;
            p = st.Menu.FindPage(pid);
            if (p == null) { p = NewPage(st, pid, null); st.Menu.AddPage(p); }
            var e = WireReader.CreateEntry(d, c);
            p.Add(e);
            pendingResync.Add(e);
            st.StructureDirty = true;
            structureChanged = true;
        }

        private static object OnControl(BridgeClient c, IDictionary<string, object> d)
        {
            string what = WireReader.Str(d, "control");
            var nav = ServiceHub.Navigator;
            switch (what)
            {
                case "open":
                {
                    Flush();
                    string mid = WireReader.Str(d, "menu"), pid = WireReader.Str(d, "page");
                    var st = FindMenu(mid);
                    if (st != null && st.DynBuild != null) st.Menu.EnsurePagesBuilt(false);
                    if (nav == null) { Plugin.LogOnce("bridge:nonav", "ModMenu.Open: the panel host is not available"); return null; }
                    try { nav.Open(mid, pid); } catch (Exception e) { Plugin.LogOnce("bridge:openex", "ModMenu.Open failed: " + e.Message); }
                    return null;
                }
                case "close":
                    if (nav != null) { try { nav.Close(); } catch (Exception e) { Plugin.LogOnce("bridge:closeex", "ModMenu.Close failed: " + e.Message); } }
                    return null;
                case "toast":
                {
                    string text = WireReader.Str(d, "text") ?? "";
                    var kind = (ToastKind)WireReader.Int(d, "kind");
                    float secs = Mathf.Clamp(WireReader.Flt(d, "seconds", 3f), 0.5f, 30f);
                    var pop = ServiceHub.Popups;
                    if (pop != null) { try { pop.Toast(text, kind, secs); return null; } catch (Exception e) { Plugin.LogOnce("bridge:toastex", "toast failed: " + e.Message); } }
                    Plugin.Log.LogInfo("toast from " + c.DisplayName + " (" + kind + "): " + text);
                    return null;
                }
                case "refresh":
                    Flush();
                    foreach (var st in menus.Values) if (st.DynBuild != null) st.Menu.EnsurePagesBuilt(false);
                    if (nav != null) { try { nav.Refresh(); } catch { } }
                    return null;
                case "events":
                    events.Add(new EventSub
                    {
                        Client = c,
                        Opened = WireReader.Raw(d, "onOpened") as Action<string>,
                        Closed = WireReader.Raw(d, "onClosed") as Action,
                    });
                    return null;
                case "asButton":
                    AutoConfigHints.MarkButton(WireReader.Raw(d, "entry") as BepInEx.Configuration.ConfigEntryBase);
                    return null;
                case "hideInAutoConfig":
                    AutoConfigHints.MarkHidden(WireReader.Raw(d, "entry") as BepInEx.Configuration.ConfigEntryBase);
                    return null;
                default:
                    Plugin.LogOnce("bridge:ctl:" + what, c.DisplayName + ": unknown control '" + what + "' (newer bridge?) ignored");
                    return null;
            }
        }

        private static object OnQuery(IDictionary<string, object> d)
        {
            switch (WireReader.Str(d, "query"))
            {
                case "isOpen": return IsOpenNow();
                case "openMenuId": return OpenMenuIdNow();
                case "hostVersion": return Plugin.PluginVersion;
                default: return null;
            }
        }

        private static bool IsOpenNow()
        {
            var nav = ServiceHub.Navigator;
            if (nav == null) return false;
            try { return nav.IsOpen; } catch { return false; }
        }

        private static string OpenMenuIdNow()
        {
            var nav = ServiceHub.Navigator;
            if (nav == null) return null;
            try
            {
                if (!nav.IsOpen) return null;
                var m = nav.CurrentMenu;
                return m != null && !m.IsHome ? m.Id : null;
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------ dynamic pages

        /// MenuDef.RebuildPages of a bridge menu with DynamicPages. Builds into a fresh list and swaps only on success,
        /// so a throwing build keeps the previous pages (EnsurePagesBuilt then returns false).
        internal static void Rebuild(BridgeMenu st)
        {
            if (st.DynBuild == null) return;
            if (st.Rebuilding != null) throw new InvalidOperationException("DynamicPages build of " + st.Menu.Id + " re-entered");
            st.Rebuilding = new List<PageDef>();
            List<PageDef> built;
            try { st.DynBuild(); }
            catch (Exception e)
            {
                st.Rebuilding = null;
                WireReader.ReportMenu(st.Menu.Id, "DynamicPages build", e);
                throw;
            }
            built = st.Rebuilding;
            st.Rebuilding = null;
            st.Menu.Pages.Clear();
            foreach (var p in built) st.Menu.AddPage(p);
            foreach (var p in built)
                foreach (var e in p.Entries) e.Resync?.Invoke(e);
            st.Rebuilds++;
            MarkSubPages(st.Menu);
            MenuRegistry.Bump();
        }

        private static void BuildIfNeeded(BridgeMenu st, bool force)
        {
            if (st.DynBuild == null) return;
            st.Menu.EnsurePagesBuilt(force);
        }

        // ------------------------------------------------------------------ ticks

        /// Applies everything received so far (end-of-frame re-reads, first dynamic builds, structure bumps).
        internal static void Flush()
        {
            if (pendingResync.Count > 0)
            {
                var list = pendingResync.ToArray();
                pendingResync.Clear();
                foreach (var e in list) { try { e.Resync?.Invoke(e); } catch { } }
            }
            if (pendingMenus.Count > 0)
            {
                var list = pendingMenus.ToArray();
                pendingMenus.Clear();
                foreach (var st in list)
                {
                    ResyncMenu(st);
                    if (st.NeedsInitialBuild) { st.NeedsInitialBuild = false; BuildIfNeeded(st, true); }
                }
            }
            if (structureChanged)
            {
                structureChanged = false;
                foreach (var st in menus.Values)
                    if (st.StructureDirty) { st.StructureDirty = false; MarkSubPages(st.Menu); }
                MenuRegistry.Bump();
            }
        }

        private static void ResyncMenu(BridgeMenu st)
        {
            int r = WireReader.Rev(st.Wire);
            if (r == st.SeenRev) return;
            st.SeenRev = r;
            bool hadDyn = st.DynBuild != null;
            try { WireReader.ReadMenu(st); }
            catch (Exception e) { Plugin.LogOnce("bridge:menuread:" + st.Menu.Id, "re-reading menu " + st.Menu.Id + " failed: " + e.Message); }
            if (!hadDyn && st.DynBuild != null)                             // DynamicPages added after Menu()
            {
                st.NeedsInitialBuild = false;
                BuildIfNeeded(st, true);
            }
            MenuRegistry.Bump();
        }

        /// Re-reads every bridge menu, page and entry whose rev changed (once a second).
        private static void FullResync()
        {
            foreach (var st in menus.Values)
            {
                ResyncMenu(st);
                foreach (var p in st.Menu.Pages)
                {
                    if (p.Wire != null)
                    {
                        int r = WireReader.Rev(p.Wire);
                        if (r != pageRevs.Get(p)) { pageRevs.Set(p, r); WireReader.ReadPage(p, p.Wire, st.Client); }
                    }
                    foreach (var e in p.Entries) { try { e.Resync?.Invoke(e); } catch { } }
                }
            }
        }

        /// SubPage targets are not tabs.
        private static void MarkSubPages(MenuDef m)
        {
            HashSet<string> targets = null;
            foreach (var p in m.Pages)
                foreach (var e in p.Entries)
                    if (e.Kind == EntryKind.SubPage && e.Layout?.PageId != null)
                        (targets ?? (targets = new HashSet<string>())).Add(e.Layout.PageId);
            foreach (var p in m.Pages) p.IsSubPage = targets != null && targets.Contains(p.Id);
        }

        private static void WatchNavigator()
        {
            bool open = IsOpenNow();
            string menuId = open ? OpenMenuIdNow() : null;
            if (menuId != null && !menus.ContainsKey(menuId)) menuId = null;   // only bridge menus get OnOpen/OnClose
            if (open != wasOpen)
            {
                wasOpen = open;
                string id = open ? OpenMenuIdNow() : null;
                foreach (var s in events.ToArray())
                {
                    try
                    {
                        if (open) s.Opened?.Invoke(id);
                        else s.Closed?.Invoke();
                    }
                    catch (Exception e) { WireReader.ReportMenu(s.Client.DisplayName, open ? "Events onOpened" : "Events onClosed", e); }
                }
            }
            if (menuId != shownMenuId)
            {
                var prev = FindMenu(shownMenuId);
                shownMenuId = menuId;
                if (prev != null && prev.OnClose != null)
                {
                    try { prev.OnClose(); } catch (Exception e) { WireReader.ReportMenu(prev.Menu.Id, "OnClose", e); }
                }
                var cur = FindMenu(menuId);
                if (cur != null)
                {
                    BuildIfNeeded(cur, false);
                    if (cur.OnOpen != null)
                    {
                        try { cur.OnOpen(); } catch (Exception e) { WireReader.ReportMenu(cur.Menu.Id, "OnOpen", e); }
                    }
                }
            }
        }

        internal static void Tick()
        {
            if (offThread.Count > 0)
            {
                Assembly[] list;
                lock (offThread) { list = offThread.ToArray(); offThread.Clear(); }
                foreach (var a in list) TryAttach(a);
            }
            Flush();
            float now = Time.realtimeSinceStartup;
            if (now >= nextScan) { nextScan = now + 1f; FullResync(); }
            WatchNavigator();
            if (now >= nextDyn)
            {
                nextDyn = now + 0.25f;
                var st = FindMenu(shownMenuId);
                if (st != null) BuildIfNeeded(st, false);
            }
            if (!lateRescanDone && now - startTime > 5f) { lateRescanDone = true; ScanAll(); }
            Flush();
        }

        /// Lives on the manager's DontDestroyOnLoad host object.
        internal sealed class Runner : MonoBehaviour
        {
            private bool failed;
            private void LateUpdate()
            {
                if (failed) return;
                try { Tick(); }
                catch (Exception e)
                {
                    // never per-frame spam: one error, then retry after a pause
                    Plugin.LogOnce("bridge:tick", "Bridge tick failed: " + e);
                    failed = true;
                    Invoke(nameof(Resume), 2f);
                }
            }
            private void Resume() { failed = false; }
        }
    }
}
