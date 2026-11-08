// AoQ Mod Manager v2: popup contract (WP1; implemented by UI/Popups/*, WP3).
// Popups are a modal layer on the panel canvas: the laser can't reach rows behind them; the menu button or Cancel
// closes the top popup first, then the menu. Every request is fire-and-forget with callbacks on the main thread.
// Names (spec 3.8): MM_Num_*, MM_Key_*, MM_Opt_<text>, MM_Confirm_Yes/_No, MM_Color_Swatch<n>.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using UnityEngine;

namespace AoQModManager.Services
{
    internal interface IPopupHost
    {
        bool IsOpen { get; }
        void CloseTop();
        void CloseAll();

        void Numpad(NumpadRequest r);
        void Keyboard(KeyboardRequest r);
        /// Single choice (dropdown) or, with r.Multi, a checklist (flags).
        void Options(OptionsRequest r);
        void ColorPicker(ColorRequest r);
        /// Key picker (VR: grouped KeyCode list) or capture ("press a key...", 5 s, flat screen).
        void KeyPicker(KeyRequest r);
        void Confirm(string title, string richText, Action yes, Action no = null, string yesText = "Yes", string noText = "No");
        void Info(string title, string richText);
        void Toast(string text, ToastKind kind = ToastKind.Info, float seconds = 3f);
    }

    internal sealed class NumpadRequest
    {
        internal string Title;
        internal double Value;
        internal double Min = double.NegativeInfinity, Max = double.PositiveInfinity;
        internal bool Integer;
        internal string Format = "0.##";
        internal Action<double> Ok;
        internal Action Cancel;
    }

    internal sealed class KeyboardRequest
    {
        internal string Title;
        internal string Value;
        internal KeyboardLayout Layout;
        internal int MaxLength;
        internal bool Password;
        internal string[] Presets;
        internal Func<string, string> Validate;   // error text or null (OK disabled while invalid)
        internal Action<string> Ok;
        internal Action Cancel;
    }

    internal sealed class OptionsRequest
    {
        internal string Title;
        internal IList<string> Options;
        internal int Selected = -1;              // single choice
        internal bool Multi;                     // checklist
        internal bool[] Checked;                 // Multi
        internal Action<int> Picked;             // single choice
        internal Action<bool[]> CheckedOk;       // Multi
        internal Action Cancel;
    }

    internal sealed class ColorRequest
    {
        internal string Title;
        internal Color Value;
        internal bool Alpha;
        internal Color[] Swatches;
        internal Action<Color> Ok;
        internal Action Cancel;
    }

    internal sealed class KeyRequest
    {
        internal string Title;
        internal KeyCode Value;
        internal bool Capture;                   // true = "press a key..." (flat), false = picker list (VR)
        internal bool AllowNone = true;          // offers "None" (= off for string hotkeys)
        internal Action<KeyCode> Ok;
        internal Action Cancel;
    }
}
