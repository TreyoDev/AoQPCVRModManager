// AoQ Mod Manager v2: image rows (WP3, spec 3.7) and link rows (spec 3.4).
// Image: centred, aspect kept, optional caption below. heightMm 0 = from the image's aspect (up to 220 mm), measured
// again once the image has loaded; a failed image shows a grey placeholder with "image unavailable" (logged once).
// Link: the whole row is a button; https only; opens the PC's browser after a confirm popup (suppressed in test
// builds, which only log the URL).
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UImage = UnityEngine.UI.Image;

namespace AoQModManager.UI.Widgets
{
    internal sealed class ImageWidget : IWidget
    {
        internal const float CaptionH = 14f, DefaultH = 60f, MaxH = 220f;
        public RectTransform Rect { get; }
        private readonly UImage img;
        private readonly TMP_Text caption, missing;
        private EntryDef entry;
        private Sprite shownSprite;
        private bool measuredLoaded;

        internal ImageWidget(RectTransform parent)
        {
            var bg = Theme.MakeImage(parent, "row", 0f, 0f, Panel.ContentW, DefaultH, new Color(1f, 1f, 1f, 0f), null, true);
            Rect = bg.rectTransform;
            img = Theme.MakeImage(Rect, "Image", 0f, 0f, 10f, 10f, Color.white, null);
            img.preserveAspect = true;
            caption = Theme.MakeText(Rect, "Caption", 8f, 0f, Panel.ContentW - 16f, CaptionH, "", 9.5f, Theme.LabelColor, TextAlignmentOptions.Center);
            caption.fontStyle = FontStyles.Italic;
            missing = Theme.MakeText(img.rectTransform, "Missing", 0f, 0f, 10f, 10f, "image unavailable", 9f, Color.white, TextAlignmentOptions.Center);
            Theme.Stretch(missing.rectTransform);
        }

        internal static float Measure(EntryDef e, float widthMm)
        {
            var l = e?.Layout;
            float cap = l != null && !string.IsNullOrEmpty(l.Caption) ? CaptionH : 0f;
            if (l != null && l.HeightMm > 0f) return l.HeightMm + cap + 4f;
            var size = Images.Size(l?.Image);
            if (size.x > 0f && size.y > 0f)
            {
                float w = widthMm - 16f;
                return Mathf.Min(MaxH, w * size.y / size.x) + cap + 4f;
            }
            return DefaultH + cap + 4f;
        }

        public void Bind(EntryDef e, WidgetContext ctx)
        {
            entry = e;
            string n = Naming.Row(ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix, e);
            if (Rect.name != n) Rect.name = n;
            shownSprite = null;
            measuredLoaded = Images.Size(e?.Layout?.Image).x > 0f;
            Tick();
        }

        public void Tick()
        {
            if (entry == null) return;
            var l = entry.Layout;
            var sp = Images.Get(l?.Image, out bool failed, out bool pending);
            if (sp != shownSprite) { img.sprite = sp; shownSprite = sp; }
            Theme.SetActive(missing, failed || pending);
            Theme.SetText(missing, pending ? "loading..." : "image unavailable");
            float rowH = Rect.sizeDelta.y;
            string cap = l != null ? l.Caption : null;
            float capH = string.IsNullOrEmpty(cap) ? 0f : CaptionH;
            float h = Mathf.Max(4f, rowH - capH - 4f);
            float w = Panel.ContentW - 16f;
            var size = failed || pending ? Vector2.zero : new Vector2(sp.rect.width, sp.rect.height);
            if (size.x > 0f && size.y > 0f)
            {
                float k = Mathf.Min(w / size.x, h / size.y);
                w = size.x * k; h = size.y * k;
            }
            else w = Mathf.Min(w, Mathf.Max(h * 1.6f, 120f));
            Theme.Place(img.rectTransform, (Panel.ContentW - w) / 2f, 2f, w, h);
            Theme.SetColor(img, failed || pending ? Theme.OffColor : Color.white);
            Theme.SetActive(caption, capH > 0f);
            if (capH > 0f) { Theme.SetText(caption, cap); Theme.Place(caption.rectTransform, 8f, rowH - capH - 1f, Panel.ContentW - 16f, capH); }
            if (!measuredLoaded && !failed && !pending && (l == null || l.HeightMm <= 0f)) { measuredLoaded = true; Panel.InvalidateMeasure(entry); }
        }

        public void Unbind() { entry = null; shownSprite = null; }
    }

    internal sealed class ImageFactory : IWidgetFactory
    {
        public string PoolKey => "image";
        public int Priority => AdvancedWidgets.Priority;
        public bool Handles(EntryDef e) => e != null && e.Kind == EntryKind.Image;
        public IWidget Create(RectTransform parent, WidgetContext ctx) => new ImageWidget(parent);
        public float MeasureMm(EntryDef e, float widthMm) => ImageWidget.Measure(e, widthMm);
    }

    internal sealed class LinkWidget : RowWidget
    {
        private TMP_Text hostText;

        protected override void Build()
        {
            hostText = Theme.MakeText(Rect, "Url", W - 150f, 0f, 142f, H, "", 9.5f, Theme.DimText, TextAlignmentOptions.MidlineRight);
            hostText.richText = false;
            ControlsLeft = W - 154f;
        }

        protected override Color LabelColor => new Color(0.10f, 0.35f, 0.75f, 1f);

        private string Url => E?.Layout?.Url ?? "";

        internal static bool IsHttps(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && !string.IsNullOrEmpty(u.Host) && string.IsNullOrEmpty(u.UserInfo);

        protected override void OnTick()
        {
            string url = Url;
            bool ok = IsHttps(url);
            string host = ok ? new Uri(url).Host + "  >" : "invalid link";
            Theme.SetText(hostText, host);
            Theme.SetColor(hostText, ok ? Theme.DimText : Theme.ErrorColor);
            Theme.SetInteractable(RootButton, Interactable && ok);
            LabelText.fontStyle = FontStyles.Underline;
        }

        protected override void OnRowClick()
        {
            if (E == null || !Interactable) return;
            string url = Url;
            LogClick("[link] " + url);
            if (!IsHttps(url)) { Report(new InvalidOperationException("only https:// links can be opened: " + url)); return; }
            Action open = () =>
            {
#if AOQMM_TESTBUILD
                Plugin.Log.LogInfo("TEST BUILD: would open " + url);
                Services.ServiceHub.Navigator?.ShowResult("Test build: not opening " + url);
#else
                Plugin.Log.LogInfo("opening " + url);
                Application.OpenURL(url);
                Services.ServiceHub.Navigator?.ShowResult("Opened in your PC's browser: " + url);
#endif
            };
            if (Ctx?.Popups != null)
                Ctx.Popups.Confirm("Open link", "Open this link in your PC's web browser?\n\n<b><noparse>" + url + "</noparse></b>\n\n<color=" + Theme.DimHex
                    + ">It opens on the desktop, take off the headset to see it.</color>", open, null, "Open", "Cancel");
            else open();
        }
    }
}
