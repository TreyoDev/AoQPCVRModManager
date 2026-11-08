// AoQ Mod Manager v2: text block rows (WP3, spec 3.4/3.5): long rich text that wraps. maxLines 0 = the row grows to
// the text; > 0 = the row is that many lines tall and the text scrolls in place (thumbstick while the laser is on it,
// <row>_prev / <row>_next page buttons for click-only use; the scroll area is <row>_scroll). Text(Func<string>)
// is re-read at 4 Hz; when its height changes the row is measured again (Panel.InvalidateMeasure).
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class TextBlockWidget : IWidget
    {
        internal const float Size = 10.5f, PadX = 8f, PadY = 4f;
        internal static float LineH => Size * 1.32f;
        private static readonly System.Collections.Generic.Dictionary<int, float> linesH = new System.Collections.Generic.Dictionary<int, float>();

        /// Height of n lines of this font size, measured with TMP (cached; falls back to the estimate).
        internal static float LinesHeight(int n)
        {
            if (n <= 0) return 0f;
            if (linesH.TryGetValue(n, out float h)) return h;
            var p = Panel.Current;
            if (p == null || p.Root == null || Theme.Font == null) return n * LineH;
            var sb = new System.Text.StringBuilder("Xg");
            for (int i = 1; i < n; i++) sb.Append("\nXg");
            h = Theme.MeasureHeight(p.Root, sb.ToString(), Size, 500f);
            if (h <= 1f) return n * LineH;
            linesH[n] = h;
            return h;
        }

        public RectTransform Rect { get; }
        private readonly Image bg;
        private readonly ScrollArea area;
        private readonly TMP_Text text;
        private readonly Button prev, next;
        private EntryDef entry;
        private WidgetContext ctx;
        private string shown;
        private float measuredFor = -1f;

        internal TextBlockWidget(RectTransform parent)
        {
            bg = Theme.MakeImage(parent, "row", 0f, 0f, Panel.ContentW, 40f, new Color(1f, 1f, 1f, 0.06f), Theme.Round, true);
            Rect = bg.rectTransform;
            area = new ScrollArea(Rect, "row_scroll", PadX, PadY, Panel.ContentW - 2f * PadX, 32f, true);
            text = Theme.MakeText(area.Content, "Text", 0f, 0f, area.Width, 32f, "", Size, Theme.LabelColor, TextAlignmentOptions.TopLeft);
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;
            prev = Theme.MakeButton(Rect, "row_prev", Panel.ContentW - 26f, 3f, 22f, 16f, "^", () => area.Page(-1), Theme.TabColor, 9f);
            next = Theme.MakeButton(Rect, "row_next", Panel.ContentW - 26f, 21f, 22f, 16f, "v", () => area.Page(1), Theme.TabColor, 9f);
        }

        internal static string Read(EntryDef e)
        {
            var l = e?.Layout;
            if (l == null) return e?.Label ?? "";
            if (l.RichTextGetter != null)
            {
                try { return l.RichTextGetter() ?? ""; }
                catch (Exception x) { if (e.Fail(x)) Plugin.Log.LogWarning("text of " + e + " threw: " + x.Message); return "<color=" + Theme.ErrorHex + ">Error: " + e.LastError + "</color>"; }
            }
            return l.RichText ?? e.Label ?? "";
        }

        private static float TextHeight(string s, float width)
        {
            var p = Panel.Current;
            return Theme.MeasureHeight(p != null ? p.Root : null, s, Size, width);
        }

        internal static float Measure(EntryDef e, float widthMm)
        {
            string s = Read(e);
            int max = e?.Layout != null ? e.Layout.MaxLines : 0;
            float full = TextHeight(s, widthMm - 2f * PadX - (max > 0 ? 28f : 0f));
            float h = full;
            if (max > 0) h = Mathf.Min(full, LinesHeight(max));
            return Mathf.Max(LineH, h) + 2f * PadY;
        }

        public void Bind(EntryDef e, WidgetContext c)
        {
            entry = e; ctx = c;
            string n = Naming.Row(c?.NamePrefix ?? MenuDef.DefaultNamePrefix, e);
            if (Rect.name != n) { Rect.name = n; area.Viewport.name = n + "_scroll"; prev.name = n + "_prev"; next.name = n + "_next"; }
            shown = null;
            area.ScrollTo(0f);
            Tick();
        }

        public void Tick()
        {
            if (entry == null) return;
            string s = Read(entry);
            float rowH = Rect.sizeDelta.y;
            if (s != shown || Mathf.Abs(rowH - measuredFor) > 0.5f)
            {
                bool changed = shown != null && s != shown;
                shown = s;
                measuredFor = rowH;
                int max = entry.Layout != null ? entry.Layout.MaxLines : 0;
                float w = Panel.ContentW - 2f * PadX;
                float full = TextHeight(s, w - (max > 0 ? 28f : 0f));
                bool scrolls = max > 0 && full > LinesHeight(max) + 1f;
                float aw = scrolls ? w - 28f : w;
                if (scrolls) full = TextHeight(s, aw);
                Theme.SetText(text, s);
                text.rectTransform.sizeDelta = new Vector2(aw, full + 2f);
                float viewH = Mathf.Max(LineH, rowH - 2f * PadY);
                area.Resize(aw, viewH);
                area.SetContentHeight(full + 2f);
                Theme.SetActive(prev, scrolls);
                Theme.SetActive(next, scrolls);
                if (scrolls) { Theme.Place((RectTransform)next.transform, Panel.ContentW - 26f, Mathf.Max(21f, rowH - 19f), 22f, 16f); }
                // the row was measured for other text: measure again at the next refresh
                float want = Measure(entry, Panel.ContentW);
                if (changed && Mathf.Abs(want - rowH) > 1f) Panel.InvalidateMeasure(entry);
            }
        }

        public void Unbind()
        {
            if (TextFx.Hovered == area) TextFx.Hovered = null;
            entry = null; ctx = null; shown = null;
        }

        internal ScrollArea Area => area;
    }

    internal sealed class TextBlockFactory : IWidgetFactory
    {
        public string PoolKey => "textblock";
        public int Priority => AdvancedWidgets.Priority;
        public bool Handles(EntryDef e) => e != null && e.Kind == EntryKind.Text;
        public IWidget Create(RectTransform parent, WidgetContext ctx) => new TextBlockWidget(parent);
        public float MeasureMm(EntryDef e, float widthMm) => TextBlockWidget.Measure(e, widthMm);
    }
}
