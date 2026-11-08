// AoQ Mod Manager v2: dropdown choice rows and flags checklists (WP3, spec 3.4).
// - Choice entries whose Inputs ask for Dropdown without Cycle: one value button <row>_dropdown ("Hard  v") that opens
//   the option popup (WP2's cycle row keeps the Auto / Cycle cases and has its own dropdown button).
// - Flags entries ([Flags] enums): the button shows the set flags and opens the checklist popup.
// Without a popup host (WP3 popups failed) the dropdown falls back to cycling on click.
using System;
using System.Collections.Generic;
using System.Globalization;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class DropdownWidget : RowWidget
    {
        private Button box;
        private TMP_Text valueText;
        private string[] options = new string[0];
        private int index = -1;

        internal static bool Wants(EntryDef e)
        {
            if (e == null) return false;
            if (e.Kind == EntryKind.Flags) return e.Choice != null || (e.ValueType != null && e.ValueType.IsEnum);
            if (e.Kind != EntryKind.Choice) return false;
            if (e.Choice == null && (e.ValueType == null || !e.ValueType.IsEnum)) return false;
            var inp = e.Choice != null ? e.Choice.Inputs : ChoiceInput.Auto;
            return (inp & ChoiceInput.Dropdown) != 0 && (inp & ChoiceInput.Cycle) == 0;
        }

        protected override void Build()
        {
            box = Part("_dropdown", W - 164f, 160f, "", () => Open(), Theme.ValueBoxColor, 11f);
            valueText = Theme.ButtonLabel(box);
            valueText.color = Color.white;
            valueText.fontStyle = FontStyles.Bold;
            valueText.alignment = TextAlignmentOptions.MidlineLeft;
            valueText.enableAutoSizing = true; valueText.fontSizeMin = 7f; valueText.fontSizeMax = 11f;
            Theme.MakeText(box.transform, "Chevron", 160f - 18f, 0f, 14f, H - 4f, "v", 11f, Theme.Accent, TextAlignmentOptions.Center).fontStyle = FontStyles.Bold;
            ((RectTransform)valueText.transform).offsetMax = new Vector2(-20f, 0f);
            ControlsLeft = W - 168f;
        }

        private bool IsFlags => E != null && E.Kind == EntryKind.Flags;
        private ChoiceSpec C => E?.Choice;

        private long[] FlagValues()
        {
            var c = C;
            if (c?.FlagValues != null) return c.FlagValues;
            if (E.ValueType == null || !E.ValueType.IsEnum) return new long[0];
            var vals = new List<long>();
            foreach (var v in Enum.GetValues(E.ValueType)) { long l = Convert.ToInt64(v, CultureInfo.InvariantCulture); if (l != 0 && !vals.Contains(l)) vals.Add(l); }
            return vals.ToArray();
        }

        private void Read()
        {
            var c = C;
            options = null; index = -1;
            try
            {
                if (c?.Options != null) options = c.Options();
                else if (E.ValueType != null && E.ValueType.IsEnum)
                {
                    if (IsFlags)
                    {
                        var fv = FlagValues();
                        options = new string[fv.Length];
                        for (int i = 0; i < fv.Length; i++) options[i] = Enum.GetName(E.ValueType, Enum.ToObject(E.ValueType, fv[i])) ?? fv[i].ToString(CultureInfo.InvariantCulture);
                    }
                    else options = Enum.GetNames(E.ValueType);
                }
            }
            catch (Exception e) { Report(e); }
            if (options == null) options = new string[0];
            if (IsFlags) return;
            try
            {
                if (c?.GetIndex != null) index = c.GetIndex();
                else
                {
                    object v = SafeGet();
                    var vals = E.ValueType != null && E.ValueType.IsEnum ? Enum.GetValues(E.ValueType) : null;
                    if (vals != null && v != null) index = Array.IndexOf(vals, v);
                    else if (v != null) index = Array.IndexOf(options, v.ToString());
                }
            }
            catch (Exception e) { Report(e); }
        }

        private long FlagsValue()
        {
            object v = SafeGet();
            if (v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        private string Display(int i)
        {
            if (i < 0 || i >= options.Length) return "-";
            var c = C;
            if (c?.OptionText != null) { try { return c.OptionText(i) ?? options[i]; } catch { } }
            return options[i];
        }

        private string[] DisplayAll()
        {
            var r = new string[options.Length];
            for (int i = 0; i < r.Length; i++) r[i] = Display(i);
            return r;
        }

        protected override void OnTick()
        {
            Read();
            if (IsFlags)
            {
                long cur = FlagsValue();
                var fv = FlagValues();
                var parts = new List<string>();
                for (int i = 0; i < fv.Length && i < options.Length; i++) if (fv[i] != 0 && (cur & fv[i]) == fv[i]) parts.Add(Display(i));
                Theme.SetText(valueText, parts.Count == 0 ? "None" : string.Join(", ", parts.ToArray()));
            }
            else Theme.SetText(valueText, Display(index));
            Theme.SetInteractable(box, Interactable && options.Length > 0);
        }

        private void Open()
        {
            if (E == null || !Interactable) return;
            Read();
            if (options.Length == 0) return;
            var self = this; var e = E;
            if (Ctx?.Popups == null)
            {
                if (!IsFlags) Pick((index + 1 + options.Length) % options.Length);
                return;
            }
            LogClick("[dropdown]");
            if (IsFlags)
            {
                long cur = FlagsValue();
                var fv = FlagValues();
                var chk = new bool[options.Length];
                for (int i = 0; i < chk.Length && i < fv.Length; i++) chk[i] = fv[i] != 0 && (cur & fv[i]) == fv[i];
                Ctx.Popups.Options(new OptionsRequest
                {
                    Title = Theme.StripTags(E.Label),
                    Options = DisplayAll(),
                    Multi = true,
                    Checked = chk,
                    CheckedOk = res => { if (self.E == e) self.SetFlags(res); },
                });
                return;
            }
            Ctx.Popups.Options(new OptionsRequest
            {
                Title = Theme.StripTags(E.Label),
                Options = DisplayAll(),
                Selected = index,
                Picked = i => { if (self.E == e) self.Pick(i); },
            });
        }

        private void Pick(int i)
        {
            var c = C;
            if (i < 0 || i >= options.Length) return;
            if (c?.SetIndex != null) { if (SafeRun(() => c.SetIndex(i))) Ctx?.ValueChanged?.Invoke(E); }
            else if (E.ValueType != null && E.ValueType.IsEnum) SafeSet(Enum.GetValues(E.ValueType).GetValue(i));
            else SafeSet(options[i]);
            Tick();
        }

        private void SetFlags(bool[] res)
        {
            var fv = FlagValues();
            long cur = FlagsValue(), all = 0, v = 0;
            foreach (var f in fv) all |= f;
            for (int i = 0; i < fv.Length && i < res.Length; i++) if (res[i]) v |= fv[i];
            v |= cur & ~all;   // keep bits the list doesn't show
            object boxed = E.ValueType != null && E.ValueType.IsEnum ? Enum.ToObject(E.ValueType, v) : (object)v;
            SafeSet(boxed);
            Tick();
        }
    }
}
