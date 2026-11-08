// AoQ Mod Manager v2: widget contract between the panel/row renderer (WP2) and the widget families (WP2 core,
// WP3 advanced) (WP1).
//
// The renderer keeps a virtualized list of rows (spec 3.3). For each visible EntryDef it asks WidgetCatalog.Find
// for a factory, takes a pooled IWidget with the factory's PoolKey (or Create()s one), Bind()s it, and calls Tick()
// at 4 Hz while visible. Rows scrolled out are Unbind()ed and returned to the pool. Heights come from Measure, so
// rows can be measured without a view.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using UnityEngine;

namespace AoQModManager.Services
{
    internal interface IWidget
    {
        /// The row's root (a child of the content well). Its name is set by Bind (UI/Naming.cs scheme, spec 3.8).
        RectTransform Rect { get; }
        /// Shows entry. Must not throw for bad mod data: catch, record entry.Fail(e), show a placeholder.
        void Bind(EntryDef entry, WidgetContext ctx);
        /// Re-read getters (4 Hz while visible, and right after any user change). Cheap.
        void Tick();
        /// Called before the view is pooled; drop references to the entry and stop coroutines/holds.
        void Unbind();
    }

    internal interface IWidgetFactory
    {
        /// Pool bucket: views with the same key are interchangeable.
        string PoolKey { get; }
        /// Higher wins when several factories handle an entry (e.g. a Slider factory over the plain stepper).
        int Priority { get; }
        bool Handles(EntryDef entry);
        IWidget Create(RectTransform parent, WidgetContext ctx);
        /// Row height in mm for the given content width (single-line rows 26, headers 22; text blocks measured).
        float MeasureMm(EntryDef entry, float widthMm);
    }

    /// What a widget may use from its surroundings. Built by the renderer (WP2) per page.
    internal sealed class WidgetContext
    {
        internal MenuDef Menu;
        internal PageDef Page;
        internal string NamePrefix = MenuDef.DefaultNamePrefix;
        internal GateState Gates;                    // snapshot of this refresh
        internal IPopupHost Popups;                  // may be null (WP3 not present): fall back to inline methods
        internal Action<string> ShowTip;             // footer tooltip (hover)
        internal Action<string> ShowResult;          // footer result text
        internal Action<EntryDef, Exception> ReportError;   // red footer + log once (EntryDef.Fail)
        internal Action<EntryDef> ValueChanged;      // after a successful Set: OnChanged, re-tick, ConfigEntry save is BepInEx's
        internal Action<string> OpenPage;            // SubPage entries: page id in the current menu
        internal Func<UnityEngine.Object> Font;      // TMP font asset from Theme (null until the game menu exists)
    }

    /// Registry of widget factories. WP2/WP3 register theirs in their subsystem's Init.
    internal static class WidgetCatalog
    {
        private static readonly List<IWidgetFactory> factories = new List<IWidgetFactory>();

        internal static IReadOnlyList<IWidgetFactory> All => factories;

        internal static void Register(IWidgetFactory f)
        {
            if (f == null) return;
            factories.RemoveAll(x => x.PoolKey == f.PoolKey);
            factories.Add(f);
        }

        /// Highest-priority factory handling the entry; null = the renderer shows its placeholder row.
        internal static IWidgetFactory Find(EntryDef e)
        {
            IWidgetFactory best = null;
            foreach (var f in factories)
            {
                bool ok;
                try { ok = f.Handles(e); } catch { ok = false; }
                if (ok && (best == null || f.Priority > best.Priority)) best = f;
            }
            return best;
        }
    }
}
