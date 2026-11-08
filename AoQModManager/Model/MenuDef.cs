// AoQ Mod Manager v2: a menu = a tab column of pages (WP1).
// The home menu is a MenuDef too (Id = MenuDef.HomeId). Child menus come from the bridge (WP4) and
// get a tab in the home column (MM_Menu_<id>) and optionally a pinned game-menu shortcut button.
using System;
using System.Collections.Generic;
using System.Reflection;

namespace AoQModManager.Model
{
    internal sealed class MenuDef
    {
        internal const string HomeId = "aoq.modManager.home";
        internal const string DefaultNamePrefix = "MM_";

        internal string Id;
        internal string Title;
        internal string Description;
        internal ImageRef Icon;
        internal EntryOrigin Origin;

        // ownership: which assembly/plugin registered it (relative image paths, linking a menu to its mod row)
        internal Assembly OwnerAssembly;
        internal string OwnerLocation;        // assembly file path (BaseDir for ImageRef.File)
        internal string OwnerPluginGuid;      // BepInPlugin GUID when known

        // presentation
        internal string NamePrefix = DefaultNamePrefix;
        internal Func<string> Status;         // title bar status, e.g. "HOST 2/4"
        internal string[] Views;              // ViewSwitch buttons above the tabs
        internal Func<int> GetView;
        internal Action<int> SetView;
        internal bool HideAutoConfig;         // no "All settings" tab

        // game-menu shortcut and flat hotkey
        internal bool Shortcut;
        internal string ShortcutLabel;        // null = Title
        internal int ShortcutOrder = 100;
        internal string Hotkey;               // KeyCode name, "" / null = none

        internal Action OnOpen, OnClose;

        internal readonly List<PageDef> Pages = new List<PageDef>();

        // DynamicPages (spec 4.2): rebuild every page when Revision changes (checked 4x/s while open)
        internal Func<int> PagesRevision;
        internal Action<MenuDef> RebuildPages;
        internal int BuiltPagesRevision = int.MinValue;

        internal IDictionary<string, object> Wire;   // bridge menu message (WP4)

        internal MenuDef(string id, string title) { Id = id; Title = title; }

        internal bool IsHome => Id == HomeId;

        internal PageDef FindPage(string id)
        {
            if (id == null) return null;
            foreach (var p in Pages) if (p.Id == id) return p;
            return null;
        }

        internal PageDef AddPage(PageDef p)
        {
            p.Menu = this;
            int i = Pages.FindIndex(x => x.Id == p.Id);
            if (i >= 0) Pages[i] = p; else Pages.Add(p);
            return p;
        }

        /// Runs RebuildPages when stale (or force). Returns false if it threw (pages kept as they were).
        internal bool EnsurePagesBuilt(bool force, Action<Exception> onError = null)
        {
            if (RebuildPages == null) return true;
            int rev = 0;
            try { rev = PagesRevision != null ? PagesRevision() : 0; } catch { }
            if (!force && rev == BuiltPagesRevision) return true;
            try
            {
                RebuildPages(this);
                foreach (var p in Pages) p.Menu = this;
                BuiltPagesRevision = rev;
                return true;
            }
            catch (Exception e) { BuiltPagesRevision = rev; onError?.Invoke(e); return false; }   // retry only on a new revision or an explicit refresh
        }

        public override string ToString() => "menu " + Id + " '" + Title + "' (" + Pages.Count + " pages)";
    }
}
