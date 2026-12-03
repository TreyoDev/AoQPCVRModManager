// AoQ Mod Manager v2: look and UI construction helpers (WP2, spec 3.1).
// Palette, procedural 9-sliced sprites and the "make" helpers (matched to the game's own menu look).
// Units are millimetres: the panel root is scaled 0.001 * PanelScale, so 1 canvas unit = 1 mm at scale 1.
// Every rect made here is anchored top-left with y growing DOWN (x, y = offset from the parent's top-left corner).
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI
{
    internal static class Theme
    {
        // ---- palette: the game's dark-green menu panels with white buttons ----
        internal static readonly Color FrameColor = new Color(0.40f, 0.56f, 0.46f, 1f);
        internal static readonly Color PanelColor = new Color(0.16f, 0.23f, 0.20f, 1f);
        internal static readonly Color TitleBarColor = new Color(0.10f, 0.15f, 0.13f, 1f);
        internal static readonly Color WellColor = new Color(0.12f, 0.18f, 0.155f, 1f);
        internal static readonly Color BtnColor = new Color(0.96f, 0.96f, 0.95f, 1f);
        internal static readonly Color BtnText = new Color(0.08f, 0.10f, 0.09f, 1f);
        internal static readonly Color Accent = new Color(0.62f, 0.85f, 0.68f, 1f);
        internal static readonly Color TabColor = new Color(0.86f, 0.90f, 0.87f, 1f);
        internal static readonly Color TabSelColor = new Color(0.55f, 0.84f, 0.62f, 1f);
        internal static readonly Color OnColor = new Color(0.20f, 0.62f, 0.30f, 1f);
        internal static readonly Color OffColor = new Color(0.52f, 0.55f, 0.54f, 1f);
        internal static readonly Color ItemColor = new Color(0.88f, 0.93f, 0.91f, 1f);
        internal static readonly Color SelColor = new Color(0.62f, 0.86f, 0.98f, 1f);
        internal static readonly Color ValueBoxColor = new Color(0.17f, 0.25f, 0.22f, 1f);
        internal static readonly Color LabelColor = new Color(0.86f, 0.91f, 0.88f, 1f);
        internal static readonly Color DimText = new Color(0.50f, 0.59f, 0.54f, 1f);
        internal static readonly Color FooterColor = new Color(0.80f, 0.87f, 0.83f, 1f);
        internal static readonly Color HostBadge = new Color(1.00f, 0.78f, 0.22f, 1f);
        internal static readonly Color NetBadge = new Color(0.38f, 0.64f, 0.95f, 1f);
        internal static readonly Color UpdateBadge = new Color(0.30f, 0.78f, 0.42f, 1f);
        internal static readonly Color NewBadge = new Color(0.35f, 0.82f, 0.86f, 1f);
        internal static readonly Color ErrorColor = new Color(0.93f, 0.36f, 0.32f, 1f);
        internal static readonly Color WarnColor = new Color(0.98f, 0.74f, 0.25f, 1f);
        internal static readonly Color CloseColor = new Color(0.93f, 0.55f, 0.50f, 1f);
        // panel chrome: Close Menu / Game Menu are neutral; Close Game is the only red, filled "danger" button
        internal static readonly Color ChromeBtnColor = new Color(0.80f, 0.86f, 0.83f, 1f);
        internal static readonly Color DangerColor = new Color(0.62f, 0.09f, 0.08f, 1f);
        internal static readonly Color DangerEdge = new Color(1.00f, 0.33f, 0.28f, 1f);
        internal static readonly Color ManagerChrome = new Color(0.30f, 0.62f, 0.86f, 1f);   // manager-owned rows on a mod page
        internal static readonly Color GreyedText = new Color(0.08f, 0.10f, 0.09f, 0.45f);

        internal const string ErrorHex = "#ff8080", DimHex = "#7f978a", AccentHex = "#9fd8a9", HostHex = "#FFCC00";

        // ---- sizes (mm) ----
        internal const float RowH = 26f, HeaderH = 22f, SeparatorH = 8f, RowGap = 4f;
        internal const float LabelSize = 12f, SmallSize = 9.5f, BadgeH = 14f;

        // ---- shared assets ----
        private static Texture2D roundTex;
        internal static Sprite Round, Pill;
        /// The game font (InteractMenu's TMP font), set by the Panel when it is built; null = TMP default.
        internal static TMP_FontAsset Font;
        /// Layer of the game menu (the laser only hits this layer); new objects inherit it from their parent.
        internal static int Layer;

        /// Anti-aliased circle texture used 9-sliced: small corners for rows (Round), full pills (Pill).
        internal static void EnsureSprites()
        {
            if (roundTex != null && Round != null && Pill != null) return;
            const int S = 48;
            const float R = S / 2f;
            roundTex = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "AoQMMRound", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - R, dy = y + 0.5f - R;
                    float a = Mathf.Clamp01(R - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            roundTex.SetPixels32(px);
            roundTex.Apply(false, true);
            roundTex.hideFlags = HideFlags.DontUnloadUnusedAsset | HideFlags.DontSave;
            var border = new Vector4(R, R, R, R);
            // canvas units per sprite pixel = 100 / ppu: ppu 600 -> 4 mm corners; ppu 100 -> pill at any height
            Round = Sprite.Create(roundTex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 600f, 0, SpriteMeshType.FullRect, border);
            Pill = Sprite.Create(roundTex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            Round.hideFlags = Pill.hideFlags = HideFlags.DontUnloadUnusedAsset | HideFlags.DontSave;
        }

        // Handle shapes drawn into their own textures (not 9-sliced, so they look the same on any canvas).
        private static Sprite capsule, cornerArc;

        private static Sprite MakeShape(string name, int w, int h, Func<float, float, float> alpha)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha(x + 0.5f, y + 0.5f)) * 255f));
            tex.SetPixels32(px);
            tex.Apply(false, true);
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset | HideFlags.DontSave;
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sp.hideFlags = HideFlags.DontUnloadUnusedAsset | HideFlags.DontSave;
            return sp;
        }

        /// A fully rounded bar, 10:1.
        internal static Sprite Capsule
        {
            get
            {
                if (capsule == null)
                {
                    const int W = 320, H = 32; const float r = H / 2f;
                    capsule = MakeShape("AoQMMCapsule", W, H, (x, y) =>
                    {
                        float cx = Mathf.Clamp(x, r, W - r);
                        return r - Mathf.Sqrt((x - cx) * (x - cx) + (y - r) * (y - r)) + 0.5f;
                    });
                }
                return capsule;
            }
        }

        /// A quarter ring with round ends, curving around a bottom-right corner (its centre is the sprite's top-left).
        internal static Sprite CornerArc
        {
            get
            {
                if (cornerArc == null)
                {
                    const int S = 128; const float t = 38f, c = t / 2f, rm = S - t;   // band thickness, inset, mid radius
                    cornerArc = MakeShape("AoQMMCornerArc", S, S, (x, y) =>
                    {
                        float dx = x - c, dy = (S - c) - y;   // from the centre, y down
                        float band = dx >= 0f && dy >= 0f ? t / 2f - Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - rm) : -1f;
                        float capA = t / 2f - Mathf.Sqrt((dx - rm) * (dx - rm) + dy * dy);
                        float capB = t / 2f - Mathf.Sqrt(dx * dx + (dy - rm) * (dy - rm));
                        return Mathf.Max(band, Mathf.Max(capA, capB)) + 0.5f;
                    });
                }
                return cornerArc;
            }
        }

        /// Colour of a badge by its text (spec 3.6): HOST yellow, MP/SP blue, UPDATE green, ...
        internal static Color BadgeColor(string text, out bool darkText)
        {
            darkText = false;
            string t = (text ?? "").ToUpperInvariant();
            if (t.StartsWith("HOST")) { darkText = true; return HostBadge; }
            if (t.StartsWith("MP") || t.StartsWith("SP")) return NetBadge;
            if (t.StartsWith("UPDATE")) return UpdateBadge;
            if (t == "NEW") { darkText = true; return NewBadge; }
            if (t.StartsWith("INCOMPAT") || t.StartsWith("ERROR")) return ErrorColor;
            if (t.StartsWith("DISABLED")) return OffColor;
            if (t == "MENU") { darkText = true; return Accent; }
            darkText = true;
            return TabColor;
        }

        // ---- construction ----

        internal static RectTransform MakeRect(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent != null ? parent.gameObject.layer : Layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            rt.localScale = Vector3.one;
            return rt;
        }

        internal static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            var p = new Vector2(x, -y);
            if (rt.anchoredPosition != p) rt.anchoredPosition = p;
            var s = new Vector2(w, h);
            if (rt.sizeDelta != s) rt.sizeDelta = s;
        }

        /// Fills the parent (with optional insets left, top, right, bottom).
        internal static void Stretch(RectTransform rt, float l = 0f, float t = 0f, float r = 0f, float b = 0f)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
        }

        internal static Image MakeImage(Transform parent, string name, float x, float y, float w, float h, Color color, Sprite sprite, bool raycast = false)
        {
            var rt = MakeRect(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            if (sprite != null) { img.sprite = sprite; img.type = Image.Type.Sliced; }
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        internal static TMP_Text MakeText(Transform parent, string name, float x, float y, float w, float h, string text,
            float size, Color color, TextAlignmentOptions align)
        {
            var rt = MakeRect(parent, name, x, y, w, h);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (Font != null) t.font = Font;
            t.text = text ?? "";
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.richText = true;
            t.raycastTarget = false;
            return t;
        }

        /// A game-style button. onClick runs inside try/catch with the game's click feedback, and is skipped when the
        /// row under the laser changed between trigger-down and click (RowTag/PressGuard, spec 3.3).
        internal static Button MakeButton(Transform parent, string name, float x, float y, float w, float h, string text,
            Action onClick, Color? color = null, float textSize = 12f)
        {
            var rt = MakeRect(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = Round; img.type = Image.Type.Sliced;
            img.color = color ?? BtnColor;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.transition = Selectable.Transition.ColorTint;
            var cb = b.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.82f, 1f, 0.86f, 1f);
            cb.pressedColor = new Color(0.62f, 0.84f, 0.67f, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.62f, 0.64f, 0.63f, 0.55f);
            cb.fadeDuration = 0.06f;
            b.colors = cb;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var label = MakeText(rt, "Text", 0f, 0f, w, h, text, textSize, BtnText, TextAlignmentOptions.Center);
            float inset = w < 40f ? 1.5f : 6f;   // small -/+ < > (i) buttons must not ellipsize their glyph
            Stretch((RectTransform)label.transform, inset, 0f, inset, 0f);
            var guard = rt.gameObject.AddComponent<PressGuard>();
            if (onClick != null)
                b.onClick.AddListener(() =>
                {
                    Host.Feedback.Click();
                    if (!guard.ClickAllowed()) return;
                    Guard("ui:" + name, onClick);
                });
            return b;
        }

        internal static TMP_Text ButtonLabel(Button b) => b != null ? b.GetComponentInChildren<TMP_Text>(true) : null;

        internal static void SetText(TMP_Text t, string s)
        {
            if (t == null) return;
            s = s ?? "";
            if (t.text != s) t.text = s;
        }

        internal static void SetColor(Graphic g, Color c)
        {
            if (g != null && g.color != c) g.color = c;
        }

        internal static void SetActive(Component c, bool on)
        {
            if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
        }

        internal static void SetInteractable(Selectable s, bool on)
        {
            if (s != null && s.interactable != on) s.interactable = on;
        }

        internal static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform c in t) SetLayer(c, layer);
        }

        /// Pill badge; returns its width (mm). Text is bold, dark or white by colour.
        internal static float MakeBadge(Transform parent, string text, float x, float y, Color? color = null)
        {
            bool dark;
            Color c;
            if (color.HasValue) { c = color.Value; dark = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f > 0.6f; }
            else c = BadgeColor(text, out dark);
            float bw = BadgeWidth(text);
            var img = MakeImage(parent, "Badge_" + Naming.Clean(text).Replace(' ', '_'), x, y, bw, BadgeH, c, Pill);
            var t = MakeText(img.transform, "Text", 0f, 0f, bw, BadgeH, text, 8.5f, dark ? BtnText : Color.white, TextAlignmentOptions.Center);
            t.fontStyle = FontStyles.Bold;
            return bw;
        }

        internal static float BadgeWidth(string text) => 10f + 5.6f * (text ?? "").Length;

        // ---- text measuring (rows of measured height: descriptions, text blocks) ----

        private static TextMeshProUGUI measurer;

        /// Preferred height (mm) of rich text at a font size wrapped to width. Uses one hidden TMP object under host.
        internal static float MeasureHeight(Transform host, string text, float size, float width)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            try
            {
                if (measurer == null && host != null)
                {
                    var rt = MakeRect(host, "AoQMM_Measure", 0f, 0f, width, 10f);
                    measurer = rt.gameObject.AddComponent<TextMeshProUGUI>();
                    measurer.enableWordWrapping = true;
                    measurer.richText = true;
                    measurer.raycastTarget = false;
                    measurer.enabled = false;
                }
                if (measurer == null) return size * 1.3f;
                if (Font != null && measurer.font != Font) measurer.font = Font;
                measurer.fontSize = size;
                var v = measurer.GetPreferredValues(text, width, 0f);
                return Mathf.Ceil(v.y);
            }
            catch { return size * 1.3f * Math.Max(1, text.Length * size * 0.5f / Math.Max(10f, width)); }
        }

        // ---- callback guard: a callback must never break the UI or throw into Unity's event system ----

        internal static bool Guard(string key, Action a)
        {
            try { a(); return true; }
            catch (Exception e)
            {
                Plugin.LogOnce("cb:" + key, "menu callback '" + key + "' threw: " + e);
                Services.ServiceHub.Navigator?.ShowError("Error: " + Inner(e).Message);
                return false;
            }
        }

        internal static Exception Inner(Exception e) =>
            e is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException : e;

        private static readonly Regex Tags = new Regex("<[^>]*>", RegexOptions.Compiled);
        internal static string StripTags(string s) => string.IsNullOrEmpty(s) ? "" : Tags.Replace(s, "");
    }
}
