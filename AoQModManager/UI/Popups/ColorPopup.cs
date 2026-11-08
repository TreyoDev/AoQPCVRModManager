// AoQ Mod Manager v2: HSV colour picker popup (WP3, spec 3.4): hue, saturation, value and (optional) alpha sliders
// each with -/+ (MM_Color_<H|S|V|A>_minus / _slider / _plus), swatches (default palette + the mod's) MM_Color_Swatch<n>,
// hex field MM_Color_Hex (keyboard, Hex layout), old/new preview, MM_Color_Cancel / MM_Color_OK.
using System;
using System.Collections.Generic;
using System.Globalization;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal sealed class ColorPopup : Popup
    {
        internal static readonly Color[] DefaultSwatches =
        {
            Color.white, new Color(0.6f, 0.6f, 0.6f), new Color(0.2f, 0.2f, 0.2f), Color.black,
            new Color(0.93f, 0.26f, 0.21f), new Color(1f, 0.6f, 0.1f), new Color(1f, 0.92f, 0.23f), new Color(0.3f, 0.78f, 0.35f),
            new Color(0.1f, 0.74f, 0.83f), new Color(0.13f, 0.47f, 0.95f), new Color(0.55f, 0.3f, 0.85f), new Color(0.95f, 0.4f, 0.7f),
        };

        private readonly ColorRequest r;
        private float h, s, v, a;
        private Image newSwatch;
        private TMP_Text hexText;
        private readonly Dictionary<char, MmSlider> sliders = new Dictionary<char, MmSlider>();
        private readonly Dictionary<char, TMP_Text> values = new Dictionary<char, TMP_Text>();
        private readonly List<Color> swatches = new List<Color>();
        private Texture2D hueTex;
        private Sprite hueSprite;
        private const float Step = 0.05f, HueStep = 5f / 360f;

        internal ColorPopup(ColorRequest req)
        {
            r = req;
            TitleText = string.IsNullOrEmpty(req.Title) ? "Pick a colour" : req.Title;
            Color.RGBToHSV(req.Value, out h, out s, out v);
            a = req.Alpha ? Mathf.Clamp01(req.Value.a) : 1f;
            swatches.AddRange(DefaultSwatches);
            if (req.Swatches != null) foreach (var c in req.Swatches) if (swatches.Count < 24) swatches.Add(c);
            WinW = 380f;
            int rows = req.Alpha ? 4 : 3;
            int swRows = (swatches.Count + 11) / 12;
            WinH = BodyTop + 44f + rows * 28f + 6f + swRows * 24f + 8f + 32f + 8f;
        }

        internal override string Kind => "Color";

        protected override void BuildBody()
        {
            float x0 = 12f, y = BodyTop;
            Label("OldLabel", x0, y, 40f, 12f, "Old", 8.5f, Theme.DimText, TextAlignmentOptions.MidlineLeft);
            Label("NewLabel", x0 + 64f, y, 40f, 12f, "New", 8.5f, Theme.DimText, TextAlignmentOptions.MidlineLeft);
            Checker(x0, y + 12f, 58f, 28f);
            Theme.MakeImage(Win, "Old", x0, y + 12f, 58f, 28f, r.Value, Theme.Round);
            Checker(x0 + 64f, y + 12f, 58f, 28f);
            newSwatch = Theme.MakeImage(Win, "New", x0 + 64f, y + 12f, 58f, 28f, r.Value, Theme.Round);
            var hex = Btn("MM_Color_Hex", x0 + 136f, y + 12f, WinW - 24f - 136f, 28f, "", () => OpenHex(), Theme.ValueBoxColor, 12f);
            hexText = Theme.ButtonLabel(hex);
            hexText.color = Color.white; hexText.fontStyle = FontStyles.Bold; hexText.richText = false;
            y += 44f;
            MakeHueSprite();
            Row('H', "Hue", y); y += 28f;
            Row('S', "Saturation", y); y += 28f;
            Row('V', "Brightness", y); y += 28f;
            if (r.Alpha) { Row('A', "Alpha", y); y += 28f; }
            y += 6f;
            for (int i = 0; i < swatches.Count; i++)
            {
                int col = i % 12, row = i / 12;
                var c = swatches[i];
                int idx = i;
                var b = Btn("MM_Color_Swatch" + i, x0 + col * 29.5f, y + row * 24f, 26f, 20f, "", () => PickSwatch(idx), c);
                b.targetGraphic.color = c;
                var cb = b.colors; cb.normalColor = Color.white; b.colors = cb;
            }
            y += ((swatches.Count + 11) / 12) * 24f + 8f;
            float by = WinH - 8f - 30f, bw = (WinW - 24f - 6f) / 2f;
            Btn("MM_Color_Cancel", x0, by, bw, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            var ok = Btn("MM_Color_OK", x0 + bw + 6f, by, bw, 28f, "OK", () => Ok(), Theme.OnColor);
            Bold(ok); Theme.ButtonLabel(ok).color = Color.white;
            Refresh();
        }

        private void Checker(float x, float y, float w, float hgt)
        {
            Theme.MakeImage(Win, "Checker", x, y, w, hgt, new Color(0.85f, 0.85f, 0.85f), Theme.Round);
            Theme.MakeImage(Win, "Checker2", x, y, w / 2f, hgt / 2f, new Color(0.55f, 0.55f, 0.55f), null);
            Theme.MakeImage(Win, "Checker3", x + w / 2f, y + hgt / 2f, w / 2f, hgt / 2f, new Color(0.55f, 0.55f, 0.55f), null);
        }

        private void MakeHueSprite()
        {
            try
            {
                hueTex = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "AoQMM_Hue" };
                for (int i = 0; i < 64; i++) hueTex.SetPixel(i, 0, Color.HSVToRGB(i / 63f, 1f, 1f));
                hueTex.Apply(false, true);
                hueSprite = Sprite.Create(hueTex, new Rect(0, 0, 64, 1), new Vector2(0.5f, 0.5f), 100f);
            }
            catch { hueSprite = null; }
        }

        private void Row(char ch, string label, float y)
        {
            float x0 = 12f;
            Label("L" + ch, x0, y, 70f, 24f, label, 10f, Theme.LabelColor, TextAlignmentOptions.MidlineLeft);
            string n = "MM_Color_" + ch;
            var minus = Btn(n + "_minus", x0 + 72f, y, 24f, 24f, "-", () => Nudge(ch, -1), Theme.Accent, 13f);
            Bold(minus);
            var sl = MmSlider.Make(Win, n + "_slider", x0 + 100f, y, WinW - 24f - 100f - 28f - 46f, 24f, Theme.Accent, ch == 'H' ? hueSprite : null);
            sl.Changed = (f, final) => { Set(ch, f); Refresh(); };
            sliders[ch] = sl;
            var plus = Btn(n + "_plus", WinW - 12f - 46f - 26f, y, 24f, 24f, "+", () => Nudge(ch, 1), Theme.Accent, 13f);
            Bold(plus);
            values[ch] = Label("V" + ch, WinW - 12f - 44f, y, 44f, 24f, "", 10f, Color.white, TextAlignmentOptions.MidlineRight);
        }

        private float Get(char ch) => ch == 'H' ? h : ch == 'S' ? s : ch == 'V' ? v : a;

        private void Set(char ch, float f)
        {
            f = Mathf.Clamp01(f);
            switch (ch) { case 'H': h = f; break; case 'S': s = f; break; case 'V': v = f; break; default: a = f; break; }
        }

        private void Nudge(char ch, int dir)
        {
            float st = ch == 'H' ? HueStep : Step;
            float f = Mathf.Round((Get(ch) + dir * st) / st) * st;
            if (ch == 'H' && f > 1f) f = 0f;
            else if (ch == 'H' && f < 0f) f = 1f - HueStep;
            Set(ch, f);
            Refresh();
        }

        private Color Current
        {
            get { var c = Color.HSVToRGB(h, s, v); c.a = r.Alpha ? a : 1f; return c; }
        }

        private void PickSwatch(int i)
        {
            if (i < 0 || i >= swatches.Count) return;
            SetColor(swatches[i]);
        }

        private void SetColor(Color c)
        {
            float nh, ns, nv;
            Color.RGBToHSV(c, out nh, out ns, out nv);
            if (ns > 0.001f && nv > 0.001f) h = nh;   // keep the hue for greys
            s = ns; v = nv;
            if (r.Alpha) a = Mathf.Clamp01(c.a);
            Refresh();
        }

        internal string Hex => "#" + (r.Alpha ? ColorUtility.ToHtmlStringRGBA(Current) : ColorUtility.ToHtmlStringRGB(Current));

        private void Refresh()
        {
            var c = Current;
            Theme.SetColor(newSwatch, c);
            Theme.SetText(hexText, Hex);
            foreach (var kv in sliders)
            {
                kv.Value.SetValue(Get(kv.Key));
                if (kv.Key == 'S') kv.Value.SetFillColor(Color.HSVToRGB(h, 1f, 1f));
                if (kv.Key == 'V') kv.Value.SetFillColor(Color.HSVToRGB(h, s, 1f));
            }
            foreach (var kv in values)
                Theme.SetText(kv.Value, kv.Key == 'H' ? Mathf.RoundToInt(h * 360f).ToString() : Mathf.RoundToInt(Get(kv.Key) * 100f) + "%");
        }

        private void OpenHex()
        {
            int len = r.Alpha ? 8 : 6;
            Host?.Keyboard(new KeyboardRequest
            {
                Title = "Hex colour (" + (r.Alpha ? "RRGGBBAA" : "RRGGBB") + ")",
                Value = Hex,
                Layout = KeyboardLayout.Hex,
                MaxLength = len + 1,
                Validate = t => ParseHex(t, r.Alpha, out _) ? null : "Use " + len + " hex digits, e.g. #" + (r.Alpha ? "FF8800FF" : "FF8800"),
                Ok = t => { if (!Closed && ParseHex(t, r.Alpha, out Color c)) SetColor(c); },
            });
        }

        internal static bool ParseHex(string t, bool alpha, out Color c)
        {
            c = Color.white;
            if (string.IsNullOrEmpty(t)) return false;
            t = t.Trim();
            if (!t.StartsWith("#")) t = "#" + t;
            int n = t.Length - 1;
            if (n != 6 && !(alpha && n == 8)) return false;
            for (int i = 1; i < t.Length; i++) if (!Uri.IsHexDigit(t[i])) return false;
            return ColorUtility.TryParseHtmlString(t, out c);
        }

        private void Ok()
        {
            var c = Current;
            Plugin.Log.LogInfo("[color] " + Theme.StripTags(TitleText) + " = " + Hex);
            var cb = r.Ok;
            Done("color-ok", () => cb?.Invoke(c));
        }

        internal override void Cancelled() => Run("color-cancel", r.Cancel);

        internal override void Destroyed()
        {
            if (hueSprite != null) UnityEngine.Object.Destroy(hueSprite);
            if (hueTex != null) UnityEngine.Object.Destroy(hueTex);
            hueSprite = null; hueTex = null;
        }

        internal override string State() => "hex=" + Hex + " h=" + Mathf.RoundToInt(h * 360f) + " s=" + Mathf.RoundToInt(s * 100f) + " v=" + Mathf.RoundToInt(v * 100f)
            + " a=" + Mathf.RoundToInt(a * 100f);
    }
}
