// AoQ Mod Manager v2: layout rows (WP2, spec 3.4): Header, Separator, Spacer, SubPage link, and the placeholder row
// for kinds no factory handles (newer bridge kinds: "needs a newer Mod Manager"; WP3 kinds missing: value as text).
using System;
using AoQModManager.Model;
using TMPro;
using UnityEngine;

namespace AoQModManager.UI.Widgets
{
    internal sealed class HeaderWidget : RowWidget
    {
        protected override float H => Theme.HeaderH;
        protected override Color LabelColor => Theme.Accent;
        protected override bool DimWhenBlocked => false;

        protected override void Build()
        {
            RootImage.color = new Color(0f, 0f, 0f, 0f);   // transparent strip, still a raycast target (hover footer)
            LabelText.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            LabelText.characterSpacing = 4f;
            LabelText.fontSize = 11f;
            LabelText.alignment = TextAlignmentOptions.BottomLeft;
            SetLabelLeft(2f);
            Theme.MakeImage(Rect, "Line", 0f, H - 2f, W, 1.2f, new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.35f), null);
            ControlsLeft = W - 2f;
        }

        protected override string LabelOf(EntryDef e) =>
            !string.IsNullOrEmpty(e.Label) ? e.Label : e.Layout?.RichText ?? "";
    }

    internal sealed class SeparatorWidget : RowWidget
    {
        protected override float H => Theme.SeparatorH;

        protected override void Build()
        {
            RootImage.color = new Color(0f, 0f, 0f, 0f);
            LabelText.gameObject.SetActive(false);
            Theme.MakeImage(Rect, "Line", 6f, H / 2f - 0.5f, W - 12f, 1f, new Color(1f, 1f, 1f, 0.14f), null);
        }

        protected override string LabelOf(EntryDef e) => "";
    }

    internal sealed class SpacerWidget : RowWidget
    {
        protected override float H => 10f;

        protected override void Build()
        {
            RootImage.color = new Color(0f, 0f, 0f, 0f);
            RootImage.raycastTarget = false;
            LabelText.gameObject.SetActive(false);
        }

        protected override string LabelOf(EntryDef e) => "";

        internal static float Height(EntryDef e) => e.Layout != null && e.Layout.HeightMm > 0f ? Mathf.Min(e.Layout.HeightMm, 300f) : 10f;
    }

    /// A row button with a chevron: opens a sub page of the current menu (pushed on the navigator stack).
    internal sealed class SubPageWidget : RowWidget
    {
        protected override void Build()
        {
            var chev = Theme.MakeText(Rect, "Chevron", W - 24f, 0f, 16f, H, ">", 14f, new Color(0.25f, 0.35f, 0.30f), TextAlignmentOptions.Center);
            chev.fontStyle = FontStyles.Bold;
            ControlsLeft = W - 28f;
        }

        protected override void OnRowClick()
        {
            if (E == null || !Interactable) return;
            string id = E.Layout?.PageId;
            if (string.IsNullOrEmpty(id)) { Result("This link has no page"); return; }
            LogClick("-> " + id);
            Ctx?.OpenPage?.Invoke(id);
        }
    }

    /// Fallback row: Unknown kinds (from a newer bridge) and kinds whose widget package isn't present.
    internal sealed class PlaceholderWidget : RowWidget
    {
        private TMP_Text value;

        protected override Color LabelColor => Theme.LabelColor;

        protected override void Build()
        {
            RootImage.color = new Color(1f, 1f, 1f, 0.06f);
            value = Theme.MakeText(Rect, "Value", W - 156f, 0f, 150f, H, "", 10f, Theme.DimText, TextAlignmentOptions.MidlineRight);
            value.fontStyle = FontStyles.Italic;
            ControlsLeft = W - 160f;
        }

        protected override void OnTick()
        {
            string v;
            if (E.Kind == EntryKind.Unknown) v = "needs a newer Mod Manager" + (string.IsNullOrEmpty(E.UnknownKind) ? "" : " (" + E.UnknownKind + ")");
            else if (E.Get != null) { var o = SafeGet(); v = o == null ? "-" : o.ToString(); }
            else if (E.Layout?.RichTextGetter != null) { try { v = E.Layout.RichTextGetter(); } catch (Exception e) { Report(e); v = "-"; } }
            else if (E.Layout?.RichText != null) v = E.Layout.RichText;
            else if (E.Layout?.Url != null) v = E.Layout.Url;
            else v = E.Kind.ToString();
            Theme.SetText(value, v);
        }
    }
}
