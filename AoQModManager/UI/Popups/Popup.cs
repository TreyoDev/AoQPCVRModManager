// AoQ Mod Manager v2: popup base (WP3). A popup is a full-panel blocker (raycast target, so the laser can't reach the
// rows behind it) with a centred window: frame, title bar, close X (MM_Popup_Close), body built by the subclass.
// Sizes are mm on the panel canvas (Panel.W x Panel.H = 480 x 360).
using System;
using AoQModManager.UI.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal abstract class Popup
    {
        internal PopupHost Host;
        internal RectTransform Root, Win;
        internal bool Closed;
        internal string TitleText;
        internal abstract string Kind { get; }
        /// Escape on the flat screen cancels (the keyboard popup handles its own keys).
        internal virtual bool EscapeCancels => true;

        protected float WinW = 300f, WinH = 200f;
        protected TMP_Text TitleLabel;
        protected const float Pad = 10f, TitleH = 26f;
        protected float BodyTop => TitleH + 8f;

        internal void Build(RectTransform layer)
        {
            Prepare();
            Root = Theme.MakeRect(layer, "MM_Popup_" + Kind, 0f, 0f, Panel.W, Panel.H);
            Theme.MakeImage(Root, "Blocker", 0f, 0f, Panel.W, Panel.H, new Color(0.02f, 0.04f, 0.03f, 0.66f), Theme.Round, true);
            WinW = Mathf.Min(WinW, Panel.W - 8f);
            WinH = Mathf.Min(WinH, Panel.H - 8f);
            float x = (Panel.W - WinW) / 2f, y = Mathf.Max(4f, (Panel.H - WinH) / 2f);
            var frame = Theme.MakeImage(Root, "Window", x, y, WinW, WinH, Theme.FrameColor, Theme.Round, true);
            Win = frame.rectTransform;
            Theme.MakeImage(Win, "Body", 1.5f, 1.5f, WinW - 3f, WinH - 3f, Theme.PanelColor, Theme.Round);
            Theme.MakeImage(Win, "TitleBar", 1.5f, 1.5f, WinW - 3f, TitleH, Theme.TitleBarColor, Theme.Round);
            TitleLabel = Theme.MakeText(Win, "Title", Pad, 1.5f, WinW - 2f * Pad - 26f, TitleH, TitleText ?? "", 12f, Color.white, TextAlignmentOptions.MidlineLeft);
            TitleLabel.fontStyle = FontStyles.Bold;
            TitleLabel.enableAutoSizing = true; TitleLabel.fontSizeMin = 8f; TitleLabel.fontSizeMax = 12f;
            Theme.MakeButton(Win, "MM_Popup_Close", WinW - 27f, 4f, 22f, 20f, "X", () => Host?.Cancel(this), Theme.CloseColor, 10f);
            BuildBody();
        }

        protected abstract void BuildBody();
        /// Main thread, right before the window is built: measure text etc. (constructors may run on any thread).
        protected virtual void Prepare() { }

        /// Every frame while this popup is on top.
        internal virtual void Frame(float now) { }
        /// Thumbstick while on top (consumed either way).
        internal virtual void Stick(float y) { }
        /// The user cancelled (X, Cancel, Escape, menu button, menu closed): run the request's cancel callback.
        internal virtual void Cancelled() { }
        /// Free textures etc. (called once on close).
        internal virtual void Destroyed() { }
        /// Short state for TestHooks.Popups.
        internal virtual string State() => "";

        // ---- helpers ----

        protected Button Btn(string name, float x, float y, float w, float h, string text, Action a, Color? c = null, float size = 12f)
            => Theme.MakeButton(Win, name, x, y, w, h, text, a, c, size);

        protected TMP_Text Label(string name, float x, float y, float w, float h, string text, float size, Color color, TextAlignmentOptions align)
            => Theme.MakeText(Win, name, x, y, w, h, text, size, color, align);

        /// Closes this popup (OK path) then runs the callback. Returns false if it was already closed.
        protected bool Done(string key, Action callback)
        {
            if (Host == null || !Host.Finish(this)) return false;
            if (callback != null) Theme.Guard(key, callback);
            return true;
        }

        protected void Cancel() => Host?.Cancel(this);

        protected static void Run(string key, Action a) { if (a != null) Theme.Guard(key, a); }

        internal static void Bold(Button b, float size = -1f)
        {
            var t = Theme.ButtonLabel(b);
            if (t == null) return;
            t.fontStyle = FontStyles.Bold;
            if (size > 0f) t.fontSize = size;
        }
    }
}
