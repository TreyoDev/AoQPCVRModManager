// AoQ Mod Manager v2: numpad popup (WP3, spec 3.4): digits, ".", "-", backspace, clear, range hint, OK/Cancel.
// Names MM_Num_0..9, MM_Num_Dot, MM_Num_Neg, MM_Num_Back, MM_Num_Clear, MM_Num_OK, MM_Num_Cancel.
// The current value is shown first (dim); the first digit replaces it. Invalid or out-of-range input turns the value
// red and disables OK. Physical keys work on the flat screen (digits . - Backspace Enter Escape).
using System;
using System.Globalization;
using AoQModManager.Services;
using AoQModManager.UI.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal sealed class NumpadPopup : Popup
    {
        private readonly NumpadRequest r;
        private string buf = "";
        private bool fresh = true;
        private TMP_Text display, hint;
        private Button ok, dot, neg;
        private const float K = 46f, Gap = 6f, Kh = 30f;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal NumpadPopup(NumpadRequest req)
        {
            r = req;
            TitleText = string.IsNullOrEmpty(req.Title) ? "Enter a number" : req.Title;
            WinW = 4f * K + 3f * Gap + 2f * 12f;
            WinH = BodyTop + 30f + 16f + 4f * (Kh + Gap) + 34f + 8f;
        }

        internal override string Kind => "Numpad";

        protected override void BuildBody()
        {
            float x0 = 12f, y = BodyTop;
            var box = Theme.MakeImage(Win, "Display", x0, y, WinW - 24f, 30f, Theme.ValueBoxColor, Theme.Round);
            display = Theme.MakeText(box.transform, "Value", 6f, 0f, WinW - 36f, 30f, "", 15f, Color.white, TextAlignmentOptions.MidlineRight);
            display.fontStyle = FontStyles.Bold;
            display.richText = false;
            y += 31f;
            hint = Label("Hint", x0, y, WinW - 24f, 14f, RangeText(), 9f, Theme.DimText, TextAlignmentOptions.MidlineRight);
            y += 16f;
            string[,] keys = { { "7", "8", "9", "Back" }, { "4", "5", "6", "Clear" }, { "1", "2", "3", "Neg" }, { "0", "", "Dot", "" } };
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 4; col++)
                {
                    string k = keys[row, col];
                    if (k.Length == 0) continue;
                    float x = x0 + col * (K + Gap), w = K;
                    if (k == "0") w = 2f * K + Gap;
                    string label = k == "Back" ? "<-" : k == "Clear" ? "C" : k == "Neg" ? "+/-" : k == "Dot" ? "." : k;
                    string key = k;
                    var b = Btn("MM_Num_" + k, x, y + row * (Kh + Gap), w, Kh, label, () => Press(key),
                        k.Length == 1 ? Theme.BtnColor : Theme.TabColor, k.Length == 1 ? 15f : 11f);
                    Bold(b);
                    if (k == "Dot") dot = b;
                    if (k == "Neg") neg = b;
                }
            float by = y + 4f * (Kh + Gap) + 2f;
            float half = (WinW - 24f - Gap) / 2f;
            Btn("MM_Num_Cancel", x0, by, half, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            ok = Btn("MM_Num_OK", x0 + half + Gap, by, half, 28f, "OK", () => Ok(), Theme.OnColor);
            Bold(ok);
            Theme.ButtonLabel(ok).color = Color.white;
            Theme.SetInteractable(dot, !r.Integer);
            Theme.SetInteractable(neg, !(r.Min >= 0));
            Refresh();
        }

        private string RangeText()
        {
            bool lo = !double.IsInfinity(r.Min) && !double.IsNaN(r.Min), hi = !double.IsInfinity(r.Max) && !double.IsNaN(r.Max);
            string f(double d) => d.ToString(string.IsNullOrEmpty(r.Format) ? "0.##" : r.Format, Inv);
            if (lo && hi) return "Range " + f(r.Min) + " to " + f(r.Max) + (r.Integer ? ", whole numbers" : "");
            if (lo) return "At least " + f(r.Min);
            if (hi) return "At most " + f(r.Max);
            return r.Integer ? "Whole numbers" : "";
        }

        private void Press(string k)
        {
            switch (k)
            {
                case "Back":
                    if (fresh) { fresh = false; buf = Current(); }
                    if (buf.Length > 0) buf = buf.Substring(0, buf.Length - 1);
                    break;
                case "Clear": fresh = false; buf = ""; break;
                case "Neg":
                    if (fresh) { fresh = false; buf = Current(); }
                    buf = buf.StartsWith("-") ? buf.Substring(1) : "-" + buf;
                    break;
                case "Dot":
                    if (r.Integer) return;
                    if (fresh) { fresh = false; buf = ""; }
                    if (buf.Contains(".")) return;
                    buf += buf.Length == 0 || buf == "-" ? "0." : ".";
                    break;
                default:
                    if (fresh) { fresh = false; buf = ""; }
                    if (buf.Length >= 18) return;
                    if (buf == "0") buf = "";
                    else if (buf == "-0") buf = "-";
                    buf += k;
                    break;
            }
            Refresh();
        }

        private string Current() => r.Value.ToString(r.Integer ? "0" : "0.##########", Inv);

        /// null = invalid; else the parsed value.
        private double? Parse(out string why)
        {
            why = null;
            if (fresh) return r.Value;
            if (buf.Length == 0 || buf == "-" || buf == "." || buf == "-.") { why = "Enter a number"; return null; }
            if (!double.TryParse(buf, NumberStyles.Float, Inv, out double d) || double.IsNaN(d) || double.IsInfinity(d)) { why = "Not a number"; return null; }
            if (r.Integer && Math.Abs(d - Math.Round(d)) > 1e-9) { why = "Whole numbers only"; return null; }
            if (d < r.Min || d > r.Max) { why = "Out of range"; return d; }
            return d;
        }

        private bool Valid
        {
            get { var d = Parse(out string why); return d.HasValue && why == null; }
        }

        private void Refresh()
        {
            var d = Parse(out string why);
            Theme.SetText(display, fresh ? Current() : buf.Length == 0 ? "" : buf);
            bool bad = why != null;
            Theme.SetColor(display, fresh ? Theme.DimText : bad ? Theme.ErrorColor : Color.white);
            Theme.SetText(hint, bad && buf.Length > 0 ? why + ". " + RangeText() : RangeText());
            Theme.SetColor(hint, bad && buf.Length > 0 ? Theme.ErrorColor : Theme.DimText);
            Theme.SetInteractable(ok, !bad);
        }

        private void Ok()
        {
            var d = Parse(out string why);
            if (!d.HasValue || why != null) { Refresh(); return; }
            double v = d.Value;
            Plugin.Log.LogInfo("[numpad] " + Theme.StripTags(TitleText) + " = " + v.ToString("R", Inv));
            var cb = r.Ok;
            Done("numpad-ok", () => cb?.Invoke(v));
        }

        internal override void Cancelled() => Run("numpad-cancel", r.Cancel);

        internal override void Frame(float now)
        {
            string s;
            try { s = Input.inputString; } catch { s = null; }
            if (!string.IsNullOrEmpty(s))
                foreach (char c in s)
                {
                    if (c >= '0' && c <= '9') Press(c.ToString());
                    else if (c == '.' || c == ',') Press("Dot");
                    else if (c == '-') Press("Neg");
                    else if (c == '\b') Press("Back");
                    else if (c == '\n' || c == '\r') { Ok(); return; }
                }
        }

        internal override string State() => "value=" + (fresh ? Current() : buf) + " valid=" + (Valid ? 1 : 0) + " ok=" + (ok != null && ok.interactable ? 1 : 0)
            + " red=" + (display != null && display.color == Theme.ErrorColor ? 1 : 0);
    }
}
