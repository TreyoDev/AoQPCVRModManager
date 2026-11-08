// AoQ Mod Manager v2: the home menu (WP5). Spec 3.2 / 5.
//
// The home tab column is a MenuDef with Id MenuDef.HomeId (it is NOT in MenuRegistry, which only holds child menus).
// Tabs in order: Mods, Updates, Browse, Manage, Settings; the renderer (WP2) adds one tab per MenuRegistry child menu
// after them and draws HomeMenu.CloseGame at the bottom of the column.
//
// Contract for the other packages:
//   HomeMenu.Menu                       the home MenuDef (created on first use, any time, any order)
//   HomeMenu.SetPage(page, order)       add or replace (same Id) a home tab; tabs are kept sorted by order.
//                                       WP6 replaces the placeholder "updates" / "browse" pages with its real ones
//                                       (order HomeMenu.UpdatesOrder / BrowseOrder), e.g. in RegistrySubsystem.Init.
//   HomeMenu.Find(id)                   ModsId, UpdatesId, BrowseId, ManageId, SettingsId
//   HomeMenu.CloseGame                  the red "Close Game" trigger (Id "CloseGame" -> MM_CloseGame), confirm popup
//   HomeMenu.Revision                   bumped when the tab set changes
// Main thread only.
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using UnityEngine;

namespace AoQModManager.Home
{
    internal static class HomeMenu
    {
        internal const string ModsId = "mods", UpdatesId = "updates", BrowseId = "browse", ManageId = "manage", SettingsId = "settings";
        internal const int ModsOrder = 10, UpdatesOrder = 20, BrowseOrder = 30, ManageOrder = 40, SettingsOrder = 50;

        private static MenuDef menu;
        private static readonly Dictionary<string, int> order = new Dictionary<string, int>();
        private static EntryDef closeGame;

        internal static int Revision { get; private set; }

        internal static MenuDef Menu
        {
            get
            {
                if (menu == null)
                {
                    menu = new MenuDef(MenuDef.HomeId, "Mod Manager")
                    {
                        Origin = EntryOrigin.Builtin,
                        NamePrefix = MenuDef.DefaultNamePrefix,
                        OwnerPluginGuid = Plugin.PluginGuid,
                        OwnerAssembly = typeof(HomeMenu).Assembly,
                        Description = "Mods, updates and settings.",
                    };
                    // WP6 pages are placeholders until the update engine registers its own (same id replaces them).
                    SetPage(Placeholder(UpdatesId, "Updates"), UpdatesOrder);
                    SetPage(Placeholder(BrowseId, "Browse"), BrowseOrder);
                }
                return menu;
            }
        }

        internal static PageDef Find(string id) => Menu.FindPage(id);

        /// Adds or replaces (same Id) a home tab and keeps the tabs sorted by order (stable).
        internal static PageDef SetPage(PageDef page, int sortOrder)
        {
            if (page == null || string.IsNullOrEmpty(page.Id)) return page;
            var m = Menu;
            page.Origin = EntryOrigin.Builtin;
            order[page.Id] = sortOrder;
            m.AddPage(page);
            page.Menu = null;   // home pages have no owning child menu (PageDef.Menu contract)
            var sorted = new List<PageDef>(m.Pages);
            // stable sort by order
            for (int i = 1; i < sorted.Count; i++)
            {
                var x = sorted[i]; int j = i - 1; int ox = OrderOf(x);
                while (j >= 0 && OrderOf(sorted[j]) > ox) { sorted[j + 1] = sorted[j]; j--; }
                sorted[j + 1] = x;
            }
            m.Pages.Clear();
            m.Pages.AddRange(sorted);
            Revision++;
            return page;
        }

        private static int OrderOf(PageDef p) => p != null && order.TryGetValue(p.Id, out int o) ? o : 1000;

        internal static bool IsPlaceholder(PageDef p) => p != null && p.BadgeText == null && p.Entries.Count == 1 && p.Entries[0].Id == "UpdateEnginePlaceholder";

        private static PageDef Placeholder(string id, string title)
        {
            var p = new PageDef(id, title) { Origin = EntryOrigin.Builtin };
            p.Add(new EntryDef(EntryKind.Text, "Not available")
            {
                Id = "UpdateEnginePlaceholder",
                Origin = EntryOrigin.Builtin,
                OwnerName = Plugin.PluginName,
                Layout = new LayoutSpec { RichText = "<i>The update engine is not available in this build of the Mod Manager.</i>" },
            });
            return p;
        }

        /// Red danger-styled "Close Game" button at the bottom of the home column, far from Close Menu (spec 5.6, v1 label kept). The trigger widget asks
        /// for confirmation (popup with ConfirmPrompt, or the inline "Confirm?" second click without popups).
        internal static EntryDef CloseGame
        {
            get
            {
                if (closeGame == null)
                {
                    closeGame = new EntryDef(EntryKind.Trigger, "Close Game")
                    {
                        Id = "CloseGame",
                        Origin = EntryOrigin.Builtin,
                        OwnerName = Plugin.PluginName,
                        Tooltip = "Quit Attack on Quest to the desktop (asks first).",
                        Trigger = new TriggerSpec
                        {
                            Run = QuitGame,
                            ButtonText = "Close Game",
                            Confirm = true,
                            ConfirmPrompt = "Quit Attack on Quest to the desktop now?\nThis is not the Close Menu button: the game itself closes.",
                        },
                    };
                }
                return closeGame;
            }
        }

        internal static void QuitGame()
        {
            Plugin.Log.LogInfo("Close Game confirmed: Application.Quit()");
            Application.Quit();
        }

        /// Opens the home menu on a tab (used by the Mods/Manage cross links). No-op without a navigator.
        internal static void ShowTab(string id)
        {
            var nav = ServiceHub.Navigator;
            var p = Find(id);
            if (nav == null || p == null) return;
            if (!nav.IsOpen || nav.CurrentMenu == null || !nav.CurrentMenu.IsHome) nav.Open(null, id);
            else nav.ShowTab(p);
        }
    }
}
