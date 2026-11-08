// AoQ Mod Manager v2: info popup (WP3): scrollable rich text (the (i) button of a row). Thumbstick scrolls;
// MM_Info_Up / MM_Info_Down page for click-only use; MM_Info_Close.
using TMPro;
using UnityEngine;

namespace AoQModManager.UI.Popups
{
    internal sealed class InfoPopup : Popup
    {
        private readonly string text;
        private ScrollArea area;
        private float textH;
        internal const float Size = 11f;

        internal InfoPopup(string title, string richText)
        {
            TitleText = string.IsNullOrEmpty(title) ? "Info" : title;
            text = richText ?? "";
            WinW = 420f;
        }

        protected override void Prepare()
        {
            var p = Panel.Current;
            textH = Theme.MeasureHeight(p != null ? p.Root : null, text, Size, WinW - 24f - 32f) + 6f;
            WinH = BodyTop + Mathf.Clamp(textH, 40f, 250f) + 10f + 32f + 8f;
        }

        internal override string Kind => "Info";

        protected override void BuildBody()
        {
            float listH = WinH - BodyTop - 10f - 32f - 8f;
            area = new ScrollArea(Win, "Text", 12f, BodyTop, WinW - 24f - 32f, listH);
            var t = Theme.MakeText(area.Content, "Body", 0f, 0f, area.Width, textH, text, Size, Color.white, TextAlignmentOptions.TopLeft);
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Overflow;
            area.SetContentHeight(textH);
            Btn("MM_Info_Up", WinW - 12f - 26f, BodyTop, 26f, listH / 2f - 2f, "^", () => area.Page(-1), Theme.TabColor, 11f);
            Btn("MM_Info_Down", WinW - 12f - 26f, BodyTop + listH / 2f + 2f, 26f, listH / 2f - 2f, "v", () => area.Page(1), Theme.TabColor, 11f);
            Btn("MM_Info_Close", WinW - 12f - 110f, WinH - 8f - 30f, 110f, 28f, "Close", () => Done("info-close", null), Theme.TabColor);
        }

        internal override void Stick(float y) => area?.StickScroll(y);
        internal override string State() => "scroll=" + (area != null ? area.Scroll.ToString("0") : "-") + "/" + (area != null ? area.Max.ToString("0") : "-");
    }
}
