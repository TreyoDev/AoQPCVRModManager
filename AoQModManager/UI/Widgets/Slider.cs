// AoQ Mod Manager v2: slider rows (WP3, spec 3.4) and the slider control shared with the colour picker.
// SliderWidget handles Int/Float entries with a known range when Inputs is Auto or contains Slider (priority over
// WP2's stepper): [-] [==|====] [value = numpad] [+]. Parts <row>_minus, <row>_slider, <row>_numpad, <row>_plus.
// LogScale maps the track logarithmically (min > 0). While dragging, the value is applied at most 10x/s (a ConfigEntry
// set saves the .cfg file) and always on release.
// MmSlider is our own track (not UnityEngine.UI.Slider): the laser's OVRPointerEventData carries a world ray, so
// the position is found by intersecting it with the track plane (screen position as fallback), like the scrollbar.
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class MmSlider : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IInitializePotentialDragHandler
    {
        internal Action<float, bool> Changed;   // (value01, final)
        internal bool Interactable = true;
        internal float Value01 { get; private set; }
        internal bool Dragging { get; private set; }
        private RectTransform track, fill, handle;
        private Image fillImg;

        internal static MmSlider Make(Transform parent, string name, float x, float y, float w, float h, Color fillColor, Sprite trackSprite = null)
        {
            var bg = Theme.MakeImage(parent, name, x, y, w, h, new Color(0f, 0f, 0f, 0f), null, true);   // full-height hit area
            var s = bg.gameObject.AddComponent<MmSlider>();
            float th = Mathf.Min(8f, h * 0.4f);
            var tr = Theme.MakeImage(bg.rectTransform, "Track", 0f, (h - th) / 2f, w, th, new Color(0.55f, 0.60f, 0.57f, 1f), trackSprite != null ? null : Theme.Pill);
            if (trackSprite != null) { tr.sprite = trackSprite; tr.type = Image.Type.Simple; tr.color = Color.white; }
            s.track = tr.rectTransform;
            s.fillImg = Theme.MakeImage(bg.rectTransform, "Fill", 0f, (h - th) / 2f, 0f, th, fillColor, Theme.Pill);
            s.fill = s.fillImg.rectTransform;
            if (trackSprite != null) s.fillImg.enabled = false;
            float hw = Mathf.Min(12f, h - 2f);
            s.handle = Theme.MakeImage(bg.rectTransform, "Handle", 0f, (h - hw) / 2f, hw, hw, Color.white, Theme.Pill).rectTransform;
            Theme.MakeImage(s.handle, "Ring", 2f, 2f, hw - 4f, hw - 4f, fillColor, Theme.Pill);
            s.SetVisual(0f);
            return s;
        }

        internal void SetFillColor(Color c) { if (fillImg != null) Theme.SetColor(fillImg, c); var ring = handle != null && handle.childCount > 0 ? handle.GetChild(0).GetComponent<Image>() : null; if (ring != null) Theme.SetColor(ring, c); }

        /// Sets the shown position without raising Changed (ignored while the user drags).
        internal void SetValue(float v01)
        {
            if (Dragging) return;
            SetVisual(v01);
        }

        private void SetVisual(float v01)
        {
            Value01 = Mathf.Clamp01(float.IsNaN(v01) ? 0f : v01);
            var rt = (RectTransform)transform;
            float w = rt.rect.width > 0f ? rt.rect.width : rt.sizeDelta.x;
            float hw = handle != null ? handle.sizeDelta.x : 0f;
            if (fill != null) fill.sizeDelta = new Vector2(Mathf.Max(0f, Value01 * w), fill.sizeDelta.y);
            if (handle != null) handle.anchoredPosition = new Vector2(Value01 * (w - hw), handle.anchoredPosition.y);
        }

        /// Test/click path: as if the laser pressed at v01 and released.
        internal void SetFromUser(float v01, bool final)
        {
            SetVisual(v01);
            Fire(final);
        }

        public void OnInitializePotentialDrag(PointerEventData e) { if (e != null) e.useDragThreshold = false; }

        public void OnPointerDown(PointerEventData e)
        {
            if (!Interactable || e == null || e.button != PointerEventData.InputButton.Left) return;
            if (!Locate(e, out float v)) return;
            Dragging = true;
            SetVisual(v);
            Host.Feedback.Click();
            Fire(false);
        }

        public void OnDrag(PointerEventData e)
        {
            if (!Dragging || !Interactable) return;
            if (!Locate(e, out float v)) return;
            if (Mathf.Abs(v - Value01) < 0.0005f) return;
            SetVisual(v);
            Fire(false);
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (!Dragging) return;
            Dragging = false;
            if (Interactable) Fire(true);
        }

        private void OnDisable() { if (Dragging) { Dragging = false; Fire(true); } }

        private void Fire(bool final)
        {
            try { Changed?.Invoke(Value01, final); }
            catch (Exception x) { Plugin.LogOnce("slider:" + name, "slider handler threw: " + x.Message); }
        }

        private bool Locate(PointerEventData e, out float v)
        {
            v = Value01;
            var rt = (RectTransform)transform;
            Vector2 local = Vector2.zero;
            bool ok = false;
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
            if (!ok) return false;
            float w = rt.rect.width;
            float hw = handle != null ? handle.sizeDelta.x : 0f;
            // pivot top-left: local.x goes from 0 to width
            v = Mathf.Clamp01((local.x - hw / 2f) / Mathf.Max(1f, w - hw));
            return true;
        }
    }

    internal sealed class SliderWidget : RowWidget
    {
        private Button minus, plus, valueBtn;
        private TMP_Text valueText;
        private MmSlider slider;
        private HoldButton minusHold, plusHold;
        private int bindGen, repeatDir;
        private float repeatNext, lastApply;
        private double pending = double.NaN;

        internal static bool Wants(EntryDef e)
        {
            if (e == null || (e.Kind != EntryKind.Int && e.Kind != EntryKind.Float) || e.Number == null || !e.Number.HasRange || !(e.Number.Max > e.Number.Min)) return false;
            var inp = e.Number.Inputs;
            return inp == NumberInput.Auto || (inp & NumberInput.Slider) != 0;
        }

        protected override void Build()
        {
            plus = Part("_plus", W - 30f, 26f, "+", () => StepBy(1, false));
            valueBtn = Part("_numpad", W - 92f, 58f, "", () => OpenNumpad(), Theme.ValueBoxColor, 11f);
            valueText = Theme.ButtonLabel(valueBtn);
            valueText.color = Color.white;
            valueText.fontStyle = FontStyles.Bold;
            valueText.enableAutoSizing = true; valueText.fontSizeMin = 6.5f; valueText.fontSizeMax = 11f;
            var vc = valueBtn.colors; vc.disabledColor = Color.white; valueBtn.colors = vc;
            slider = MmSlider.Make(Rect, "row_slider", W - 196f, 2f, 100f, H - 4f, Theme.OnColor);
            slider.Changed = (v, final) => OnSlide(v, final);
            minus = Part("_minus", W - 226f, 26f, "-", () => StepBy(-1, false));
            foreach (var b in new[] { minus, plus })
            {
                var t = Theme.ButtonLabel(b);
                t.fontStyle = FontStyles.Bold; t.fontSize = 14f;
                Theme.Stretch((RectTransform)t.transform);
            }
            minusHold = HoldButton.On(minus, d => OnHold(d, -1));
            plusHold = HoldButton.On(plus, d => OnHold(d, 1));
            ControlsLeft = W - 228f;
        }

        private NumberSpec N => E?.Number;
        private bool Integer => (N != null && N.Integer) || E.Kind == EntryKind.Int || NumberConv.IsIntegerType(E.ValueType);
        private bool ShowStepper => N == null || N.Inputs == NumberInput.Auto || (N.Inputs & NumberInput.Stepper) != 0;
        private bool ShowNumpad => (N == null || N.Inputs == NumberInput.Auto || (N.Inputs & NumberInput.Numpad) != 0) && Ctx?.Popups != null;

        protected override void OnBind()
        {
            bindGen++; repeatDir = 0; pending = double.NaN;
            if (slider != null && slider.name != Name + "_slider") slider.name = Name + "_slider";
            slider.SetFillColor(Theme.OnColor);
        }

        protected override void OnUnbind() { bindGen++; repeatDir = 0; Flush(); }

        protected override void OnTick()
        {
            var n = N;
            object v = SafeGet();
            bool has = NumberConv.TryToDouble(v, out double d);
            if (!double.IsNaN(pending)) d = pending;
            Theme.SetText(valueText, has || !double.IsNaN(pending) ? NumberConv.Format(d, n) : v == null ? "-" : v.ToString());
            if (has && n != null) slider.SetValue(To01(d, n));
            slider.Interactable = Interactable;
            Theme.SetActive(minus, ShowStepper);
            Theme.SetActive(plus, ShowStepper);
            SetPartsInteractable(Interactable);
            Theme.SetInteractable(valueBtn, Interactable && ShowNumpad);
            slider.SetFillColor(Interactable ? Theme.OnColor : Theme.OffColor);
        }

        internal static float To01(double v, NumberSpec n)
        {
            if (n.LogScale && n.Min > 0 && n.Max > n.Min) return Mathf.Clamp01((float)((Math.Log(Math.Max(v, n.Min)) - Math.Log(n.Min)) / (Math.Log(n.Max) - Math.Log(n.Min))));
            return Mathf.Clamp01((float)((v - n.Min) / (n.Max - n.Min)));
        }

        internal static double From01(float f, NumberSpec n)
        {
            if (n.LogScale && n.Min > 0 && n.Max > n.Min) return Math.Exp(Math.Log(n.Min) + f * (Math.Log(n.Max) - Math.Log(n.Min)));
            return n.Min + f * (n.Max - n.Min);
        }

        private double Step
        {
            get
            {
                var n = N;
                if (n?.StepChoices != null && n.StepChoices.Length > 0 && n.StepChoices[0] != 0f) return Math.Abs(n.StepChoices[0]);
                if (n != null && n.Step > 0) return n.Step;
                if (Integer) return 1;
                return n != null && n.HasRange ? Math.Pow(10, Math.Floor(Math.Log10((n.Max - n.Min) / 100.0))) : 0.1;
            }
        }

        private double Snap(double v)
        {
            var n = N;
            double st = Step;
            if (n != null && st > 0 && !n.LogScale) v = n.Min + Math.Round((v - n.Min) / st) * st;
            if (Integer) v = Math.Round(v);
            v = Math.Round(v, NumberConv.Decimals(st) + 1);
            if (n != null) { if (v < n.Min) v = n.Min; if (v > n.Max) v = n.Max; }
            return v;
        }

        private void OnSlide(float f, bool final)
        {
            if (E == null || !Interactable || N == null) return;
            double v = Snap(From01(f, N));
            pending = v;
            Theme.SetText(valueText, NumberConv.Format(v, N));
            float now = Time.unscaledTime;
            if (final || now - lastApply >= 0.1f) Apply(final);
        }

        private void Apply(bool final)
        {
            if (double.IsNaN(pending) || E == null) return;
            double v = pending;
            lastApply = Time.unscaledTime;
            if (final) { pending = double.NaN; LogClick("[slider] " + NumberConv.Format(v, N)); }
            if (NumberConv.TryToDouble(SafeGet(), out double cur) && Math.Abs(cur - v) < 1e-12) return;
            SafeSet(NumberConv.FromDouble(v, E.ValueType));
        }

        private void Flush() { if (!double.IsNaN(pending)) Apply(true); }

        /// TestHooks.SetSlider: the same path as a laser press at f and release.
        internal void TestSet(float f) { slider.SetFromUser(f, false); slider.SetFromUser(f, true); }

        private void StepBy(int dir, bool repeat)
        {
            if (E == null || !Interactable) return;
            Flush();
            if (!NumberConv.TryToDouble(SafeGet(), out double cur)) cur = 0;
            double st = Step;
            double v = Math.Round(cur + dir * st, NumberConv.Decimals(st) + 1);
            var n = N;
            if (n != null) { if (v < n.Min) v = n.Min; if (v > n.Max) v = n.Max; }
            if (Integer) v = Math.Round(v);
            if (!repeat) LogClick(dir < 0 ? "[-]" : "[+]");
            if (Math.Abs(v - cur) < 1e-12) { if (!repeat) Result(Theme.StripTags(E.Label) + " is at its " + (dir < 0 ? "minimum" : "maximum")); return; }
            SafeSet(NumberConv.FromDouble(v, E.ValueType));
            Tick();
        }

        private void OnHold(bool down, int dir)
        {
            if (!down || E == null || !Interactable || repeatDir != 0) return;
            repeatDir = dir;
            repeatNext = Time.unscaledTime + 0.45f;
            int gen = bindGen;
            Panel.AddFrame(() =>
            {
                var h = dir < 0 ? minusHold : plusHold;
                if (gen != bindGen || E == null || h == null || !h.Held) { if (gen == bindGen) repeatDir = 0; return false; }
                float now = Time.unscaledTime;
                if (now < repeatNext) return true;
                repeatNext = now + 0.1f;
                Host.Feedback.Pulse(0.05f);
                StepBy(dir, true);
                return true;
            });
        }

        private void OpenNumpad()
        {
            if (E == null || !Interactable || Ctx?.Popups == null) return;
            Flush();
            var e = E; var ctx = Ctx; var n = N;
            NumberConv.TryToDouble(SafeGet(), out double cur);
            LogClick("[numpad]");
            ctx.Popups.Numpad(new NumpadRequest
            {
                Title = Theme.StripTags(e.Label),
                Value = cur,
                Min = n != null ? n.Min : double.NegativeInfinity,
                Max = n != null ? n.Max : double.PositiveInfinity,
                Integer = Integer,
                Format = n?.Format ?? "0.##",
                Ok = d =>
                {
                    if (n != null) { if (d < n.Min) d = n.Min; if (d > n.Max) d = n.Max; }
                    try { e.Set(NumberConv.FromDouble(d, e.ValueType)); ctx.ValueChanged?.Invoke(e); }
                    catch (Exception ex) { ctx.ReportError?.Invoke(e, Theme.Inner(ex)); }
                },
            });
        }
    }
}
