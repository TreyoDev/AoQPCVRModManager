// AoQ Mod Manager v2: toasts (WP3, spec 3.4; ModMenu.Toast, update results). Non-modal, never take the laser.
// While the panel is open they stack at the bottom of the panel above the footer; otherwise they show on a small
// head-locked world canvas in front of the main camera (works in the headset and on the flat screen), so a toast
// from gameplay or from the boot apply ("Updated 3 mods") is seen without opening the menu. At most 3 live, newest
// at the bottom; each fades out over its last 0.4 s. The head-locked canvas is recreated if the camera changes
// (scene change) and destroyed when nothing is shown.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal sealed class ToastHost
    {
        private sealed class Item
        {
            internal string Text;
            internal ToastKind Kind;
            internal float Until, Seconds;
            internal RectTransform View;
            internal CanvasGroup Group;
            internal bool OnPanel;
        }

        private readonly List<Item> items = new List<Item>();
        private GameObject headCanvas;
        private Camera headCam;
        internal int Shown;
        internal string LastText;
        internal const int MaxLive = 3;
        private const float W = 300f, H = 26f, Gap = 4f;

        internal int Live => items.Count;
        internal string HeadInfo => headCanvas == null ? "none" : "cam=" + (headCam != null ? headCam.name : "?") + " layer=" + headCanvas.layer
            + " scale=" + headCanvas.transform.lossyScale.x.ToString("0.0000")
            + " culled=" + (headCam != null && (headCam.cullingMask & (1 << headCanvas.layer)) == 0 ? 1 : 0)
            + " dist=" + (headCam != null ? Vector3.Distance(headCam.transform.position, headCanvas.transform.position).ToString("0.00") : "?");
        internal string Where => items.Count == 0 ? "none" : items[items.Count - 1].OnPanel ? "panel" : "head";

        private readonly List<Item> incoming = new List<Item>();

        /// Any thread: queued, shown from the next frame on (main thread).
        internal void Add(string text, ToastKind kind, float seconds)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (float.IsNaN(seconds) || seconds <= 0f) seconds = 3f;
            seconds = Mathf.Clamp(seconds, 1f, 30f);
            lock (incoming) { if (incoming.Count < 16) incoming.Add(new Item { Text = text, Kind = kind, Seconds = seconds }); }
            Shown++;
            LastText = Theme.StripTags(text);
            Plugin.Log.LogInfo("toast (" + kind + "): " + LastText);
        }

        private void Drain(float now)
        {
            Item[] add = null;
            lock (incoming) { if (incoming.Count > 0) { add = incoming.ToArray(); incoming.Clear(); } }
            if (add == null) return;
            foreach (var it in add)
            {
                while (items.Count >= MaxLive) Drop(items[0]);
                it.Until = now + it.Seconds;
                items.Add(it);
            }
        }

        internal void Frame(float now)
        {
            Drain(now);
            if (items.Count == 0) { if (headCanvas != null) { UnityEngine.Object.Destroy(headCanvas); headCanvas = null; } return; }
            var panel = Panel.Current;
            bool onPanel = panel != null && panel.ActiveInHierarchy && panel.PopupLayer != null;
            for (int i = items.Count - 1; i >= 0; i--) if (now >= items[i].Until) Drop(items[i]);
            if (items.Count == 0) return;
            Transform parent = onPanel ? panel.Root : HeadParent();
            if (parent == null) return;
            float baseY = onPanel ? Panel.FooterY - 6f : 0f;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it.View == null || it.OnPanel != onPanel || it.View.parent != parent) { Kill(it); Build(it, parent, onPanel); }
                if (it.View == null) continue;
                if (onPanel) it.View.SetAsLastSibling();
                int fromBottom = items.Count - 1 - i;
                float x = onPanel ? Panel.ContentX + (Panel.ContentW - W) / 2f : 0f;
                float y = onPanel ? baseY - H - fromBottom * (H + Gap) : (items.Count - 1 - fromBottom) * (H + Gap);
                Theme.Place(it.View, x, y, W, H);
                float left = it.Until - now;
                it.Group.alpha = Mathf.Clamp01(left / 0.4f);
            }
        }

        private Transform HeadParent()
        {
            var cam = Camera.main;
            if (cam == null) return null;
            if (headCanvas == null || headCam != cam)
            {
                if (headCanvas != null) UnityEngine.Object.Destroy(headCanvas);
                headCam = cam;
                headCanvas = new GameObject("AoQMM_Toasts", typeof(RectTransform));
                // the game menu's layer is drawn by the player camera (Theme.Layer, known once the panel was built)
                int layer = Theme.Layer != 0 && (cam.cullingMask & (1 << Theme.Layer)) != 0 ? Theme.Layer
                    : (cam.cullingMask & (1 << cam.gameObject.layer)) != 0 ? cam.gameObject.layer : 0;
                headCanvas.layer = layer;
                // a root Canvas in its default (screen overlay) mode drives its RectTransform (screen size, scale 1):
                // switch to world space BEFORE placing it, or the placement below is overwritten
                var c = headCanvas.AddComponent<Canvas>();
                c.renderMode = RenderMode.WorldSpace;
                c.sortingOrder = 32000;
                c.worldCamera = cam;
                var rt = (RectTransform)headCanvas.transform;
                rt.SetParent(cam.transform, false);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(W, MaxLive * (H + Gap));
                rt.localPosition = new Vector3(0f, -0.16f, 0.75f);
                rt.localRotation = Quaternion.identity;
                rt.localScale = Vector3.one * 0.001f;
                var inner = Theme.MakeRect(rt, "Stack", 0f, 0f, W, MaxLive * (H + Gap));
                inner.anchorMin = inner.anchorMax = inner.pivot = new Vector2(0f, 1f);
                inner.anchoredPosition = new Vector2(0f, 0f);
                // world-space canvas: (0,1) anchored children start at the top-left of the canvas rect
            }
            var s = headCanvas.transform.Find("Stack");
            return s != null ? s : headCanvas.transform;
        }

        private static Color Bg(ToastKind k)
        {
            switch (k)
            {
                case ToastKind.Success: return new Color(0.16f, 0.45f, 0.24f, 0.97f);
                case ToastKind.Warning: return new Color(0.55f, 0.40f, 0.08f, 0.97f);
                case ToastKind.Error: return new Color(0.58f, 0.18f, 0.16f, 0.97f);
                default: return new Color(0.10f, 0.15f, 0.13f, 0.97f);
            }
        }

        private void Build(Item it, Transform parent, bool onPanel)
        {
            try
            {
                var img = Theme.MakeImage(parent, "MM_Toast", 0f, 0f, W, H, Bg(it.Kind), Theme.Round, false);
                it.View = img.rectTransform;
                it.OnPanel = onPanel;
                it.Group = img.gameObject.AddComponent<CanvasGroup>();
                it.Group.blocksRaycasts = false;
                it.Group.interactable = false;
                Theme.MakeImage(img.rectTransform, "Edge", 0f, 0f, 4f, H, it.Kind == ToastKind.Info ? Theme.Accent : Color.white, Theme.Pill);
                var t = Theme.MakeText(img.rectTransform, "Text", 10f, 0f, W - 16f, H, it.Text, 10.5f, Color.white, TextAlignmentOptions.MidlineLeft);
                t.enableAutoSizing = true; t.fontSizeMin = 7f; t.fontSizeMax = 10.5f;
                if (onPanel) Theme.SetLayer(img.rectTransform, Theme.Layer);
                else Theme.SetLayer(img.rectTransform, parent.gameObject.layer);
            }
            catch (Exception e) { Plugin.LogOnce("toast-build", "toast view failed: " + e.Message); it.View = null; }
        }

        private void Kill(Item it)
        {
            if (it.View != null) UnityEngine.Object.Destroy(it.View.gameObject);
            it.View = null;
        }

        private void Drop(Item it)
        {
            Kill(it);
            items.Remove(it);
        }

        internal void Clear()
        {
            foreach (var it in items.ToArray()) Drop(it);
            if (headCanvas != null) UnityEngine.Object.Destroy(headCanvas);
            headCanvas = null;
        }
    }
}
