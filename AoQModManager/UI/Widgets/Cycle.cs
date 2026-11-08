// AoQ Mod Manager v2: choice rows (WP2, spec 3.4): cycle <row>_prev / <row>_next (wraps), value box; <row>_dropdown
// opens WP3's option popup when it exists. Options come from ChoiceSpec (re-read while visible) or an enum ValueType.
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class CycleWidget : RowWidget
    {
        private Button prev, next, drop;
        private TMP_Text valueText;
        private string[] options = new string[0];
        private int index = -1;

        protected override void Build()
        {
            prev = Part("_prev", W - 190f, 28f, "<", () => Move(-1));
            var box = Theme.MakeImage(Rect, "ValueBox", W - 159f, 2f, 100f, H - 4f, Theme.ValueBoxColor, Theme.Round);
            valueText = Theme.MakeText(box.transform, "Value", 3f, 0f, 94f, H - 4f, "", 11f, Color.white, TextAlignmentOptions.Center);
            valueText.fontStyle = FontStyles.Bold;
            valueText.enableAutoSizing = true; valueText.fontSizeMin = 7f; valueText.fontSizeMax = 11f;
            next = Part("_next", W - 56f, 28f, ">", () => Move(1));
            drop = Part("_dropdown", W - 25f, 22f, "v", () => OpenDropdown(), Theme.TabColor, 10f);
            foreach (var b in new[] { prev, next }) Theme.ButtonLabel(b).fontStyle = FontStyles.Bold;
            ControlsLeft = W - 194f;
        }

        private ChoiceSpec C => E?.Choice;

        private Array EnumValues => E?.ValueType != null && E.ValueType.IsEnum ? Enum.GetValues(E.ValueType) : null;

        private void Read()
        {
            var c = C;
            options = null;
            index = -1;
            try
            {
                if (c?.Options != null) options = c.Options();
                else if (E.ValueType != null && E.ValueType.IsEnum) options = Enum.GetNames(E.ValueType);
            }
            catch (Exception e) { Report(e); }
            if (options == null) options = new string[0];
            try
            {
                if (c?.GetIndex != null) index = c.GetIndex();
                else
                {
                    var vals = EnumValues;
                    object v = SafeGet();
                    if (vals != null && v != null) index = Array.IndexOf(vals, v);
                    else if (v != null) index = Array.IndexOf(options, v.ToString());
                }
            }
            catch (Exception e) { Report(e); }
        }

        private string Text(int i)
        {
            if (i < 0 || i >= options.Length) return "-";
            var c = C;
            if (c?.OptionText != null) { try { return c.OptionText(i) ?? options[i]; } catch { } }
            return options[i];
        }

        protected override void OnTick()
        {
            Read();
            Theme.SetText(valueText, Text(index));
            bool ok = Interactable && options.Length > 0;
            Theme.SetInteractable(prev, ok);
            Theme.SetInteractable(next, ok);
            Theme.SetActive(drop, Ctx?.Popups != null);
            Theme.SetInteractable(drop, ok);
        }

        private void Move(int dir)
        {
            if (E == null || !Interactable) return;
            Read();
            if (options.Length == 0) return;
            int i = index < 0 ? (dir > 0 ? 0 : options.Length - 1) : ((index + dir) % options.Length + options.Length) % options.Length;
            LogClick(dir < 0 ? "[<]" : "[>]");
            Pick(i);
        }

        private void Pick(int i)
        {
            var c = C;
            if (c?.SetIndex != null)
            {
                if (SafeRun(() => c.SetIndex(i))) Ctx?.ValueChanged?.Invoke(E);
            }
            else
            {
                var vals = EnumValues;
                if (vals != null) SafeSet(vals.GetValue(i));
                else SafeSet(options[i]);
            }
            Tick();
        }

        private void OpenDropdown()
        {
            if (E == null || !Interactable || Ctx?.Popups == null) return;
            Read();
            var self = this; var e = E;
            LogClick("[dropdown]");
            Ctx.Popups.Options(new OptionsRequest
            {
                Title = Theme.StripTags(E.Label),
                Options = Array.ConvertAll(options, x => x),
                Selected = index,
                Picked = i => { if (self.E == e) self.Pick(i); },
            });
        }
    }
}
