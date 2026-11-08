// AoQ Mod Manager v2: number rows (WP2, spec 3.4): stepper -/+ (hold repeats 0.45 s / 0.1 s), step precision chooser
// (<row>_step cycles x10 / /10 like v1), value box opens WP3's numpad popup (<row>_numpad) when it exists.
// Int and Float kinds over any numeric ValueType (int, long, short, byte, float, double, decimal...). Values clamped.
using System;
using System.Globalization;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal static class NumberConv
    {
        internal static bool TryToDouble(object v, out double d)
        {
            d = 0;
            if (v == null) return false;
            try { d = Convert.ToDouble(v, CultureInfo.InvariantCulture); return !double.IsNaN(d); } catch { return false; }
        }

        /// Converts to the entry's numeric type (rounding for integer types, clamped to the type's range).
        internal static object FromDouble(double d, Type t)
        {
            if (t == null || t == typeof(object)) return d;
            if (t.IsEnum) t = Enum.GetUnderlyingType(t);
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Single: return (float)d;
                case TypeCode.Double: return d;
                case TypeCode.Decimal: return (decimal)d;
                case TypeCode.Int32: return (int)Clamp(Math.Round(d), int.MinValue, int.MaxValue);
                case TypeCode.Int64: return (long)Clamp(Math.Round(d), long.MinValue, long.MaxValue);
                case TypeCode.Int16: return (short)Clamp(Math.Round(d), short.MinValue, short.MaxValue);
                case TypeCode.Byte: return (byte)Clamp(Math.Round(d), byte.MinValue, byte.MaxValue);
                case TypeCode.SByte: return (sbyte)Clamp(Math.Round(d), sbyte.MinValue, sbyte.MaxValue);
                case TypeCode.UInt16: return (ushort)Clamp(Math.Round(d), ushort.MinValue, ushort.MaxValue);
                case TypeCode.UInt32: return (uint)Clamp(Math.Round(d), uint.MinValue, uint.MaxValue);
                case TypeCode.UInt64: return (ulong)Clamp(Math.Round(d), 0, ulong.MaxValue);
                default: return Convert.ChangeType(d, t, CultureInfo.InvariantCulture);
            }
        }

        internal static bool IsIntegerType(Type t)
        {
            if (t == null) return false;
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Int16: case TypeCode.Int32: case TypeCode.Int64: case TypeCode.Byte: case TypeCode.SByte:
                case TypeCode.UInt16: case TypeCode.UInt32: case TypeCode.UInt64: return true;
                default: return false;
            }
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        internal static int Decimals(double step)
        {
            if (step <= 0 || double.IsNaN(step) || double.IsInfinity(step)) return 2;
            int d = (int)Math.Ceiling(-Math.Log10(step) - 1e-9);
            return Math.Max(0, Math.Min(10, d));
        }

        internal static string Format(double v, NumberSpec n)
        {
            string s;
            try
            {
                if (n != null && n.Percent && n.HasRange && n.Max > n.Min)
                    s = ((v - n.Min) / (n.Max - n.Min) * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%";
                else s = v.ToString(string.IsNullOrEmpty(n?.Format) ? "0.##" : n.Format, CultureInfo.InvariantCulture);
            }
            catch { s = v.ToString(CultureInfo.InvariantCulture); }
            if (!string.IsNullOrEmpty(n?.Unit) && !(n.Percent && n.HasRange)) s += n.Unit.StartsWith("%") || n.Unit.StartsWith("x") ? n.Unit : " " + n.Unit;
            return s;
        }
    }

    internal sealed class StepperWidget : RowWidget
    {
        private Button minus, plus, valueBtn, stepBtn;
        private TMP_Text valueText, stepText;
        private HoldButton minusHold, plusHold;
        private double[] steps;
        private int stepIdx;
        private bool integer;
        private int bindGen, repeatDir;
        private float repeatNext;

        protected override void Build()
        {
            // compact controls (step chip, -, value, +) so the label keeps ~140 mm (walkthrough: 'Titan Up ...')
            stepBtn = Part("_step", W - 166f, 32f, "x1", () => CycleStep(), Theme.TabColor, 8.5f);
            stepText = Theme.ButtonLabel(stepBtn);
            stepText.enableAutoSizing = true; stepText.fontSizeMin = 6.5f; stepText.fontSizeMax = 8.5f;
            minus = Part("_minus", W - 131f, 28f, "-", () => StepBy(-1, false));
            valueBtn = Part("_numpad", W - 100f, 68f, "", () => OpenNumpad(), Theme.ValueBoxColor, 11f);
            valueText = Theme.ButtonLabel(valueBtn);
            valueText.color = Color.white;
            valueText.fontStyle = FontStyles.Bold;
            valueText.enableAutoSizing = true; valueText.fontSizeMin = 7f; valueText.fontSizeMax = 11f;
            var vc = valueBtn.colors; vc.disabledColor = Color.white; valueBtn.colors = vc;   // a plain value box without the numpad (WP3)
            plus = Part("_plus", W - 30f, 28f, "+", () => StepBy(1, false));
            foreach (var b in new[] { minus, plus })
            {
                var t = Theme.ButtonLabel(b);
                t.fontStyle = FontStyles.Bold; t.fontSize = 14f;
                Theme.Stretch((RectTransform)t.transform);
            }
            minusHold = HoldButton.On(minus, d => OnHold(d, -1));
            plusHold = HoldButton.On(plus, d => OnHold(d, 1));
            ControlsLeft = W - 168f;
        }

        private NumberSpec N => E?.Number;

        protected override void OnBind()
        {
            bindGen++;
            repeatDir = 0;
            var n = N;
            integer = (n != null && n.Integer) || E.Kind == EntryKind.Int || NumberConv.IsIntegerType(E.ValueType);
            steps = BuildSteps(n, integer);
            stepIdx = 0;
            Theme.SetText(stepText, StepLabel());
        }

        protected override void OnUnbind() { bindGen++; repeatDir = 0; }

        /// float -> double noise off (0.05f is 0.0500000007 as a double): 7 significant digits.
        internal static double CleanStep(double v)
        {
            if (v == 0 || double.IsNaN(v) || double.IsInfinity(v)) return v;
            return double.Parse(v.ToString("G7", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static double[] BuildSteps(NumberSpec n, bool integer)
        {
            var r = BuildStepsRaw(n, integer);
            for (int i = 0; i < r.Length; i++) r[i] = CleanStep(r[i]);
            return r;
        }

        private static double[] BuildStepsRaw(NumberSpec n, bool integer)
        {
            if (n?.StepChoices != null && n.StepChoices.Length > 0)
            {
                var r = new double[n.StepChoices.Length];
                for (int i = 0; i < r.Length; i++) r[i] = Math.Abs(n.StepChoices[i]);
                return r;
            }
            double b = n != null && n.Step > 0 ? n.Step : 0;
            if (b <= 0)
            {
                if (integer) b = 1;
                else if (n != null && n.HasRange && n.Max > n.Min) b = Math.Pow(10, Math.Floor(Math.Log10((n.Max - n.Min) / 100.0)));
                else b = 0.1;
            }
            if (integer) return new[] { Math.Max(1, Math.Round(b)), Math.Max(1, Math.Round(b)) * 10, Math.Max(1, Math.Round(b)) * 100 };
            return new[] { b, b / 10.0, b / 100.0, b * 10.0 };
        }

        private double Step => steps != null && steps.Length > 0 ? steps[Mathf.Clamp(stepIdx, 0, steps.Length - 1)] : 1;

        internal static string StepText(double step) => "±" + CleanStep(step).ToString(step >= 1 ? "0.###" : "0.#######", CultureInfo.InvariantCulture);
        private string StepLabel() => StepText(Step);

        private void CycleStep()
        {
            if (steps == null || steps.Length < 2) return;
            stepIdx = (stepIdx + 1) % steps.Length;
            Theme.SetText(stepText, StepLabel());
            Result("Step " + StepLabel() + " for " + Theme.StripTags(E.Label));
        }

        protected override void OnTick()
        {
            object v = SafeGet();
            Theme.SetText(valueText, NumberConv.TryToDouble(v, out double d) ? NumberConv.Format(d, N) : v == null ? "-" : v.ToString());
            SetPartsInteractable(Interactable);
            Theme.SetActive(stepBtn, steps != null && steps.Length > 1);
            if (Ctx?.Popups == null) Theme.SetInteractable(valueBtn, false);
        }

        private void StepBy(int dir, bool repeat)
        {
            if (E == null || !Interactable) return;
            if (!NumberConv.TryToDouble(SafeGet(), out double cur)) cur = 0;
            double st = Step;
            double v = cur + dir * st;
            v = Math.Round(v, NumberConv.Decimals(st) + 1);
            var n = N;
            if (n != null) { if (v < n.Min) v = n.Min; if (v > n.Max) v = n.Max; }
            if (integer) v = Math.Round(v);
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
            var e = E; var ctx = Ctx; var n = N;
            NumberConv.TryToDouble(SafeGet(), out double cur);
            LogClick("[numpad]");
            ctx.Popups.Numpad(new NumpadRequest
            {
                Title = Theme.StripTags(e.Label),
                Value = cur,
                Min = n != null ? n.Min : double.NegativeInfinity,
                Max = n != null ? n.Max : double.PositiveInfinity,
                Integer = integer,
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
