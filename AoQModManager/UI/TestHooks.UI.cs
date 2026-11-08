// AoQ Mod Manager v2: WP3 test hooks (test builds only). A local probe menu "wp3" with every WP3 widget, and hooks
// to inspect popups, marquee, sliders, text scroll areas, images and toasts from harness scripts:
//   call AoQModManager.TestHooks UiProbe            -> registers menu wp3 (tabs MM_Tab_Inputs / Values / Text)
//   call AoQModManager.TestHooks UiValues           -> every probe value on one line
//   call AoQModManager.TestHooks Popups             -> popup stack ("open=1 [Numpad:value=12.5 valid=1 ok=1 red=0]")
//   call AoQModManager.TestHooks Marquee <row>      -> marquee state/offset of a hovered row
//   call AoQModManager.TestHooks SetSlider <name> <0..1>
//   call AoQModManager.TestHooks HoverScroll <row> / TextScroll <row>
//   call AoQModManager.TestHooks ImageStats / Toast <text> / ToastState
#if AOQMM_TESTBUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI;
using AoQModManager.UI.Popups;
using AoQModManager.UI.Widgets;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager
{
    [Flags] public enum Wp3Flags { None = 0, Fire = 1, Water = 2, Earth = 4, Air = 8 }

    public static partial class TestHooks
    {
        public const string Wp3MenuId = "wp3";
        public static float UiSpeed = 10f, UiExact = 3f;
        public static int UiCount = 4, UiChoice = 1, UiBig, UiTableRuns, UiCaptures;
        public static string UiCallsign = "", UiText = "", UiSecret = "", UiKeyName = "", UiPad = "", UiList = "alpha,beta,gamma";
        public static Wp3Flags UiFlags = Wp3Flags.Fire;
        public static Color UiColor = new Color(1f, 0.5f, 0f, 1f);
        public static Vector3 UiVec = Vector3.zero;
        public static Vector2 UiVec2 = new Vector2(1f, 1f);
        public static KeyCode UiKey = KeyCode.F7;
        public static KeyboardShortcut UiShortcut = new KeyboardShortcut(KeyCode.G, KeyCode.LeftControl);
        public static bool UiBool;
        private static readonly int[] scores = { 30, 5, 120, 42, 7 };
        private static readonly string[] players = { "Eren", "Mikasa", "Armin", "Levi", "Hange" };
        private static Texture2D probeTex;

        private static GameObject FindUi(string name)
        {
            var p = MenuHost_P();
            if (p?.Root == null || string.IsNullOrEmpty(name)) return null;
            foreach (var t in p.Root.GetComponentsInChildren<Transform>(false)) if (t.name == name) return t.gameObject;
            return null;
        }

        private static Panel MenuHost_P() => Host.MenuHost.Instance != null ? Host.MenuHost.Instance.Panel : null;

        private static EntryDef V(EntryKind k, string label, Type t, Func<object> get, Action<object> set) =>
            new EntryDef(k, label) { ValueType = t, Get = get, Set = set, Origin = EntryOrigin.Builtin, OwnerName = "WP3 probe" };

        public static string UiProbe()
        {
            try
            {
                var m = new MenuDef(Wp3MenuId, "WP3 Probe") { Origin = EntryOrigin.Builtin, Description = "Every WP3 widget and popup." };
                m.AddPage(InputsPage());
                m.AddPage(ValuesPage());
                m.AddPage(TextPage());
                MenuRegistry.Register(m);
                return "ok wp3 probe menu with " + m.Pages.Count + " pages";
            }
            catch (Exception e) { return "err " + e; }
        }

        private static PageDef InputsPage()
        {
            var p = new PageDef("inputs", "Inputs") { Description = "Numbers, text and choices." };
            var speed = V(EntryKind.Float, "Speed", typeof(float), () => UiSpeed, v => UiSpeed = (float)v);
            speed.Number = new NumberSpec { Min = 1, Max = 40, Step = 0.5, Format = "0.0", Unit = "m/s" };
            p.Add(speed);
            var exact = V(EntryKind.Float, "Exact", typeof(float), () => UiExact, v => UiExact = (float)v);
            exact.Number = new NumberSpec { Min = 0, Max = 20, Format = "0.##", Inputs = NumberInput.Stepper | NumberInput.Numpad };
            p.Add(exact);
            var count = V(EntryKind.Int, "Count", typeof(int), () => UiCount, v => UiCount = (int)v);
            count.Number = new NumberSpec { Integer = true, Min = 0, Max = 10, Format = "0" };
            p.Add(count);
            var log = V(EntryKind.Float, "Log scale", typeof(float), () => UiSpeed, v => UiSpeed = (float)v);
            log.Number = new NumberSpec { Min = 1, Max = 40, Format = "0.0", LogScale = true };
            log.Id = "LogScale";
            p.Add(log);
            var cs = V(EntryKind.TextField, "Callsign", typeof(string), () => UiCallsign, v => UiCallsign = (string)v);
            cs.Text = new TextSpec { MaxLength = 12, Presets = new[] { "SCOUT", "ACE", "TITAN" }, Layout = KeyboardLayout.Name,
                Validate = s => (s ?? "").ToUpperInvariant().Contains("BAD") ? "BAD is not allowed" : null };
            p.Add(cs);
            var tx = V(EntryKind.TextField, "Free text", typeof(string), () => UiText, v => UiText = (string)v);
            tx.Text = new TextSpec { Layout = KeyboardLayout.Full };
            tx.Id = "FreeText";
            p.Add(tx);
            var sec = V(EntryKind.TextField, "Secret", typeof(string), () => UiSecret, v => UiSecret = (string)v);
            sec.Text = new TextSpec { Password = true };
            p.Add(sec);
            var diff = new EntryDef(EntryKind.Choice, "Difficulty") { Origin = EntryOrigin.Builtin };
            diff.Choice = new ChoiceSpec { Options = () => new[] { "Easy", "Normal", "Hard", "Very Hard" }, GetIndex = () => UiChoice, SetIndex = i => UiChoice = i, Inputs = ChoiceInput.Dropdown };
            p.Add(diff);
            var bigOpts = Enumerable.Range(1, 30).Select(i => "Opt-" + i).ToArray();
            var big = new EntryDef(EntryKind.Choice, "Big list") { Origin = EntryOrigin.Builtin };
            big.Choice = new ChoiceSpec { Options = () => bigOpts, GetIndex = () => UiBig, SetIndex = i => UiBig = i, Inputs = ChoiceInput.Cycle | ChoiceInput.Dropdown };
            big.Id = "BigList";
            p.Add(big);
            p.Add(V(EntryKind.Flags, "Elements", typeof(Wp3Flags), () => UiFlags, v => UiFlags = (Wp3Flags)Enum.ToObject(typeof(Wp3Flags), v)));
            return p;
        }

        private static PageDef ValuesPage()
        {
            var p = new PageDef("values", "Values");
            var col = V(EntryKind.Color, "Tint", typeof(Color), () => UiColor, v => UiColor = (Color)v);
            col.Color = new ColorSpec { Alpha = true, Swatches = new[] { new Color(1f, 0f, 1f, 1f) } };
            p.Add(col);
            var vec = V(EntryKind.Vector, "Offset", typeof(Vector3), () => UiVec, v => UiVec = (Vector3)v);
            vec.Vector = new VectorSpec { Dimensions = 3, Step = 0.5f, Min = new Vector4(-5, -5, -5, 0), Max = new Vector4(5, 5, 5, 0),
                CaptureLabel = "Use 1,2,3", Capture = () => { UiCaptures++; return new Vector3(1f, 2f, 3f); } };
            p.Add(vec);
            var v2 = V(EntryKind.Vector, "Size", typeof(Vector2), () => UiVec2, v => UiVec2 = (Vector2)v);
            v2.Vector = new VectorSpec { Dimensions = 2, Step = 0.25f };
            p.Add(v2);
            p.Add(V(EntryKind.KeyBind, "Hotkey", typeof(KeyCode), () => UiKey, v => UiKey = KeyBindWidget.ToKey(v)).With(e => e.KeyBind = new KeyBindSpec()));
            p.Add(V(EntryKind.KeyBind, "Combo", typeof(KeyboardShortcut), () => UiShortcut, v => UiShortcut = v is KeyboardShortcut k ? k : new KeyboardShortcut(KeyBindWidget.ToKey(v)))
                .With(e => e.KeyBind = new KeyBindSpec { Kind = KeyBindKind.KeyboardShortcut }));
            p.Add(V(EntryKind.KeyBindName, "Hotkey name", typeof(string), () => UiKeyName, v => UiKeyName = (string)v).With(e => e.Id = "HotkeyName"));
            p.Add(V(EntryKind.ControllerBind, "Pad", typeof(string), () => UiPad, v => UiPad = (string)v));
            p.Add(V(EntryKind.StringList, "Names", typeof(string), () => UiList, v => UiList = (string)v).With(e => e.Text = new TextSpec { Separator = ',' }));
            var tbl = new EntryDef(EntryKind.Table, "Scores") { Origin = EntryOrigin.Builtin };
            tbl.Table = new TableSpec
            {
                Columns = new[] { "Player", "Score" },
                Items = () => Enumerable.Range(0, players.Length).Cast<object>().ToList(),
                Cells = o => new[] { players[(int)o], scores[(int)o].ToString() },
                Sortable = true,
            };
            tbl.Table.RowActions.Add(new ListActionDef { Label = "Bump", Run = o => { scores[(int)o] += 100; UiTableRuns++; } });
            p.Add(tbl);
            return p;
        }

        private static PageDef TextPage()
        {
            var p = new PageDef("text", "Text");
            p.Add(V(EntryKind.Toggle, "This toggle has a very long label that cannot fit into the row and scrolls while the laser is on it",
                typeof(bool), () => UiBool, v => UiBool = (bool)v).With(e => { e.Toggle = new ToggleSpec(); e.Id = "LongToggle"; }));
            p.Add(new EntryDef(EntryKind.Text, "Grow") { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText =
                "<b>Text block</b> that grows with its content. It wraps over several lines because it is long enough to need more than one line in the content well of the panel." } });
            var lines = string.Join("\n", Enumerable.Range(1, 16).Select(i => "Scroll line " + i + (i == 1 ? " (top)" : i == 16 ? " (bottom)" : "")).ToArray());
            p.Add(new EntryDef(EntryKind.Text, "Scroller") { Id = "Scroller", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = lines, MaxLines = 3 } });
            var info = new EntryDef(EntryKind.Trigger, "Has info") { Id = "HasInfo", Origin = EntryOrigin.Builtin,
                Info = "<b>Info popup</b>\n" + string.Join("\n", Enumerable.Range(1, 40).Select(i => "Info line " + i).ToArray()),
                Trigger = new TriggerSpec { Run = () => { } } };
            p.Add(info);
            var conf = new EntryDef(EntryKind.Trigger, "Confirm me") { Id = "ConfirmMe", Origin = EntryOrigin.Builtin,
                Trigger = new TriggerSpec { Run = () => UiTableRuns += 1000, Confirm = true, ConfirmPrompt = "Really run <b>Confirm me</b>?" } };
            p.Add(conf);
            p.Add(new EntryDef(EntryKind.Link, "Docs") { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Url = "https://example.com/docs" } });
            p.Add(new EntryDef(EntryKind.Link, "Bad link") { Id = "BadLink", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Url = "http://example.com/" } });
            string probeDir = Path.Combine(BepInEx.Paths.PluginPath, "_MMProbe");
            p.Add(new EntryDef(EntryKind.Image, "File image") { Id = "FileImg", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Image = ImageRef.File("probe.png", probeDir), Caption = "File image (aspect)" } });
            var probeAsm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "_MMProbe");
            p.Add(new EntryDef(EntryKind.Image, "Resource image") { Id = "ResImg", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Image = ImageRef.Resource("probe.png", probeAsm), HeightMm = 40f, Caption = "Resource image" } });
            p.Add(new EntryDef(EntryKind.Image, "Texture image") { Id = "TexImg", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Image = ImageRef.FromTexture(ProbeTexture()), HeightMm = 30f, Caption = "Texture image" } });
            p.Add(new EntryDef(EntryKind.Image, "Missing image") { Id = "MissingImg", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Image = ImageRef.File("missing.png", probeDir), HeightMm = 30f, Caption = "Missing image" } });
            return p;
        }

        private static Texture2D ProbeTexture()
        {
            if (probeTex != null) return probeTex;
            probeTex = new Texture2D(64, 16, TextureFormat.RGBA32, false) { name = "wp3-gradient" };
            for (int x = 0; x < 64; x++) for (int y = 0; y < 16; y++) probeTex.SetPixel(x, y, Color.HSVToRGB(x / 64f, 0.8f, 0.9f));
            probeTex.Apply();
            return probeTex;
        }

        public static string UiValues()
            => "speed=" + UiSpeed.ToString("0.###") + " exact=" + UiExact.ToString("0.###") + " count=" + UiCount + " callsign='" + UiCallsign + "' text='" + UiText
               + "' secret=" + UiSecret.Length + " choice=" + UiChoice + " big=" + UiBig + " flags=" + UiFlags + " color=#" + ColorUtility.ToHtmlStringRGBA(UiColor)
               + " vec=" + UiVec.ToString("0.##") + " vec2=" + UiVec2.ToString("0.##") + " key=" + UiKey + " combo=" + UiShortcut + " keyname='" + UiKeyName
               + "' pad='" + UiPad + "' list='" + UiList + "' scores=" + string.Join(",", scores.Select(s => s.ToString()).ToArray()) + " tableRuns=" + UiTableRuns
               + " captures=" + UiCaptures + " bool=" + UiBool;

        public static string Popups() => PopupHost.Instance != null ? "ok " + PopupHost.Instance.Describe() : "err no popup host";

        public static string PopupCloseTop()
        {
            if (PopupHost.Instance == null) return "err no popup host";
            PopupHost.Instance.CloseTop();
            return "ok " + PopupHost.Instance.Describe();
        }

        public static string Marquee(string name)
        {
            var go = FindUi(name);
            var m = go != null ? go.GetComponent<MarqueeHover>() : MarqueeHover.Last;
            if (m == null) return "err no marquee on " + name;
            return "ok running=" + (m.Running ? 1 : 0) + " offset=" + m.Offset.ToString("0.0") + " t=" + Time.unscaledTime.ToString("0.00");
        }

        public static string SetSlider(string name, float f)
        {
            var go = FindUi(name);
            var s = go != null ? go.GetComponent<MmSlider>() : null;
            if (s == null) return "err no slider " + name;
            if (!s.Interactable) return "err slider not interactable";
            s.SetFromUser(Mathf.Clamp01(f), false);
            s.SetFromUser(Mathf.Clamp01(f), true);
            return "ok " + name + " = " + s.Value01.ToString("0.###");
        }

        private static ScrollArea AreaOf(string row)
        {
            var go = FindUi(row);
            var h = go != null ? go.GetComponentInChildren<ScrollHover>(false) : null;
            return h != null ? h.Area : null;
        }

        public static string HoverScroll(string row)
        {
            var a = AreaOf(row);
            if (a == null) return "err no scroll area in " + row;
            TextFx.Hovered = a;
            Panel.TestHover = true;
            return "ok hovering text of " + row + " max=" + a.Max.ToString("0");
        }

        public static string TextScroll(string row)
        {
            var a = AreaOf(row);
            var p = MenuHost_P();
            if (a == null) return "err no scroll area in " + row;
            return "ok scroll=" + a.Scroll.ToString("0.0") + " max=" + a.Max.ToString("0.0") + " panelScroll=" + (p != null ? p.Scroll.ToString("0.0") : "-");
        }

        public static string ImageStats() => "ok " + Images.Stats();

        public static string Toast(string text)
        {
            if (ServiceHub.Popups == null) return "err no popups";
            ServiceHub.Popups.Toast(text, ToastKind.Success, 6f);
            return "ok";
        }

        public static string ToastState()
        {
            var t = PopupHost.Instance?.Toasts;
            if (t == null) return "err no toasts";
            var head = GameObject.Find("AoQMM_Toasts");
            return "ok live=" + t.Live + " where=" + t.Where + " shown=" + t.Shown + " last='" + t.LastText + "' headCanvas=" + (head != null ? 1 : 0) + " " + t.HeadInfo;
        }

        /// Opens a confirm popup from "background" code (works with the panel closed: it waits until it opens).
        public static string BackgroundConfirm()
        {
            if (ServiceHub.Popups == null) return "err no popups";
            ServiceHub.Popups.Confirm("Background", "Shown when the Mod Manager opens.", () => UiTableRuns += 10000);
            return "ok " + PopupHost.Instance.Describe();
        }
    }
}
#endif
