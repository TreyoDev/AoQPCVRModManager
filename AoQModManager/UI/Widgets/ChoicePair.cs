// AoQ Mod Manager v2: two dropdowns in one row (builtin pages only): the entry's own Choice and ChoiceSpec.Pair,
// e.g. the Mods list's "Show [All v]  Sort [Name A-Z v]". Saves a row on list pages (walkthrough: list density).
// Names: <row>_dropdown (the entry) and <pair row>_dropdown (the pair, e.g. MM_Filter_dropdown / MM_Sort_dropdown).
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class ChoicePairWidget : RowWidget
    {
        private const float Box1X = 50f, Box1W = 100f, Label2X = 158f, Label2W = 34f, Box2X = 192f;
        private Button box1, box2;
        private TMP_Text text1, text2, label2;

        internal static bool Wants(EntryDef e) => e != null && e.Kind == EntryKind.Choice && e.Choice?.Pair?.Choice != null;

        protected override bool ShowBadges => false;   // the tooltip shows in the footer on hover; no room for (i)

        protected override void Build()
        {
            box1 = Part("_dropdown", Box1X, Box1W, "", () => Open(E), Theme.ValueBoxColor, 11f);
            text1 = Style(box1, Box1W);
            label2 = Theme.MakeText(Rect, "PairLabel", Label2X, 0f, Label2W, H, "", Theme.LabelSize, Theme.BtnText, TextAlignmentOptions.MidlineLeft);
            float w2 = W - 2f - Box2X;
            box2 = Theme.MakeButton(Rect, "pair_dropdown", Box2X, 2f, w2, H - 4f, "", () => { if (E != null) Open(E.Choice.Pair); }, Theme.ValueBoxColor, 11f);
            text2 = Style(box2, w2);
            ControlsLeft = Box1X - 2f;
        }

        private TMP_Text Style(Button b, float w)
        {
            var t = Theme.ButtonLabel(b);
            t.color = Color.white;
            t.fontStyle = FontStyles.Bold;
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.enableAutoSizing = true; t.fontSizeMin = 7f; t.fontSizeMax = 11f;
            Theme.MakeText(b.transform, "Chevron", w - 18f, 0f, 14f, H - 4f, "v", 11f, Theme.Accent, TextAlignmentOptions.Center).fontStyle = FontStyles.Bold;
            ((RectTransform)t.transform).offsetMin = new Vector2(6f, 0f);
            ((RectTransform)t.transform).offsetMax = new Vector2(-20f, 0f);
            return t;
        }

        protected override void OnBind()
        {
            var pair = E.Choice.Pair;
            string n2 = Naming.Row(Prefix, pair) + "_dropdown";
            if (box2.name != n2) box2.name = n2;
            Theme.SetText(label2, pair.Label ?? "");
        }

        private static string[] Options(EntryDef e)
        {
            try { return e?.Choice?.Options != null ? e.Choice.Options() ?? new string[0] : new string[0]; } catch { return new string[0]; }
        }

        private static int Index(EntryDef e)
        {
            try { return e?.Choice?.GetIndex != null ? e.Choice.GetIndex() : -1; } catch { return -1; }
        }

        private static string Display(EntryDef e)
        {
            var o = Options(e);
            int i = Index(e);
            return i >= 0 && i < o.Length ? o[i] : "-";
        }

        protected override void OnTick()
        {
            Theme.SetText(text1, Display(E));
            Theme.SetText(text2, Display(E.Choice.Pair));
            Theme.SetInteractable(box1, Interactable);
            Theme.SetInteractable(box2, Interactable);
        }

        private void Open(EntryDef e)
        {
            if (e?.Choice == null || !Interactable) return;
            var opts = Options(e);
            if (opts.Length == 0) return;
            var self = this; var bound = E;
            Plugin.Log.LogInfo("[click] " + (Ctx?.Page != null ? Ctx.Page.Title : "?") + " > " + Theme.StripTags(e.Label) + " [dropdown]");
            if (Ctx?.Popups == null) { Pick(e, (Index(e) + 1) % opts.Length); return; }
            Ctx.Popups.Options(new OptionsRequest
            {
                Title = Theme.StripTags(e.Label),
                Options = opts,
                Selected = Index(e),
                Picked = i => { if (self.E == bound) self.Pick(e, i); },
            });
        }

        private void Pick(EntryDef e, int i)
        {
            if (e?.Choice?.SetIndex == null) return;
            try { e.Choice.SetIndex(i); Ctx?.ValueChanged?.Invoke(e); }
            catch (Exception x) { Report(x); }
            Tick();
        }
    }
}
