// AoQ Mod Manager v2: text field rows (WP3, spec 3.4): value box <row>_kbd opens the VR keyboard (layout, max
// length, validator, password mask and presets from TextSpec). The current value shows red when the validator
// rejects it (the reason is in the footer tooltip on hover via the row's LastError).
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class TextFieldWidget : RowWidget
    {
        private Button box;
        private TMP_Text valueText;

        protected override void Build()
        {
            box = Part("_kbd", W - 174f, 170f, "", () => Open(), Theme.ValueBoxColor, 11f);
            valueText = Theme.ButtonLabel(box);
            valueText.color = Color.white;
            valueText.alignment = TextAlignmentOptions.MidlineLeft;
            valueText.richText = false;
            valueText.enableAutoSizing = true; valueText.fontSizeMin = 7f; valueText.fontSizeMax = 11f;
            var vc = box.colors; vc.disabledColor = new Color(1f, 1f, 1f, 0.6f); box.colors = vc;
            ControlsLeft = W - 178f;
        }

        private TextSpec T => E?.Text;

        private string Current()
        {
            object v = SafeGet();
            return v == null ? "" : v.ToString();
        }

        private string Check(string s)
        {
            var t = T;
            if (t?.Validate == null) return null;
            try { return t.Validate(s); } catch (Exception e) { return "Validator error: " + Theme.Inner(e).Message; }
        }

        protected override void OnTick()
        {
            string s = Current();
            var t = T;
            string shown = t != null && t.Password ? new string('*', s.Length) : s;
            Theme.SetText(valueText, shown.Length == 0 ? "(empty)" : shown);
            string err = s.Length > 0 ? Check(s) : null;
            Theme.SetColor(valueText, err != null ? Theme.ErrorColor : shown.Length == 0 ? Theme.DimText : Color.white);
            Theme.SetInteractable(box, Interactable && Ctx?.Popups != null);
        }

        private void Open()
        {
            if (E == null || !Interactable || Ctx?.Popups == null) return;
            var e = E; var ctx = Ctx; var t = T ?? new TextSpec();
            LogClick("[keyboard]");
            ctx.Popups.Keyboard(new KeyboardRequest
            {
                Title = Theme.StripTags(e.Label),
                Value = Current(),
                Layout = t.Layout,
                MaxLength = t.MaxLength,
                Password = t.Password,
                Presets = t.Presets,
                Validate = t.Validate,
                Ok = s =>
                {
                    try { e.Set(s); ctx.ValueChanged?.Invoke(e); }
                    catch (Exception ex) { ctx.ReportError?.Invoke(e, Theme.Inner(ex)); }
                },
            });
        }
    }
}
