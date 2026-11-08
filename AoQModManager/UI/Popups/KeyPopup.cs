// AoQ Mod Manager v2: key binding popups (WP3, spec 3.4).
// - KeyCapturePopup: "press a key..." for 5 s (flat screen). Mouse and joystick buttons are ignored (the click that
//   opened it, VR controllers); Escape cancels. MM_Capture_Cancel.
// - KeyPickerPopup: grouped KeyCode list for VR (no keyboard): group tabs MM_KeyGroup_<group>, keys MM_Opt_<KeyCode>,
//   MM_Opt_None when allowed, MM_KeyPick_Cancel. The list scrolls (thumbstick, MM_KeyPick_Up / _Down).
// - ControllerCapturePopup: next OVRInput button on either Touch controller, stored as "LTouch:One" (ControllerBind
//   rows). The index triggers (laser click) and Start (game menu) are not captured. MM_Capture_Cancel.
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal sealed class KeyCapturePopup : Popup
    {
        private readonly KeyRequest r;
        private float started, until;
        private TMP_Text countdown;
        internal const float Seconds = 5f;
        private static KeyCode[] keys;

        internal KeyCapturePopup(KeyRequest req)
        {
            r = req;
            TitleText = string.IsNullOrEmpty(req.Title) ? "Bind a key" : req.Title;
            WinW = 300f; WinH = BodyTop + 70f + 32f + 8f;
        }

        internal override string Kind => "KeyCapture";
        internal override bool EscapeCancels => false;

        internal static KeyCode[] Capturable
        {
            get
            {
                if (keys != null) return keys;
                var l = new List<KeyCode>();
                foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
                {
                    if (k == KeyCode.None || k == KeyCode.Escape || l.Contains(k)) continue;
                    string n = k.ToString();
                    if (n.StartsWith("Mouse") || n.StartsWith("Joystick")) continue;
                    l.Add(k);
                }
                return keys = l.ToArray();
            }
        }

        protected override void BuildBody()
        {
            Label("Prompt", 12f, BodyTop, WinW - 24f, 34f, "Press a key on the keyboard...\n<color=" + Theme.DimHex + ">Escape cancels. Current: " + r.Value + "</color>",
                11f, Color.white, TextAlignmentOptions.Center).enableWordWrapping = true;
            countdown = Label("Countdown", 12f, BodyTop + 38f, WinW - 24f, 26f, "", 16f, Theme.Accent, TextAlignmentOptions.Center);
            countdown.fontStyle = FontStyles.Bold;
            Btn("MM_Capture_Cancel", 12f, WinH - 8f - 30f, WinW - 24f, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            started = Time.unscaledTime;
            until = started + Seconds;
        }

        internal override void Frame(float now)
        {
            Theme.SetText(countdown, Mathf.CeilToInt(Mathf.Max(0f, until - now)) + " s");
            if (now >= until) { Plugin.Log.LogInfo("[capture] no key pressed"); ServiceHub.Navigator?.ShowResult("No key pressed."); Cancel(); return; }
            if (now - started < 0.15f) return;   // the frame of the click that opened it
            if (PopupHost.Key(KeyCode.Escape)) { Cancel(); return; }
            foreach (var k in Capturable)
            {
                bool down;
                try { down = Input.GetKeyDown(k); } catch { down = false; }
                if (!down) continue;
                // a modifier going down may start a combination (Ctrl+H): it only counts alone, at its release
                if (IsModifier(k)) { if (pendingMod == KeyCode.None) pendingMod = k; continue; }
                Accept(k);
                return;
            }
            if (pendingMod != KeyCode.None)
            {
                bool up;
                try { up = Input.GetKeyUp(pendingMod); } catch { up = false; }
                if (up) Accept(pendingMod);
            }
        }

        private KeyCode pendingMod = KeyCode.None;

        internal static bool IsModifier(KeyCode k) => k >= KeyCode.RightShift && k <= KeyCode.AltGr;

        private void Accept(KeyCode k)
        {
            Plugin.Log.LogInfo("[capture] " + Theme.StripTags(TitleText) + " = " + k);
            var cb = r.Ok;
            Done("capture-ok", () => cb?.Invoke(k));
        }

        internal override void Cancelled() => Run("capture-cancel", r.Cancel);
        internal override string State() => "left=" + Mathf.Max(0f, until - Time.unscaledTime).ToString("0.0");
    }

    internal sealed class KeyPickerPopup : Popup
    {
        private readonly KeyRequest r;
        private string group;
        private ScrollArea area;
        private readonly List<KeyValuePair<string, Button>> tabs = new List<KeyValuePair<string, Button>>();
        internal static readonly string[] Groups = { "Letters", "Digits", "Function", "Keypad", "Navigation", "Modifiers", "Other" };
        private const float Kw = 70f, Kh = 24f, G = 4f;
        private const int Cols = 5;

        internal KeyPickerPopup(KeyRequest req)
        {
            r = req;
            TitleText = string.IsNullOrEmpty(req.Title) ? "Pick a key" : req.Title;
            group = GroupOf(req.Value);
            WinW = Cols * Kw + (Cols - 1) * G + 24f + 30f;
            WinH = 320f;
        }

        internal override string Kind => "KeyPicker";

        internal static string GroupOf(KeyCode k)
        {
            if (k >= KeyCode.A && k <= KeyCode.Z) return "Letters";
            if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return "Digits";
            if (k >= KeyCode.F1 && k <= KeyCode.F15) return "Function";
            if (k >= KeyCode.Keypad0 && k <= KeyCode.KeypadEquals) return "Keypad";
            if ((k >= KeyCode.UpArrow && k <= KeyCode.PageDown) || k == KeyCode.Backspace || k == KeyCode.Tab || k == KeyCode.Return
                || k == KeyCode.Space || k == KeyCode.Delete || k == KeyCode.Escape || k == KeyCode.Pause) return "Navigation";
            if (k >= KeyCode.Numlock && k <= KeyCode.AltGr) return "Modifiers";
            return k == KeyCode.None ? "Function" : "Other";
        }

        private static IEnumerable<KeyCode> KeysOf(string g)
        {
            var seen = new HashSet<string>();
            foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
            {
                if (k == KeyCode.None) continue;
                string n = k.ToString();
                if (n.StartsWith("Mouse") || n.StartsWith("Joystick") || !seen.Add(n)) continue;
                if (GroupOf(k) == g) yield return k;
            }
        }

        protected override void BuildBody()
        {
            float x0 = 12f, y = BodyTop;
            float tw = (WinW - 24f - (Groups.Length - 1) * 3f) / Groups.Length;
            for (int i = 0; i < Groups.Length; i++)
            {
                string g = Groups[i];
                var b = Btn("MM_KeyGroup_" + g, x0 + i * (tw + 3f), y, tw, 22f, g, () => { group = g; Rebuild(); }, Theme.TabColor, 8f);
                tabs.Add(new KeyValuePair<string, Button>(g, b));
            }
            y += 26f;
            float listH = WinH - y - 8f - 32f - 6f;
            area = new ScrollArea(Win, "Keys", x0, y, Cols * Kw + (Cols - 1) * G, listH);
            Btn("MM_KeyPick_Up", WinW - 12f - 26f, y, 26f, listH / 2f - 2f, "^", () => area.Page(-1), Theme.TabColor, 11f);
            Btn("MM_KeyPick_Down", WinW - 12f - 26f, y + listH / 2f + 2f, 26f, listH / 2f - 2f, "v", () => area.Page(1), Theme.TabColor, 11f);
            float by = WinH - 8f - 30f;
            Label("Current", x0, by, 150f, 28f, "Current: " + (r.Value == KeyCode.None ? "none" : r.Value.ToString()), 9.5f, Theme.DimText, TextAlignmentOptions.MidlineLeft);
            if (r.AllowNone) Btn("MM_Opt_None", WinW - 12f - 104f - 6f - 90f, by, 90f, 28f, "None (off)", () => Pick(KeyCode.None), Theme.TabColor, 10f);
            Btn("MM_KeyPick_Cancel", WinW - 12f - 104f, by, 104f, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            Rebuild();
        }

        private void Rebuild()
        {
            area.Clear();
            int i = 0;
            float revealY = -1f;
            foreach (var k in KeysOf(group))
            {
                int col = i % Cols, row = i / Cols;
                var key = k;
                float y = row * (Kh + G);
                var b = Theme.MakeButton(area.Content, "MM_Opt_" + k, col * (Kw + G), y, Kw, Kh, k.ToString(), () => Pick(key), k == r.Value ? Theme.SelColor : Theme.ItemColor, 9.5f);
                TextFx.AttachMarquee(b);
                if (k == r.Value) revealY = y;
                i++;
            }
            area.SetContentHeight(((i + Cols - 1) / Cols) * (Kh + G));
            if (revealY >= 0f) area.Reveal(revealY, Kh);
            Theme.SetLayer(area.Content, Theme.Layer);
            foreach (var kv in tabs) Theme.SetColor(kv.Value.targetGraphic, kv.Key == group ? Theme.TabSelColor : Theme.TabColor);
        }

        private void Pick(KeyCode k)
        {
            Plugin.Log.LogInfo("[keypicker] " + Theme.StripTags(TitleText) + " = " + k);
            var cb = r.Ok;
            Done("keypick-ok", () => cb?.Invoke(k));
        }

        internal override void Cancelled() => Run("keypick-cancel", r.Cancel);
        internal override void Stick(float y) => area?.StickScroll(y);
        internal override string State() => "group=" + group + " scroll=" + (area != null ? area.Scroll.ToString("0") : "-");
    }

    internal sealed class ControllerCapturePopup : Popup
    {
        private readonly Action<string> ok;
        private readonly Action cancel;
        private float started, until;
        private TMP_Text countdown;

        internal static readonly OVRInput.Button[] Buttons =
        {
            OVRInput.Button.One, OVRInput.Button.Two, OVRInput.Button.Three, OVRInput.Button.Four,
            OVRInput.Button.PrimaryHandTrigger, OVRInput.Button.PrimaryThumbstick,
            OVRInput.Button.PrimaryThumbstickUp, OVRInput.Button.PrimaryThumbstickDown,
            OVRInput.Button.PrimaryThumbstickLeft, OVRInput.Button.PrimaryThumbstickRight,
            OVRInput.Button.PrimaryTouchpad,
        };

        internal static readonly OVRInput.Controller[] Controllers = { OVRInput.Controller.LTouch, OVRInput.Controller.RTouch };

        /// "LTouch:One", "RTouch:PrimaryHandTrigger", ... (the stored format of ControllerBind entries).
        internal static IList<string> AllNames()
        {
            var l = new List<string>();
            foreach (var c in Controllers) foreach (var b in Buttons) l.Add(c + ":" + b);
            return l;
        }

        internal ControllerCapturePopup(string title, Action<string> ok, Action cancel)
        {
            this.ok = ok; this.cancel = cancel;
            TitleText = string.IsNullOrEmpty(title) ? "Bind a controller button" : title;
            WinW = 320f; WinH = BodyTop + 70f + 32f + 8f;
        }

        internal override string Kind => "ControllerCapture";

        protected override void BuildBody()
        {
            Label("Prompt", 12f, BodyTop, WinW - 24f, 34f, "Press a button on either controller...\n<color=" + Theme.DimHex + ">Triggers and the menu button are not captured.</color>",
                11f, Color.white, TextAlignmentOptions.Center).enableWordWrapping = true;
            countdown = Label("Countdown", 12f, BodyTop + 38f, WinW - 24f, 26f, "", 16f, Theme.Accent, TextAlignmentOptions.Center);
            countdown.fontStyle = FontStyles.Bold;
            Btn("MM_Capture_Cancel", 12f, WinH - 8f - 30f, WinW - 24f, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            started = Time.unscaledTime;
            until = started + KeyCapturePopup.Seconds;
        }

        internal override void Frame(float now)
        {
            Theme.SetText(countdown, Mathf.CeilToInt(Mathf.Max(0f, until - now)) + " s");
            if (now >= until) { ServiceHub.Navigator?.ShowResult("No button pressed."); Cancel(); return; }
            if (now - started < 0.2f) return;
            foreach (var c in Controllers)
                foreach (var b in Buttons)
                {
                    bool down;
                    try { down = OVRInput.GetDown(b, c); } catch { down = false; }
                    if (!down) continue;
                    string v = c + ":" + b;
                    Plugin.Log.LogInfo("[capture] " + Theme.StripTags(TitleText) + " = " + v);
                    var cb = ok;
                    Done("pad-capture-ok", () => cb?.Invoke(v));
                    return;
                }
        }

        internal override void Cancelled() => Run("pad-capture-cancel", cancel);
    }
}
