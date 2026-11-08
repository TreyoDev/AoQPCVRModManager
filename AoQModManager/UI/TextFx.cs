// AoQ Mod Manager v2: text overflow effects (WP3, spec 3.5).
// - Marquee: single-line labels that don't fit are ellipsized; while the laser is on the row (or tab, or popup
//   option) the label scrolls inside a RectMask2D at 30 mm/s with 0.8 s pauses at both ends, and snaps back on exit.
//   The original label is never moved or reparented (the row widgets own its layout): it is disabled and a clipped
//   copy scrolls in a child mask, kept in sync with the label's text and colour every frame.
//   MarqueeHover components are attached at 4 Hz to the panel's visible row roots and tab buttons (row views are
//   pooled, so this stays a handful of components) and to popup option buttons by the popups themselves.
// - ScrollArea: a clipped viewport + content used by text blocks, the Info popup and the option lists; -/+ page
//   buttons for click-only use, the thumbstick while hovered (Stick routing below, installed as Panel.StickOverride).
using System;
using System.Collections.Generic;
using AoQModManager.UI.Popups;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AoQModManager.UI
{
    internal static class TextFx
    {
        internal const float MarqueeSpeed = 30f, MarqueePause = 0.8f;
        private const float StickDead = 0.25f, StickSpeed = 220f;
        private static float nextScan;

        /// The scroll area under the laser (text block rows), set by ScrollHover.
        internal static ScrollArea Hovered;

        internal static void Frame(float now)
        {
            if (now < nextScan) return;
            nextScan = now + 0.25f;
            var p = Panel.Current;
            if (p == null || p.Root == null || !p.ActiveInHierarchy) return;
            Attach(p.Root.Find("Viewport/Content"));
            Attach(p.Root.Find("Tabs"));
        }

        private static void Attach(Transform holder)
        {
            if (holder == null) return;
            for (int i = 0; i < holder.childCount; i++)
            {
                var c = holder.GetChild(i);
                if (c.gameObject.activeSelf && c.GetComponent<MarqueeHover>() == null) c.gameObject.AddComponent<MarqueeHover>();
            }
        }

        internal static void AttachMarquee(Component c)
        {
            if (c != null && c.GetComponent<MarqueeHover>() == null) c.gameObject.AddComponent<MarqueeHover>();
        }

        /// Panel.StickOverride: popups take the stick first, then a hovered scroll area (text block) that can scroll.
        internal static bool Stick(float y)
        {
            var ph = PopupHost.Instance;
            if (ph != null && ph.Stick(y)) return true;
            var a = Hovered;
            if (a == null || !a.Alive) { Hovered = null; return false; }
            return a.StickScroll(y);
        }

        /// Stick deflection -> mm for this frame (0 inside the dead zone). Push up = negative (towards the top).
        internal static float StickDelta(float y)
        {
            if (Mathf.Abs(y) < StickDead) return 0f;
            float speed = (Mathf.Abs(y) - StickDead) / (1f - StickDead) * StickSpeed;
            return -Mathf.Sign(y) * speed * Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
        }

        /// Ping-pong offset in [0, dist] for time t: pause, forward, pause, back.
        internal static float PingPong(float t, float dist)
        {
            if (dist <= 0f) return 0f;
            float travel = dist / MarqueeSpeed;
            float cycle = 2f * (MarqueePause + travel);
            t %= cycle;
            if (t < MarqueePause) return 0f;
            t -= MarqueePause;
            if (t < travel) return t * MarqueeSpeed;
            t -= travel;
            if (t < MarqueePause) return dist;
            t -= MarqueePause;
            return Mathf.Max(0f, dist - t * MarqueeSpeed);
        }
    }

    /// Marquee for the label of the object it sits on (the child named "Text", or the first TMP child).
    internal sealed class MarqueeHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private TMP_Text label, copy;
        private RectTransform mask;
        private float start, dist;
        private string text;
        internal bool Running => copy != null;
        internal float Offset { get; private set; }
        internal static MarqueeHover Last;

        public void OnPointerEnter(PointerEventData e)
        {
            try { Begin(); } catch (Exception x) { Plugin.LogOnce("marquee", "marquee failed: " + x.Message); Stop(); }
        }

        public void OnPointerExit(PointerEventData e) => Stop();
        private void OnDisable() => Stop();
        private void OnDestroy() => Stop();

        private TMP_Text FindLabel()
        {
            var t = transform.Find("Text");
            var l = t != null ? t.GetComponent<TMP_Text>() : null;
            return l != null ? l : GetComponentInChildren<TMP_Text>(false);
        }

        internal void Begin()
        {
            if (Running) return;
            label = FindLabel();
            if (label == null || !label.isActiveAndEnabled || label.enableWordWrapping) return;
            var lrt = label.rectTransform;
            float w = lrt.rect.width;
            float pref = label.GetPreferredValues(label.text, float.PositiveInfinity, lrt.rect.height).x;
            if (w <= 1f || pref <= w + 1f) return;
            dist = pref - w + 2f;
            text = label.text;
            mask = Theme.MakeRect(lrt, "MarqueeMask", 0f, 0f, w, lrt.rect.height);
            Theme.Stretch(mask);
            mask.gameObject.AddComponent<RectMask2D>();
            var crt = Theme.MakeRect(mask, "Text", 0f, 0f, pref + 4f, lrt.rect.height);
            crt.anchorMin = new Vector2(0f, 0f); crt.anchorMax = new Vector2(0f, 1f); crt.pivot = new Vector2(0f, 0.5f);
            crt.sizeDelta = new Vector2(pref + 4f, 0f);
            crt.anchoredPosition = Vector2.zero;
            var c = crt.gameObject.AddComponent<TextMeshProUGUI>();
            c.font = label.font;
            c.fontSize = label.fontSize;
            c.fontStyle = label.fontStyle;
            c.characterSpacing = label.characterSpacing;
            c.color = label.color;
            c.richText = label.richText;
            c.enableWordWrapping = false;
            c.overflowMode = TextOverflowModes.Overflow;
            c.raycastTarget = false;
            var al = label.alignment;
            bool middle = al == TextAlignmentOptions.MidlineLeft || al == TextAlignmentOptions.Midline || al == TextAlignmentOptions.MidlineRight || al == TextAlignmentOptions.Center
                || al == TextAlignmentOptions.Left || al == TextAlignmentOptions.Right;
            c.alignment = middle ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.TopLeft;
            c.margin = label.margin;
            c.text = text;
            copy = c;
            label.enabled = false;
            start = Time.unscaledTime;
            Offset = 0f;
            Last = this;
        }

        private void Update()
        {
            if (!Running) return;
            if (label == null || mask == null || label.text != text) { Stop(); return; }
            if (copy.color != label.color) copy.color = label.color;
            Offset = TextFx.PingPong(Time.unscaledTime - start, dist);
            copy.rectTransform.anchoredPosition = new Vector2(-Offset, 0f);
        }

        internal void Stop()
        {
            if (mask != null) Destroy(mask.gameObject);
            mask = null;
            copy = null;
            if (label != null) label.enabled = true;
            Offset = 0f;
        }
    }

    /// A clipped, vertically scrolling area. Content is top-anchored; Scroll is in mm from the top.
    internal sealed class ScrollArea
    {
        internal readonly RectTransform Viewport, Content;
        internal readonly float Width;
        internal float Height { get; private set; }
        private float contentH, scroll;
        internal float Scroll => scroll;
        internal float Max => Mathf.Max(0f, contentH - Height);
        internal bool Alive => Viewport != null;
        internal bool CanScroll => Max > 0.5f;

        internal ScrollArea(Transform parent, string name, float x, float y, float w, float h, bool hoverable = false)
        {
            Width = w; Height = h;
            Viewport = Theme.MakeRect(parent, name, x, y, w, h);
            Viewport.gameObject.AddComponent<RectMask2D>();
            if (hoverable)
            {
                var img = Viewport.gameObject.AddComponent<Image>();
                img.color = new Color(1f, 1f, 1f, 0f);
                img.raycastTarget = true;
                Viewport.gameObject.AddComponent<ScrollHover>().Area = this;
            }
            Content = Theme.MakeRect(Viewport, "Content", 0f, 0f, w, h);
        }

        internal void Resize(float w, float h)
        {
            Height = h;
            Viewport.sizeDelta = new Vector2(w, h);
            Clamp();
        }

        internal void Clear()
        {
            for (int i = Content.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(Content.GetChild(i).gameObject);
            scroll = 0f;
            Apply();
        }

        internal void SetContentHeight(float h)
        {
            contentH = Mathf.Max(0f, h);
            Content.sizeDelta = new Vector2(Width, Mathf.Max(contentH, Height));
            Clamp();
        }

        internal void ScrollTo(float mm) { scroll = mm; Clamp(); }
        internal bool ScrollBy(float mm) { float b = scroll; scroll += mm; Clamp(); return Mathf.Abs(scroll - b) > 0.001f; }
        internal void Page(int dir) { ScrollBy(dir * Mathf.Max(10f, Height - 18f)); Host.Feedback.Pulse(0.05f); }

        /// Scrolls so [y, y+h] is inside the viewport.
        internal void Reveal(float y, float h)
        {
            if (y < scroll) ScrollTo(y);
            else if (y + h > scroll + Height) ScrollTo(y + h - Height);
        }

        /// true = the stick belongs to this area (it can scroll): the panel list doesn't move, even at the ends, so the
        /// list never jumps while the laser rests on a text block. Move the laser off it to scroll the page.
        internal bool StickScroll(float y)
        {
            if (!CanScroll) return false;
            float d = TextFx.StickDelta(y);
            if (d != 0f) ScrollBy(d);
            return true;
        }

        private void Clamp()
        {
            scroll = Mathf.Clamp(scroll, 0f, Max);
            Apply();
        }

        private void Apply()
        {
            if (Content == null) return;
            var p = new Vector2(0f, scroll);
            if (Content.anchoredPosition != p) Content.anchoredPosition = p;
        }
    }

    internal sealed class ScrollHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        internal ScrollArea Area;
        public void OnPointerEnter(PointerEventData e) => TextFx.Hovered = Area;
        public void OnPointerExit(PointerEventData e) { if (TextFx.Hovered == Area) TextFx.Hovered = null; }
        private void OnDisable() { if (TextFx.Hovered == Area) TextFx.Hovered = null; }
    }
}
