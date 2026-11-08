// AoQ Mod Manager v2: table rows (WP3, spec 3.4): typed Table<T> from the API. Expanded into sub rows like lists so
// long tables stay virtualized: title <row>, column headers <row>_Header with buttons <row>_Col_<column> (click
// sorts when Sortable: first click ascending, again descending; numbers compare as numbers), data rows <row>_Row<i>
// with per-row action buttons <row>_Row<i>_<Action>, then "... N more" past MaxRows. Rows re-read at 4 Hz.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class TableFactory : IWidgetFactory, IRowExpander
    {
        internal const char CellSep = '\t';   // also what the footer shows on hover (TMP renders a tab as space)
        public string PoolKey => "table";
        public int Priority => AdvancedWidgets.Priority;
        public bool Handles(EntryDef e) => e != null && e.Kind == EntryKind.Table && e.Table != null;
        public IWidget Create(RectTransform parent, WidgetContext ctx) => new TableRowWidget().Create(parent, false, Theme.ItemColor);
        public float MeasureMm(EntryDef e, float widthMm) => Theme.RowH;

        public void Expand(EntryDef e, WidgetContext ctx, List<RowItem> into)
        {
            var T = e.Table;
            string prefix = ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix;
            string rowName = Naming.Row(prefix, e);
            string baseKey = "table:" + rowName;
            if (!string.IsNullOrEmpty(Theme.StripTags(e.Label)))
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = 0, SubKind = "title", Text = e.Label, Name = rowName, Key = baseKey + ":title", H = Theme.HeaderH });
            into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = 0, SubKind = "header", Name = rowName + "_Header", Key = baseKey + ":header", H = 22f });
            var rows = new List<KeyValuePair<object, string[]>>();
            try
            {
                IEnumerable items = T.Items != null ? T.Items() : null;
                if (items != null)
                    foreach (var it in items)
                    {
                        string[] cells;
                        try { cells = T.Cells != null ? T.Cells(it) : new[] { it?.ToString() ?? "" }; }
                        catch (Exception x) { if (e.Fail(Theme.Inner(x))) Plugin.Log.LogWarning("table " + e + " cells threw: " + Theme.Inner(x)); cells = new[] { "(error)" }; }
                        cells = cells != null ? (string[])cells.Clone() : new string[0];
                        for (int c = 0; c < cells.Length; c++) cells[c] = (cells[c] ?? "").Replace('\t', ' ').Replace('\n', ' ');
                        rows.Add(new KeyValuePair<object, string[]>(it, cells));
                        if (rows.Count > 5000) break;
                    }
            }
            catch (Exception x)
            {
                if (e.Fail(Theme.Inner(x))) Plugin.Log.LogWarning("table " + e + " items threw: " + Theme.Inner(x));
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = 0, SubKind = "empty", Text = "<color=" + Theme.ErrorHex + ">Error: " + e.LastError + "</color>",
                    Name = rowName + "_error", Key = baseKey + ":error", H = Theme.RowH });
                return;
            }
            int col = T.SortColumn;
            if (col >= 0)
            {
                bool desc = T.SortDescending;
                var idx = new List<int>();
                for (int i = 0; i < rows.Count; i++) idx.Add(i);
                idx.Sort((a, b) =>
                {
                    int c = CompareCells(Cell(rows[a].Value, col), Cell(rows[b].Value, col));
                    if (desc) c = -c;
                    return c != 0 ? c : a.CompareTo(b);
                });
                var sorted = new List<KeyValuePair<object, string[]>>(rows.Count);
                foreach (int i in idx) sorted.Add(rows[i]);
                rows = sorted;
            }
            int max = Math.Max(1, T.MaxRows);
            for (int i = 0; i < rows.Count && i < max; i++)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = i, SubKind = "row", Item = rows[i].Key, Text = string.Join(CellSep.ToString(), rows[i].Value),
                    Name = rowName + "_Row" + i, Key = baseKey + ":row:" + i, H = Theme.RowH });
            if (rows.Count > max)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = 0, SubKind = "more", Text = "... " + (rows.Count - max) + " more rows not shown",
                    Name = rowName + "_more", Key = baseKey + ":more", H = Theme.RowH });
            if (rows.Count == 0)
                into.Add(new RowItem { Entry = e, Factory = this, PoolKey = PoolKey, Sub = 0, SubKind = "empty", Text = "(no rows)", Name = rowName + "_empty", Key = baseKey + ":empty", H = Theme.RowH });
        }

        private static string Cell(string[] cells, int i) => cells != null && i >= 0 && i < cells.Length ? Theme.StripTags(cells[i] ?? "") : "";

        internal static int CompareCells(string a, string b)
        {
            bool na = double.TryParse(a.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double da);
            bool nb = double.TryParse(b.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double db);
            if (na && nb) return da.CompareTo(db);
            if (na != nb) return na ? -1 : 1;
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class TableRowWidget : RowWidget, ISubRowWidget
    {
        private const int MaxCols = 8, MaxActions = 4;
        private const float ActW = 58f, ActGap = 4f;
        private readonly TMP_Text[] cells = new TMP_Text[MaxCols];
        private readonly Button[] heads = new Button[MaxCols];
        private readonly Button[] acts = new Button[MaxActions];
        private readonly ListActionDef[] actDefs = new ListActionDef[MaxActions];
        private RowItem row;
        private string mode = "";

        protected override bool ShowBadges => mode == "title";
        protected override Color LabelColor => mode == "title" ? Theme.Accent : Theme.DimText;

        protected override void Build()
        {
            for (int i = 0; i < MaxCols; i++)
            {
                int c = i;
                cells[i] = Theme.MakeText(Rect, "Cell" + i, 0f, 0f, 40f, H, "", 10.5f, Theme.BtnText, TextAlignmentOptions.MidlineLeft);
                heads[i] = Theme.MakeButton(Rect, "row_Col" + i, 0f, 1f, 40f, 20f, "", () => Sort(c), Theme.TabColor, 9.5f);
                var hl = Theme.ButtonLabel(heads[i]);
                hl.fontStyle = FontStyles.Bold;
                hl.alignment = TextAlignmentOptions.MidlineLeft;
                Theme.SetActive(cells[i], false);
                Theme.SetActive(heads[i], false);
            }
            for (int i = 0; i < MaxActions; i++)
            {
                int a = i;
                acts[i] = Theme.MakeButton(Rect, "row_Act" + i, 0f, 2f, ActW, H - 4f, "", () => RunAction(a), Theme.Accent, 9.5f);
                Theme.SetActive(acts[i], false);
            }
            ControlsLeft = W - 6f;
        }

        private TableSpec T => E?.Table;

        public void BindRow(RowItem r)
        {
            row = r;
            if (r == null) return;
            mode = r.SubKind ?? "";
            if (Rect.name != r.Name) Rect.name = r.Name;
            bool title = mode == "title";
            LabelText.fontStyle = title ? FontStyles.Bold | FontStyles.UpperCase : FontStyles.Italic;
            LabelText.characterSpacing = title ? 4f : 0f;
            LabelText.fontSize = title ? 11f : 10f;
            SetLabelLeft(title ? 2f : 9f);
            Theme.SetActive(LabelText, title || mode == "more" || mode == "empty");
            Theme.SetText(LabelText, r.Text ?? "");
            Layout();
            Tick();
        }

        private void Layout()
        {
            var t = T;
            string[] cols = t?.Columns ?? new string[0];
            int n = Mathf.Clamp(cols.Length, 1, MaxCols);
            int na = 0;
            if (mode == "row" && t != null)
                foreach (var a in t.RowActions) { if (a == null || na >= MaxActions) continue; actDefs[na++] = a; }
            for (int i = na; i < MaxActions; i++) actDefs[i] = null;
            float actionsW = (t != null ? Math.Min(MaxActions, t.RowActions.Count) : 0) * (ActW + ActGap);
            float x0 = 8f, avail = W - x0 - 4f - actionsW;
            float cw = avail / n;
            string[] vals = mode == "row" && row.Text != null ? row.Text.Split(TableFactory.CellSep) : null;
            for (int i = 0; i < MaxCols; i++)
            {
                bool on = i < n;
                Theme.SetActive(cells[i], on && mode == "row");
                Theme.SetActive(heads[i], on && mode == "header");
                if (!on) continue;
                float x = x0 + i * cw;
                if (mode == "row")
                {
                    Theme.Place(cells[i].rectTransform, x, 0f, cw - 4f, H);
                    Theme.SetText(cells[i], vals != null && i < vals.Length ? vals[i] : "");
                }
                else if (mode == "header")
                {
                    Theme.Place((RectTransform)heads[i].transform, x, 1f, cw - 3f, 20f);
                    string hn = row.Name.Substring(0, row.Name.Length - "_Header".Length) + "_Col_" + Naming.Clean(i < cols.Length ? cols[i] : "?");
                    if (heads[i].name != hn) heads[i].name = hn;
                }
            }
            float ax = W - 4f - actionsW + ActGap;
            for (int i = 0; i < MaxActions; i++)
            {
                bool on = mode == "row" && actDefs[i] != null;
                Theme.SetActive(acts[i], on);
                if (!on) continue;
                Theme.Place((RectTransform)acts[i].transform, ax + i * (ActW + ActGap), 2f, ActW, H - 4f);
                Theme.SetText(Theme.ButtonLabel(acts[i]), actDefs[i].Label);
                string an = row.Name + "_" + Naming.Clean(actDefs[i].Label);
                if (acts[i].name != an) acts[i].name = an;
            }
        }

        protected override void OnUnbind() { row = null; }

        protected override void OnTick()
        {
            if (row == null) return;
            var t = T;
            bool header = mode == "header", data = mode == "row";
            Theme.SetColor(RootImage, mode == "title" ? new Color(0f, 0f, 0f, 0f) : header ? new Color(1f, 1f, 1f, 0.12f)
                : data ? (row.Sub % 2 == 0 ? Theme.ItemColor : Theme.BtnColor) : new Color(1f, 1f, 1f, 0.05f));
            if (header && t != null)
            {
                var cols = t.Columns ?? new string[0];
                for (int i = 0; i < MaxCols && i < cols.Length; i++)
                {
                    string arrow = t.SortColumn == i ? (t.SortDescending ? "  v" : "  ^") : "";
                    Theme.SetText(Theme.ButtonLabel(heads[i]), (cols[i] ?? "") + arrow);
                    Theme.SetInteractable(heads[i], t.Sortable);
                    Theme.SetColor(heads[i].targetGraphic, t.SortColumn == i ? Theme.TabSelColor : Theme.TabColor);
                }
            }
            if (data)
                for (int i = 0; i < MaxActions; i++)
                {
                    var a = actDefs[i];
                    if (a == null) continue;
                    bool ok = Interactable && (Ctx == null || Gates.FlagsBlock(a.Flags, Ctx.Gates) == null) && Gates.FlagsVisible(a.Flags, Ctx != null ? Ctx.Gates : GateState.Capture());
                    Theme.SetInteractable(acts[i], ok);
                }
        }

        private void Sort(int c)
        {
            var t = T;
            if (t == null || !t.Sortable || mode != "header") return;
            if (t.SortColumn == c) t.SortDescending = !t.SortDescending;
            else { t.SortColumn = c; t.SortDescending = false; }
            string col = t.Columns != null && c < t.Columns.Length ? t.Columns[c] : c.ToString();
            Plugin.Log.LogInfo("[click] " + (Ctx?.Page?.Title ?? "?") + " > " + Theme.StripTags(E.Label) + " sort by '" + col + "' " + (t.SortDescending ? "descending" : "ascending"));
            Result("Sorted by " + col + (t.SortDescending ? " (descending)" : ""));
            Panel.RequestFull();
        }

        private void RunAction(int i)
        {
            if (row == null || mode != "row" || i < 0 || i >= MaxActions) return;
            var a = actDefs[i];
            if (a == null || !Interactable) return;
            if (Ctx != null && Gates.FlagsBlock(a.Flags, Ctx.Gates) != null) return;
            var item = row.Item;
            string first = row.Text != null ? row.Text.Split(TableFactory.CellSep)[0] : "";
            Plugin.Log.LogInfo("[click] " + (Ctx?.Page?.Title ?? "?") + " > " + Theme.StripTags(E.Label) + " '" + Theme.StripTags(a.Label) + "' on '" + Theme.StripTags(first) + "'");
            if (SafeRun(() => a.Run?.Invoke(item)))
            {
                Ctx?.ValueChanged?.Invoke(E);
                Result("Done: " + Theme.StripTags(a.Label) + " (" + Theme.StripTags(first) + ")");
            }
            Panel.RequestFull();
        }
    }
}
