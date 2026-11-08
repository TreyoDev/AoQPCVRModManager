// AoQ Mod Manager v2: base class of the row widgets (WP2; WP3's widgets may derive from it too).
// A row is a 310 mm wide strip: label on the left, then (i), badges, then the kind's controls on the right.
// The Panel places/sizes the root (Theme.Place), adds the RowTag (hover footer, press guard), calls Bind/Tick/Unbind.
// Every mod callback goes through SafeGet/SafeSet/SafeRun: a throwing mod never breaks the menu (spec 4.1).
using System;
using System.Collections.Generic;
using System.Reflection;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal abstract class RowWidget : IWidget
    {
        public RectTransform Rect { get; private set; }
        protected EntryDef E;
        protected WidgetContext Ctx;
        protected string Name;               // root name (<prefix><Label>)
        protected TMP_Text LabelText;
        protected Button RootButton;         // whole-row button (toggles, triggers, sub page links), else null
        protected Image RootImage;
        protected string Block;              // null = interactable; else the reason (footer on hover)
        protected bool Interactable => Block == null;

        private RectTransform badgeHolder;
        private string badgeSig = "";
        private Button infoBtn;
        private Button labelHit;             // non-button rows: clicking the name pins the description (DescPin)
        private bool infoLit;
        private float labelLeft = 9f;
        /// x (mm) where the kind's controls start; badges end 4 mm left of it. Set in Build.
        protected float ControlsLeft = Panel.ContentW - 8f;

        protected static float W => Panel.ContentW;
        protected virtual float H => Theme.RowH;

        // ---- construction ----

        /// Called once from the factory. asButton: the whole row is a button (click -> OnRowClick).
        internal RowWidget Create(RectTransform parent, bool asButton, Color? color = null)
        {
            if (asButton)
            {
                RootButton = Theme.MakeButton(parent, "row", 0f, 0f, W, H, "", () => OnRowClick(), color ?? Theme.BtnColor);
                Rect = (RectTransform)RootButton.transform;
                RootImage = (Image)RootButton.targetGraphic;
                LabelText = Theme.ButtonLabel(RootButton);
                LabelText.alignment = TextAlignmentOptions.MidlineLeft;
                LabelText.fontSize = Theme.LabelSize;
                var lrt = (RectTransform)LabelText.transform;
                lrt.anchorMin = lrt.anchorMax = lrt.pivot = new Vector2(0f, 1f);
            }
            else
            {
                RootImage = Theme.MakeImage(parent, "row", 0f, 0f, W, H, color ?? Theme.BtnColor, Theme.Round, true);   // raycast: hover footer
                Rect = RootImage.rectTransform;
                LabelText = Theme.MakeText(Rect, "Text", labelLeft, 0f, 100f, H, "", Theme.LabelSize, Theme.BtnText, TextAlignmentOptions.MidlineLeft);
                // long names shrink and wrap to 2 lines before they are cut ('Titan Up ...')
                LabelText.enableWordWrapping = true;
                LabelText.enableAutoSizing = true; LabelText.fontSizeMin = 8.5f; LabelText.fontSizeMax = Theme.LabelSize;
                LabelText.lineSpacing = -12f;
                // invisible button over the name: click = pin/unpin the description (item 11). Kinds that put their
                // own controls over the label area build them later (Build), so those stay on top.
                labelHit = Theme.MakeButton(Rect, "row_label", labelLeft, 0f, 100f, H, "", () => PinInfo(), new Color(1f, 1f, 1f, 0f));
                labelHit.transform.SetSiblingIndex(LabelText.transform.GetSiblingIndex());
            }
            badgeHolder = Theme.MakeRect(Rect, "Badges", 0f, 0f, 0f, H);
            Build();
            LayoutLabel(0f);
            return this;
        }

        /// Build the kind's controls under Rect (set ControlsLeft).
        protected abstract void Build();

        // ---- IWidget ----

        public void Bind(EntryDef entry, WidgetContext ctx)
        {
            E = entry; Ctx = ctx;
            Name = Naming.Row(ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix, entry);
            if (Rect.name != Name) Rect.name = Name;
            RenameParts();
            try
            {
                OnBind();
                Theme.SetText(LabelText, LabelOf(entry));
            }
            catch (Exception e) { ctx?.ReportError?.Invoke(entry, e); }
            badgeSig = null;
            Tick();
        }

        public void Tick()
        {
            if (E == null || Rect == null) return;
            try
            {
                Block = Ctx != null ? Gates.BlockReason(E, Ctx.Gates) : null;
                UpdateIcon();
                UpdateBadges();
                if (RootButton != null) Theme.SetInteractable(RootButton, Interactable || RootAlwaysInteractable);
                Theme.SetColor(LabelText, Interactable || !DimWhenBlocked ? LabelColor : Theme.GreyedText);
                OnTick();   // may override the root's interactable state (cooldown, running)
                if (infoBtn != null)
                {
                    Theme.SetInteractable(infoBtn, true);
                    bool lit = IsPinned;
                    if (lit != infoLit) { infoLit = lit; ((Image)infoBtn.targetGraphic).color = lit ? Theme.Accent : Theme.TabColor; }
                }
                if (labelHit != null)
                {
                    var k = E.Kind;
                    bool on = ShowBadges && k != EntryKind.Header && k != EntryKind.Separator && k != EntryKind.Spacer && k != EntryKind.Unknown;
                    Theme.SetInteractable(labelHit, on);
                    var g = labelHit.targetGraphic;
                    if (g != null && g.raycastTarget != on) g.raycastTarget = on;
                }
            }
            catch (Exception e)
            {
                if (E != null && E.Fail(e)) Plugin.Log.LogWarning("row " + E + " refresh threw: " + e);
            }
        }

        public void Unbind()
        {
            try { OnUnbind(); } catch { }
            E = null; Ctx = null; Block = null;
        }

        // ---- for subclasses ----

        protected virtual void OnBind() { }
        protected virtual void OnTick() { }
        protected virtual void OnUnbind() { }
        protected virtual void OnRowClick() { }
        protected virtual Color LabelColor => Theme.BtnText;
        protected virtual bool DimWhenBlocked => true;
        protected virtual bool RootAlwaysInteractable => false;
        protected virtual bool ShowBadges => true;
        protected virtual string LabelOf(EntryDef e) => e.Label ?? "";

        protected string Prefix => Ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix;

        /// Child button named <row name><suffix> (renamed on every Bind via RenameParts).
        protected Button Part(string suffix, float x, float w, string text, Action click, Color? color = null, float textSize = 12f)
        {
            var b = Theme.MakeButton(Rect, "row" + suffix, x, 2f, w, H - 4f, text, () => { if (E != null) click(); }, color ?? Theme.Accent, textSize);
            parts.Add(new KeyValuePair<string, Button>(suffix, b));
            return b;
        }

        private readonly List<KeyValuePair<string, Button>> parts = new List<KeyValuePair<string, Button>>();

        private void RenameParts()
        {
            foreach (var kv in parts) { string n = Name + kv.Key; if (kv.Value != null && kv.Value.name != n) kv.Value.name = n; }
            if (infoBtn != null && infoBtn.name != Name + "_info") infoBtn.name = Name + "_info";
            if (labelHit != null && labelHit.name != Name + "_label") labelHit.name = Name + "_label";
        }

        protected void SetPartsInteractable(bool on)
        {
            foreach (var kv in parts) Theme.SetInteractable(kv.Value, on);
        }

        protected object SafeGet()
        {
            if (E?.Get == null) return null;
            try { return E.Get(); }
            catch (Exception e) { Report(e); return null; }
        }

        protected bool SafeSet(object v)
        {
            if (E?.Set == null) return false;
            try
            {
                E.Set(v);
                Ctx?.ValueChanged?.Invoke(E);
                return true;
            }
            catch (Exception e) { Report(e); return false; }
        }

        protected bool SafeRun(Action a)
        {
            try { a(); return true; }
            catch (Exception e) { Report(e); return false; }
        }

        protected void Report(Exception e)
        {
            if (Ctx?.ReportError != null) Ctx.ReportError(E, Theme.Inner(e));
            else if (E != null && E.Fail(e)) Plugin.Log.LogWarning(E + " threw: " + e);
        }

        protected void Result(string text) => Ctx?.ShowResult?.Invoke(text);

        protected void LogClick(string what)
        {
            string page = Ctx?.Page != null ? Ctx.Page.Title : "?";
            Plugin.Log.LogInfo("[click] " + page + " > " + Theme.StripTags(E?.Label) + (string.IsNullOrEmpty(what) ? "" : " " + what));
        }

        // ---- badges, (i), label ----

        private void UpdateBadges()
        {
            var texts = ShowBadges ? BadgeTexts() : new List<string>();
            bool hasInfo = DescPin.HasDescription(E);
            string sig = string.Join(",", texts.ToArray()) + "|" + (hasInfo ? "i" : "");
            if (sig == badgeSig) return;
            badgeSig = sig;
            for (int i = badgeHolder.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(badgeHolder.GetChild(i).gameObject);
            float right = ControlsLeft - 4f, x = right;
            for (int i = texts.Count - 1; i >= 0; i--)
            {
                float bw = Theme.BadgeWidth(texts[i]);
                x -= bw;
                Color? c = null;
                if (E.Badges != null) foreach (var b in E.Badges) if (b.Text == texts[i] && b.HasColor) c = b.Color;
                Theme.MakeBadge(badgeHolder, texts[i], x, (H - Theme.BadgeH) / 2f, c);
                x -= 4f;
            }
            if (hasInfo && ShowBadges)
            {
                if (infoBtn == null)
                {
                    // round (i) icon (a bold italic "i" on a square read as "/"): click pins the description (item 11)
                    infoBtn = Theme.MakeButton(Rect, Name + "_info", 0f, (H - 18f) / 2f, 18f, 18f, "i", () => ShowInfo(), Theme.TabColor, 11f);
                    ((Image)infoBtn.targetGraphic).sprite = Theme.Pill;
                    infoLit = false;
                }
                Theme.SetActive(infoBtn, true);
                ((RectTransform)infoBtn.transform).anchoredPosition = new Vector2(x - 18f, -(H - 18f) / 2f);
                var il = Theme.ButtonLabel(infoBtn);
                il.fontStyle = FontStyles.Bold;
                il.alignment = TextAlignmentOptions.Center;
                x -= 22f;
            }
            else if (infoBtn != null) Theme.SetActive(infoBtn, false);
            LayoutLabel(right - x);
        }

        private List<string> BadgeTexts()
        {
            var r = new List<string>(3);
            var f = E.Flags;
            var g = Ctx != null ? Ctx.Gates : default;
            // badges only where they explain something: single player counts as host (no HOST badge), an MP-only row
            // in a room and an SP-only row offline need no badge
            if ((f & EntryFlags.MasterOnly) != 0 && g.InRoom) r.Add(g.IsMaster ? "HOST" : "HOST ONLY");
            if ((f & EntryFlags.InRoomOnly) != 0 && !g.InRoom) r.Add("MP ONLY");
            if ((f & EntryFlags.OfflineOnly) != 0 && g.InRoom) r.Add("SP ONLY");
            if (E.Badges != null) foreach (var b in E.Badges) if (b != null && !string.IsNullOrEmpty(b.Text)) r.Add(b.Text);
            return r;
        }

        private void ShowInfo() => PinInfo();

        /// (i) / name click: pin (or unpin) the description in the card above the list. Outside a panel (no
        /// Panel.Current) the Info popup is the fallback.
        private void PinInfo()
        {
            if (E == null) return;
            string label = Theme.StripTags(LabelOf(E));
            var p = Panel.Current;
            if (p != null && p.Pin != null) { LogClick("[describe]"); p.PinDescription(E, label); return; }
            string text = !string.IsNullOrEmpty(E.Info) ? E.Info : E.Tooltip;
            if (string.IsNullOrEmpty(text)) return;
            if (Ctx?.Popups != null) Ctx.Popups.Info(label, text);
            else Result(text);
        }

        private bool IsPinned { get { var p = Panel.Current; return p != null && p.Pin != null && p.Pin.Pinned && p.Pin.Entry == E; } }

        /// Label from labelLeft up to the badges (badgesWidth = space they take left of ControlsLeft).
        private void LayoutLabel(float badgesWidth)
        {
            var lrt = (RectTransform)LabelText.transform;
            float left = labelLeft + (iconShown ? IconSize + 3f : 0f);
            float w = Mathf.Max(20f, ControlsLeft - 6f - badgesWidth - left);
            lrt.anchorMin = lrt.anchorMax = lrt.pivot = new Vector2(0f, 1f);
            lrt.anchoredPosition = new Vector2(left, 0f);
            lrt.sizeDelta = new Vector2(w, H);
            if (labelHit != null) Theme.Place((RectTransform)labelHit.transform, left, 0f, w, H);
        }

        // ---- row icon (EntryDef.Icon, spec 3.7): a square left of the label, loaded through Images ----

        private Image iconImg;
        private bool iconShown;
        private float IconSize => Mathf.Max(8f, H - 8f);

        private void UpdateIcon()
        {
            var r = E?.Icon;
            bool want = r != null;
            if (want && iconImg == null)
            {
                iconImg = Theme.MakeImage(Rect, "Icon", labelLeft, 4f, IconSize, IconSize, Color.white, null);
                iconImg.preserveAspect = true;
            }
            if (iconImg != null)
            {
                if (want)
                {
                    var sp = Images.Get(r, out bool failed, out bool pending);
                    if (iconImg.sprite != sp) iconImg.sprite = sp;
                    var c = failed || pending ? new Color(1f, 1f, 1f, 0.35f) : Color.white;
                    if (iconImg.color != c) iconImg.color = c;
                    var irt = iconImg.rectTransform;
                    var pos = new Vector2(labelLeft, -4f);
                    if (irt.anchoredPosition != pos) irt.anchoredPosition = pos;
                }
                if (iconImg.gameObject.activeSelf != want) iconImg.gameObject.SetActive(want);
            }
            if (iconShown != want) { iconShown = want; badgeSig = null; LayoutLabel(0f); }
        }

        protected void SetLabelLeft(float x) { labelLeft = x; LayoutLabel(0f); badgeSig = null; }
    }

    /// Press-and-hold on a button: OnHold(true) at pointer down, OnHold(false) at up/exit. Held is checked against the
    /// Selectable's own pressed state, so a lost pointer-up (menu closed with the trigger down) can't stick.
    internal sealed class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        internal Action<bool> OnHold;
        private bool down;

        private static readonly MethodInfo IsPressedMethod =
            typeof(Selectable).GetMethod("IsPressed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);

        public void OnPointerDown(PointerEventData e) { if (e != null && e.button != PointerEventData.InputButton.Left) return; down = true; Fire(true); }
        public void OnPointerUp(PointerEventData e) { if (down) { down = false; Fire(false); } }
        public void OnPointerExit(PointerEventData e) { if (down) { down = false; Fire(false); } }
        private void OnDisable() { if (down) { down = false; Fire(false); } }

        private void Fire(bool on) { try { OnHold?.Invoke(on); } catch (Exception ex) { Plugin.LogOnce("hold:" + name, "hold handler threw: " + ex.Message); } }

        internal bool Held
        {
            get
            {
                if (!down || !isActiveAndEnabled) return false;
                var sel = GetComponent<Selectable>();
                if (sel == null) return true;
                if (!sel.IsInteractable()) return false;
                if (IsPressedMethod == null) return true;
                try { return (bool)IsPressedMethod.Invoke(sel, null); } catch { return true; }
            }
        }

        internal static HoldButton On(Component c, Action<bool> onHold)
        {
            var h = c.gameObject.GetComponent<HoldButton>() ?? c.gameObject.AddComponent<HoldButton>();
            h.OnHold = onHold;
            return h;
        }
    }

    /// The common factory: pool key, priority, which entries, how to make the view and its height.
    internal sealed class SimpleFactory : IWidgetFactory
    {
        private readonly Func<EntryDef, bool> handles;
        private readonly Func<RectTransform, IWidget> make;
        private readonly Func<EntryDef, float, float> measure;
        public string PoolKey { get; }
        public int Priority { get; }

        internal SimpleFactory(string key, int priority, Func<EntryDef, bool> handles, Func<RectTransform, IWidget> make, Func<EntryDef, float, float> measure = null)
        {
            PoolKey = key; Priority = priority; this.handles = handles; this.make = make; this.measure = measure;
        }

        public bool Handles(EntryDef e) => e != null && handles(e);
        public IWidget Create(RectTransform parent, WidgetContext ctx) => make(parent);
        public float MeasureMm(EntryDef e, float widthMm) => measure != null ? measure(e, widthMm) : Theme.RowH;
    }
}
