// AoQ Mod Manager v2: bool rows (WP2, spec 3.4): switch (default), checkbox, ON/OFF button pair.
// The whole row is a button that flips the value; OnOffButtons adds <row>_on / <row>_off.
using System;
using AoQModManager.Model;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class ToggleWidget : RowWidget
    {
        private Image track, knob, box, tick;
        private TMP_Text state;
        private Button onBtn, offBtn;
        private bool value;

        protected override void Build()
        {
            // switch: pill track with ON/OFF and a knob at the right edge
            track = Theme.MakeImage(Rect, "Switch", W - 58f, (H - 18f) / 2f, 50f, 18f, Theme.OffColor, Theme.Pill);
            state = Theme.MakeText(track.transform, "State", 0f, 0f, 50f, 18f, "", 9f, Color.white, TextAlignmentOptions.Center);
            state.fontStyle = FontStyles.Bold;
            knob = Theme.MakeImage(track.transform, "Knob", 2f, 2f, 14f, 14f, Color.white, Theme.Pill);
            // checkbox
            box = Theme.MakeImage(Rect, "Checkbox", W - 30f, (H - 18f) / 2f, 18f, 18f, Theme.ValueBoxColor, Theme.Round);
            tick = Theme.MakeImage(box.transform, "Check", 4f, 4f, 10f, 10f, Theme.OnColor, Theme.Round);
            // ON/OFF pair
            onBtn = Part("_on", W - 96f, 44f, "ON", () => Click(true), Theme.TabColor, 10f);
            offBtn = Part("_off", W - 50f, 44f, "OFF", () => Click(false), Theme.TabColor, 10f);
            ControlsLeft = W - 62f;
        }

        private ToggleStyle Style => E?.Toggle != null ? E.Toggle.Style : ToggleStyle.Switch;

        protected override void OnBind()
        {
            var s = Style;
            Theme.SetActive(track, s == ToggleStyle.Switch);
            Theme.SetActive(box, s == ToggleStyle.Checkbox);
            Theme.SetActive(onBtn, s == ToggleStyle.OnOffButtons);
            Theme.SetActive(offBtn, s == ToggleStyle.OnOffButtons);
            ControlsLeft = s == ToggleStyle.Switch ? W - 62f : s == ToggleStyle.Checkbox ? W - 34f : W - 100f;
        }

        protected override void OnTick()
        {
            object v = SafeGet();
            try { value = v != null && Convert.ToBoolean(v); } catch { value = false; }
            switch (Style)
            {
                case ToggleStyle.Switch:
                {
                    var c = value ? Theme.OnColor : Theme.OffColor;
                    if (!Interactable) c = new Color(c.r, c.g, c.b, 0.5f);
                    Theme.SetColor(track, c);
                    Theme.SetText(state, value ? "ON" : "OFF");
                    var kp = new Vector2(value ? 34f : 2f, -2f);
                    if (knob.rectTransform.anchoredPosition != kp) knob.rectTransform.anchoredPosition = kp;
                    var sp = new Vector2(value ? -7f : 7f, 0f);
                    var srt = (RectTransform)state.transform;
                    if (srt.anchoredPosition != sp) srt.anchoredPosition = sp;
                    break;
                }
                case ToggleStyle.Checkbox:
                    Theme.SetActive(tick, value);
                    break;
                default:
                    Theme.SetColor(onBtn.targetGraphic, value ? Theme.OnColor : Theme.TabColor);
                    Theme.SetColor(offBtn.targetGraphic, !value ? Theme.OffColor : Theme.TabColor);
                    Theme.SetInteractable(onBtn, Interactable);
                    Theme.SetInteractable(offBtn, Interactable);
                    break;
            }
        }

        protected override void OnRowClick() => Click(!value);

        private void Click(bool to)
        {
            if (E == null || !Interactable) return;
            LogClick(to ? "-> ON" : "-> OFF");
            if (SafeSet(to)) value = to;
            Tick();
        }
    }
}
