// AoQ Mod Manager v2: trigger / action rows (WP2, spec 3.4).
// Button (whole row + the <row>_run pill) with: confirm (inline "Confirm?" second click within 3 s, or a confirm popup
// when the entry has prompt text and WP3's popups exist), hold-to-repeat, hold-to-activate (fills a bar; a plain click
// never runs it), cooldown, coroutine actions (spinner until done), returned text to the footer, bool-as-button.
using System;
using System.Collections;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Widgets
{
    internal sealed class TriggerWidget : RowWidget
    {
        private Button run;
        private TMP_Text runText;
        private Image fill;
        private HoldButton runHold, rowHold;
        private float confirmUntil, holdStart, repeatNext;
        private bool holding, holdDone, repeating;
        private int bindGen;

        internal static int Executions;   // test hook: successful runs (all trigger rows)

        protected override void Build()
        {
            run = Part("_run", W - 82f, 74f, "Run", OnRunClick, Theme.Accent, 11f);
            runText = Theme.ButtonLabel(run);
            runText.fontStyle = FontStyles.Bold;
            fill = Theme.MakeImage(run.transform, "HoldFill", 0f, 0f, 0f, H - 4f, new Color(0.10f, 0.40f, 0.20f, 0.55f), Theme.Round);
            fill.transform.SetAsFirstSibling();
            runText.transform.SetAsLastSibling();
            runHold = HoldButton.On(run, OnHold);
            rowHold = HoldButton.On(RootButton, OnHold);
            ControlsLeft = W - 86f;
        }

        protected override void OnBind()
        {
            bindGen++;
            confirmUntil = 0f; holding = repeating = holdDone = false;
            SetFill(0f);
        }

        protected override void OnUnbind() { bindGen++; holding = repeating = false; }

        private TriggerSpec T => E?.Trigger;

        protected override void OnTick()
        {
            var t = T;
            float now = Time.unscaledTime;
            string text = t != null && !string.IsNullOrEmpty(t.ButtonText) ? t.ButtonText : "Run";
            bool enabled = Interactable;
            if (t != null && t.Running) { text = new string('.', 1 + (int)(now * 3f) % 3); enabled = false; }
            else if (t != null && t.CooldownUntil > now) { text = Mathf.CeilToInt(t.CooldownUntil - now) + "s"; enabled = false; }
            else if (confirmUntil > now) text = "Confirm?";
            else if (confirmUntil > 0f) confirmUntil = 0f;
            Theme.SetText(runText, text);
            Theme.SetInteractable(run, enabled);
            if (RootButton != null) Theme.SetInteractable(RootButton, enabled);
            if (t != null && t.CooldownUntil > now || confirmUntil > now) Panel.RequestTickSoon();
        }

        protected override void OnRowClick() => OnRunClick();

        private void OnRunClick()
        {
            var t = T;
            if (E == null || !Interactable) return;
            float now = Time.unscaledTime;
            if (t != null && t.Running) { Result("Still running: " + Theme.StripTags(E.Label)); return; }
            if (t != null && t.CooldownUntil > now) { Result("Wait " + Mathf.CeilToInt(t.CooldownUntil - now) + " s"); return; }
            if (t != null && t.HoldSeconds > 0f)
            {
                if (holdDone) { holdDone = false; return; }   // the release of a completed hold
                Result("Hold the trigger on " + Theme.StripTags(E.Label) + " for " + t.HoldSeconds.ToString("0.#") + " s to activate");
                return;
            }
            if (t != null && t.Confirm)
            {
                if (!string.IsNullOrEmpty(t.ConfirmPrompt) && Ctx?.Popups != null)
                {
                    var e = E; var c = Ctx;
                    LogClick("(confirm popup)");
                    Ctx.Popups.Confirm(Theme.StripTags(E.Label), t.ConfirmPrompt, () => Execute(e, c));
                    return;
                }
                if (confirmUntil <= now)
                {
                    confirmUntil = now + 3f;
                    LogClick("(confirm?)");
                    Result("Click again to confirm: " + Theme.StripTags(E.Label) + (string.IsNullOrEmpty(t.ConfirmPrompt) ? "" : "\n" + t.ConfirmPrompt));
                    Tick();
                    return;
                }
                confirmUntil = 0f;
            }
            Execute(E, Ctx);
            Tick();
        }

        private void OnHold(bool down)
        {
            var t = T;
            if (t == null || E == null) return;
            if (!down) return;   // the frame steps notice the release through HoldButton.Held
            if (!Interactable || t.Running || t.CooldownUntil > Time.unscaledTime) return;
            int gen = bindGen;
            float now = Time.unscaledTime;
            if (t.HoldSeconds > 0f && !holding)
            {
                holding = true; holdDone = false; holdStart = now;
                Panel.AddFrame(() => HoldStep(gen));
            }
            else if (t.RepeatInterval > 0f && !repeating)
            {
                repeating = true;
                repeatNext = now + (t.RepeatDelay > 0f ? t.RepeatDelay : 0.45f);
                Panel.AddFrame(() => RepeatStep(gen));
            }
        }

        private bool Held => (runHold != null && runHold.Held) || (rowHold != null && rowHold.Held);

        private bool HoldStep(int gen)
        {
            var t = T;
            if (gen != bindGen || t == null || E == null) { holding = false; SetFill(0f); return false; }
            if (!Held)
            {
                holding = false; SetFill(0f);
                if (!holdDone) Result("Released too early: hold " + t.HoldSeconds.ToString("0.#") + " s to activate");
                return false;
            }
            float p = (Time.unscaledTime - holdStart) / Mathf.Max(0.05f, t.HoldSeconds);
            SetFill(Mathf.Clamp01(p));
            if (p < 1f) return true;
            holding = false; holdDone = true;
            SetFill(0f);
            Execute(E, Ctx);
            Tick();
            return false;
        }

        private bool RepeatStep(int gen)
        {
            var t = T;
            if (gen != bindGen || t == null || E == null || !Held) { repeating = false; return false; }
            float now = Time.unscaledTime;
            if (now < repeatNext) return true;
            repeatNext = now + Mathf.Max(0.03f, t.RepeatInterval);
            Host.Feedback.Pulse(0.05f);
            Execute(E, Ctx, true);
            return true;
        }

        private void SetFill(float p)
        {
            if (fill == null) return;
            var s = new Vector2(74f * p, H - 4f);
            if (fill.rectTransform.sizeDelta != s) fill.rectTransform.sizeDelta = s;
        }

        /// Runs the entry's action (captured entry/context: also valid from a popup callback after the row scrolled).
        internal static void Execute(EntryDef e, WidgetContext ctx, bool repeat = false)
        {
            if (e == null) return;
            var t = e.Trigger;
            string label = Theme.StripTags(e.Label);
            if (!repeat) Plugin.Log.LogInfo("[click] " + (ctx?.Page != null ? ctx.Page.Title : "?") + " > " + label + " [run]");
            string text = null;
            bool coroutine = false;
            try
            {
                if (t == null) { if (e.Set != null) e.Set(true); else return; }
                else if (t.RunCoroutine != null)
                {
                    var co = t.RunCoroutine();
                    if (co != null && Host.MenuHost.Instance != null)
                    {
                        coroutine = true;
                        Host.MenuHost.Instance.StartCoroutine(Wrap(co, t, e, ctx));
                    }
                }
                else if (t.RunText != null) text = t.RunText();
                else if (t.Run != null) t.Run();
                else if (t.ButtonEntry != null) t.ButtonEntry.Value = true;
                else return;
            }
            catch (Exception ex)
            {
                var inner = Theme.Inner(ex);
                if (ctx?.ReportError != null) ctx.ReportError(e, inner);
                else if (e.Fail(inner)) Plugin.Log.LogWarning(e + " threw: " + inner);
                return;
            }
            Executions++;
            if (t != null && t.CooldownSeconds > 0f) t.CooldownUntil = Time.unscaledTime + t.CooldownSeconds;
            ctx?.ValueChanged?.Invoke(e);
            if (!repeat && (t == null || !t.Silent)) ctx?.ShowResult?.Invoke(!string.IsNullOrEmpty(text) ? text : (coroutine ? "Running: " : "Done: ") + label);
        }

        private static IEnumerator Wrap(IEnumerator inner, TriggerSpec t, EntryDef e, WidgetContext ctx)
        {
            t.Running = true;
            while (true)
            {
                object cur;
                try
                {
                    if (!inner.MoveNext()) break;
                    cur = inner.Current;
                }
                catch (Exception ex)
                {
                    t.Running = false;
                    var i = Theme.Inner(ex);
                    if (ctx?.ReportError != null) ctx.ReportError(e, i); else if (e.Fail(i)) Plugin.Log.LogWarning(e + " coroutine threw: " + i);
                    yield break;
                }
                yield return cur;
            }
            t.Running = false;
            ServiceHub.Navigator?.ShowResult("Done: " + Theme.StripTags(e.Label));
            Panel.RequestTickSoon();
        }
    }
}
