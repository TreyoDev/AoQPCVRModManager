// AoQ Mod Manager v2: vector rows (WP3, spec 3.4): Vector2/3/4 (Quaternion entries arrive as Euler Vector3).
// First line: label, badges and the optional capture button <row>_capture ("Use my position"); then one line per
// axis: <row>_<x|y|z|w>_minus, value box <row>_<axis>_numpad (numpad popup), <row>_<axis>_plus. Holding -/+ repeats
// (0.45 s / 0.1 s). Values are clamped to VectorSpec.Min/Max per axis.
using System;
using System.Globalization;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class VectorWidget : RowWidget
    {
        internal const float AxisH = 22f, AxisGap = 3f;
        private static readonly string[] Axes = { "x", "y", "z", "w" };
        private readonly Button[] minus = new Button[4], plus = new Button[4], box = new Button[4];
        private readonly TMP_Text[] boxText = new TMP_Text[4], axisLabel = new TMP_Text[4];
        private readonly HoldButton[] minusHold = new HoldButton[4], plusHold = new HoldButton[4];
        private Button capture;
        private int dims = 3, bindGen, repeatAxis = -1;
        private float repeatNext;

        internal static float Height(EntryDef e)
        {
            int d = e?.Vector != null ? Mathf.Clamp(e.Vector.Dimensions, 2, 4) : 3;
            return Theme.RowH + d * (AxisH + AxisGap) + 3f;
        }

        protected override void Build()
        {
            capture = Part("_capture", W - 124f, 120f, "Use my position", () => Capture(), Theme.Accent, 10f);
            for (int i = 0; i < 4; i++)
            {
                int a = i;
                float y = Theme.RowH + i * (AxisH + AxisGap);
                axisLabel[i] = Theme.MakeText(Rect, "Axis" + Axes[i], 20f, y, 40f, AxisH, Axes[i].ToUpperInvariant(), 11f, Theme.BtnText, TextAlignmentOptions.MidlineLeft);
                axisLabel[i].fontStyle = FontStyles.Bold;
                minus[i] = Theme.MakeButton(Rect, "row_" + Axes[i] + "_minus", W - 190f, y, 30f, AxisH, "-", () => { if (E != null) Step(a, -1, false); }, Theme.Accent, 13f);
                box[i] = Theme.MakeButton(Rect, "row_" + Axes[i] + "_numpad", W - 156f, y, 118f, AxisH, "", () => { if (E != null) Numpad(a); }, Theme.ValueBoxColor, 11f);
                boxText[i] = Theme.ButtonLabel(box[i]);
                boxText[i].color = Color.white; boxText[i].fontStyle = FontStyles.Bold;
                var vc = box[i].colors; vc.disabledColor = Color.white; box[i].colors = vc;
                plus[i] = Theme.MakeButton(Rect, "row_" + Axes[i] + "_plus", W - 34f, y, 30f, AxisH, "+", () => { if (E != null) Step(a, 1, false); }, Theme.Accent, 13f);
                Popups.Popup.Bold(minus[i]); Popups.Popup.Bold(plus[i]);
                minusHold[i] = HoldButton.On(minus[i], d => OnHold(d, a, -1));
                plusHold[i] = HoldButton.On(plus[i], d => OnHold(d, a, 1));
            }
            ControlsLeft = W - 128f;
        }

        private VectorSpec V => E?.Vector;

        protected override void OnBind()
        {
            bindGen++; repeatAxis = -1;
            dims = V != null ? Mathf.Clamp(V.Dimensions, 2, 4) : E.ValueType == typeof(Vector2) ? 2 : E.ValueType == typeof(Vector4) ? 4 : 3;
            for (int i = 0; i < 4; i++)
            {
                bool on = i < dims;
                Theme.SetActive(axisLabel[i], on); Theme.SetActive(minus[i], on); Theme.SetActive(box[i], on); Theme.SetActive(plus[i], on);
                string n = Name + "_" + Axes[i];
                if (minus[i].name != n + "_minus") { minus[i].name = n + "_minus"; box[i].name = n + "_numpad"; plus[i].name = n + "_plus"; }
                Theme.SetText(axisLabel[i], V != null && V.IsQuaternion ? Axes[i].ToUpperInvariant() + " deg" : Axes[i].ToUpperInvariant());
            }
            var cap = V;
            Theme.SetActive(capture, cap?.Capture != null);
            if (cap?.Capture != null) Theme.SetText(Theme.ButtonLabel(capture), string.IsNullOrEmpty(cap.CaptureLabel) ? "Use my position" : cap.CaptureLabel);
        }

        protected override void OnUnbind() { bindGen++; repeatAxis = -1; }

        internal static Vector4 ToV4(object v)
        {
            if (v is Vector2 a) return new Vector4(a.x, a.y, 0f, 0f);
            if (v is Vector3 b) return new Vector4(b.x, b.y, b.z, 0f);
            if (v is Vector4 c) return c;
            if (v is Quaternion q) { var e = q.eulerAngles; return new Vector4(e.x, e.y, e.z, 0f); }
            return Vector4.zero;
        }

        private object FromV4(Vector4 v)
        {
            var t = E.ValueType;
            if (t == typeof(Vector2)) return new Vector2(v.x, v.y);
            if (t == typeof(Vector4)) return v;
            if (t == typeof(Quaternion)) return Quaternion.Euler(v.x, v.y, v.z);
            if (dims == 2 && t == null) return new Vector2(v.x, v.y);
            return new Vector3(v.x, v.y, v.z);
        }

        private string Fmt(float f)
        {
            float st = V != null && V.Step > 0f ? V.Step : 0.1f;
            int dec = NumberConv.Decimals(st);
            return f.ToString("0." + new string('#', Math.Max(1, dec + 1)), CultureInfo.InvariantCulture);
        }

        protected override void OnTick()
        {
            var v = ToV4(SafeGet());
            for (int i = 0; i < dims; i++)
            {
                Theme.SetText(boxText[i], Fmt(v[i]));
                Theme.SetInteractable(minus[i], Interactable);
                Theme.SetInteractable(plus[i], Interactable);
                Theme.SetInteractable(box[i], Interactable && Ctx?.Popups != null);
            }
            Theme.SetInteractable(capture, Interactable);
        }

        private float Clamp(int a, float f)
        {
            var s = V;
            if (s == null) return f;
            if (!float.IsInfinity(s.Min[a]) && f < s.Min[a]) f = s.Min[a];
            if (!float.IsInfinity(s.Max[a]) && f > s.Max[a]) f = s.Max[a];
            return f;
        }

        private void SetAxis(int a, float f)
        {
            var v = ToV4(SafeGet());
            v[a] = Clamp(a, f);
            SafeSet(FromV4(v));
            Tick();
        }

        private void Step(int a, int dir, bool repeat)
        {
            if (!Interactable) return;
            float st = V != null && V.Step > 0f ? V.Step : 0.1f;
            var v = ToV4(SafeGet());
            float n = (float)Math.Round(v[a] + dir * st, NumberConv.Decimals(st) + 1);
            if (!repeat) LogClick("[" + Axes[a] + (dir < 0 ? " -]" : " +]"));
            if (Math.Abs(Clamp(a, n) - v[a]) < 1e-7f) { if (!repeat) Result(Theme.StripTags(E.Label) + " " + Axes[a].ToUpperInvariant() + " is at its " + (dir < 0 ? "minimum" : "maximum")); return; }
            SetAxis(a, n);
        }

        private void OnHold(bool down, int a, int dir)
        {
            if (!down || E == null || !Interactable || repeatAxis >= 0) return;
            repeatAxis = a;
            repeatNext = Time.unscaledTime + 0.45f;
            int gen = bindGen;
            Panel.AddFrame(() =>
            {
                var h = dir < 0 ? minusHold[a] : plusHold[a];
                if (gen != bindGen || E == null || h == null || !h.Held) { if (gen == bindGen) repeatAxis = -1; return false; }
                float now = Time.unscaledTime;
                if (now < repeatNext) return true;
                repeatNext = now + 0.1f;
                Host.Feedback.Pulse(0.05f);
                Step(a, dir, true);
                return true;
            });
        }

        private void Numpad(int a)
        {
            if (!Interactable || Ctx?.Popups == null) return;
            var e = E; var self = this; var s = V;
            var v = ToV4(SafeGet());
            LogClick("[" + Axes[a] + " numpad]");
            Ctx.Popups.Numpad(new NumpadRequest
            {
                Title = Theme.StripTags(e.Label) + " " + Axes[a].ToUpperInvariant(),
                Value = v[a],
                Min = s != null && !float.IsInfinity(s.Min[a]) ? s.Min[a] : double.NegativeInfinity,
                Max = s != null && !float.IsInfinity(s.Max[a]) ? s.Max[a] : double.PositiveInfinity,
                Format = "0.###",
                Ok = d => { if (self.E == e) self.SetAxis(a, (float)d); },
            });
        }

        private void Capture()
        {
            var s = V;
            if (!Interactable || s?.Capture == null) return;
            Vector3 p;
            try { p = s.Capture(); }
            catch (Exception ex) { Report(ex); return; }
            LogClick("[capture] " + p.ToString("F2"));
            var v = ToV4(SafeGet());
            for (int i = 0; i < Math.Min(3, dims); i++) v[i] = Clamp(i, p[i]);
            SafeSet(FromV4(v));
            Result(Theme.StripTags(E.Label) + " set to " + Fmt(v.x) + ", " + Fmt(v.y) + (dims > 2 ? ", " + Fmt(v.z) : ""));
            Tick();
        }
    }
}
