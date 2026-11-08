// AoQ Mod Manager v2: colour rows (WP3, spec 3.4): swatch + hex in the button <row>_color, which opens the HSV picker
// popup (alpha and swatches from ColorSpec). A checker shows behind translucent colours.
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class ColorWidget : RowWidget
    {
        private Button box;
        private Image swatch;
        private TMP_Text hexText;

        protected override void Build()
        {
            box = Part("_color", W - 134f, 130f, "", () => Open(), Theme.ValueBoxColor, 10.5f);
            hexText = Theme.ButtonLabel(box);
            hexText.color = Color.white;
            hexText.richText = false;
            hexText.alignment = TextAlignmentOptions.MidlineRight;
            Theme.MakeImage(box.transform, "Checker", 4f, 3f, 44f, H - 10f, new Color(0.85f, 0.85f, 0.85f), Theme.Round);
            Theme.MakeImage(box.transform, "Checker2", 4f, 3f, 22f, (H - 10f) / 2f, new Color(0.55f, 0.55f, 0.55f), null);
            Theme.MakeImage(box.transform, "Checker3", 26f, 3f + (H - 10f) / 2f, 22f, (H - 10f) / 2f, new Color(0.55f, 0.55f, 0.55f), null);
            swatch = Theme.MakeImage(box.transform, "Swatch", 4f, 3f, 44f, H - 10f, Color.white, Theme.Round);
            ControlsLeft = W - 138f;
        }

        private bool Alpha => E?.Color != null && E.Color.Alpha;

        private Color Current()
        {
            object v = SafeGet();
            if (v is Color c) return c;
            if (v is Color32 c32) return c32;
            if (v is string s && ColorUtility.TryParseHtmlString(s.StartsWith("#") ? s : "#" + s, out Color p)) return p;
            return Color.white;
        }

        protected override void OnTick()
        {
            var c = Current();
            Theme.SetColor(swatch, Alpha ? c : new Color(c.r, c.g, c.b, 1f));
            Theme.SetText(hexText, "#" + (Alpha ? ColorUtility.ToHtmlStringRGBA(c) : ColorUtility.ToHtmlStringRGB(c)));
            Theme.SetInteractable(box, Interactable && Ctx?.Popups != null);
        }

        private void Open()
        {
            if (E == null || !Interactable || Ctx?.Popups == null) return;
            var e = E; var ctx = Ctx;
            LogClick("[color]");
            ctx.Popups.ColorPicker(new ColorRequest
            {
                Title = Theme.StripTags(e.Label),
                Value = Current(),
                Alpha = Alpha,
                Swatches = e.Color?.Swatches,
                Ok = c =>
                {
                    try
                    {
                        object v = e.ValueType == typeof(Color32) ? (object)(Color32)c : e.ValueType == typeof(string) ? (object)("#" + ColorUtility.ToHtmlStringRGBA(c)) : c;
                        e.Set(v);
                        ctx.ValueChanged?.Invoke(e);
                    }
                    catch (Exception ex) { ctx.ReportError?.Invoke(e, Theme.Inner(ex)); }
                },
            });
        }
    }
}
