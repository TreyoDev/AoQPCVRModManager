// AoQ Mod Manager v2: the popup layer (WP3, spec 3.4). Implements Services.IPopupHost (ServiceHub.Popups).
// Popups are a modal stack on the panel's PopupLayer (last sibling of the panel root): a dark blocker covers the
// whole panel so the laser can't reach rows behind it. Cancel (X, the popup's Cancel button, Escape on the flat
// screen, or the game's menu button) closes the top popup first; the menu button press is then taken back from the
// game (CancelInvoke of the 0.1 s delayed OVRPlayerController.MenuToggle) so the menu stays open. On the dev 0.5.0h
// rig the menu button toggles the menu directly; there the popups close together with the menu (MenuHost CloseAll).
// Requests made while the panel is closed (background confirms, e.g. "Updates are ready") wait until it opens.
// Every callback into a widget/mod runs inside Theme.Guard: a throwing callback never breaks the popup stack.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using UnityEngine;

namespace AoQModManager.UI.Popups
{
    internal sealed class PopupHost : IPopupHost
    {
        internal static PopupHost Instance;

        private readonly List<Popup> stack = new List<Popup>();
        private readonly List<Popup> pending = new List<Popup>();
        internal readonly ToastHost Toasts = new ToastHost();
        internal int Opened, ClosedCount;
        internal string LastClosed;

        private readonly int mainThread;

        /// Created on the main thread (UiSubsystem.Init). Requests from other threads are queued for the next frame.
        internal PopupHost() { Instance = this; mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId; }

        private bool OnMain => System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread;

        public bool IsOpen { get { Prune(); return stack.Count > 0; } }
        internal Popup Top { get { Prune(); return stack.Count > 0 ? stack[stack.Count - 1] : null; } }
        internal int Count { get { Prune(); return stack.Count; } }
        internal int PendingCount { get { lock (pending) return pending.Count; } }

        // ---- IPopupHost ----

        public void Numpad(NumpadRequest r) { if (r != null) Show(new NumpadPopup(r)); }
        public void Keyboard(KeyboardRequest r) { if (r != null) Show(new KeyboardPopup(r)); }
        public void Options(OptionsRequest r) { if (r != null) Show(new OptionsPopup(r)); }
        public void ColorPicker(ColorRequest r) { if (r != null) Show(new ColorPopup(r)); }
        public void KeyPicker(KeyRequest r) { if (r != null) Show(r.Capture ? (Popup)new KeyCapturePopup(r) : new KeyPickerPopup(r)); }

        public void Confirm(string title, string richText, Action yes, Action no = null, string yesText = "Yes", string noText = "No")
            => Show(new ConfirmPopup(title, richText, yes, no, yesText, noText));

        /// Confirm whose No button is the highlighted one (cancel still counts as No).
        internal void ConfirmNoPrimary(string title, string richText, Action yes, Action no, string yesText, string noText)
            => Show(new ConfirmPopup(title, richText, yes, no, yesText, noText) { NoIsPrimary = true });

        public void Info(string title, string richText) => Show(new InfoPopup(title, richText));

        public void Toast(string text, ToastKind kind = ToastKind.Info, float seconds = 3f) => Toasts.Add(text, kind, seconds);

        /// Controller button capture for ControllerBind rows ("LTouch:One"), 5 s. Not part of IPopupHost (WP3 only).
        internal void ControllerCapture(string title, Action<string> ok, Action cancel = null) => Show(new ControllerCapturePopup(title, ok, cancel));

        public void CloseTop()
        {
            var t = Top;
            if (t != null) Cancel(t);
        }

        public void CloseAll()
        {
            Prune();
            for (int guard = 0; stack.Count > 0 && guard < 64; guard++) Cancel(stack[stack.Count - 1]);
        }

        // ---- stack ----

        internal bool Show(Popup p)
        {
            var panel = OnMain ? Panel.Current : null;
            if (panel == null || !panel.ActiveInHierarchy || panel.PopupLayer == null)
            {
                lock (pending)
                {
                    if (pending.Count >= 8) pending.RemoveAt(0);
                    pending.Add(p);
                }
                Plugin.Log.LogInfo("popup " + p.Kind + " '" + Theme.StripTags(p.TitleText) + "' waits until the Mod Manager is open");
                return false;
            }
            try
            {
                panel.PopupLayer.SetAsLastSibling();
                p.Host = this;
                p.Build(panel.PopupLayer);
                Theme.SetLayer(p.Root, Theme.Layer);
                stack.Add(p);
                Opened++;
                Plugin.Log.LogInfo("popup open: " + p.Kind + " '" + Theme.StripTags(p.TitleText) + "'");
                return true;
            }
            catch (Exception e)
            {
                Plugin.LogOnce("popup-build:" + p.Kind, "building the " + p.Kind + " popup threw: " + e);
                try { if (p.Root != null) UnityEngine.Object.Destroy(p.Root.gameObject); } catch { }
                ServiceHub.Navigator?.ShowError("Error: could not open the " + p.Kind + " popup");
                return false;
            }
        }

        /// Closes p and runs its cancel callback.
        internal void Cancel(Popup p)
        {
            if (!Remove(p, "cancel")) return;
            Theme.Guard("popup-cancel:" + p.Kind, p.Cancelled);
        }

        /// Closes p after its OK path; the caller runs the result callback after this returns (so it may open a popup).
        internal bool Finish(Popup p) => Remove(p, "ok");

        private bool Remove(Popup p, string how)
        {
            if (p == null || p.Closed) return false;
            p.Closed = true;
            stack.Remove(p);
            try { p.Destroyed(); } catch { }
            try { if (p.Root != null) UnityEngine.Object.Destroy(p.Root.gameObject); } catch { }
            ClosedCount++;
            LastClosed = p.Kind + ":" + how;
            Plugin.Log.LogInfo("popup closed: " + p.Kind + " (" + how + ")");
            return true;
        }

        private void Prune()
        {
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                var p = stack[i];
                if (p.Root == null || p.Closed) { stack.RemoveAt(i); if (!p.Closed) { p.Closed = true; try { p.Destroyed(); } catch { } } }
            }
        }

        // ---- per frame (PopupDriver) ----

        internal void Frame(float now)
        {
            var panel = Panel.Current;
            if (panel != null && panel.ActiveInHierarchy && panel.PopupLayer != null)
            {
                Popup[] copy = null;
                lock (pending) { if (pending.Count > 0) { copy = pending.ToArray(); pending.Clear(); } }
                if (copy != null) foreach (var p in copy) Show(p);
            }
            var t = Top;
            if (t != null)
            {
                try { t.Frame(now); }
                catch (Exception e) { Plugin.LogOnce("popup-frame:" + t.Kind, t.Kind + " popup frame threw: " + e.Message); }
                if (!t.Closed && t.EscapeCancels && Key(KeyCode.Escape)) Cancel(t);
            }
            Toasts.Frame(now);
        }

        /// LateUpdate: the game's menu button (Start on the left controller) closes the top popup instead of the menu.
        internal void LateFrame()
        {
            if (Count == 0) return;
            bool pressed;
            try { pressed = OVRInput.GetDown(OVRInput.Button.Start, OVRInput.Controller.LTouch); } catch { pressed = false; }
            if (!pressed) return;
            var t = Top;
            Plugin.Log.LogInfo("menu button: closing the " + (t != null ? t.Kind : "?") + " popup first");
            CloseTop();
            try
            {
                var mh = AoQModManager.Host.MenuHost.Instance;
                var pc = mh != null ? mh.Gm.Pc : null;
                if (pc == null) pc = UnityEngine.Object.FindObjectOfType<OVRPlayerController>();
                if (pc != null) pc.CancelInvoke("MenuToggle");
            }
            catch (Exception e) { Plugin.LogOnce("popup-menubutton", "could not keep the game menu open: " + e.Message); }
        }

        /// The thumbstick while a popup is open: the top popup's scroll area (if any) takes it; rows behind never scroll.
        internal bool Stick(float y)
        {
            var t = Top;
            if (t == null) return false;
            try { t.Stick(y); } catch { }
            return true;
        }

        internal static bool Key(KeyCode k)
        {
            try { return Input.GetKeyDown(k); } catch { return false; }
        }

        internal string Describe()
        {
            Prune();
            var sb = new System.Text.StringBuilder();
            sb.Append("open=").Append(stack.Count).Append(" pending=").Append(PendingCount).Append(" opened=").Append(Opened)
              .Append(" closed=").Append(ClosedCount).Append(" last=").Append(LastClosed ?? "-");
            foreach (var p in stack) sb.Append(" [").Append(p.Kind).Append(":").Append(p.State()).Append("]");
            sb.Append(" toasts=").Append(Toasts.Live);
            return sb.ToString();
        }
    }

    /// Per-frame driver on the manager's host object.
    internal sealed class PopupDriver : MonoBehaviour
    {
        private void Update()
        {
            try { PopupHost.Instance?.Frame(Time.unscaledTime); }
            catch (Exception e) { Plugin.LogOnce("popup-driver", "popup update threw: " + e); }
            try { TextFx.Frame(Time.unscaledTime); }
            catch (Exception e) { Plugin.LogOnce("textfx-driver", "text effects update threw: " + e); }
        }

        private void LateUpdate()
        {
            try { PopupHost.Instance?.LateFrame(); }
            catch (Exception e) { Plugin.LogOnce("popup-late", "popup late update threw: " + e); }
        }
    }
}
