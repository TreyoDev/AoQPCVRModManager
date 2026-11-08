// AoQ Mod Manager v2: key binding rows (WP3, spec 3.4).
// - KeyBind (KeyCode or BepInEx KeyboardShortcut) and KeyBindName (KeyCode name string, "" = off, string hotkeys):
//   value box, <row>_capture ("press a key...", 5 s, flat screen; a KeyboardShortcut also takes the modifiers held
//   at that moment) and <row>_dropdown (grouped key picker for VR, with "None").
// - ControllerBind ("LTouch:One" string): <row>_capture listens to both Touch controllers, <row>_dropdown lists the
//   buttons, "(none)" clears.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI.Popups;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class KeyBindWidget : RowWidget
    {
        private Button box, capture, drop;
        private TMP_Text valueText;

        private static readonly KeyCode[] Modifiers =
        {
            KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftAlt, KeyCode.RightAlt,
            KeyCode.AltGr, KeyCode.LeftCommand, KeyCode.RightCommand,
        };

        protected override void Build()
        {
            box = Part("_value", W - 186f, 100f, "", () => OpenPicker(), Theme.ValueBoxColor, 11f);
            valueText = Theme.ButtonLabel(box);
            valueText.color = Color.white;
            valueText.fontStyle = FontStyles.Bold;
            valueText.richText = false;
            valueText.enableAutoSizing = true; valueText.fontSizeMin = 6.5f; valueText.fontSizeMax = 11f;
            capture = Part("_capture", W - 82f, 54f, "Press", () => Capture(), Theme.Accent, 10f);
            drop = Part("_dropdown", W - 25f, 22f, "v", () => OpenPicker(), Theme.TabColor, 10f);
            ControlsLeft = W - 190f;
        }

        private bool IsPad => E != null && E.Kind == EntryKind.ControllerBind;
        private bool IsName => E != null && E.Kind == EntryKind.KeyBindName;
        private bool IsShortcut => E != null && (E.ValueType == typeof(KeyboardShortcut) || (E.KeyBind != null && E.KeyBind.Kind == KeyBindKind.KeyboardShortcut));

        internal static KeyCode ToKey(object v)
        {
            if (v is KeyCode k) return k;
            if (v is KeyboardShortcut ks) return ks.MainKey;
            if (v is string s) return string.IsNullOrEmpty(s) ? KeyCode.None : Enum.TryParse(s.Trim(), true, out KeyCode p) ? p : KeyCode.None;
            if (v is int i) return (KeyCode)i;
            return KeyCode.None;
        }

        private string Shown()
        {
            object v = SafeGet();
            if (IsPad) { string s = v as string; return string.IsNullOrEmpty(s) ? "(none)" : s; }
            if (IsName) { string s = v as string; return string.IsNullOrEmpty(s) ? "Off" : s; }
            if (v is KeyboardShortcut ks) return ks.MainKey == KeyCode.None ? "None" : ks.ToString();
            var k = ToKey(v);
            return k == KeyCode.None ? "None" : k.ToString();
        }

        protected override void OnTick()
        {
            Theme.SetText(valueText, Shown());
            bool pop = Ctx?.Popups != null;
            Theme.SetInteractable(box, Interactable && pop);
            Theme.SetInteractable(capture, Interactable && pop);
            Theme.SetInteractable(drop, Interactable && pop);
        }

        private void Apply(KeyCode k, KeyCode[] mods)
        {
            if (E == null) return;
            if (IsName) SafeSet(k == KeyCode.None ? "" : k.ToString());
            else if (IsShortcut) SafeSet(k == KeyCode.None ? KeyboardShortcut.Empty : new KeyboardShortcut(k, mods ?? new KeyCode[0]));
            else if (E.ValueType == typeof(string)) SafeSet(k == KeyCode.None ? "" : k.ToString());
            else SafeSet(k);
            Tick();
        }

        private void Capture()
        {
            if (E == null || !Interactable || Ctx?.Popups == null) return;
            var self = this; var e = E;
            LogClick("[capture]");
            if (IsPad)
            {
                var ph = Ctx.Popups as PopupHost;
                if (ph == null) return;
                ph.ControllerCapture(Theme.StripTags(E.Label), s => { if (self.E == e) { self.SafeSet(s); self.Tick(); } });
                return;
            }
            Ctx.Popups.KeyPicker(new KeyRequest
            {
                Title = Theme.StripTags(E.Label),
                Value = ToKey(SafeGet()),
                Capture = true,
                Ok = k =>
                {
                    if (self.E != e) return;
                    KeyCode[] mods = null;
                    if (self.IsShortcut)
                    {
                        var l = new List<KeyCode>();
                        foreach (var m in Modifiers) { bool held; try { held = Input.GetKey(m); } catch { held = false; } if (held && m != k) l.Add(m); }
                        mods = l.ToArray();
                    }
                    self.Apply(k, mods);
                },
            });
        }

        private void OpenPicker()
        {
            if (E == null || !Interactable || Ctx?.Popups == null) return;
            var self = this; var e = E;
            LogClick("[picker]");
            if (IsPad)
            {
                var names = new List<string> { "(none)" };
                names.AddRange(ControllerCapturePopup.AllNames());
                string cur = SafeGet() as string ?? "";
                Ctx.Popups.Options(new OptionsRequest
                {
                    Title = Theme.StripTags(E.Label),
                    Options = names,
                    Selected = Math.Max(0, names.IndexOf(cur)),
                    Picked = i => { if (self.E == e) { self.SafeSet(i <= 0 ? "" : names[i]); self.Tick(); } },
                });
                return;
            }
            Ctx.Popups.KeyPicker(new KeyRequest
            {
                Title = Theme.StripTags(E.Label),
                Value = ToKey(SafeGet()),
                Capture = false,
                AllowNone = true,
                Ok = k => { if (self.E == e) self.Apply(k, null); },
            });
        }
    }
}
