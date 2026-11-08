// AoQ Mod Manager v2: pinned description card (hand-test item 11).
// The footer tooltip sits at the bottom of the panel and only shows while the laser rests on a row, so the controller
// covers it. Clicking a row's (i) button or its name pins the row's description into a card at the TOP of the content
// area; the row list moves down below it (Panel.SetViewTop) so no row is hidden. The card stays until its X is
// clicked, the same row is clicked again (toggle), another row is pinned, or the page changes. Hover keeps previewing
// in the footer. Long text scrolls inside the card: right thumbstick while the laser is on it (TextFx.ScrollArea),
// or the ^ / v buttons (click-only, harness).
// Names: MM_DescPin (card), MM_DescPin_Title, MM_DescPin_Body, MM_DescClose, MM_DescUp, MM_DescDown.
using System;
using System.Text;
using AoQModManager.Model;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI
{
    internal sealed class DescPin
    {
        internal const float BodySize = 10.5f, MaxBodyH = 58f, Gap = 4f, TitleH = 17f, Pad = 6f;
        internal const string CardName = "MM_DescPin", CloseName = "MM_DescClose", UpName = "MM_DescUp", DownName = "MM_DescDown";
        internal static float CardW => Panel.ContentW + 11f;

        private readonly Panel panel;
        private readonly RectTransform card;
        private readonly TMP_Text title, body;
        private readonly ScrollArea area;
        private readonly Button up, down;
        private readonly float bodyW;

        internal EntryDef Entry { get; private set; }
        internal string Key { get; private set; }
        internal float Height { get; private set; }
        internal bool Pinned => Key != null;
        internal string TitleText => title != null ? title.text : "";
        internal string BodyText => body != null ? body.text : "";
        internal ScrollArea Area => area;

        internal DescPin(Panel owner, RectTransform root)
        {
            panel = owner;
            var bg = Theme.MakeImage(root, CardName, Panel.ContentX, Panel.TopY, CardW, 40f, Theme.ValueBoxColor, Theme.Round, true);
            card = bg.rectTransform;
            var stripe = Theme.MakeImage(card, "Stripe", 0f, 0f, 3f, 40f, Theme.Accent, null).rectTransform;
            stripe.anchorMin = new Vector2(0f, 0f); stripe.anchorMax = new Vector2(0f, 1f); stripe.pivot = new Vector2(0f, 1f);
            stripe.offsetMin = new Vector2(0f, 3f); stripe.offsetMax = new Vector2(3f, -3f);

            title = Theme.MakeText(card, CardName + "_Title", Pad + 3f, 3f, CardW - Pad - 3f - 30f, TitleH - 2f, "", 11f, Theme.Accent, TextAlignmentOptions.MidlineLeft);
            title.fontStyle = FontStyles.Bold;
            var close = Theme.MakeButton(card, CloseName, CardW - 26f, 3f, 22f, TitleH - 2f, "X", () => Clear(true), Theme.CloseColor, 10f);
            Theme.ButtonLabel(close).fontStyle = FontStyles.Bold;

            bodyW = CardW - Pad - 3f - Pad - 22f;
            area = new ScrollArea(card, CardName + "_Body", Pad + 3f, TitleH + 2f, bodyW, 20f, true);
            body = Theme.MakeText(area.Content, "Text", 0f, 0f, bodyW, 20f, "", BodySize, Theme.FooterColor, TextAlignmentOptions.TopLeft);
            body.enableWordWrapping = true;
            body.overflowMode = TextOverflowModes.Overflow;
            up = Theme.MakeButton(card, UpName, CardW - 24f, TitleH + 2f, 20f, 18f, "^", () => { area.Page(-1); Sync(); }, Theme.TabColor, 10f);
            down = Theme.MakeButton(card, DownName, CardW - 24f, TitleH + 22f, 20f, 18f, "v", () => { area.Page(1); Sync(); }, Theme.TabColor, 10f);
            card.gameObject.SetActive(false);
        }

        /// Pins e's description (or unpins it when it is already pinned). key = row identity (RowItem key).
        internal void Toggle(EntryDef e, string key, string label, Model.GateState g)
        {
            if (e == null) return;
            key = key ?? ("entry:" + e.GetHashCode());
            if (Key == key) { Clear(true); return; }
            Show(e, key, label, Compose(e, g));
        }

        internal void Show(EntryDef e, string key, string label, string text)
        {
            if (card == null) return;
            Entry = e; Key = key;
            Theme.SetText(title, string.IsNullOrEmpty(label) ? "Description" : label);
            Theme.SetText(body, text);
            float measured = Theme.MeasureHeight(area.Content, text, BodySize, bodyW) + 2f;
            float bodyH = Mathf.Clamp(measured, 16f, MaxBodyH);
            Height = TitleH + 2f + bodyH + 5f;
            Theme.Place(card, Panel.ContentX, Panel.TopY, CardW, Height);
            area.Resize(bodyW, bodyH);
            ((RectTransform)body.transform).sizeDelta = new Vector2(bodyW, measured);
            area.SetContentHeight(measured);
            area.ScrollTo(0f);
            card.gameObject.SetActive(true);
            card.SetAsLastSibling();
            if (panel.PopupLayer != null) panel.PopupLayer.SetAsLastSibling();   // popups stay on top
            Sync();
            panel.SetViewTop(Panel.TopY + Height + Gap);
            Plugin.Log.LogInfo("[describe] pinned " + Theme.StripTags(label));
        }

        /// Unpins. userAction = the X / a second click (logged); false = page change.
        internal void Clear(bool userAction)
        {
            if (Key == null) return;
            Key = null; Entry = null; Height = 0f;
            if (card != null) card.gameObject.SetActive(false);
            panel.SetViewTop(Panel.TopY);
            if (userAction) Plugin.Log.LogInfo("[describe] closed");
        }

        private void Sync()
        {
            bool scrolls = area.CanScroll;
            Theme.SetActive(up, scrolls);
            Theme.SetActive(down, scrolls);
            Theme.SetInteractable(up, area.Scroll > 0.5f);
            Theme.SetInteractable(down, area.Scroll < area.Max - 0.5f);
        }

        /// Called from the panel's frame while pinned (thumbstick scrolling changes the offset).
        internal void Frame() { if (Key != null) Sync(); }

        /// Full description of an entry: unavailable reason, tooltip, (i) info, last error.
        internal static string Compose(EntryDef e, Model.GateState g)
        {
            var sb = new StringBuilder();
            string block = null;
            try { block = Gates.BlockReason(e, g); } catch { }
            if (block != null) sb.Append("<color=").Append("#f0c060").Append(">").Append(block).Append("</color>\n");
            string tip = e.Tooltip, info = e.Info;
            if (!string.IsNullOrEmpty(tip)) sb.Append(tip);
            if (!string.IsNullOrEmpty(info) && info != tip)
            {
                if (!string.IsNullOrEmpty(tip)) sb.Append("\n\n");
                sb.Append(info);
            }
            if (string.IsNullOrEmpty(tip) && string.IsNullOrEmpty(info))
                sb.Append("<color=").Append(Theme.DimHex).Append("><i>This row has no description.</i></color>");
            if (e.FailureCount > 0 && e.LastError != null)
                sb.Append("\n<color=").Append(Theme.ErrorHex).Append(">Last error: ").Append(e.LastError).Append("</color>");
            return sb.ToString();
        }

        internal static bool HasDescription(EntryDef e) => e != null && (!string.IsNullOrEmpty(e.Tooltip) || !string.IsNullOrEmpty(e.Info));
    }
}
