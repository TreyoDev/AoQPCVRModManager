// WP4 probe: registers every ModMenuBridge entry type and modifier. Everything the harness checks is a public static
// (get _MMProbe.Plugin.<field>, call _MMProbe.Plugin <method>). Callbacks log "MMPROBE ..." lines.
using System;
using System.Collections;
using System.Collections.Generic;
using AoQMM;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace _MMProbe
{
    [BepInPlugin("zz.aoqmm.probe", "MM Probe", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        public enum Mode { Easy, Normal, Hard }
        [Flags] public enum Parts { None = 0, Head = 1, Arms = 2, Legs = 4 }
        public sealed class Row { public string Name; public int Score; public override string ToString() => Name; }

        // ConfigEntries
        public static ConfigEntry<bool> CfgBool, CfgButton, CfgFire;
        public static ConfigEntry<int> CfgInt;
        public static ConfigEntry<float> CfgFloat;
        public static ConfigEntry<Mode> CfgMode;
        public static ConfigEntry<Parts> CfgParts;
        public static ConfigEntry<string> CfgChoice, CfgText, CfgList, CfgKeyName, CfgPad, CfgHidden;
        public static ConfigEntry<Color> CfgColor;
        public static ConfigEntry<Vector3> CfgVec;
        public static ConfigEntry<KeyCode> CfgKey;
        public static ConfigEntry<KeyboardShortcut> CfgShortcut;
        public static ConfigEntry<double> CfgDouble;
        public static ConfigEntry<int> CfgRanged;

        // func-backed values
        public static bool FuncBool;
        public static int FuncInt = 3;
        public static float FuncFloat = 1.5f;
        public static Mode FuncMode = Mode.Normal;
        public static int FuncChoice;
        public static string FuncText = "hello";
        public static Color FuncColor = Color.red;
        public static Vector3 FuncVec = new Vector3(1, 2, 3);
        public static Vector2 FuncVec2 = new Vector2(4, 5);
        public static Vector3 CapturePos = new Vector3(7, 8, 9);
        public static int View;

        // counters
        public static int Clicks, TextRuns, CoRuns, CoDone, CfgButtonFires, FireFires, Repeats, Dangers, Changed, DynClicks;
        public static int ListActs, TableActs, MenuOpens, MenuCloses, EventsOpened, EventsClosed, Throws, LateTips, LateEntries;
        public static string LastList = "", LastOpenedId = "-";
        public static bool ShowHidden, Allow, ThrowInBuild;
        public static int Revision;
        public static readonly List<string> Items = new List<string> { "Alpha", "Bravo", "Charlie" };
        public static readonly List<Row> Rows = new List<Row> { new Row { Name = "Ann", Score = 3 }, new Row { Name = "Bob", Score = 9 } };

        // what the bridge itself reports (properties: `get _MMProbe.Plugin.Present`)
        public static bool Present => ModMenu.HostPresent;
        public static int HostApi => ModMenu.HostApiVersion;
        public static bool MenuOpen => ModMenu.IsOpen;
        public static string OpenId => ModMenu.OpenMenuId ?? "null";
        public static string AwakePresent = "?";

        private static PageBuilder latePage;
        private static Texture2D tex;
        internal static BepInEx.Logging.ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            CfgBool = Config.Bind("Settings", "ProbeBool", false, "A ConfigEntry bool.");
            CfgInt = Config.Bind("Settings", "ProbeInt", 5, "A ConfigEntry int.");
            CfgFloat = Config.Bind("Settings", "ProbeFloat", 2.5f, "A ConfigEntry float.");
            CfgMode = Config.Bind("Settings", "ProbeMode", Mode.Easy, "A ConfigEntry enum.");
            CfgParts = Config.Bind("Settings", "ProbeParts", Parts.Head, "A ConfigEntry [Flags] enum.");
            CfgChoice = Config.Bind("Settings", "ProbeChoice", "Red", "A ConfigEntry string choice.");
            CfgText = Config.Bind("Settings", "ProbeText", "SCOUT", "A ConfigEntry string.");
            CfgList = Config.Bind("Settings", "ProbeList", "a,b,c", "A ConfigEntry string list.");
            CfgKeyName = Config.Bind("Settings", "ProbeKey", "F9", "A KeyCode name (empty = off).");
            CfgPad = Config.Bind("Settings", "ProbePad", "LTouch:One", "A controller button.");
            CfgColor = Config.Bind("Visual", "ProbeColor", new Color(0.3f, 0.8f, 1f, 1f), "A ConfigEntry Color.");
            CfgVec = Config.Bind("Visual", "ProbeVec", new Vector3(0, 1, 0), "A ConfigEntry Vector3.");
            CfgKey = Config.Bind("Settings", "ProbeKeyCode", KeyCode.F10, "A ConfigEntry KeyCode.");
            CfgShortcut = Config.Bind("Settings", "ProbeShortcut", new KeyboardShortcut(KeyCode.G, KeyCode.LeftControl), "A KeyboardShortcut.");
            CfgDouble = Config.Bind("Settings", "ProbeDouble", 0.25, "A ConfigEntry double for Setting().");
            CfgRanged = Config.Bind("Settings", "ProbeRanged", 4, new ConfigDescription("Ranged int for Setting().", new AcceptableValueRange<int>(0, 10)));
            CfgHidden = Config.Bind("Settings", "ProbeHidden", "x", "Hidden from auto config.");
            CfgButton = Config.Bind("Actions", "ProbeButton", false, "A button: bool-as-button.");
            CfgButton.Value = false;
            CfgButton.SettingChanged += (_, __) => { if (!CfgButton.Value) return; CfgButton.Value = false; CfgButtonFires++; Log.LogInfo("MMPROBE cfg button"); };
            CfgFire = Config.Bind("Misc", "Fire", false, "Explicit AsButton.");
            CfgFire.Value = false;
            CfgFire.SettingChanged += (_, __) => { if (!CfgFire.Value) return; CfgFire.Value = false; FireFires++; };

            AwakePresent = ModMenu.HostPresent ? "yes" : "no";
            tex = new Texture2D(4, 4) { name = "MMProbeTex" };
            try { Register(); }
            catch (Exception e) { Log.LogError("MMPROBE register failed: " + e); }
            Log.LogInfo("MMPROBE registered (host present at Awake: " + AwakePresent + ")");
        }

        private static IEnumerator SlowJob()
        {
            CoRuns++;
            yield return null;
            yield return new WaitForSecondsRealtime(0.2f);
            CoDone++;
        }

        private static IEnumerator BadJob()
        {
            yield return null;
            throw new InvalidOperationException("probe coroutine failure");
        }

        private static void Register()
        {
            ModMenu.Events(id => { EventsOpened++; LastOpenedId = id ?? "home"; }, () => EventsClosed++);
            ModMenu.AsButton(CfgFire);
            ModMenu.HideInAutoConfig(CfgHidden);

            var menu = ModMenu.Menu("mmprobe", "MM Probe")
                .Description("<b>MM Probe</b>: every entry type.")
                .Icon(ImageRef.Resource("_MMProbe.probe.png"))
                .Shortcut("Probe", 50)
                .Hotkey("F4")
                .NamePrefix("MMP_")
                .Status(() => "PROBE " + Revision)
                .ViewSwitch(new[] { "Basic", "Extra" }, () => View, v => View = v)
                .OnOpen(() => MenuOpens++)
                .OnClose(() => MenuCloses++);
            if (ModMenu.Menu("mmprobe", "ignored") != menu) Log.LogError("MMPROBE Menu() returned a different builder");

            menu.Page("basic", "Basic")
                .Description("Toggles, triggers, numbers, text.")
                .HeaderImage(ImageRef.File("probe.png"), 30f)
                .Header("Basics")
                .Toggle("Cfg toggle", CfgBool)
                .Toggle("Func toggle", () => FuncBool, v => FuncBool = v).Style(ToggleStyle.Checkbox)
                .Trigger("Click me", () => { Clicks++; Log.LogInfo("MMPROBE click"); }, "Go")
                    .Tip("Counts clicks").Info("<i>Long</i> help").Icon(ImageRef.File("probe.png")).Badge("NEW", Color.green)
                .Trigger("Say hi", () => { TextRuns++; return "hi #" + TextRuns; })
                .Trigger("Slow job", (Func<IEnumerator>)SlowJob, "Start")
                .Trigger("Cfg button", CfgButton, "Fire").Confirm("Sure?")
                .Trigger("Inline confirm", () => Clicks++).Confirm()
                .Trigger("Repeat", () => Repeats++).HoldToRepeat(0.3f, 0.05f)
                .Trigger("Danger", () => Dangers++).HoldToActivate(1.5f).Cooldown(2f).MasterOnly()
                .Int("Cfg int", CfgInt, 0, 10)
                .Int("Func int", () => FuncInt, v => FuncInt = v, 1, 9, 2).Inputs(NumberInput.Stepper | NumberInput.Numpad).Unit("pcs")
                .Float("Cfg float", CfgFloat, 0f, 5f, 0.5f, "0.0").StepChoices(0.1f, 1f, 10f)
                .Float("Func float", () => FuncFloat, v => FuncFloat = v, 0.01f, 100f).LogScale().Inputs(NumberInput.Slider)
                .Separator().Id("MMP_Sep")
                .Spacer(10f).Id("MMP_Spacer")
                .Text("Static <b>rich</b> text that wraps.", 3).Id("MMP_Text1")
                .Text(() => "Dynamic text rev " + Revision).Id("MMP_Text2");

            menu.Page("choices", "Choices")
                .Enum("Cfg enum", CfgMode)
                .Enum("Func enum", () => FuncMode, v => FuncMode = v).Inputs(ChoiceInput.Dropdown)
                .Enum("Cfg flags", CfgParts)
                .Choice("Cfg choice", new[] { "Red", "Green", "Blue" }, CfgChoice)
                .Choice("Func choice", new[] { "One", "Two", "Three" }, () => FuncChoice, v => FuncChoice = v).OptionText(i => "#" + (i + 1))
                .TextField("Cfg text", CfgText).MaxLength(12).Presets("SCOUT", "ACE").Layout(KeyboardLayout.Name)
                .TextField("Func text", () => FuncText, v => FuncText = v).Validate(s => s.Length < 3 ? "too short" : null).Password()
                .StringList("Cfg list", CfgList, ';');

            menu.Page("more", "More")
                .Color("Cfg color", CfgColor).Swatches(Color.white, Color.cyan)
                .Color("Func color", () => FuncColor, v => FuncColor = v, true)
                .Vector("Cfg vec", CfgVec, 0.5f).Range(new Vector3(-5, -5, -5), new Vector3(5, 5, 5)).Capture("Use mine", () => CapturePos)
                .Vector("Func vec", () => FuncVec, v => FuncVec = v)
                .Vector2("Func vec2", () => FuncVec2, v => FuncVec2 = v, 0.25f)
                .KeyBind("Cfg keycode", CfgKey)
                .KeyBind("Cfg shortcut", CfgShortcut)
                .KeyBindName("Cfg key name", CfgKeyName)
                .ControllerBind("Cfg pad", CfgPad)
                .Setting(CfgDouble)
                .Setting(CfgRanged, "Ranged setting")
                .Setting(CfgFire, "Fire setting")
                .Status("Status", () => "rev " + Revision, 0.5f)
                .Progress("Progress", () => 0.4f, () => "40%")
                .Indicator("Indicator", () => StatusLevel.Warn, () => "careful")
                .Image(ImageRef.File("probe.png"), 40f, "File image")
                .Image(ImageRef.Resource("_MMProbe.probe.png"), 0f, "Resource image")
                .Image(ImageRef.Texture(tex), 20f, "Texture image")
                .Image(ImageRef.File("missing.png"), 20f, "Missing image")
                .Link("Docs", "https://example.invalid/docs")
                .Link("Bad link", "http://example.invalid/")
                .SubPage("Go deeper", "deep");

            menu.Page("deep", "Deep").Text("A sub page.");

            menu.Page("lists", "Lists")
                .List("Items", () => Items, s => s.ToUpperInvariant())
                    .Action("Pick", s => { ListActs++; LastList = s; })
                    .Action("Only B", s => { ListActs++; LastList = "B:" + s; }, EntryFlags.None, s => s.StartsWith("B"), "Bravo only")
                    .Action("Host act", s => ListActs++, EntryFlags.MasterOnly)
                    .ItemIcon(s => ImageRef.File("probe.png"))
                    .MaxItems(50)
                    .End()
                .Tip("list tip")
                .Table("Scores", new[] { "Name", "Score" }, () => Rows, r => new[] { r.Name, r.Score.ToString() })
                    .RowAction("Bump", r => { r.Score++; TableActs++; })
                    .Sortable()
                    .MaxRows(20)
                    .End();

            menu.Page("gates", "Gates", EntryFlags.Advanced)
                .Toggle("Private one", () => FuncBool, v => FuncBool = v).Private()
                .Toggle("Advanced one", () => FuncBool, v => FuncBool = v).Advanced()
                .Trigger("MP only", () => Clicks++).InRoomOnly()
                .Trigger("SP only", () => Clicks++).OfflineOnly()
                .Toggle("Read only", () => FuncBool, v => FuncBool = v).Flags(EntryFlags.ReadOnly)
                .Toggle("Hidden unless", () => FuncBool, v => FuncBool = v).When(() => ShowHidden)
                .Trigger("Greyed", () => Clicks++).EnabledWhen(() => Allow, "Because the probe says so")
                .Toggle("Stable", () => FuncBool, v => FuncBool = v).Id("MMP_StableName").OnChanged(() => Changed++)
                .Status("No setter status", () => "ro");

            menu.Page("errors", "Errors")
                .Trigger("Throw", (Action)(() => { Throws++; throw new InvalidOperationException("probe failure"); }))
                .Status("Bad status", () => { throw new Exception("status failure"); })
                .Toggle("Bad setter", () => false, v => { throw new ArgumentException("setter failure"); })
                .Trigger("Bad coroutine", (Func<IEnumerator>)BadJob)
                .Raw("fancy99", "Future widget", new Dictionary<string, object> { { "api", 99 }, { "fancy", true } });

            latePage = menu.Page("late", "Late").Toggle("Late target", () => FuncBool, v => FuncBool = v);

            // a second menu whose structure depends on runtime state
            ModMenu.Menu("mmprobe.dyn", "MM Probe Dyn")
                .HideAutoConfig()
                .DynamicPages(() => Revision, m =>
                {
                    if (ThrowInBuild) throw new InvalidOperationException("probe build failure");
                    int n = Revision % 3 + 1;
                    for (int i = 0; i < n; i++)
                        m.Page("p" + i, "Dyn " + i)
                            .Status("Rev", () => Revision.ToString())
                            .Trigger("Dyn click", () => DynClicks++).Tip("rev " + Revision);
                });
        }

        // ---- harness entry points
        public static string Bump() { Revision++; return "rev=" + Revision; }
        public static string BumpMany(int n) { for (int i = 0; i < n; i++) Revision++; return "rev=" + Revision; }
        public static string LateTip() { LateTips++; latePage.Tip("late tip " + LateTips).Private(); return "ok"; }
        public static string LateEntry() { LateEntries++; latePage.Trigger("Late " + LateEntries, () => Clicks++); return "ok"; }
        public static string OpenMenu() { ModMenu.Open("mmprobe", "choices"); return "ok"; }
        public static string CloseMenu() { ModMenu.Close(); return "ok"; }
        public static string DoToast() { ModMenu.Toast("probe toast", ToastKind.Success, 2f); return "ok"; }
        public static string DoRefresh() { ModMenu.Refresh(); return "ok"; }
    }
}
