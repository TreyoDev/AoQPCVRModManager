// AoQ Mod Manager v2: one page (a tab of a menu, a sub page, a home page) (WP1).
using System;
using System.Collections.Generic;

namespace AoQModManager.Model
{
    internal sealed class PageDef
    {
        internal string Id;
        internal string Title;
        internal string Description;          // landing text, rich, collapsible, scrolls
        internal Func<string> DescriptionGetter;
        internal ImageRef HeaderImage;
        internal float HeaderImageHeightMm = 60f;
        internal EntryFlags Flags;            // Advanced -> hidden unless ShowAdvanced
        internal ImageRef Icon;
        internal string BadgeText;            // tab badge, e.g. the Updates count ("2")
        internal Func<string> BadgeGetter;
        internal bool IsSubPage;              // reached through a SubPage entry, not listed as a tab
        internal EntryOrigin Origin;
        internal MenuDef Menu;                // owning menu (null for home pages)

        internal readonly List<EntryDef> Entries = new List<EntryDef>();

        /// Pages whose content depends on runtime state (home pages: Mods, Updates, Browse, Manage) rebuild their
        /// Entries through this when shown and when Revision changes. Called on the main thread inside try/catch.
        internal Action<PageDef> Build;
        internal Func<int> Revision;
        internal int BuiltRevision = int.MinValue;

        /// Bridge pages (WP4) keep their wire dictionary for live modifiers.
        internal IDictionary<string, object> Wire;

        internal PageDef(string id, string title) { Id = id; Title = title; }

        internal PageDef Add(EntryDef e) { Entries.Add(e); return this; }

        internal string CurrentDescription
        {
            get
            {
                if (DescriptionGetter == null) return Description;
                try { return DescriptionGetter(); } catch { return Description; }
            }
        }

        /// Runs Build if the page has one and it is stale (or force). Returns false if Build threw (entries kept).
        internal bool EnsureBuilt(bool force, Action<Exception> onError = null)
        {
            if (Build == null) return true;
            int rev = 0;
            try { rev = Revision != null ? Revision() : 0; } catch { }
            if (!force && Revision != null && rev == BuiltRevision) return true;
            try
            {
                Entries.Clear();
                Build(this);
                BuiltRevision = rev;
                return true;
            }
            catch (Exception e) { onError?.Invoke(e); return false; }
        }

        public override string ToString() => "page " + Id + " '" + Title + "' (" + Entries.Count + " entries)";
    }
}
