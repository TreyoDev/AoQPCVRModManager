// AoQ Mod Manager v2: the set of child menus (WP1). Written by BridgeHost (WP4) for mods using the bridge,
// read by the home tab column, the game-menu injector (shortcuts) and the hotkey handler (WP2), and the Mods page
// (MENU badge, "Open menu") (WP5). Main thread only.
using System;
using System.Collections.Generic;

namespace AoQModManager.Model
{
    internal static class MenuRegistry
    {
        private static readonly List<MenuDef> menus = new List<MenuDef>();

        /// Bumped on every add/remove/replace; UIs compare it instead of subscribing.
        internal static int Revision { get; private set; }

        /// Raised after a change (handlers are wrapped; a throwing handler never breaks registration).
        internal static event Action Changed;

        internal static IReadOnlyList<MenuDef> All => menus;

        internal static MenuDef Find(string id)
        {
            if (id == null) return null;
            foreach (var m in menus) if (m.Id == id) return m;
            return null;
        }

        /// Menus whose OwnerPluginGuid matches (a plugin may own several).
        internal static List<MenuDef> ForPlugin(string guid)
        {
            var r = new List<MenuDef>();
            if (guid != null) foreach (var m in menus) if (m.OwnerPluginGuid == guid) r.Add(m);
            return r;
        }

        /// Adds or replaces (same Id) a menu.
        internal static MenuDef Register(MenuDef m)
        {
            if (m == null || string.IsNullOrEmpty(m.Id)) throw new ArgumentException("menu needs an id");
            if (m.Id == MenuDef.HomeId) throw new ArgumentException("reserved menu id");
            int i = menus.FindIndex(x => x.Id == m.Id);
            if (i >= 0) menus[i] = m; else menus.Add(m);
            Bump();
            return m;
        }

        internal static bool Remove(string id)
        {
            int i = menus.FindIndex(x => x.Id == id);
            if (i < 0) return false;
            menus.RemoveAt(i);
            Bump();
            return true;
        }

        internal static void Bump()
        {
            Revision++;
            var h = Changed;
            if (h == null) return;
            foreach (Action a in h.GetInvocationList())
            {
                try { a(); } catch (Exception e) { Plugin.LogOnce("MenuRegistry.Changed:" + a.Method.Name, "MenuRegistry change handler threw: " + e); }
            }
        }
    }
}
