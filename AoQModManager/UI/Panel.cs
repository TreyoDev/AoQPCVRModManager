// AoQ Mod Manager v2: the world-space panel and its row renderer (WP2, spec 3.1-3.3, 3.5-3.6).
// Built in code next to InteractMenu (child of MainMenuCanvas, same layer, a copy of its OVRRaycaster) so the game's
// own laser/OVRInputModule drives it. Dies with the scene; MenuHost rebuilds it on the next open.
//
// Layout (mm, y down): title bar (breadcrumb, status, MM_Back, MM_GameMenu, MM_Close = "Close Menu") | tab column
// (home tabs, child menus, MM_CloseGame: red danger button, bottom-left, far from Close Menu, confirm step) | content well: virtualized variable-height rows in a RectMask2D viewport, thin scrollbar (click to
// jump), footer (tooltip / result / error), pager (MM_PagePrev, "9-16 of 24", MM_PageNext). PopupLayer on top (WP3).
//
// Refresh: 4x/s while open (gates snapshot, page (re)build, row list, visible rows re-read their getters), plus a
// cheap per-frame pass while scrolling (only views entering the viewport are bound). Rows are keyed (pool kind +
// name), so a re-sorted or rebuilt list keeps the view under the laser.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AoQModManager.UI
{
    internal sealed class Panel
    {
        // ---- layout (mm) ----
        internal const float BaseW = 480f, H = 360f, TitleH = 34f;
        // Panel width in mm: Display.PanelWidth, latched when the panel is built (every widget is laid out against it,
        // so a change rebuilds the panel the next time the menu opens).
        internal static float W { get; private set; } = BaseW;
        internal static float WantedW => Mathf.Clamp(Host.HostSubsystem.PanelWidth != null ? Host.HostSubsystem.PanelWidth.Value : BaseW, BaseW, 800f);
        internal const float TabX = 12f, TabW = 116f, TabTopY = 48f, TabH = 24f, TabGap = 3f;
        internal const float ContentX = 148f;
        internal static float ContentW => W - ContentX - 22f;                  // 310 at the base width
        internal const float TopY = 46f, FooterY = 292f, PagerY = 324f;
        internal const float ViewH = FooterY - 4f - TopY;                      // 242
        private const float RefreshInterval = 0.25f;
        private const float StickDead = 0.25f, StickSpeed = 260f;             // mm/s at full deflection

        internal static Panel Current;

        /// WP3 (scrollable text blocks): return true to consume the stick while a scrollable element is hovered.
        internal static Func<float, bool> StickOverride;
        /// Test builds: overrides the laser-over-panel state (TestHooks.Hover). null = real pointer state.
        internal static bool? TestHover;

        internal GameObject Go;
        internal RectTransform Root;
        /// Modal layer for popups (WP3): full panel, last sibling.
        internal RectTransform PopupLayer;
        internal Transform Parent => Go != null ? Go.transform.parent : null;
        internal bool Alive => Go != null;

        private RectTransform viewport, content, tabHolder, track, thumb;
        private TMP_Text title, status, footer, pager;
        private Button back, close, prevBtn, nextBtn;
        private PanelHover hover;

        private readonly RowPool pool = new RowPool();
        private readonly RowLayout layout = new RowLayout();
        private readonly Dictionary<string, View> views = new Dictionary<string, View>(StringComparer.Ordinal);
        private readonly List<string> drop = new List<string>();
        private readonly Dictionary<EntryDef, IWidgetFactory> factoryCache = new Dictionary<EntryDef, IWidgetFactory>();
        private readonly Dictionary<EntryDef, float> heightCache = new Dictionary<EntryDef, float>();
        private readonly Dictionary<EntryDef, string> keyCache = new Dictionary<EntryDef, string>();
        private int catalogCount = -1;

        private sealed class View { internal IWidget W; internal EntryDef Entry; internal string Pool; internal RowTag Tag; internal bool Seen; }

        private PageDef shownPage;
        private MenuDef shownMenu;
        private WidgetContext ctx;
        private EntryDef descEntry;
        private bool descExpanded;
        private float scroll, scrollTravel;
        // Rows flagged EntryDef.PinBottom sit in their own strip between the scrolling rows and the footer.
        internal const int MaxPinned = 3;
        private RectTransform pinnedHolder;
        private readonly List<RowItem> pinnedItems = new List<RowItem>();
        private readonly Dictionary<string, View> pinnedViews = new Dictionary<string, View>();
        private float pinnedH;
        private float ViewBottom => FooterY - 4f - pinnedH;
        private float viewTop = TopY, viewH = ViewH;   // viewport moves down while a description is pinned (DescPin)
        /// Pinned description card at the top of the content (hand-test item 11).
        internal DescPin Pin;
        private bool scrollDirty;
        private float nextFull;
        private static bool fullRequested, forceBuild;
        private string note;
        private bool noteError;
        private float noteUntil, closeGameConfirmUntil;
        private RowTag hoverTag;
        private string tabSig;
        private int tabPage;

        private static readonly List<Func<bool>> frame = new List<Func<bool>>();

        internal float Scroll => scroll;
        internal float MaxScroll => Mathf.Max(0f, layout.Total - viewH);
        internal int RowCount => layout.Items.Count;
        internal int ViewCount => views.Count;
        internal int PoolCreated => pool.Created;
        internal bool OverPanel => TestHover ?? (hover != null && hover.Over);
        internal bool ActiveInHierarchy => Go != null && Go.activeInHierarchy;
        internal IReadOnlyList<RowItem> Items => layout.Items;

        // =====================================================================================
        // construction
        // =====================================================================================

        internal bool Build(Transform mainCanvas, Transform interactMenu)
        {
            if (mainCanvas == null || interactMenu == null) return false;
            var stale = mainCanvas.Find(Naming.PanelName);
            if (stale != null) UnityEngine.Object.Destroy(stale.gameObject);
            W = WantedW;
            Theme.EnsureSprites();
            var srcCanvas = interactMenu.GetComponent<Canvas>();
            var srcRay = interactMenu.GetComponent<OVRRaycaster>();
            var tmp = interactMenu.GetComponentInChildren<TextMeshProUGUI>(true);
            Theme.Font = tmp != null ? tmp.font : TMP_Settings.defaultFontAsset;
            int layer = interactMenu.gameObject.layer;
            Theme.Layer = layer;

            Go = new GameObject(Naming.PanelName, typeof(RectTransform));
            Go.SetActive(false);
            Go.layer = layer;
            Root = (RectTransform)Go.transform;
            Root.SetParent(mainCanvas, false);
            Root.localPosition = new Vector3(interactMenu.localPosition.x, 0.15f, 0.053f);
            Root.localRotation = interactMenu.localRotation;
            Root.localScale = Vector3.one * 0.001f;
            Root.sizeDelta = new Vector2(W, H);
            Root.pivot = new Vector2(0.5f, 0.5f);

            var canvas = Go.AddComponent<Canvas>();
            if (srcCanvas != null) canvas.worldCamera = srcCanvas.worldCamera;
            var ray = Go.AddComponent<OVRRaycaster>();
            if (srcRay != null)
            {
                ray.pointer = srcRay.pointer;
                ray.sortOrder = srcRay.sortOrder;
                ray.blockingObjects = srcRay.blockingObjects;
                ray.ignoreReversedGraphics = srcRay.ignoreReversedGraphics;
            }
            var frameImg = Go.AddComponent<Image>();
            frameImg.sprite = Theme.Round; frameImg.type = Image.Type.Sliced;
            frameImg.color = Theme.FrameColor;
            frameImg.raycastTarget = true;   // the laser stops on the panel instead of hitting things behind it
            hover = Go.AddComponent<PanelHover>();

            Theme.MakeImage(Root, "Body", 1.5f, 1.5f, W - 3f, H - 3f, Theme.PanelColor, Theme.Round);
            Theme.MakeImage(Root, "TitleBar", 1.5f, 1.5f, W - 3f, TitleH, Theme.TitleBarColor, Theme.Round);
            Theme.MakeImage(Root, "TitleLine", 1.5f, TitleH + 0.5f, W - 3f, 1.2f, new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.45f), null);
            title = Theme.MakeText(Root, "Title", 14f, 3f, W - 390f, 30f, "", 15f, Color.white, TextAlignmentOptions.MidlineLeft);
            title.enableAutoSizing = true; title.fontSizeMin = 9f; title.fontSizeMax = 15f;
            status = Theme.MakeText(Root, "Status", W - 372f, 3f, 78f, 30f, "", 9.5f, Theme.LabelColor, TextAlignmentOptions.MidlineLeft);
            // Float / Dock: detach the panel from the hand menu into the play space (moves with stick locomotion, stays
            // put when the player walks in the room), and put it back. The grab handle under the panel moves it.
            floatBtn = Theme.MakeButton(Root, Naming.Float, W - 230f, 7f, 50f, 22f, "Float", ToggleFloat, Theme.ChromeBtnColor, 11f);
            var gh = Theme.MakeImage(Root, Naming.Grab, (W - 150f) / 2f, H + 8f, 150f, 15f, Theme.Accent, null, true);
            gh.sprite = Theme.Capsule; gh.type = Image.Type.Simple;
            grabHandle = gh.gameObject;
            grabHandle.AddComponent<GrabHandle>().Owner = this;
            grabHandle.SetActive(false);
            // a quarter ring hugging the bottom-right corner from outside
            var sh = Theme.MakeImage(Root, Naming.Resize, W - 6.5f, H - 6.5f, 18.5f, 18.5f, Theme.Accent, null, true);
            sh.sprite = Theme.CornerArc; sh.type = Image.Type.Simple;
            scaleHandle = sh.gameObject;
            scaleHandle.AddComponent<ScaleHandle>().Owner = this;
            scaleHandle.SetActive(false);
            scaleRay = null; dragScale = 0f;
            LoadFloatState();
            Floating = false; grabRay = null; canvasRef = canvas;
            status.enableAutoSizing = true; status.fontSizeMin = 7f; status.fontSizeMax = 9.5f;
            status.enableWordWrapping = true;   // a child menu's own status line may need 2 lines
            back = Theme.MakeButton(Root, Naming.Back, W - 290f, 7f, 56f, 22f, "< Back", () => Services.ServiceHub.Navigator?.Back(), Theme.TabColor, 11f);
            // "Game Menu": back to the game's left-hand menu; "Close Menu": closes the manager and the game menu
            Theme.MakeButton(Root, Naming.GameMenu, W - 176f, 7f, 82f, 22f, "Game Menu", BackToGameMenu, Theme.ChromeBtnColor, 11f);
            close = Theme.MakeButton(Root, Naming.Close, W - 90f, 7f, 80f, 22f, "Close Menu", CloseMenu, Theme.ChromeBtnColor, 11f);
            Theme.ButtonLabel(close).fontStyle = FontStyles.Bold;

            Theme.MakeImage(Root, "TabWell", 8f, 42f, TabW + 8f, H - 50f, Theme.WellColor, Theme.Round);
            tabHolder = Theme.MakeRect(Root, "Tabs", TabX, TabTopY, TabW, PagerY + 22f - TabTopY);

            Theme.MakeImage(Root, "ContentWell", ContentX - 8f, 42f, W - ContentX, H - 50f, Theme.WellColor, Theme.Round);
            viewport = Theme.MakeRect(Root, "Viewport", ContentX, TopY, ContentW, ViewH);
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Theme.MakeRect(viewport, "Content", 0f, 0f, ContentW, ViewH);
            var trackImg = Theme.MakeImage(Root, "MM_ScrollTrack", ContentX + ContentW + 6f, TopY, 5f, ViewH, new Color(1f, 1f, 1f, 0.10f), Theme.Pill, true);
            track = trackImg.rectTransform;
            track.gameObject.AddComponent<ScrollTrackClick>().Owner = this;
            thumb = Theme.MakeImage(track, "Thumb", 0f, 0f, 5f, 20f, Theme.Accent, Theme.Pill).rectTransform;
            Theme.MakeImage(Root, "FooterLine", ContentX, FooterY, ContentW, 1f, new Color(1f, 1f, 1f, 0.10f), null);
            footer = Theme.MakeText(Root, "Footer", ContentX + 2f, FooterY + 2f, ContentW - 4f, PagerY - FooterY - 5f, "", 9.5f,
                Theme.FooterColor, TextAlignmentOptions.TopLeft);
            footer.enableWordWrapping = true;
            footer.overflowMode = TextOverflowModes.Ellipsis;
            footer.fontStyle = FontStyles.Italic;
            prevBtn = Theme.MakeButton(Root, Naming.PagePrev, ContentX, PagerY, 74f, 22f, "< Prev", () => ScrollBy(-viewH + Theme.RowH), Theme.TabColor);
            pager = Theme.MakeText(Root, "Pager", ContentX + 78f, PagerY, ContentW - 156f, 22f, "", 10f, Theme.LabelColor, TextAlignmentOptions.Center);
            nextBtn = Theme.MakeButton(Root, Naming.PageNext, ContentX + ContentW - 74f, PagerY, 74f, 22f, "Next >", () => ScrollBy(viewH - Theme.RowH), Theme.TabColor);

            viewTop = TopY; viewH = ViewH; pinnedH = 0f;
            pinnedHolder = Theme.MakeRect(Root, "Pinned", ContentX, FooterY - 4f, ContentW, 0f);
            Pin = new DescPin(this, Root);
            Occluder.Attach(Root, W, H, 4f, Theme.PanelColor);   // panel writes depth: nothing behind it shows through (item 2)
            PopupLayer = Theme.MakeRect(Root, "PopupLayer", 0f, 0f, W, H);
            Theme.SetLayer(Root, layer);
            Current = this;
            tabSig = null; shownPage = null; shownMenu = null;
            return true;
        }

        internal void Destroy()
        {
            foreach (var v in views.Values) { try { v.W?.Unbind(); } catch { } }
            foreach (var v in pinnedViews.Values) { try { v.W?.Unbind(); } catch { } }
            views.Clear(); pinnedViews.Clear(); pinnedItems.Clear();
            pool.Clear();
            if (Go != null) UnityEngine.Object.Destroy(Go);
            Go = null;
            if (Current == this) Current = null;
            frame.Clear();
        }

        internal void Show(bool on)
        {
            if (Go == null) return;
            if (on) { fullRequested = true; tabSig = null; }
            else { hoverTag = null; ClearViews(); frame.Clear(); }
            if (Go.activeSelf != on) Go.SetActive(on);
        }

        // =====================================================================================
        // floating (detached from the hand menu)
        // =====================================================================================

        internal bool Floating { get; private set; }
        private Button floatBtn;
        private GameObject grabHandle;
        private Canvas canvasRef;
        private Transform dockParent, grabRay;
        private Vector3 dockPos, grabPos;
        private Quaternion dockRot, grabRot;
        private float floatFactor = 1f;
        internal bool Grabbing => grabRay != null || scaleRay != null;
        private GameObject scaleHandle;
        private Transform scaleRay;
        private float scaleStartDist, scaleStart, dragScale;   // dragScale > 0: the size while the corner handle is held
        private static bool stateLoaded;

        private static float FloatScaleValue => Mathf.Clamp(Host.HostSubsystem.FloatScale != null ? Host.HostSubsystem.FloatScale.Value : 1f, 0.4f, 3f);

        private static Transform LaserRay()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                var mod = es != null ? es.currentInputModule as OVRInputModule : null;
                if (mod == null) mod = UnityEngine.Object.FindObjectOfType<OVRInputModule>();
                return mod != null ? mod.rayTransform : null;
            }
            catch { return null; }
        }

        /// Distance from the panel centre to where the laser meets the panel's plane (-1: no hit).
        private float LaserDistance(Transform ray)
        {
            var plane = new Plane(Root.forward, Root.position);
            var r = new Ray(ray.position, ray.forward);
            return plane.Raycast(r, out float t) ? Vector3.Distance(r.GetPoint(t), Root.position) : -1f;
        }

        /// True while the laser hand points at the floating panel or within padMm of its edges (the handles included).
        internal bool LaserNear(float padMm)
        {
            if (!Floating || Root == null || !Go.activeInHierarchy) return false;
            var ray = LaserRay();
            if (ray == null) return false;
            var plane = new Plane(Root.forward, Root.position);
            var r = new Ray(ray.position, ray.forward);
            if (!plane.Raycast(r, out float t) || t > 10f) return false;
            Vector3 p = Root.InverseTransformPoint(r.GetPoint(t));   // mm from the panel centre
            return Mathf.Abs(p.x) <= W / 2f + padMm && p.y <= H / 2f + padMm && p.y >= -H / 2f - padMm - 25f;
        }

        /// Trigger down on the corner handle: dragging away from the centre grows the panel, towards it shrinks it.
        internal void BeginScale()
        {
            if (!Floating || Root == null) return;
            var ray = LaserRay();
            if (ray == null) return;
            float d = LaserDistance(ray);
            if (d < 0.01f) return;
            scaleRay = ray; scaleStartDist = d; scaleStart = FloatScaleValue; dragScale = scaleStart;
            Host.Feedback.Pulse(0.08f);
        }

        internal void EndScale()
        {
            if (scaleRay == null) return;
            scaleRay = null;
            float v = Mathf.Round(Mathf.Clamp(dragScale, 0.4f, 3f) * 100f) / 100f;
            dragScale = 0f;
            try { if (Host.HostSubsystem.FloatScale != null) Host.HostSubsystem.FloatScale.Value = v; } catch { }
            ApplyScale();
            Host.Feedback.Pulse(0.05f);
        }

        private void FollowScale()
        {
            if (scaleRay == null || Root == null) { scaleRay = null; return; }
            float d = LaserDistance(scaleRay);
            if (d < 0f) return;
            dragScale = Mathf.Clamp(scaleStart * d / scaleStartDist, 0.4f, 3f);
            ApplyScale();
        }

        // ---- saved across restarts (Display.RememberFloating) ----
        private static void LoadFloatState()
        {
            if (stateLoaded) return;
            stateLoaded = true;
            try
            {
                var h = Host.HostSubsystem.RememberFloating;
                string s = Host.HostSubsystem.FloatState != null ? Host.HostSubsystem.FloatState.Value : null;
                if (h == null || !h.Value || string.IsNullOrEmpty(s)) return;
                var p = s.Split(',');
                if (p.Length != 7) return;
                var f = new float[7];
                for (int i = 0; i < 7; i++) if (!float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f[i])) return;
                floatPos = new Vector3(f[0], f[1], f[2]);
                floatRot = new Quaternion(f[3], f[4], f[5], f[6]);
                if (floatPos.magnitude > 50f || Mathf.Abs(floatRot.x * floatRot.x + floatRot.y * floatRot.y + floatRot.z * floatRot.z + floatRot.w * floatRot.w - 1f) > 0.05f) return;
                hasFloatPose = true; FloatWanted = true;
            }
            catch (Exception e) { Plugin.LogOnce("float-load", "reading the saved floating position failed: " + e.Message); }
        }

        private static void SaveFloatState()
        {
            try
            {
                var e = Host.HostSubsystem.FloatState;
                if (e == null) return;
                bool keep = FloatWanted && hasFloatPose && Host.HostSubsystem.RememberFloating != null && Host.HostSubsystem.RememberFloating.Value;
                var c = System.Globalization.CultureInfo.InvariantCulture;
                string s = !keep ? "" : string.Join(",", new[] { floatPos.x, floatPos.y, floatPos.z, floatRot.x, floatRot.y, floatRot.z, floatRot.w }
                    .Select(v => v.ToString("0.####", c)).ToArray());
                if (e.Value != s) e.Value = s;
            }
            catch (Exception x) { Plugin.LogOnce("float-save", "saving the floating position failed: " + x.Message); }
        }
        // Remembered for the session (the panel dies with the player rig on every scene change): whether the player
        // floated the menu, and where, relative to the tracking space.
        internal static bool FloatWanted { get; private set; }
        internal bool FloatWantedNow => FloatWanted;
        private static bool hasFloatPose;
        private static Vector3 floatPos;
        private static Quaternion floatRot = Quaternion.identity;
        private void RememberPose() { if (Floating && Root != null) { floatPos = Root.localPosition; floatRot = Root.localRotation; hasFloatPose = true; SaveFloatState(); } }

        private void ToggleFloat() { if (Floating) Dock(); else { hasFloatPose = false; Float(); } }

        /// Moves the panel out of the hand menu into the rig's tracking space, in front of the player.
        internal bool Float(bool restoring = false)
        {
            if (Floating || Root == null) return Floating;
            try
            {
                var rig = UnityEngine.Object.FindObjectOfType<OVRCameraRig>();
                Transform space = rig != null ? rig.trackingSpace : null;
                Transform head = rig != null ? rig.centerEyeAnchor : null;
                if (space == null || head == null) { Note("Can't float the menu: no camera rig found", true); return false; }
                dockParent = Root.parent; dockPos = Root.localPosition; dockRot = Root.localRotation;
                floatFactor = dockParent != null ? dockParent.lossyScale.x / Mathf.Max(1e-6f, space.lossyScale.x) : 1f;
                // as a root canvas ours must keep the hand menu's pixel settings, or sliced corners come out rounder
                Canvas rc = canvasRef != null ? canvasRef.rootCanvas : null;
                float rppu = rc != null ? rc.referencePixelsPerUnit : 100f, sf = rc != null ? rc.scaleFactor : 1f;
                Root.SetParent(space, true);
                if (canvasRef != null)
                {
                    canvasRef.renderMode = RenderMode.WorldSpace;
                    canvasRef.referencePixelsPerUnit = rppu;
                    canvasRef.scaleFactor = sf;
                }
                RefreshClipping();
                Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                fwd.Normalize();
                if (hasFloatPose) { Root.localPosition = floatPos; Root.localRotation = floatRot; }
                else
                {
                    Root.rotation = Quaternion.LookRotation(fwd, Vector3.up);
                    float dist = Host.HostSubsystem.FloatDistance != null ? Mathf.Clamp(Host.HostSubsystem.FloatDistance.Value, 0.3f, 2f) : 0.65f;
                    Root.position = head.position + fwd * dist - Vector3.up * 0.05f;
                }
                Floating = true; FloatWanted = true;
                RememberPose();
                Root.localScale = Vector3.zero;   // forces ApplyScale below
                ApplyScale();
                if (grabHandle != null) grabHandle.SetActive(true);
                if (scaleHandle != null) scaleHandle.SetActive(true);
                Theme.SetText(Theme.ButtonLabel(floatBtn), "Dock");
                Host.MenuHost.Instance?.OnFloatChanged(true);
                if (!restoring) Note("Floating. Hold the trigger on the bar under the menu to move it; Dock puts it back on your hand.", false);
                return true;
            }
            catch (Exception e) { Plugin.LogOnce("float", "floating the panel failed: " + e); return false; }
        }

        /// Back onto the hand menu.
        internal void Dock()
        {
            if (!Floating || Root == null) return;
            grabRay = null; scaleRay = null; dragScale = 0f;
            Floating = false; FloatWanted = false; hasFloatPose = false;
            SaveFloatState();
            try
            {
                if (dockParent == null) { Host.MenuHost.Instance?.OnFloatChanged(false); return; }
                Root.SetParent(dockParent, false);
                RefreshClipping();
                Root.localPosition = dockPos; Root.localRotation = dockRot;
                Root.localScale = Vector3.zero;
                ApplyScale();
                if (grabHandle != null) grabHandle.SetActive(false);
                if (scaleHandle != null) scaleHandle.SetActive(false);
                Theme.SetText(Theme.ButtonLabel(floatBtn), "Float");
                Host.MenuHost.Instance?.OnFloatChanged(false);
            }
            catch (Exception e) { Plugin.LogOnce("dock", "docking the panel failed: " + e); }
        }

        // The row viewport's RectMask2D caches its root canvas; after a reparent it must look it up again or it clips every row.
        private void RefreshClipping()
        {
            if (Go == null || !Go.activeSelf) return;
            Go.SetActive(false);
            Go.SetActive(true);
        }

        /// Trigger down on the grab handle: the panel follows the laser hand until the trigger is released.
        internal void BeginGrab()
        {
            if (!Floating || Root == null) return;
            Transform ray = null;
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                var mod = es != null ? es.currentInputModule as OVRInputModule : null;
                if (mod == null) mod = UnityEngine.Object.FindObjectOfType<OVRInputModule>();
                ray = mod != null ? mod.rayTransform : null;
            }
            catch { }
            if (ray == null) return;
            grabRay = ray;
            grabPos = ray.InverseTransformPoint(Root.position);
            grabRot = Quaternion.Inverse(ray.rotation) * Root.rotation;
            Host.Feedback.Pulse(0.08f);
        }

        internal void EndGrab() { if (grabRay != null) { grabRay = null; RememberPose(); Host.Feedback.Pulse(0.05f); } }

        private void FollowGrab()
        {
            if (grabRay == null || Root == null) { grabRay = null; return; }
            // the stick pushes the panel away or pulls it in along the laser while it is held
            float y = Host.HostInput.StickY();
            if (Mathf.Abs(y) >= StickDead)
            {
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
                float scale = Mathf.Max(1e-4f, grabRay.lossyScale.z);
                float z = grabPos.z + (y - Mathf.Sign(y) * StickDead) / (1f - StickDead) * 1.2f * dt / scale;   // up to 1.2 m/s
                grabPos.z = Mathf.Clamp(z, 0.15f / scale, 6f / scale);
            }
            Root.position = grabRay.TransformPoint(grabPos);
            Root.rotation = grabRay.rotation * grabRot;   // follows the hand on every axis, twist included
        }

        internal void ApplyScale(Action replaced = null)
        {
            if (Root == null) return;
            float k = Host.HostSubsystem.PanelScale != null ? Host.HostSubsystem.PanelScale.Value : 1f;
            float s = Floating ? (dragScale > 0f ? dragScale : FloatScaleValue) * 0.001f * floatFactor : Mathf.Clamp(k, 0.6f, 1.6f) * 0.001f;
            if (Mathf.Abs(Root.localScale.x - s) <= 1e-6f) return;
            Root.localScale = Vector3.one * s;
            replaced?.Invoke();
        }

        // =====================================================================================
        // per frame / refresh
        // =====================================================================================

        internal static void AddFrame(Func<bool> step) { if (step != null) frame.Add(step); }
        internal static void RequestFull() { fullRequested = true; }
        // Set by a list item click: after the next layout, scroll so the item and the action rows under it are visible
        // (otherwise a selection near the bottom hides its actions until the user scrolls).
        private static string revealKey;
        internal static void RequestReveal(string itemKey) { revealKey = itemKey; fullRequested = true; }
        internal static void RequestBuild() { fullRequested = true; forceBuild = true; }
        internal static void RequestTickSoon()
        {
            var p = Current;
            if (p != null) p.nextFull = Mathf.Min(p.nextFull, Time.unscaledTime + 0.1f);
        }

        /// Text rows whose content changed size (WP3 text blocks): measured again at the next refresh.
        internal static void InvalidateMeasure(EntryDef e)
        {
            if (e != null && Current != null) { Current.heightCache.Remove(e); fullRequested = true; }
        }

        internal void Frame(Navigator nav, float now)
        {
            if (frame.Count > 0)
            {
                var copy = frame.ToArray();
                frame.Clear();
                foreach (var step in copy)
                {
                    bool keep;
                    try { keep = step(); } catch (Exception e) { Plugin.LogOnce("frame:" + e.GetType().Name, "UI frame step threw: " + e); keep = false; }
                    if (keep) frame.Add(step);
                }
            }
            FollowGrab();
            FollowScale();
            PollStick(now);
            Pin?.Frame();
            if ((fullRequested || now >= nextFull) && !PressGuard.Holding) Refresh(nav);
            else if (scrollDirty) { SyncViews(false); Chrome(nav, ctx != null ? ctx.Gates : GateState.Capture(), false); }
        }

        private void PollStick(float now)
        {
            if (Host.HostSubsystem.ThumbstickScroll != null && !Host.HostSubsystem.ThumbstickScroll.Value) return;
            if (grabRay != null || scaleRay != null) return;   // the stick moves the grabbed panel (FollowGrab)
            if (!OverPanel) return;
            float y = Host.HostInput.StickY();
            if (Mathf.Abs(y) < StickDead) return;
            if (StickOverride != null) { try { if (StickOverride(y)) return; } catch { StickOverride = null; } }
            float speed = (Mathf.Abs(y) - StickDead) / (1f - StickDead) * StickSpeed;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            ScrollBy(-Mathf.Sign(y) * speed * dt, true);   // push up = towards the top
        }

        internal void ScrollBy(float mm, bool fromStick = false)
        {
            float before = scroll;
            scroll = Mathf.Clamp(scroll + mm, 0f, MaxScroll);
            if (Mathf.Abs(scroll - before) < 0.001f) return;
            scrollDirty = true;
            scrollTravel += Mathf.Abs(scroll - before);
            if (!fromStick) { Host.Feedback.Pulse(0.06f); scrollTravel = 0f; }
            else if (scrollTravel >= Theme.RowH) { scrollTravel = 0f; Host.Feedback.Pulse(0.04f); }
            SetContentPos();
        }

        internal void ScrollTo(float mm)
        {
            scroll = Mathf.Clamp(mm, 0f, MaxScroll);
            scrollDirty = true;
            SetContentPos();
        }

        private void SetContentPos()
        {
            if (content == null) return;
            var p = new Vector2(0f, scroll);
            if (content.anchoredPosition != p) content.anchoredPosition = p;
        }

        internal void Note(string text, bool error)
        {
            note = text;
            noteError = error;
            noteUntil = Time.unscaledTime + (error ? 5f : 3f);
            if (footer != null) UpdateFooter(ctx != null ? ctx.Gates : GateState.Capture());
        }

        internal void Refresh(Navigator nav)
        {
            if (Go == null) return;
            float now = Time.unscaledTime;
            nextFull = now + RefreshInterval;
            bool force = forceBuild;
            fullRequested = forceBuild = false;
            ApplyScale(() => Host.MenuHost.Instance?.Replace());
            var gates = GateState.Capture();

            nav.Validate(force);
            var menu = nav.CurrentMenu;
            var page = nav.CurrentPage;
            if (page != null) page.EnsureBuilt(force, e => BuildFailed(page, e));
            if (page != shownPage || menu != shownMenu)
            {
                ClearViews();
                factoryCache.Clear(); heightCache.Clear(); keyCache.Clear();
                shownPage = page; shownMenu = menu;
                ctx = MakeContext(nav, menu, page);
                descEntry = null; descExpanded = false;
                Pin?.Clear(false);
                hoverTag = null;
                layout.Items.Clear(); layout.Total = 0f;
                scroll = nav.TakeScroll(page);
            }
            if (WidgetCatalog.All.Count != catalogCount) { catalogCount = WidgetCatalog.All.Count; factoryCache.Clear(); ClearViews(); }
            ctx.Gates = gates;
            ctx.Popups = ServiceHub.Popups;

            BuildItems(page, gates);
            ArrangePinned();
            layout.Arrange(Theme.RowGap);
            scroll = Mathf.Clamp(scroll, 0f, MaxScroll);
            if (revealKey != null) { RevealGroup(revealKey); revealKey = null; }
            SetContentPos();
            SyncViews(true);
            SyncPinned();
            Chrome(nav, gates, true);
        }

        private void BuildFailed(PageDef p, Exception e)
        {
            Plugin.LogOnce("build:" + p.Id, "building " + p + " threw: " + e);
            Note("Error building this page: " + Theme.Inner(e).Message, true);
        }

        private WidgetContext MakeContext(Navigator nav, MenuDef menu, PageDef page)
        {
            return new WidgetContext
            {
                Menu = menu,
                Page = page,
                NamePrefix = Naming.Prefix(menu),
                Popups = ServiceHub.Popups,
                ShowTip = t => { if (!string.IsNullOrEmpty(t)) Note(t, false); },
                ShowResult = t => Note(t, false),
                ReportError = (e, ex) =>
                {
                    var inner = ex == null ? null : Theme.Inner(ex);
                    if (e != null && inner != null) { if (e.Fail(inner)) Plugin.Log.LogWarning(e + " threw: " + inner); }
                    else if (inner != null) Plugin.LogOnce("ui-err:" + inner.GetType().Name, "UI error: " + inner);
                    Note("Error: " + (inner != null ? inner.Message : "unknown"), true);
                },
                ValueChanged = e =>
                {
                    if (e?.OnChanged != null)
                    {
                        try { e.OnChanged(); }
                        catch (Exception ex) { var i = Theme.Inner(ex); if (e.Fail(i)) Plugin.Log.LogWarning("OnChanged of " + e + " threw: " + i); Note("Error: " + i.Message, true); }
                    }
                    RequestTickSoon();
                },
                OpenPage = id => nav.OpenPage(id),
                Font = () => Theme.Font,
            };
        }

        // ---- rows ----

        private EntryDef headerEntry;
        private PageDef headerPage;

        private void BuildItems(PageDef page, GateState gates)
        {
            var items = layout.Items;
            items.Clear();
            pinnedItems.Clear();
            if (page == null) return;
            if (page.HeaderImage != null)
            {
                // the page's header image (spec 3.7) as an ordinary image row on top
                if (headerEntry == null || headerPage != page)
                {
                    headerPage = page;
                    headerEntry = new EntryDef(EntryKind.Image, "") { Id = "HeaderImage",
                        Layout = new LayoutSpec { Image = page.HeaderImage, HeightMm = page.HeaderImageHeightMm } };
                }
                var hf = FactoryFor(headerEntry);
                if (hf != null) items.Add(new RowItem { Entry = headerEntry, Factory = hf, PoolKey = hf.PoolKey, Key = "headerimg", H = HeightFor(headerEntry, hf) });
            }
            string desc = page.CurrentDescription;
            if (!string.IsNullOrEmpty(desc))
            {
                if (descEntry == null) descEntry = new EntryDef(EntryKind.Text, "") { Id = "Description", Layout = new LayoutSpec() };
                if (descEntry.Layout.RichText != desc) { descEntry.Layout.RichText = desc; heightCache.Remove(descEntry); }
                items.Add(new RowItem { Entry = descEntry, Factory = DescFactory.Instance, PoolKey = DescFactory.Instance.PoolKey, Key = "desc",
                    H = DescHeight(desc) });
            }
            foreach (var e in page.Entries)
            {
                if (!Gates.IsVisible(e, gates)) continue;
                var f = FactoryFor(e);
                if (e.PinBottom && !(f is IRowExpander) && pinnedItems.Count < MaxPinned)
                {
                    pinnedItems.Add(new RowItem { Entry = e, Factory = f, PoolKey = f.PoolKey, Key = "pin:" + KeyFor(e, f), H = HeightFor(e, f) });
                    continue;
                }
                if (f is IRowExpander ex)
                {
                    try { ex.Expand(e, ctx, items); }
                    catch (Exception x) { if (e.Fail(x)) Plugin.Log.LogWarning("expanding " + e + " threw: " + x); }
                    continue;
                }
                items.Add(new RowItem { Entry = e, Factory = f, PoolKey = f.PoolKey, Key = KeyFor(e, f), H = HeightFor(e, f) });
            }
            layout.Dedupe();
        }

        private IWidgetFactory FactoryFor(EntryDef e)
        {
            if (factoryCache.TryGetValue(e, out var f)) return f;
            f = e.Kind == EntryKind.Unknown ? null : WidgetCatalog.Find(e);
            if (f == null) f = CoreWidgets.Placeholder;
            factoryCache[e] = f;
            return f;
        }

        private string KeyFor(EntryDef e, IWidgetFactory f)
        {
            if (keyCache.TryGetValue(e, out var k)) return k;
            k = f.PoolKey + ":" + Naming.Row(ctx.NamePrefix, e);
            keyCache[e] = k;
            return k;
        }

        private float HeightFor(EntryDef e, IWidgetFactory f)
        {
            if (heightCache.TryGetValue(e, out var h)) return h;
            try { h = f.MeasureMm(e, ContentW); } catch (Exception x) { if (e.Fail(x)) Plugin.Log.LogWarning("measuring " + e + " threw: " + x.Message); h = Theme.RowH; }
            if (float.IsNaN(h) || h < 2f) h = 2f;
            if (h > 2000f) h = 2000f;
            heightCache[e] = h;
            return h;
        }

        private float DescHeight(string desc)
        {
            float full = Theme.MeasureHeight(content, desc, DescWidget.Size, ContentW - 16f) + 8f;
            float collapsed = DescWidget.Size * 1.25f * 1f + 8f;   // one line; click expands (list density)
            DescWidget.Collapsible = full > collapsed + 1f;
            return descExpanded || !DescWidget.Collapsible ? full : collapsed;
        }

        internal void ToggleDescription() { descExpanded = !descExpanded; RequestFull(); }
        internal bool DescriptionExpanded => descExpanded;

        // ---- pinned description (DescPin, item 11) ----

        /// Moves the top of the row viewport (and the scrollbar) to y; the bottom stays above the footer.
        internal void SetViewTop(float top)
        {
            top = Mathf.Clamp(top, TopY, Mathf.Max(TopY, ViewBottom - 3f * Theme.RowH));
            if (Mathf.Abs(top - viewTop) < 0.01f) return;
            viewTop = top; viewH = ViewBottom - top;
            if (viewport != null) Theme.Place(viewport, ContentX, viewTop, ContentW, viewH);
            if (track != null) Theme.Place(track, ContentX + ContentW + 6f, viewTop, 5f, viewH);
            scroll = Mathf.Clamp(scroll, 0f, MaxScroll);
            SetContentPos();
            RequestFull();
        }

        internal float ViewTop => viewTop;
        internal float ViewHeight => viewH;

        /// (i) button / row name click: pin (or unpin) this row's description.
        internal void PinDescription(EntryDef e, string label)
        {
            if (Pin == null || e == null) return;
            string key = null;
            foreach (var v in views.Values) if (v.Entry == e && v.Tag != null) { key = v.Tag.Key; break; }
            Pin.Toggle(e, key ?? (e.Id ?? e.Label), label, ctx != null ? ctx.Gates : GateState.Capture());
        }

        private void SyncViews(bool full)
        {
            scrollDirty = false;
            if (content == null) return;
            foreach (var v in views.Values) v.Seen = false;
            var items = layout.Items;
            float top = scroll - 2f, bottom = scroll + viewH + 2f;
            for (int i = layout.FirstAt(top); i < items.Count && items[i].Y <= bottom; i++)
            {
                var it = items[i];
                if (views.TryGetValue(it.Key, out var v) && v.Pool == it.PoolKey && v.W?.Rect != null)
                {
                    v.Seen = true;
                    if (v.Entry != it.Entry) { Rebind(v, it); }
                    else
                    {
                        if (v.W is ISubRowWidget sub) Guarded(it.Entry, () => sub.BindRow(it));
                        if (full) { Resync(it.Entry); Guarded(it.Entry, () => v.W.Tick()); }
                    }
                    v.Tag.Item = it;
                    Theme.Place(v.W.Rect, 0f, it.Y, ContentW, it.H);
                    continue;
                }
                if (v != null) { pool.Return(v.Pool, v.W); views.Remove(it.Key); }
                var f = it.Factory ?? CoreWidgets.Placeholder;
                IWidget w = null;
                try { w = pool.Take(it.PoolKey, () => f.Create(content, ctx)); }
                catch (Exception x) { Plugin.LogOnce("create:" + it.PoolKey, "creating a '" + it.PoolKey + "' row view threw: " + x); }
                if (w == null || w.Rect == null) continue;
                if (w.Rect.parent != content) w.Rect.SetParent(content, false);
                var tag = w.Rect.GetComponent<RowTag>() ?? w.Rect.gameObject.AddComponent<RowTag>();
                tag.Owner = this;
                v = new View { W = w, Pool = it.PoolKey, Tag = tag, Seen = true };
                views[it.Key] = v;
                Rebind(v, it);
                Theme.SetLayer(w.Rect, Theme.Layer);
                Theme.Place(w.Rect, 0f, it.Y, ContentW, it.H);
            }
            drop.Clear();
            foreach (var kv in views) if (!kv.Value.Seen) drop.Add(kv.Key);
            foreach (var k in drop)
            {
                var v = views[k];
                if (hoverTag == v.Tag) hoverTag = null;
                pool.Return(v.Pool, v.W);
                views.Remove(k);
            }
        }

        /// Stacks the pinned rows above the footer and shrinks the scrolling viewport by their height.
        private void ArrangePinned()
        {
            float h = 0f;
            foreach (var it in pinnedItems) { it.Y = h + Theme.RowGap; h = it.Y + it.H; }
            if (Mathf.Abs(h - pinnedH) < 0.01f) return;
            pinnedH = h;
            viewTop = Mathf.Clamp(viewTop, TopY, Mathf.Max(TopY, ViewBottom - 3f * Theme.RowH));
            viewH = ViewBottom - viewTop;
            if (viewport != null) Theme.Place(viewport, ContentX, viewTop, ContentW, viewH);
            if (track != null) Theme.Place(track, ContentX + ContentW + 6f, viewTop, 5f, viewH);
            if (pinnedHolder != null) Theme.Place(pinnedHolder, ContentX, ViewBottom, ContentW, pinnedH);
        }

        private void SyncPinned()
        {
            if (pinnedHolder == null) return;
            foreach (var v in pinnedViews.Values) v.Seen = false;
            foreach (var it in pinnedItems)
            {
                if (pinnedViews.TryGetValue(it.Key, out var v) && v.Pool == it.PoolKey && v.W?.Rect != null)
                {
                    v.Seen = true;
                    if (v.Entry != it.Entry) Rebind(v, it);
                    else { Resync(it.Entry); Guarded(it.Entry, () => v.W.Tick()); }
                    v.Tag.Item = it;
                    Theme.Place(v.W.Rect, 0f, it.Y, ContentW, it.H);
                    continue;
                }
                if (v != null) { pool.Return(v.Pool, v.W); pinnedViews.Remove(it.Key); }
                var f = it.Factory ?? CoreWidgets.Placeholder;
                IWidget w = null;
                try { w = pool.Take(it.PoolKey, () => f.Create(pinnedHolder, ctx)); }
                catch (Exception x) { Plugin.LogOnce("create:" + it.PoolKey, "creating a '" + it.PoolKey + "' row view threw: " + x); }
                if (w == null || w.Rect == null) continue;
                if (w.Rect.parent != pinnedHolder) w.Rect.SetParent(pinnedHolder, false);
                var tag = w.Rect.GetComponent<RowTag>() ?? w.Rect.gameObject.AddComponent<RowTag>();
                tag.Owner = this;
                v = new View { W = w, Pool = it.PoolKey, Tag = tag, Seen = true };
                pinnedViews[it.Key] = v;
                Rebind(v, it);
                Theme.SetLayer(w.Rect, Theme.Layer);
                Theme.Place(w.Rect, 0f, it.Y, ContentW, it.H);
            }
            drop.Clear();
            foreach (var kv in pinnedViews) if (!kv.Value.Seen) drop.Add(kv.Key);
            foreach (var k in drop)
            {
                var v = pinnedViews[k];
                if (hoverTag == v.Tag) hoverTag = null;
                pool.Return(v.Pool, v.W);
                pinnedViews.Remove(k);
            }
        }

        private void Rebind(View v, RowItem it)
        {
            if (v.Entry != null) { try { v.W.Unbind(); } catch { } }
            v.Entry = it.Entry;
            v.Tag.Key = it.Key;
            v.Tag.Item = it;
            Resync(it.Entry);
            Guarded(it.Entry, () => v.W.Bind(it.Entry, ctx));
            if (v.W is ISubRowWidget sub) Guarded(it.Entry, () => sub.BindRow(it));
        }

        private void Resync(EntryDef e)
        {
            if (e?.Resync == null) return;
            try { e.Resync(e); }
            catch (Exception x) { if (e.Fail(x)) Plugin.Log.LogWarning("resync of " + e + " threw: " + x.Message); }
        }

        private void Guarded(EntryDef e, Action a)
        {
            try { a(); }
            catch (Exception x)
            {
                var i = Theme.Inner(x);
                if (e == null) Plugin.LogOnce("row:" + i.GetType().Name, "row view threw: " + i);
                else if (e.Fail(i)) Plugin.Log.LogWarning("row " + e + " threw: " + i);
            }
        }

        private void ClearViews()
        {
            foreach (var v in views.Values) pool.Return(v.Pool, v.W);
            foreach (var v in pinnedViews.Values) pool.Return(v.Pool, v.W);
            views.Clear(); pinnedViews.Clear();
            hoverTag = null;
        }

        /// Test hook / harness: the view showing a row name (null if not in the viewport).
        internal RectTransform FindRow(string name)
        {
            foreach (var v in views.Values) if (v.W?.Rect != null && v.W.Rect.name == name) return v.W.Rect;
            foreach (var v in pinnedViews.Values) if (v.W?.Rect != null && v.W.Rect.name == name) return v.W.Rect;
            return null;
        }

        /// Scrolls so the row with that GameObject name (or key) is at the top. Returns false if not on the page.
        internal bool Reveal(string name)
        {
            foreach (var it in layout.Items)
                if (it.Key == name || (it.Name ?? NameOf(it)) == name) { ScrollTo(it.Y); SyncViews(false); return true; }
            return false;
        }

        // Item row with that key plus the "action" rows directly after it: bring the whole group into view, keeping the
        // item itself visible when the group is taller than the viewport.
        private void RevealGroup(string itemKey)
        {
            var items = layout.Items;
            int i = -1;
            for (int k = 0; k < items.Count; k++) if (items[k].Key == itemKey) { i = k; break; }
            if (i < 0) return;
            int last = i;
            while (last + 1 < items.Count && items[last + 1].SubKind == "action" && items[last + 1].Entry == items[i].Entry) last++;
            float top = items[i].Y, bottom = items[last].Y + items[last].H;
            if (bottom > scroll + viewH) scroll = bottom - viewH;
            if (top < scroll) scroll = top;
            scroll = Mathf.Clamp(scroll, 0f, MaxScroll);
            scrollDirty = true;
        }

        internal string NameOf(RowItem it) => it.Name ?? (it.Entry != null && ctx != null ? Naming.Row(ctx.NamePrefix, it.Entry) : it.Key);

        // ---- hover / footer ----

        internal void OnRowHover(RowTag tag, bool enter)
        {
            if (!enter) { if (hoverTag == tag) { hoverTag = null; UpdateFooter(ctx != null ? ctx.Gates : GateState.Capture()); } return; }
            hoverTag = tag;
            var it = tag != null ? tag.Item : null;
            if (it?.Entry != null && ctx != null)
            {
                var k = it.Entry.Kind;
                bool interactive = k != EntryKind.Header && k != EntryKind.Separator && k != EntryKind.Spacer && k != EntryKind.Status
                    && k != EntryKind.Progress && k != EntryKind.Indicator && it.SubKind != "title";
                if (interactive && (Gates.BlockReason(it.Entry, ctx.Gates) == null || it.SubKind == "item")) Host.Feedback.Pulse(0.08f);
            }
            UpdateFooter(ctx != null ? ctx.Gates : GateState.Capture());
        }

        internal void OnTabHover() => Host.Feedback.Pulse(0.08f);

        internal string HoverText => hoverTag?.Item != null ? HoverTip(hoverTag.Item, ctx != null ? ctx.Gates : GateState.Capture()) : null;

        private static string HoverTip(RowItem it, GateState g)
        {
            var e = it.Entry;
            if (e == null) return null;
            if (it.Key == "desc") return DescWidget.Collapsible ? "<color=" + Theme.DimHex + ">Click the description to " + (Current != null && Current.descExpanded ? "collapse" : "expand") + " it.</color>" : null;
            string block = Gates.BlockReason(e, g);
            if (block == null && it.Action != null) block = Gates.FlagsBlock(it.Action.Flags, g);
            string tip = it.Action != null ? it.Action.Tooltip : it.SubKind == "item" ? null : e.Tooltip;
            string label = Theme.StripTags(it.SubKind != null ? it.Text : e.Label);
            var sb = new StringBuilder();
            if (block != null) sb.Append("<color=#f0c060>").Append(block).Append("</color>  ");
            if (!string.IsNullOrEmpty(tip)) sb.Append(tip);
            else if (!string.IsNullOrEmpty(label)) sb.Append("<b>").Append(label).Append("</b>");
            if (it.SubKind == null && (!string.IsNullOrEmpty(e.Info) || (tip != null && tip.Length > 110))) sb.Append("  <color=").Append(Theme.DimHex).Append(">(i) or the name pins this above the list</color>");
            if (e.FailureCount > 0 && e.LastError != null) sb.Append("  <color=").Append(Theme.ErrorHex).Append(">last error: ").Append(e.LastError).Append("</color>");
            return sb.ToString();
        }

        private void UpdateFooter(GateState g)
        {
            if (footer == null) return;
            string text;
            if (Time.unscaledTime < noteUntil && note != null) text = noteError ? "<color=" + Theme.ErrorHex + ">" + note + "</color>" : note;
            else if (hoverTag?.Item != null) text = HoverTip(hoverTag.Item, g) ?? "";
            else
            {
                bool scrolls = layout.Total > viewH + 0.5f;
                text = shownPage == null ? "<color=" + Theme.DimHex + ">This menu has no pages.</color>"
                    : layout.Items.Count == 0 ? "<color=" + Theme.DimHex + ">Nothing here yet.</color>"
                    : "<color=" + Theme.DimHex + ">Point the laser at a row to see what it does." + (scrolls ? " Right stick scrolls while the laser is on the panel." : "") + "</color>";
            }
            Theme.SetText(footer, text);
        }

        internal string FooterText => footer != null ? footer.text : "";

        // ---- chrome: title, status, nav, tabs, pager, scrollbar ----

        private void Chrome(Navigator nav, GateState gates, bool full)
        {
            var items = layout.Items;
            bool scrolls = layout.Total > viewH + 0.5f;
            int first = layout.FirstAt(scroll + 0.5f), last = first;
            while (last + 1 < items.Count && items[last + 1].Y + items[last + 1].H <= scroll + viewH + 0.5f) last++;
            Theme.SetText(pager, scrolls && items.Count > 0 ? (first + 1) + "-" + Mathf.Min(items.Count, last + 1) + " of " + items.Count : "");
            Theme.SetActive(prevBtn, scrolls);
            Theme.SetActive(nextBtn, scrolls);
            Theme.SetInteractable(prevBtn, scroll > 0.5f);
            Theme.SetInteractable(nextBtn, scroll < MaxScroll - 0.5f);
            Theme.SetActive(track, scrolls);
            if (scrolls)
            {
                float trackH = viewH;
                float h = Mathf.Max(14f, trackH * viewH / Mathf.Max(1f, layout.Total));
                float y = (trackH - h) * (MaxScroll > 0f ? scroll / MaxScroll : 0f);
                var sz = new Vector2(5f, h);
                if (thumb.sizeDelta != sz) thumb.sizeDelta = sz;
                var pos = new Vector2(0f, -y);
                if (thumb.anchoredPosition != pos) thumb.anchoredPosition = pos;
            }
            if (!full) return;

            var menu = nav.CurrentMenu;
            // deep stacks drop the "MOD MANAGER" prefix so the page names (e.g. the mod being edited) stay readable
            var stack = nav.Stack;
            bool deep = stack.Count > 1 || (menu != null && !menu.IsHome && stack.Count > 0);
            var sb = new StringBuilder(deep ? "" : "<b>MOD MANAGER</b>");
            if (menu != null && !menu.IsHome) sb.Append(sb.Length > 0 ? "  <color=" + Theme.AccentHex + ">/</color>  " : "").Append(menu.Title ?? menu.Id);
            for (int i = 0; i < stack.Count; i++) sb.Append(sb.Length > 0 ? "  <color=" + Theme.AccentHex + ">/</color>  " : "").Append(stack[i].Title ?? stack[i].Id);
            Theme.SetText(title, sb.ToString());
            string st = null;
            if (menu?.Status != null) { try { st = menu.Status(); } catch (Exception e) { Plugin.LogOnce("status:" + menu.Id, "status of " + menu + " threw: " + e.Message); } }
            Theme.SetText(status, st ?? StatusLine());
            Theme.SetActive(back, nav.CanGoBack);
            Tabs(nav, gates);
            UpdateFooter(gates);
        }

        internal static string StatusLine()
        {
            try
            {
                // short forms: the badge shares the title bar with the breadcrumb and three buttons
                if (!Photon.Pun.PhotonNetwork.InRoom || Photon.Pun.PhotonNetwork.OfflineMode) return "SOLO";
                var room = Photon.Pun.PhotonNetwork.CurrentRoom;
                string count = room != null ? " " + room.PlayerCount + "/" + room.MaxPlayers : "";
                return (Photon.Pun.PhotonNetwork.IsMasterClient ? "<color=" + Theme.HostHex + ">HOST</color>" : "CLIENT") + count;
            }
            catch { return ""; }
        }

        private sealed class TabSpec
        {
            internal string Name, Title, Badge;
            internal bool Selected, Separator, Danger, Home;
            internal Action Click;
            internal float Height = TabH;
        }

        private void Tabs(Navigator nav, GateState gates)
        {
            var menu = nav.CurrentMenu;
            var specs = new List<TabSpec>();
            var root = nav.RootPage;
            var views = menu != null && !menu.IsHome ? menu.Views : null;
            int view = -1;
            if (views != null && menu.GetView != null) { try { view = menu.GetView(); } catch { } }
            if (menu == null || menu.IsHome)
            {
                foreach (var p in Navigator.Home.Pages)
                {
                    if (p.IsSubPage || !Gates.IsVisible(p, gates)) continue;
                    var page = p;
                    specs.Add(new TabSpec { Name = Naming.HomeTab(p), Title = p.Title, Badge = BadgeOf(p), Selected = p == root,
                        Click = () => nav.ShowTab(page) });
                }
                bool sep = true;
                foreach (var m in MenuRegistry.All)
                {
                    if (m == null || !MenuVisible(m, gates)) continue;
                    string id = m.Id;
                    specs.Add(new TabSpec { Name = Naming.MenuTab(m), Title = m.Title ?? m.Id, Separator = sep,
                        Click = () => nav.Open(id, null) });
                    sep = false;
                }
            }
            else
            {
                // always a way back to the manager's own tabs (Mods, Updates, Settings...) from inside a child menu
                specs.Add(new TabSpec { Name = Naming.HomeButton, Title = "< Mod Manager", Home = true, Click = () => nav.GoHome() });
                string prefix = Naming.Prefix(menu);
                foreach (var p in menu.Pages)
                {
                    if (p.IsSubPage || !Gates.IsVisible(p, gates)) continue;
                    var page = p;
                    specs.Add(new TabSpec { Name = Naming.Tab(prefix, p.Title), Title = p.Title, Badge = BadgeOf(p), Selected = p == root,
                        Click = () => nav.ShowTab(page) });
                }
            }

            var sig = new StringBuilder(menu != null ? menu.Id : "-").Append('#').Append(tabPage).Append('#').Append(view);
            if (views != null) sig.Append('#').Append(string.Join(",", views));
            foreach (var s in specs) sig.Append('|').Append(s.Name).Append(':').Append(s.Badge).Append(s.Selected ? "*" : "").Append(s.Separator ? "-" : "");
            bool home = menu == null || menu.IsHome;
            if (home) sig.Append(closeGameConfirmUntil > Time.unscaledTime ? "#cg" : "");
            string ssig = sig.ToString();
            if (ssig == tabSig) return;
            tabSig = ssig;

            for (int i = tabHolder.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(tabHolder.GetChild(i).gameObject);
            float y = 0f;
            if (views != null && views.Length > 0)
            {
                string prefix = Naming.Prefix(menu);
                float vw = (TabW - 3f * (views.Length - 1)) / views.Length;
                for (int i = 0; i < views.Length; i++)
                {
                    int vi = i;
                    var vb = Theme.MakeButton(tabHolder, Naming.View(prefix, views[i]), i * (vw + 3f), y, vw, 20f, views[i], () =>
                    {
                        if (menu.SetView != null) menu.SetView(vi);
                        tabPage = 0;
                        nav.Refresh();
                    }, vi == view ? Theme.TabSelColor : Theme.TabColor, 10f);
                    if (vi == view) Theme.ButtonLabel(vb).fontStyle = FontStyles.Bold;
                    vb.gameObject.AddComponent<TabHover>().Owner = this;
                }
                y += 26f;
            }
            float bottom = home ? PagerY - TabTopY - 12f : PagerY + 22f - TabTopY;   // home: room for the Close Game zone
            float y0 = y;
            // pages of tabs by height (a separator takes 8 mm); with more than one page the last 26 mm hold < >
            float total = 0f;
            for (int i = 0; i < specs.Count; i++) total += (specs[i].Separator && i > 0 ? 8f : 0f) + TabH + TabGap;
            float avail = y0 + total - TabGap > bottom ? bottom - 26f : bottom;
            var pageOf = new int[specs.Count];
            int pages = 1; float py = y0;
            for (int i = 0; i < specs.Count; i++)
            {
                float need = (specs[i].Separator && py > y0 ? 8f : 0f) + TabH;
                if (py + need > avail && py > y0) { pages++; py = y0; need = TabH; }
                pageOf[i] = pages - 1;
                py += need + TabGap;
            }
            tabPage = Mathf.Clamp(tabPage, 0, pages - 1);
            if (pages > 1)
            {
                // keep the selected tab on screen after a navigation
                int sel = specs.FindIndex(s => s.Selected);
                if (sel >= 0 && pageOf[sel] != tabPage && !tabPagedByUser) tabPage = pageOf[sel];
            }
            tabPagedByUser = false;
            for (int i = 0; i < specs.Count; i++)
            {
                if (pageOf[i] != tabPage) continue;
                var s = specs[i];
                if (s.Separator && y > y0)
                {
                    Theme.MakeImage(tabHolder, "TabSeparator", 4f, y + 3f, TabW - 8f, 1.2f, new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.35f), null);
                    y += 8f;
                }
                MakeTab(s, y);
                y += TabH + TabGap;
            }
            if (pages > 1)
            {
                string prefix = Naming.Prefix(menu);
                float py2 = bottom - 22f;
                const float pw = 40f;
                var pb = Theme.MakeButton(tabHolder, prefix + "TabsPrev", 0f, py2, pw, 22f, "<", () => { tabPage--; tabPagedByUser = true; tabSig = null; }, Theme.TabColor);
                var nb = Theme.MakeButton(tabHolder, prefix + "TabsNext", TabW - pw, py2, pw, 22f, ">", () => { tabPage++; tabPagedByUser = true; tabSig = null; }, Theme.TabColor);
                Theme.MakeText(tabHolder, prefix + "TabsPage", pw, py2, TabW - 2f * pw, 22f, (tabPage + 1) + "/" + pages, 10f, Theme.LabelColor, TextAlignmentOptions.Center);
                Theme.SetInteractable(pb, tabPage > 0);
                Theme.SetInteractable(nb, tabPage < pages - 1);
            }
            if (home)
            {
                bool confirm = closeGameConfirmUntil > Time.unscaledTime;
                var cge = AoQModManager.Home.HomeMenu.CloseGame;
                string cgText = cge?.Trigger?.ButtonText ?? cge?.Label ?? "Close Game";
                // danger zone: a red rule, then a dark-red filled button with a bright edge and white text, so it never
                // reads like the neutral Close Menu button (top right); quitting always asks first
                float cgy = PagerY - TabTopY;
                Theme.MakeImage(tabHolder, "CloseGameEdge", -1.2f, cgy - 1.2f, TabW + 2.4f, 24.4f, Theme.DangerEdge, Theme.Round);
                var cg = Theme.MakeButton(tabHolder, Naming.CloseGame, 0f, cgy, TabW, 22f, confirm ? "Click again to quit" : cgText, CloseGame, Theme.DangerColor, confirm ? 9.5f : 11f);
                var cgl = Theme.ButtonLabel(cg);
                cgl.fontStyle = FontStyles.Bold;
                cgl.color = Color.white;
            }
            Theme.SetLayer(tabHolder, Theme.Layer);
        }

        private bool tabPagedByUser;

        private void MakeTab(TabSpec s, float y)
        {
            var b = Theme.MakeButton(tabHolder, s.Name, 0f, y, TabW, TabH, s.Title, s.Click, s.Home ? Theme.ChromeBtnColor : s.Selected ? Theme.TabSelColor : Theme.TabColor, 10.5f);
            var t = Theme.ButtonLabel(b);
            // one font size for every tab; long titles end in "..." instead of shrinking
            t.enableAutoSizing = false; t.fontSize = 10.5f;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Ellipsis;
            if (s.Home) t.fontStyle = FontStyles.Bold;
            float right = 6f;
            if (!string.IsNullOrEmpty(s.Badge))
            {
                float bw = Mathf.Max(16f, Theme.BadgeWidth(s.Badge) - 2f);
                var img = Theme.MakeImage(b.transform, "Badge", TabW - bw - 5f, (TabH - 14f) / 2f, bw, 14f, Theme.UpdateBadge, Theme.Pill);
                var bt = Theme.MakeText(img.transform, "Text", 0f, 0f, bw, 14f, s.Badge, 8.5f, Color.white, TextAlignmentOptions.Center);
                bt.fontStyle = FontStyles.Bold;
                right = bw + 8f;
            }
            ((RectTransform)t.transform).offsetMax = new Vector2(-right, 0f);
            if (s.Selected)
            {
                t.fontStyle = FontStyles.Bold;
                Theme.MakeImage(b.transform, "SelBar", 0f, 4f, 3f, TabH - 8f, new Color(0.10f, 0.35f, 0.18f, 1f), Theme.Pill);
            }
            b.gameObject.AddComponent<TabHover>().Owner = this;
        }

        private static string BadgeOf(PageDef p)
        {
            if (p.BadgeGetter != null) { try { return p.BadgeGetter(); } catch { return null; } }
            return p.BadgeText;
        }

        private static bool MenuVisible(MenuDef m, GateState g)
        {
            if (m.Pages.Count == 0) return true;   // dynamic pages may not be built yet
            foreach (var p in m.Pages) if (Gates.IsVisible(p, g)) return true;
            return false;
        }


        /// Chrome "Close Menu": closes the Mod Manager and the game menu (MenuHost.CloseEverything).
        private static void CloseMenu()
        {
            Plugin.Log.LogInfo("[click] Close Menu");
            var h = Host.MenuHost.Instance;
            if (h != null && h.IsOpen) h.CloseEverything();
            else ServiceHub.Navigator?.Close();
        }

        /// Chrome "Game Menu": closes the Mod Manager, the game's own left-hand menu stays open (MenuHost.BackToGameMenu).
        private static void BackToGameMenu()
        {
            Plugin.Log.LogInfo("[click] Game Menu");
            var h = Host.MenuHost.Instance;
            if (h != null && h.IsOpen) h.BackToGameMenu();
            else ServiceHub.Navigator?.Close();
        }

        /// WP5's HomeMenu.CloseGame trigger (confirm popup with WP3, else the inline "Confirm?" second click).
        private void CloseGame()
        {
            var e = AoQModManager.Home.HomeMenu.CloseGame;
            var t = e?.Trigger;
            if (e == null) return;
            var popups = ServiceHub.Popups;
            Plugin.Log.LogInfo("[click] Close Game");
            if (t != null && t.Confirm && !string.IsNullOrEmpty(t.ConfirmPrompt) && popups != null)
            {
                popups.Confirm(Theme.StripTags(e.Label), t.ConfirmPrompt, () => TriggerWidget.Execute(e, ctx), null, "Quit game", "Keep playing");
                return;
            }
            float now = Time.unscaledTime;
            if (t != null && t.Confirm && closeGameConfirmUntil <= now)
            {
                closeGameConfirmUntil = now + 3f;
                Note("Click Close Game again to quit the game.", false);
                tabSig = null;
                RequestTickSoon();
                return;
            }
            closeGameConfirmUntil = 0f;
            TriggerWidget.Execute(e, ctx);
        }

        // ---- test/debug ----

        internal string Dump(int max)
        {
            var sb = new StringBuilder();
            sb.Append("rows=").Append(layout.Items.Count).Append(" total=").Append(layout.Total.ToString("0")).Append("mm scroll=").Append(scroll.ToString("0.#"))
              .Append("/").Append(MaxScroll.ToString("0")).Append(" views=").Append(views.Count).Append(" created=").Append(pool.Created).Append(" pooled=").Append(pool.Pooled)
              .Append(" pager='").Append(pager != null ? pager.text : "").Append("'");
            int n = 0;
            int first = layout.FirstAt(scroll);
            for (int i = first; i < layout.Items.Count && n < max && layout.Items[i].Y <= scroll + viewH; i++, n++)
            {
                var it = layout.Items[i];
                sb.Append("\n  ").Append(NameOf(it)).Append(" [").Append(it.PoolKey).Append(it.SubKind != null ? "/" + it.SubKind : "").Append("] y=").Append(it.Y.ToString("0")).Append(" h=").Append(it.H.ToString("0"));
                if (views.TryGetValue(it.Key, out var v) && v.W?.Rect != null)
                {
                    var texts = v.W.Rect.GetComponentsInChildren<TMP_Text>(false);
                    var vals = new List<string>();
                    foreach (var t in texts) if (!string.IsNullOrEmpty(t.text) && vals.Count < 4) vals.Add(Theme.StripTags(t.text));
                    sb.Append(" '").Append(string.Join("|", vals.ToArray())).Append("'");
                    var sel = v.W.Rect.GetComponent<Selectable>();
                    if (sel != null && !sel.interactable) sb.Append(" (disabled)");
                }
            }
            return sb.ToString();
        }
    }

    // =====================================================================================
    // components on panel objects
    // =====================================================================================

    /// Laser over the panel (enter/exit reach the root from any child): gates thumbstick scrolling (spec 3.3).
    /// The bar under a floating panel: hold the trigger on it to carry the panel with the laser hand.
    internal sealed class GrabHandle : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        internal Panel Owner;
        public void OnPointerDown(PointerEventData e) { try { Owner?.BeginGrab(); } catch (Exception x) { Plugin.LogOnce("grab", "grab threw: " + x); } }
        public void OnPointerUp(PointerEventData e) { Owner?.EndGrab(); }
        public void OnPointerEnter(PointerEventData e) { var i = GetComponent<Image>(); if (i != null) i.color = Color.white; }
        public void OnPointerExit(PointerEventData e) { var i = GetComponent<Image>(); if (i != null) i.color = Theme.Accent; }
        private void OnDisable() { Owner?.EndGrab(); }
    }

    /// The corner handle under a floating panel: hold the trigger on it and drag to resize.
    internal sealed class ScaleHandle : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        internal Panel Owner;
        public void OnPointerDown(PointerEventData e) { try { Owner?.BeginScale(); } catch (Exception x) { Plugin.LogOnce("scale", "resize threw: " + x); } }
        public void OnPointerUp(PointerEventData e) { Owner?.EndScale(); }
        public void OnPointerEnter(PointerEventData e) { var i = GetComponent<Image>(); if (i != null) i.color = Color.white; }
        public void OnPointerExit(PointerEventData e) { var i = GetComponent<Image>(); if (i != null) i.color = Theme.Accent; }
        private void OnDisable() { Owner?.EndScale(); }
    }

    internal sealed class PanelHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        internal bool Over;
        public void OnPointerEnter(PointerEventData e) => Over = true;
        public void OnPointerExit(PointerEventData e) => Over = false;
        private void OnDisable() => Over = false;
    }

    /// On every row root: hover footer + haptics, and the row identity the press guard compares.
    internal sealed class RowTag : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        internal Panel Owner;
        internal RowItem Item;
        internal string Key;
        public void OnPointerEnter(PointerEventData e) { try { Owner?.OnRowHover(this, true); } catch (Exception x) { Plugin.LogOnce("hover", "row hover threw: " + x); } }
        public void OnPointerExit(PointerEventData e) { try { Owner?.OnRowHover(this, false); } catch { } }
    }

    internal sealed class TabHover : MonoBehaviour, IPointerEnterHandler
    {
        internal Panel Owner;
        public void OnPointerEnter(PointerEventData e) { try { Owner?.OnTabHover(); } catch { } }
    }

    /// "The list changed under the laser" protection (spec 3.3): a button remembers which row it belonged to at
    /// trigger-down; if the row view shows another row at the click, the click is dropped with a footer note.
    internal sealed class PressGuard : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private string downKey;
        private bool hadDown;
        internal static PressGuard Pressing;
        internal static float PressAt;

        /// True while a trigger is held on a menu button (refresh keeps the layout still, capped at 2 s).
        internal static bool Holding => Pressing != null && Time.unscaledTime - PressAt < 2f;

        public void OnPointerDown(PointerEventData e)
        {
            var tag = GetComponentInParent<RowTag>();
            downKey = tag != null ? tag.Key : null;
            hadDown = true;
            Pressing = this;
            PressAt = Time.unscaledTime;
        }

        public void OnPointerUp(PointerEventData e) { if (Pressing == this) Pressing = null; }
        private void OnDisable() { if (Pressing == this) Pressing = null; }

        internal bool ClickAllowed()
        {
            if (!hadDown) return true;   // click! / onClick.Invoke without a press
            hadDown = false;
            var tag = GetComponentInParent<RowTag>();
            string cur = tag != null ? tag.Key : null;
            if (downKey == null || cur == downKey) return true;
            Panel.Current?.Note("The list changed under the laser. Click again.", false);
            Panel.RequestFull();
            return false;
        }
    }

    /// Click on the scrollbar track: jump so the thumb centres at that position.
    internal sealed class ScrollTrackClick : MonoBehaviour, IPointerClickHandler
    {
        internal Panel Owner;

        public void OnPointerClick(PointerEventData e)
        {
            if (Owner == null) return;
            var rt = (RectTransform)transform;
            Vector2 local;
            bool ok = false;
            local = Vector2.zero;
            try
            {
                if (e is OVRPointerEventData oe)
                {
                    var plane = new Plane(rt.forward, rt.position);
                    if (plane.Raycast(oe.worldSpaceRay, out float d)) { local = rt.InverseTransformPoint(oe.worldSpaceRay.GetPoint(d)); ok = true; }
                }
                if (!ok) ok = RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera ?? e.enterEventCamera, out local);
            }
            catch { ok = false; }
            if (!ok) return;
            // pivot top-left: local.y goes from 0 (top) to -height (bottom)
            float f = Mathf.Clamp01(-local.y / Mathf.Max(1f, rt.rect.height));
            Owner.ScrollTo(f * Owner.MaxScroll);
            Host.Feedback.Click();
        }
    }

    // =====================================================================================
    // page description row (collapsible, rich, wraps)
    // =====================================================================================

    internal sealed class DescFactory : IWidgetFactory
    {
        internal static readonly DescFactory Instance = new DescFactory();
        public string PoolKey => "desc";
        public int Priority => int.MinValue;
        public bool Handles(EntryDef e) => false;
        public IWidget Create(RectTransform parent, WidgetContext ctx) => new DescWidget(parent);
        public float MeasureMm(EntryDef e, float widthMm) => Theme.RowH;
    }

    internal sealed class DescWidget : IWidget
    {
        internal const float Size = 10.5f;
        internal static bool Collapsible;
        private readonly Button button;
        private readonly TMP_Text text;
        private EntryDef entry;
        public RectTransform Rect { get; }

        internal DescWidget(RectTransform parent)
        {
            button = Theme.MakeButton(parent, "MM_Description", 0f, 0f, Panel.ContentW, Theme.RowH, "", () => Panel.Current?.ToggleDescription(), new Color(1f, 1f, 1f, 0.06f), Size);
            Rect = (RectTransform)button.transform;
            text = Theme.ButtonLabel(button);
            text.color = Theme.LabelColor;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Ellipsis;
            Theme.Stretch((RectTransform)text.transform, 8f, 4f, 8f, 4f);
            var cb = button.colors; cb.highlightedColor = new Color(1f, 1f, 1f, 1f); button.colors = cb;
        }

        public void Bind(EntryDef e, WidgetContext ctx)
        {
            entry = e;
            string prefix = ctx?.NamePrefix ?? MenuDef.DefaultNamePrefix;
            if (Rect.name != prefix + "Description") Rect.name = prefix + "Description";
            Tick();
        }

        public void Tick() { if (entry?.Layout != null) Theme.SetText(text, entry.Layout.RichText); }
        public void Unbind() { entry = null; }
    }
}
