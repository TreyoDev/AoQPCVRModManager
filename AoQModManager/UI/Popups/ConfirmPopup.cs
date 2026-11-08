// AoQ Mod Manager v2: confirm popup (WP3): rich text (wraps, scrolls when long), MM_Confirm_No / MM_Confirm_Yes.
// Cancel (X, Escape, menu button, menu closed) counts as "No".
using System;
using TMPro;
using UnityEngine;

namespace AoQModManager.UI.Popups
{
    internal sealed class ConfirmPopup : Popup
    {
        private readonly string text, yesText, noText;
        private readonly Action yes, no;
        private ScrollArea area;
        private float textH;

        internal ConfirmPopup(string title, string richText, Action yes, Action no, string yesText, string noText)
        {
            TitleText = string.IsNullOrEmpty(title) ? "Are you sure?" : title;
            text = richText ?? "";
            this.yes = yes; this.no = no;
            this.yesText = string.IsNullOrEmpty(yesText) ? "Yes" : yesText;
            this.noText = string.IsNullOrEmpty(noText) ? "No" : noText;
            WinW = 340f;
        }

        protected override void Prepare()
        {
            var p = Panel.Current;
            textH = Theme.MeasureHeight(p != null ? p.Root : null, text, 11f, WinW - 24f - 30f) + 4f;
            WinH = BodyTop + Mathf.Clamp(textH, 24f, 220f) + 10f + 32f + 8f;
        }

        /// The No button is the highlighted (recommended) one, e.g. the usage-stats notice's "OK" (No) vs "Turn off" (Yes).
        internal bool NoIsPrimary;

        internal override string Kind => "Confirm";

        protected override void BuildBody()
        {
            float listH = WinH - BodyTop - 10f - 32f - 8f;
            bool scrolls = textH > listH + 1f;
            area = new ScrollArea(Win, "Text", 12f, BodyTop, WinW - 24f - (scrolls ? 30f : 0f), listH);
            var t = Theme.MakeText(area.Content, "Body", 0f, 0f, area.Width, textH, text, 11f, Color.white, TextAlignmentOptions.TopLeft);
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Overflow;
            area.SetContentHeight(textH);
            if (scrolls)
            {
                Btn("MM_Confirm_Up", WinW - 12f - 26f, BodyTop, 26f, listH / 2f - 2f, "^", () => area.Page(-1), Theme.TabColor, 11f);
                Btn("MM_Confirm_Down", WinW - 12f - 26f, BodyTop + listH / 2f + 2f, 26f, listH / 2f - 2f, "v", () => area.Page(1), Theme.TabColor, 11f);
            }
            float by = WinH - 8f - 30f, bw = (WinW - 24f - 6f) / 2f;
            var n = Btn("MM_Confirm_No", 12f, by, bw, 28f, noText, () => No(), NoIsPrimary ? Theme.OnColor : Theme.TabColor);
            var y = Btn("MM_Confirm_Yes", 12f + bw + 6f, by, bw, 28f, yesText, () => Yes(), NoIsPrimary ? Theme.TabColor : Theme.OnColor);
            var primary = NoIsPrimary ? n : y;
            Bold(primary); Theme.ButtonLabel(primary).color = Color.white;
        }

        private void Yes()
        {
            Plugin.Log.LogInfo("[confirm] " + Theme.StripTags(TitleText) + ": " + Theme.StripTags(yesText));
            Done("confirm-yes", yes);
        }

        private void No()
        {
            Plugin.Log.LogInfo("[confirm] " + Theme.StripTags(TitleText) + ": " + Theme.StripTags(noText));
            Done("confirm-no", no);
        }

        internal override void Cancelled() => Run("confirm-cancel", no);
        internal override void Stick(float y) => area?.StickScroll(y);
    }
}
