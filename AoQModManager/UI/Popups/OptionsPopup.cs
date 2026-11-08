// AoQ Mod Manager v2: dropdown and checklist popup (WP3, spec 3.4). Single choice: click an option (MM_Opt_<text>)
// to pick it and close. Multi (flags): click options to tick/untick, then MM_Opts_OK (MM_Opts_All / MM_Opts_None
// helpers). The list scrolls (thumbstick, MM_Opts_Up / MM_Opts_Down); more than 20 options get a filter field
// (MM_Opts_Filter, opens the keyboard on top). Cancel: MM_Opts_Cancel or the X.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal sealed class OptionsPopup : Popup
    {
        private readonly OptionsRequest r;
        private readonly string[] opts;
        private readonly bool[] check;
        private string filter = "";
        private ScrollArea area;
        private TMP_Text filterText, countText;
        private readonly List<KeyValuePair<int, Button>> rows = new List<KeyValuePair<int, Button>>();
        private const float RowH = 24f, RowGap = 3f;
        private const int MaxShown = 500;

        internal OptionsPopup(OptionsRequest req)
        {
            r = req;
            TitleText = string.IsNullOrEmpty(req.Title) ? (req.Multi ? "Choose" : "Pick one") : req.Title;
            int n = req.Options != null ? req.Options.Count : 0;
            opts = new string[n];
            for (int i = 0; i < n; i++) opts[i] = req.Options[i] ?? "";
            check = new bool[n];
            if (req.Multi && req.Checked != null) for (int i = 0; i < n && i < req.Checked.Length; i++) check[i] = req.Checked[i];
            WinW = 320f;
            float list = Mathf.Clamp(n, 3, 9) * (RowH + RowGap);
            WinH = BodyTop + (HasFilter ? 28f : 0f) + list + 8f + 32f + 8f;
        }

        internal override string Kind => r.Multi ? "Checklist" : "Dropdown";
        private bool HasFilter => opts.Length > 20;

        protected override void BuildBody()
        {
            float x0 = 12f, y = BodyTop;
            if (HasFilter)
            {
                var fb = Btn("MM_Opts_Filter", x0, y, WinW - 24f - 70f, 24f, "", () => OpenFilter(), Theme.ValueBoxColor, 10f);
                filterText = Theme.ButtonLabel(fb);
                filterText.color = Color.white;
                filterText.alignment = TextAlignmentOptions.MidlineLeft;
                Btn("MM_Opts_FilterClear", WinW - 12f - 66f, y, 66f, 24f, "Clear", () => { filter = ""; Rebuild(); }, Theme.TabColor, 10f);
                y += 28f;
            }
            float listH = WinH - y - 8f - 32f - 8f;
            area = new ScrollArea(Win, "List", x0, y, WinW - 24f - 30f, listH);
            Btn("MM_Opts_Up", WinW - 12f - 26f, y, 26f, listH / 2f - 2f, "^", () => area.Page(-1), Theme.TabColor, 11f);
            Btn("MM_Opts_Down", WinW - 12f - 26f, y + listH / 2f + 2f, 26f, listH / 2f - 2f, "v", () => area.Page(1), Theme.TabColor, 11f);
            float by = WinH - 8f - 30f;
            if (r.Multi)
            {
                float bw = (WinW - 24f - 3f * 6f) / 4f;
                Btn("MM_Opts_All", x0, by, bw, 28f, "All", () => SetAll(true), Theme.TabColor, 10f);
                Btn("MM_Opts_None", x0 + (bw + 6f), by, bw, 28f, "None", () => SetAll(false), Theme.TabColor, 10f);
                Btn("MM_Opts_Cancel", x0 + 2f * (bw + 6f), by, bw, 28f, "Cancel", () => Cancel(), Theme.TabColor, 10f);
                var ok = Btn("MM_Opts_OK", x0 + 3f * (bw + 6f), by, bw, 28f, "OK", () => Ok(), Theme.OnColor);
                Bold(ok); Theme.ButtonLabel(ok).color = Color.white;
            }
            else
            {
                countText = Label("Count", x0, by, WinW - 24f - 110f, 28f, "", 9f, Theme.DimText, TextAlignmentOptions.MidlineLeft);
                Btn("MM_Opts_Cancel", WinW - 12f - 104f, by, 104f, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            }
            Rebuild();
            if (!r.Multi && r.Selected >= 0) area.Reveal(IndexRowY(r.Selected), RowH);
        }

        private float IndexRowY(int idx)
        {
            int pos = 0;
            foreach (var kv in rows) { if (kv.Key == idx) return pos * (RowH + RowGap); pos++; }
            return 0f;
        }

        private void Rebuild()
        {
            area.Clear();
            rows.Clear();
            var used = new HashSet<string>(StringComparer.Ordinal);
            int shown = 0, matched = 0;
            float y = 0f;
            for (int i = 0; i < opts.Length; i++)
            {
                string o = opts[i];
                if (filter.Length > 0 && Theme.StripTags(o).IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                matched++;
                if (shown >= MaxShown) continue;
                string name = "MM_Opt_" + Naming.Clean(o);
                for (int k = 2; !used.Add(name); k++) name = "MM_Opt_" + Naming.Clean(o) + "_" + k;
                int idx = i;
                var b = Theme.MakeButton(area.Content, name, 0f, y, area.Width, RowH, "", () => Click(idx), Theme.ItemColor, 11f);
                var t = Theme.ButtonLabel(b);
                t.alignment = TextAlignmentOptions.MidlineLeft;
                rows.Add(new KeyValuePair<int, Button>(i, b));
                y += RowH + RowGap;
                shown++;
            }
            area.SetContentHeight(Mathf.Max(0f, y - RowGap));
            Theme.SetLayer(area.Content, Theme.Layer);
            if (filterText != null) Theme.SetText(filterText, "Filter: " + (filter.Length > 0 ? filter : "<color=" + Theme.DimHex + ">(click to type)</color>"));
            if (countText != null) Theme.SetText(countText, matched + " option" + (matched == 1 ? "" : "s") + (matched > shown ? ", " + shown + " shown" : ""));
            Paint();
        }

        private void Paint()
        {
            foreach (var kv in rows)
            {
                int i = kv.Key;
                bool on = r.Multi ? check[i] : i == r.Selected;
                Theme.SetColor(kv.Value.targetGraphic, on ? Theme.SelColor : Theme.ItemColor);
                string mark = r.Multi ? (check[i] ? "<b>[x]</b>  " : "[  ]  ") : (on ? "<b>></b> " : "   ");
                Theme.SetText(Theme.ButtonLabel(kv.Value), mark + opts[i]);
            }
        }

        private void Click(int i)
        {
            if (i < 0 || i >= opts.Length) return;
            if (r.Multi) { check[i] = !check[i]; Paint(); return; }
            Plugin.Log.LogInfo("[dropdown] " + Theme.StripTags(TitleText) + " = '" + Theme.StripTags(opts[i]) + "'");
            var cb = r.Picked;
            Done("dropdown-pick", () => cb?.Invoke(i));
        }

        private void SetAll(bool on)
        {
            foreach (var kv in rows) check[kv.Key] = on;   // only the filtered ones
            Paint();
        }

        private void Ok()
        {
            var res = (bool[])check.Clone();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < res.Length; i++) if (res[i]) sb.Append(sb.Length > 0 ? "|" : "").Append(Theme.StripTags(opts[i]));
            Plugin.Log.LogInfo("[checklist] " + Theme.StripTags(TitleText) + " = " + (sb.Length > 0 ? sb.ToString() : "(none)"));
            var cb = r.CheckedOk;
            Done("checklist-ok", () => cb?.Invoke(res));
        }

        private void OpenFilter()
        {
            Host?.Keyboard(new KeyboardRequest
            {
                Title = "Filter " + Theme.StripTags(TitleText),
                Value = filter,
                Layout = KeyboardLayout.Full,
                MaxLength = 40,
                Ok = s => { if (Closed) return; filter = (s ?? "").Trim(); Rebuild(); },
            });
        }

        internal override void Cancelled() => Run("options-cancel", r.Cancel);
        internal override void Stick(float y) => area?.StickScroll(y);

        internal override string State()
        {
            int on = 0;
            foreach (bool b in check) if (b) on++;
            return "options=" + opts.Length + " shown=" + rows.Count + " filter='" + filter + "' checked=" + on + " scroll=" + (area != null ? area.Scroll.ToString("0") : "-");
        }
    }
}
