// AoQ Mod Manager v2: variable-height row layout of a page (WP2, spec 3.3).
// A page's visible entries become RowItems (one per entry, or several for expanding kinds like List/Table) with a
// measured height and a y offset. Only items intersecting the viewport get views (Panel + RowPool).
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;

namespace AoQModManager.UI
{
    /// One laid-out row. For a plain entry Sub = -1; expanding kinds add sub rows (Sub >= 0, Item/Action set).
    internal sealed class RowItem
    {
        internal EntryDef Entry;
        internal IWidgetFactory Factory;      // null = placeholder row
        internal string PoolKey;
        internal int Sub = -1;
        internal string SubKind;              // expander-defined ("title", "item", "action", "more", ...)
        internal object Item;                 // list item of a sub row
        internal ListActionDef Action;        // list action of a sub row
        internal string Text;                 // display text of a sub row
        internal string Name;                 // GameObject name of the row root
        internal string Key;                  // stable identity: a view showing the same key is kept (spec 3.3)
        internal bool Selected;
        internal float Y, H;                  // mm, y from the top of the content
    }

    /// Factory side of an expanding kind: adds the sub rows for an entry (called every refresh while the page shows).
    internal interface IRowExpander
    {
        void Expand(EntryDef e, WidgetContext ctx, List<RowItem> into);
    }

    /// Widget side of an expanding kind: shows one sub row (Bind is still called first with the entry).
    internal interface ISubRowWidget
    {
        void BindRow(RowItem row);
    }

    internal sealed class RowLayout
    {
        internal readonly List<RowItem> Items = new List<RowItem>();
        internal float Total;                 // content height incl. gaps

        /// First item whose bottom edge is below y (binary search; Items are sorted by Y).
        internal int FirstAt(float y)
        {
            int lo = 0, hi = Items.Count - 1, r = Items.Count;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                var it = Items[mid];
                if (it.Y + it.H >= y) { r = mid; hi = mid - 1; } else lo = mid + 1;
            }
            return r;
        }

        /// Assigns Y offsets (gap between rows) and Total.
        internal void Arrange(float gap)
        {
            float y = 0f;
            for (int i = 0; i < Items.Count; i++)
            {
                Items[i].Y = y;
                y += Items[i].H + (i < Items.Count - 1 ? gap : 0f);
            }
            Total = y;
        }

        /// Unique keys: a second row with the same key gets "#2", ... (two rows with the same label).
        internal void Dedupe()
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var it in Items)
            {
                if (seen.TryGetValue(it.Key, out int n)) { seen[it.Key] = n + 1; it.Key = it.Key + "#" + (n + 1); }
                else seen[it.Key] = 1;
            }
        }
    }
}
