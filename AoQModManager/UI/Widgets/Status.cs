// AoQ Mod Manager v2: live status rows (WP2, spec 3.4): Status text (rich), Progress bar, Indicator dot
// (ok/warn/error/busy), ReadOnlyValue. Getters are re-read at the entry's refresh rate (default 4 Hz) while visible.
using System;
using AoQModManager.Model;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class StatusWidget : RowWidget
    {
        private TMP_Text value;
        private Image barBack, bar, dot;
        private float nextRead;

        protected override Color LabelColor => Theme.LabelColor;
        protected override bool DimWhenBlocked => false;

        protected override void Build()
        {
            RootImage.color = new Color(1f, 1f, 1f, 0.07f);
            value = Theme.MakeText(Rect, "Value", W - 176f, 0f, 170f, H, "", 11f, Color.white, TextAlignmentOptions.MidlineRight);
            // long values (a room name + count + players) shrink and wrap to 2 lines before they are cut
            value.enableAutoSizing = true; value.fontSizeMin = 7.5f; value.fontSizeMax = 11f;
            value.enableWordWrapping = true; value.lineSpacing = -12f;
            barBack = Theme.MakeImage(Rect, "Bar", W - 176f, (H - 10f) / 2f, 110f, 10f, Theme.ValueBoxColor, Theme.Pill);
            bar = Theme.MakeImage(barBack.transform, "Fill", 0f, 0f, 0f, 10f, Theme.OnColor, Theme.Pill);
            dot = Theme.MakeImage(Rect, "Dot", W - 176f, (H - 10f) / 2f, 10f, 10f, Theme.OffColor, Theme.Pill);
            ControlsLeft = W - 180f;
        }

        protected override void OnBind()
        {
            nextRead = 0f;
            var k = E.Kind;
            Theme.SetActive(barBack, k == EntryKind.Progress);
            Theme.SetActive(dot, k == EntryKind.Indicator);
            var vr = (RectTransform)value.transform;
            if (k == EntryKind.Progress) Theme.Place(vr, W - 62f, 0f, 56f, H);
            else if (k == EntryKind.Indicator) Theme.Place(vr, W - 162f, 0f, 156f, H);
            else Theme.Place(vr, W - 176f, 0f, 170f, H);
            value.alignment = k == EntryKind.Indicator ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
        }

        protected override void OnTick()
        {
            float now = Time.unscaledTime;
            if (now < nextRead) return;
            var s = E.Status;
            nextRead = now + (s != null ? Mathf.Clamp(s.RefreshSeconds, 0.1f, 60f) - 0.02f : 0.23f);
            string text = null;
            try
            {
                if (s?.Value != null) text = s.Value();
                else if (E.Get != null) { var o = E.Get(); text = o?.ToString(); }
            }
            catch (Exception e) { Report(e); text = "<color=" + Theme.ErrorHex + ">error</color>"; }
            switch (E.Kind)
            {
                case EntryKind.Progress:
                {
                    float p = 0f;
                    try { if (s?.Value01 != null) p = Mathf.Clamp01(s.Value01()); } catch (Exception e) { Report(e); }
                    var size = new Vector2(Mathf.Max(p > 0f ? 10f : 0f, 110f * p), 10f);
                    if (bar.rectTransform.sizeDelta != size) bar.rectTransform.sizeDelta = size;
                    Theme.SetText(value, text ?? Mathf.RoundToInt(p * 100f) + "%");
                    break;
                }
                case EntryKind.Indicator:
                {
                    StatusLevel lv = StatusLevel.None;
                    try { if (s?.Level != null) lv = s.Level(); } catch (Exception e) { Report(e); lv = StatusLevel.Error; }
                    Theme.SetColor(dot, LevelColor(lv, now));
                    Theme.SetText(value, text ?? lv.ToString());
                    break;
                }
                default:
                    Theme.SetText(value, text ?? "-");
                    break;
            }
        }

        internal static Color LevelColor(StatusLevel lv, float now)
        {
            switch (lv)
            {
                case StatusLevel.Ok: return Theme.OnColor;
                case StatusLevel.Warn: return Theme.WarnColor;
                case StatusLevel.Error: return Theme.ErrorColor;
                case StatusLevel.Busy: return Color.Lerp(Theme.NetBadge, Color.white, Mathf.PingPong(now * 2f, 1f) * 0.6f);
                default: return Theme.OffColor;
            }
        }
    }
}
