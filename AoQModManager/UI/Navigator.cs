// AoQ Mod Manager v2: navigation (WP2, spec 3.2; implements Services.INavigator).
// A stack: home tab column -> a child menu (its own tab column, "< Back") -> sub pages / mod detail views pushed on top.
// Close always closes everything. Main thread only.
//
// The home menu (Navigator.Home, id MenuDef.HomeId) holds the home pages by id: "mods", "updates", "browse",
// "manage", "settings". WP2 fills them with placeholders; WP5/WP6 replace them with Home.AddPage(new PageDef("mods",
// "Mods") {...}) (AddPage replaces by id, keeps the order). Child menus come from Model.MenuRegistry.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using UnityEngine;

namespace AoQModManager.UI
{
    internal sealed class Navigator : INavigator
    {
        internal const string ModsId = "mods", UpdatesId = "updates", BrowseId = "browse", ManageId = "manage", SettingsId = "settings";

        /// The home menu is WP5's Home.HomeMenu.Menu; WP2 adds a placeholder for any of the five home pages still missing
        /// (a package absent or failed), so the tab column always has Mods, Updates, Browse, Manage, Settings.
        internal static MenuDef Home
        {
            get
            {
                var m = AoQModManager.Home.HomeMenu.Menu;
                if (!placeholdersChecked)
                {
                    placeholdersChecked = true;
                    try { AddMissingPlaceholders(); }
                    catch (Exception e) { Plugin.LogOnce("home-placeholders", "adding home placeholder pages failed: " + e.Message); }
                }
                return m;
            }
        }

        private static bool placeholdersChecked;

        internal static Navigator Instance;

        private readonly Host.MenuHost host;
        private MenuDef menu = Home;
        private readonly List<PageDef> stack = new List<PageDef>();
        private PageDef lastHomeTab;
        private readonly Dictionary<PageDef, float> scrolls = new Dictionary<PageDef, float>();

        public event Action<string> Opened;
        public event Action Closed;

        internal Navigator(Host.MenuHost host) { this.host = host; Instance = this; }

        public bool IsOpen => host != null && host.IsOpen;
        public MenuDef CurrentMenu => menu;
        public PageDef CurrentPage => stack.Count > 0 ? stack[stack.Count - 1] : null;
        public IReadOnlyList<PageDef> Stack => stack;
        internal PageDef RootPage => stack.Count > 0 ? stack[0] : null;
        internal bool CanGoBack => stack.Count > 1 || (menu != null && !menu.IsHome);

        private static void AddMissingPlaceholders()
        {
            var H = AoQModManager.Home.HomeMenu.Menu;
            var want = new[]
            {
                new { Id = ModsId, Title = "Mods", What = "Installed mods and their settings.", Order = AoQModManager.Home.HomeMenu.ModsOrder },
                new { Id = UpdatesId, Title = "Updates", What = "Updates for installed mods.", Order = AoQModManager.Home.HomeMenu.UpdatesOrder },
                new { Id = BrowseId, Title = "Browse", What = "Mods you can install.", Order = AoQModManager.Home.HomeMenu.BrowseOrder },
                new { Id = ManageId, Title = "Changes", What = "Enable, disable and clean up mods.", Order = AoQModManager.Home.HomeMenu.ManageOrder },
                new { Id = SettingsId, Title = "Settings", What = "Mod Manager settings.", Order = AoQModManager.Home.HomeMenu.SettingsOrder },
            };
            foreach (var w in want)
                if (H.FindPage(w.Id) == null) AoQModManager.Home.HomeMenu.SetPage(Placeholder(w.Id, w.Title, w.What), w.Order);
        }

        private static PageDef Placeholder(string id, string title, string what)
        {
            var p = new PageDef(id, title) { Origin = EntryOrigin.Builtin };
            p.Add(new EntryDef(EntryKind.Header, title) { Origin = EntryOrigin.Builtin });
            p.Add(new EntryDef(EntryKind.Status, what) { Origin = EntryOrigin.Builtin, Status = new StatusSpec { Value = () => "not available in this build" } });
            return p;
        }

        // ---- INavigator ----

        public void Open(string menuId = null, string pageId = null)
        {
            try
            {
                MenuDef m = string.IsNullOrEmpty(menuId) || menuId == MenuDef.HomeId ? Home : MenuRegistry.Find(menuId);
                string err = null;
                if (m == null) { err = "Menu not found: " + menuId; m = Home; }
                m.EnsurePagesBuilt(false, e => Plugin.LogOnce("pages:" + m.Id, "building the pages of " + m + " threw: " + e));
                bool wasOpen = IsOpen;
                // a plain open (F5, the game menu's Mods button) returns to where the player left the manager this session
                if (!wasOpen && pageId == null && m.IsHome && err == null && TryResume()) return;
                PageDef p = pageId != null ? m.FindPage(pageId) : null;
                if (pageId != null && p == null && err == null) err = "Page not found: " + pageId;
                if (p == null) p = FirstTab(m);
                SetMenu(m, wasOpen);
                stack.Clear();
                scrolls.Clear();
                if (p != null && p.IsSubPage) { var f = FirstTab(m); if (f != null && f != p) stack.Add(f); }
                if (p != null) stack.Add(p);
                if (m.IsHome && stack.Count > 0) lastHomeTab = stack[0];
                if (!wasOpen)
                {
                    if (host == null || !host.ShowPanel()) return;
                    RaiseOpened();
                }
                Panel.RequestFull();
                if (err != null) ShowError(err);
            }
            catch (Exception e) { Plugin.LogOnce("nav-open", "opening the Mod Manager failed: " + e); }
        }

        // last location (menu + page stack) when the panel closed; this session only (statics are not saved)
        private MenuDef resumeMenu;
        private List<PageDef> resumeStack;

        private bool TryResume()
        {
            var rm = resumeMenu; var rs = resumeStack;
            resumeMenu = null; resumeStack = null;
            if (rm == null || rs == null || rs.Count == 0 || rs[0] == null) return false;
            try
            {
                if (!rm.IsHome && !ReferenceEquals(MenuRegistry.Find(rm.Id), rm)) return false;   // menu re-registered/removed
                rm.EnsurePagesBuilt(false, e => Plugin.LogOnce("pages:" + rm.Id, "building the pages of " + rm + " threw: " + e));
                if (!rm.Pages.Contains(rs[0])) return false;                                       // its root tab is gone
                SetMenu(rm, false);
                stack.Clear();
                scrolls.Clear();
                stack.AddRange(rs);
                if (rm.IsHome) lastHomeTab = stack[0];
                if (host == null || !host.ShowPanel()) return true;
                RaiseOpened();
                Panel.RequestFull();
                return true;
            }
            catch (Exception e) { Plugin.LogOnce("nav-resume", "reopening the last page failed: " + e.Message); return false; }
        }

        /// From a child menu: back to the manager's own tabs (the last home tab).
        internal void GoHome()
        {
            SetMenu(Home, IsOpen);
            stack.Clear();
            scrolls.Clear();
            var p = lastHomeTab != null && Home.Pages.Contains(lastHomeTab) ? lastHomeTab : FirstTab(Home);
            if (p != null) stack.Add(p);
            Panel.RequestFull();
        }

        public void Close()
        {
            try { host?.HidePanel(); }
            catch (Exception e) { Plugin.LogOnce("nav-close", "closing the Mod Manager failed: " + e); }
        }

        public void Push(PageDef page)
        {
            if (page == null) return;
            SaveScroll();
            stack.Add(page);
            Panel.RequestFull();
        }

        public void Back()
        {
            if (stack.Count > 1)
            {
                stack.RemoveAt(stack.Count - 1);
            }
            else if (menu != null && !menu.IsHome)
            {
                SetMenu(Home, IsOpen);
                stack.Clear();
                var p = lastHomeTab != null && Home.Pages.Contains(lastHomeTab) ? lastHomeTab : FirstTab(Home);
                if (p != null) stack.Add(p);
            }
            else return;
            Panel.RequestFull();
        }

        public void ShowTab(PageDef page)
        {
            if (page == null) return;
            var owner = Home.Pages.Contains(page) ? Home : page.Menu ?? menu;
            SetMenu(owner, IsOpen);
            stack.Clear();
            scrolls.Clear();
            stack.Add(page);
            if (owner.IsHome) lastHomeTab = page;
            Panel.RequestFull();
        }

        public void Refresh() => Panel.RequestBuild();

        public void ShowResult(string text) { if (!string.IsNullOrEmpty(text)) host?.Panel?.Note(text, false); }
        public void ShowError(string text) { if (!string.IsNullOrEmpty(text)) host?.Panel?.Note(text, true); }

        // ---- for the panel / host ----

        /// SubPage entries: a page of the current menu by id.
        internal void OpenPage(string id)
        {
            var p = menu?.FindPage(id) ?? Home.FindPage(id);
            if (p == null) { ShowError("Page not found: " + id); return; }
            Push(p);
        }

        /// Keeps the stack consistent with live menus (a menu re-registered or removed, dynamic pages rebuilt).
        internal void Validate(bool force)
        {
            if (menu != null && !menu.IsHome)
            {
                var live = MenuRegistry.Find(menu.Id);
                if (live == null) { SetMenu(Home, IsOpen); stack.Clear(); }
                else if (live != menu) { menu = live; }
            }
            if (menu == null) menu = Home;
            menu.EnsurePagesBuilt(force, e => Plugin.LogOnce("pages:" + menu.Id, "building the pages of " + menu + " threw: " + e));
            if (stack.Count > 0 && !menu.Pages.Contains(stack[0]))
            {
                var same = menu.FindPage(stack[0].Id);
                if (same != null) stack[0] = same;
                else { stack.Clear(); }
            }
            if (stack.Count == 0) { var f = FirstTab(menu); if (f != null) stack.Add(f); if (menu.IsHome) lastHomeTab = f; }
        }

        internal float TakeScroll(PageDef p)
        {
            if (p != null && scrolls.TryGetValue(p, out float s)) { scrolls.Remove(p); return s; }
            return 0f;
        }

        private void SaveScroll()
        {
            var p = CurrentPage;
            var panel = host?.Panel;
            if (p != null && panel != null) scrolls[p] = panel.Scroll;
        }

        internal static PageDef FirstTab(MenuDef m)
        {
            if (m == null) return null;
            var g = GateState.Capture();
            foreach (var p in m.Pages) if (!p.IsSubPage && Gates.IsVisible(p, g)) return p;
            foreach (var p in m.Pages) if (!p.IsSubPage) return p;
            return m.Pages.Count > 0 ? m.Pages[0] : null;
        }

        private void SetMenu(MenuDef m, bool open)
        {
            if (m == null || m == menu) return;
            if (open) CallMenu(menu, false);
            menu = m;
            if (open) CallMenu(menu, true);
        }

        private static void CallMenu(MenuDef m, bool open)
        {
            if (m == null || m.IsHome) return;
            var a = open ? m.OnOpen : m.OnClose;
            if (a == null) return;
            try { a(); }
            catch (Exception e) { Plugin.LogOnce((open ? "onopen:" : "onclose:") + m.Id, m + (open ? " OnOpen" : " OnClose") + " threw: " + e); }
        }

        private void RaiseOpened()
        {
            CallMenu(menu, true);
            var h = Opened;
            if (h != null)
                foreach (Action<string> a in h.GetInvocationList())
                {
                    try { a(menu.IsHome ? null : menu.Id); }
                    catch (Exception e) { Plugin.LogOnce("opened:" + a.Method.Name, "menu Opened handler threw: " + e); }
                }
            try { ServiceHub.Updates?.NotifyMenuOpened(); }
            catch (Exception e) { Plugin.LogOnce("notify-open", "update check on menu open threw: " + e); }
        }

        /// Called by the host whenever the panel went away (Close, game menu closed, scene change, focus loss).
        internal void OnPanelClosed()
        {
            if (menu != null && stack.Count > 0) { resumeMenu = menu; resumeStack = new List<PageDef>(stack); }
            CallMenu(menu, false);
            var h = Closed;
            if (h == null) return;
            foreach (Action a in h.GetInvocationList())
            {
                try { a(); }
                catch (Exception e) { Plugin.LogOnce("closed:" + a.Method.Name, "menu Closed handler threw: " + e); }
            }
        }
    }
}
