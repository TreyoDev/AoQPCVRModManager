// AoQ Mod Manager v2: WP2 test hooks (test builds only; package.sh refuses DLLs with the test marker).
//   call AoQModManager.TestHooks Probe 500        registers the "MM Probe" child menu (every core widget, gates, N rows)
//   call AoQModManager.TestHooks Reveal MM_Row_250  scroll a (virtualized) row into the viewport so `click` finds it
//   call AoQModManager.TestHooks Hover <name>|off  laser enter on an object (footer text back) / laser off the panel
//   call AoQModManager.TestHooks Hold <name> true  trigger held on an object (pointer enter+down, no up); false = release
//   call AoQModManager.TestHooks DumpRows 12 / State / Mem / FocusLoss
#if AOQMM_TESTBUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Host;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AoQModManager
{
    public static partial class TestHooks
    {
        // ---- probe counters (`get AoQModManager.TestHooks.ProbeRuns`) ----
        public static bool ProbeSwitch, ProbeCheck, ProbeOnOff;
        public static int ProbeRuns, ProbeConfirmRuns, ProbeHoldRuns, ProbeRepeatRuns, ProbeCooldownRuns, ProbeCoDone, ProbeThrows, ListActionRuns, RowRuns;
        public static int ProbeInt = 5;
        public static float ProbeFloat = 1f;
        public static int ProbeChoice;
        internal static KeyboardLayout ProbeEnum = KeyboardLayout.Full;
        public static bool ProbeAllowed;
        public static readonly bool[] RowBools = new bool[2000];
        public static readonly int[] RowInts = new int[2000];

        public const string ProbeMenuId = "aoq.modManager.probe";

        private static MenuHost H => MenuHost.Instance;
        private static Panel P => MenuHost.Instance != null ? MenuHost.Instance.Panel : null;

        public static string Probe(int rows)
        {
            try
            {
                var m = new MenuDef(ProbeMenuId, "MM Probe") { Origin = EntryOrigin.Builtin, Shortcut = true, ShortcutLabel = "MM Probe", ShortcutOrder = 50, Hotkey = "F4" };
                m.AddPage(WidgetsPage());
                m.AddPage(GatesPage());
                m.AddPage(RowsPage(Math.Max(0, Math.Min(rows, RowBools.Length))));
                var sub = new PageDef("sub", "Probe Sub Page") { IsSubPage = true, Description = "A sub page reached through a SubPage row." };
                sub.Add(new EntryDef(EntryKind.Toggle, "Sub Toggle") { ValueType = typeof(bool), Get = () => ProbeCheck, Set = v => ProbeCheck = (bool)v });
                m.AddPage(sub);
                MenuRegistry.Register(m);
                return "ok probe menu with " + m.Pages.Count + " pages, rows page " + rows + " rows";
            }
            catch (Exception e) { return "err " + e; }
        }

        private static EntryDef Toggle(string label, Func<bool> get, Action<bool> set, ToggleStyle style = ToggleStyle.Switch) =>
            new EntryDef(EntryKind.Toggle, label) { ValueType = typeof(bool), Get = () => get(), Set = v => set((bool)v), Toggle = new ToggleSpec { Style = style } };

        private static EntryDef Trigger(string label, TriggerSpec t) => new EntryDef(EntryKind.Trigger, label) { Trigger = t };

        private static PageDef WidgetsPage()
        {
            var p = new PageDef("widgets", "Widgets") { Description = "Every core widget of WP2. Click, hold and step them from the harness." };
            p.Add(new EntryDef(EntryKind.Header, "Toggles"));
            p.Add(Toggle("Probe Switch", () => ProbeSwitch, v => ProbeSwitch = v).With(e => e.Tooltip = "A plain switch."));
            p.Add(Toggle("Probe Checkbox", () => ProbeCheck, v => ProbeCheck = v, ToggleStyle.Checkbox));
            p.Add(Toggle("Probe OnOff", () => ProbeOnOff, v => ProbeOnOff = v, ToggleStyle.OnOffButtons).With(e => e.Info = "<b>Info</b> text for the (i) button."));
            p.Add(new EntryDef(EntryKind.Header, "Triggers"));
            p.Add(Trigger("Probe Run", new TriggerSpec { Run = () => ProbeRuns++ }).With(e => e.Tooltip = "Runs once per click."));
            p.Add(Trigger("Probe Confirm", new TriggerSpec { Run = () => ProbeConfirmRuns++, Confirm = true, ButtonText = "Reset" }));
            p.Add(Trigger("Probe Hold", new TriggerSpec { Run = () => ProbeHoldRuns++, HoldSeconds = 1f, ButtonText = "Hold" }));
            p.Add(Trigger("Probe Repeat", new TriggerSpec { Run = () => ProbeRepeatRuns++, RepeatDelay = 0.45f, RepeatInterval = 0.1f, ButtonText = "Repeat" }));
            p.Add(Trigger("Probe Cooldown", new TriggerSpec { Run = () => ProbeCooldownRuns++, CooldownSeconds = 3f }));
            p.Add(Trigger("Probe Text", new TriggerSpec { RunText = () => "probe says hi " + (++ProbeRuns) }));
            p.Add(Trigger("Probe Coroutine", new TriggerSpec { RunCoroutine = ProbeCo, ButtonText = "Start" }));
            p.Add(Trigger("Probe Throw", new TriggerSpec { Run = () => { ProbeThrows++; throw new InvalidOperationException("probe failure " + ProbeThrows); } }));
            p.Add(new EntryDef(EntryKind.Header, "Numbers and choices"));
            p.Add(new EntryDef(EntryKind.Int, "Probe Int") { ValueType = typeof(int), Get = () => ProbeInt, Set = v => ProbeInt = (int)v,
                Number = new NumberSpec { Integer = true, Min = 0, Max = 10, Format = "0" } });
            p.Add(new EntryDef(EntryKind.Float, "Probe Float") { ValueType = typeof(float), Get = () => ProbeFloat, Set = v => ProbeFloat = (float)v,
                Number = new NumberSpec { Min = 0, Max = 2, Step = 0.1, Format = "0.00", Unit = "x" } });
            p.Add(new EntryDef(EntryKind.Choice, "Probe Choice") { ValueType = typeof(int),
                Choice = new ChoiceSpec { Options = () => new[] { "Easy", "Normal", "Hard" }, GetIndex = () => ProbeChoice, SetIndex = i => ProbeChoice = i } });
            p.Add(new EntryDef(EntryKind.Choice, "Probe Enum") { ValueType = typeof(KeyboardLayout), Get = () => ProbeEnum, Set = v => ProbeEnum = (KeyboardLayout)v });
            p.Add(new EntryDef(EntryKind.Header, "Status"));
            p.Add(new EntryDef(EntryKind.Status, "Probe Status") { Status = new StatusSpec { Value = () => "<b>frame</b> " + Time.frameCount } });
            p.Add(new EntryDef(EntryKind.Progress, "Probe Progress") { Status = new StatusSpec { Value01 = () => (Time.unscaledTime % 5f) / 5f } });
            p.Add(new EntryDef(EntryKind.Indicator, "Probe Indicator") { Status = new StatusSpec { Level = () => (StatusLevel)(1 + (int)(Time.unscaledTime / 2f) % 4), Value = () => "cycling" } });
            p.Add(new EntryDef(EntryKind.ReadOnlyValue, "Probe ReadOnly") { Get = () => 42 });
            p.Add(new EntryDef(EntryKind.Separator, ""));
            p.Add(new EntryDef(EntryKind.Spacer, "") { Layout = new LayoutSpec { HeightMm = 12f } });
            p.Add(new EntryDef(EntryKind.SubPage, "Probe Sub") { Layout = new LayoutSpec { PageId = "sub" }, Tooltip = "Opens a sub page." });
            var list = new EntryDef(EntryKind.List, "Probe List") { List = new ListSpec { Items = () => Enumerable.Range(1, 5).Select(i => "Item " + i), Describe = o => (string)o } };
            list.List.Actions.Add(new ListActionDef { Label = "Ping", Run = o => ListActionRuns++, Tooltip = "Counts a ping." });
            list.List.Actions.Add(new ListActionDef { Label = "Host Thing", Run = o => ListActionRuns += 100, Flags = EntryFlags.MasterOnly });
            p.Add(list);
            p.Add(new EntryDef(EntryKind.Text, "Probe Text Block") { Layout = new LayoutSpec { RichText = "text block (WP3 widget)" } });
            p.Add(new EntryDef(EntryKind.Unknown, "Probe Future") { UnknownKind = "gizmo" });
            return p;
        }

        private static IEnumerator ProbeCo()
        {
            yield return new WaitForSecondsRealtime(1f);
            ProbeCoDone++;
        }

        private static PageDef GatesPage()
        {
            var p = new PageDef("gates", "Gates") { Description = "Flag gates and EnabledWhen/When. HOST/MP/SP badges, greyed rows show the reason in the footer." };
            p.Add(Trigger("Gate Host", new TriggerSpec { Run = () => ProbeRuns++ }).With(e => e.Flags = EntryFlags.MasterOnly));
            p.Add(Trigger("Gate MP", new TriggerSpec { Run = () => ProbeRuns++ }).With(e => e.Flags = EntryFlags.InRoomOnly));
            p.Add(Trigger("Gate SP", new TriggerSpec { Run = () => ProbeRuns++ }).With(e => e.Flags = EntryFlags.OfflineOnly));
            p.Add(Toggle("Gate Advanced", () => ProbeSwitch, v => ProbeSwitch = v).With(e => e.Flags = EntryFlags.Advanced));
            p.Add(new EntryDef(EntryKind.Int, "Gate ReadOnly") { ValueType = typeof(int), Get = () => ProbeInt, Set = v => ProbeInt = (int)v, Flags = EntryFlags.ReadOnly, Number = new NumberSpec { Integer = true } });
            p.Add(Trigger("Gate EnabledWhen", new TriggerSpec { Run = () => ProbeRuns++ }).With(e => { e.Enabled = () => ProbeAllowed; e.WhyNot = "Probe not allowed yet"; }));
            p.Add(Toggle("Gate Allowed", () => ProbeAllowed, v => ProbeAllowed = v).With(e => e.AddBadge(new BadgeDef("NEW"))));
            p.Add(Trigger("Gate When", new TriggerSpec { Run = () => ProbeRuns++ }).With(e => e.Visible = () => ProbeAllowed));
            return p;
        }

        private static PageDef RowsPage(int n)
        {
            var p = new PageDef("rows", "Rows")
            {
                Description = "A long page for virtualization and scrolling: " + n + " rows of mixed kinds. " +
                              "This description is deliberately long so it wraps over more than three lines and can be collapsed and expanded " +
                              "by clicking it. Only rows intersecting the viewport get views; views are pooled per widget kind.",
            };
            for (int i = 0; i < n; i++)
            {
                int k = i;
                switch (i % 10)
                {
                    case 0: p.Add(new EntryDef(EntryKind.Header, "Section " + (i / 10))); break;
                    case 1: case 4: case 7: p.Add(Toggle("Row " + i, () => RowBools[k], v => RowBools[k] = v)); break;
                    case 2: case 5: case 8:
                        p.Add(new EntryDef(EntryKind.Int, "Row " + i) { ValueType = typeof(int), Get = () => RowInts[k], Set = v => RowInts[k] = (int)v, Number = new NumberSpec { Integer = true, Min = 0, Max = 100, Format = "0" } });
                        break;
                    default: p.Add(Trigger("Row " + i, new TriggerSpec { Run = () => RowRuns++ })); break;
                }
            }
            return p;
        }

        private static EntryDef With(this EntryDef e, Action<EntryDef> a) { a(e); return e; }

        // ---- driving the panel ----

        private static GameObject FindInPanel(string name)
        {
            var p = P;
            if (p?.Root == null) return null;
            foreach (var t in p.Root.GetComponentsInChildren<Transform>(false)) if (t.name == name) return t.gameObject;
            return null;
        }

        public static string Reveal(string name)
        {
            var p = P;
            if (p == null || !H.IsOpen) return "err panel not open";
            if (FindInPanel(name) != null) return "ok visible " + name;
            return p.Reveal(name) ? "ok revealed " + name + " scroll=" + p.Scroll.ToString("0") : "err no row " + name;
        }

        public static string Hover(string name)
        {
            var es = EventSystem.current;
            if (string.IsNullOrEmpty(name) || name == "off")
            {
                Panel.TestHover = false;
                return "ok laser off the panel";
            }
            var go = FindInPanel(name);
            if (go == null) return "err not found: " + name;
            Panel.TestHover = true;
            if (es != null)
            {
                var ped = new PointerEventData(es) { pointerEnter = go };
                ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerEnterHandler);
                // the RowTag sits on the row root: enter reaches every ancestor like the real pointer
                for (var t = go.transform.parent; t != null && t != P.Root; t = t.parent) ExecuteEvents.Execute(t.gameObject, ped, ExecuteEvents.pointerEnterHandler);
            }
            return "ok hovering " + name + " footer='" + Theme.StripTags(P.FooterText) + "'";
        }

        public static string Hold(string name, bool down)
        {
            var go = FindInPanel(name);
            if (go == null) return "err not found: " + name;
            var es = EventSystem.current;
            if (es == null) return "err no EventSystem";
            var ped = new PointerEventData(es) { button = PointerEventData.InputButton.Left, pointerEnter = go, pointerPress = go, rawPointerPress = go };
            if (down)
            {
                ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerEnterHandler);
                ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);
                held = go;
                return "ok holding " + name;
            }
            ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerExitHandler);
            return "ok released " + name;
        }

        private static GameObject held;

        /// Releases the trigger on the object last held with Hold(name, true) and clicks it, wherever that view is now
        /// (the list may have moved under the laser meanwhile). Returns its current name and the footer.
        public static string ReleaseClickHeld()
        {
            var go = held;
            held = null;
            if (go == null) return "err nothing held";
            var es = EventSystem.current;
            if (es == null) return "err no EventSystem";
            var ped = new PointerEventData(es) { button = PointerEventData.InputButton.Left, pointerEnter = go, pointerPress = go, rawPointerPress = go, clickCount = 1 };
            ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerExitHandler);
            return "ok clicked " + go.name + " footer='" + Theme.StripTags(P != null ? P.FooterText : "") + "'";
        }

        public static string DumpRows(int max) => P != null ? "ok " + P.Dump(Math.Max(0, max)) : "err no panel";

        public static string ScrollState()
        {
            var p = P;
            if (p == null) return "err no panel";
            return "ok scroll=" + p.Scroll.ToString("0.#") + " max=" + p.MaxScroll.ToString("0") + " rows=" + p.RowCount + " views=" + p.ViewCount + " created=" + p.PoolCreated + " over=" + p.OverPanel;
        }

        public static string State()
        {
            var h = H;
            if (h == null) return "err no host";
            var nav = h.Nav;
            var gm = h.Gm;
            string im = gm.InteractMenu != null ? (gm.InteractMenu.gameObject.activeSelf ? "on" : "off") : "?";
            return "ok open=" + h.IsOpen + " menu=" + (nav.CurrentMenu?.Id ?? "-") + " page=" + (nav.CurrentPage?.Id ?? "-") +
                   " stack=" + string.Join(">", nav.Stack.Select(x => x.Id).ToArray()) + " openedGameMenu=" + h.OpenedGameMenu +
                   " gameMenu=" + gm.GameMenuOpen + " interactMenu=" + im + " devRig=" + gm.IsDevRig + " hidden=" + gm.HiddenCount +
                   " boardsClosed=" + LeaderboardCloser.LastClosed + " opens=" + h.Opens + " closes=" + h.Closes + " lastClose=" + h.LastCloseReason +
                   " injections=" + h.Injector.Injections + " clicks=" + Feedback.Clicks + " executions=" + UI.Widgets.TriggerWidget.Executions;
        }

        public static string Mem()
        {
            long gc = GC.GetTotalMemory(false);
            long ws = 0, priv = 0;
            try { var pr = System.Diagnostics.Process.GetCurrentProcess(); ws = pr.WorkingSet64; priv = pr.PrivateMemorySize64; } catch { }
            long mono = 0;
            try { mono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong(); } catch { }
            return "ok gc=" + (gc >> 10) + "K mono=" + (mono >> 10) + "K ws=" + (ws >> 20) + "M priv=" + (priv >> 20) + "M views=" + (P != null ? P.ViewCount : -1) + " created=" + (P != null ? P.PoolCreated : -1);
        }

        public static string FocusLoss()
        {
            if (H == null) return "err no host";
            H.FocusLost();
            return "ok open=" + H.IsOpen;
        }
    }
}
#endif
