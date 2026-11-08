// AoQ Mod Manager v2 menu API (ModMenuBridge.cs, API family 1). Copy THIS ONE FILE into your mod project.
//
//     var menu = ModMenu.Menu("treyo.flytweaks", "Fly Tweaks").Description("Glide or hover.");
//     menu.Page("main", "Flying")
//         .Toggle("Enabled", enabled)
//         .Float("Speed", speed, 1f, 40f, 0.5f, "0.0").Unit("m/s")
//         .Trigger("Reset everything", () => ResetAll(), "Reset").Confirm("Reset every setting?");
//
// Rules:
// - Everything is `internal` in namespace AoQMM, so every mod has its own private copy and no type is shared between
//   mods. No reference to AoQModManager.dll and no BepInDependency are needed (a soft one is harmless).
// - Every call builds a plain Dictionary<string, object> message. Until the Mod Manager attaches (it finds this class
//   by reflection, in any load order) messages wait in this assembly's queue; then they are replayed and later calls
//   go straight through. Without the Mod Manager everything is a no-op: your mod must still work through its
//   ConfigEntries.
// - The Mod Manager keeps the dictionaries by reference and re-reads them, so modifiers applied after registration
//   (and later, e.g. a new tooltip) show up.
// - Call from the main thread (Awake is fine). Callbacks run on the main thread inside the manager's try/catch; the
//   first failure per entry is logged and shown in red in the footer. Getters run about 4x/s while visible: keep
//   them cheap (no disk I/O, no FindObjectsOfType), use `x != null` for Unity objects, never cache scene objects.
// - Nothing in this file throws into your code.
// - C# 7.3 compatible (the default for net46 SDK projects). Full reference: docs/API.md in the AoQ Mod Manager repo.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQMM
{
    /// <summary>Entry/page flags (combine with |). UI hints only: actions must still check their own preconditions.</summary>
    [Flags]
    internal enum EntryFlags
    {
        None = 0,
        /// <summary>HOST badge; greyed unless we are the room's master client (or offline).</summary>
        MasterOnly = 1,
        /// <summary>Retired: accepted for source/wire compatibility and ignored by the Mod Manager (no badge, never hidden).</summary>
        Private = 2,
        /// <summary>MP badge; greyed outside a multiplayer room.</summary>
        InRoomOnly = 4,
        /// <summary>SP badge; greyed inside a multiplayer room.</summary>
        OfflineOnly = 8,
        /// <summary>Hidden unless the user turns "Show advanced" on.</summary>
        Advanced = 16,
        /// <summary>Value shown, never editable.</summary>
        ReadOnly = 32,
    }

    [Flags] internal enum NumberInput { Auto = 0, Stepper = 1, Slider = 2, Numpad = 4 }
    [Flags] internal enum ChoiceInput { Auto = 0, Cycle = 1, Dropdown = 2 }
    internal enum ToggleStyle { Switch, Checkbox, OnOffButtons }
    internal enum KeyboardLayout { Full, Name, Numeric, Hex }
    internal enum StatusLevel { None, Ok, Warn, Error, Busy }
    internal enum ToastKind { Info, Success, Warning, Error }

    internal static class ModMenu
    {
        /// <summary>API family version of this file. Additive changes keep it; bumped only for breaking changes.</summary>
        internal const int ApiVersion = 1;

        private static readonly object gate = new object();
        private static List<Dictionary<string, object>> queue = new List<Dictionary<string, object>>();
        private static Func<object, object> host;
        private static int hostApi;
        private static int seq;
        private static int dynamicDepth;     // > 0 while the Mod Manager runs one of our DynamicPages builds
        private static readonly Dictionary<string, MenuBuilder> menus = new Dictionary<string, MenuBuilder>(StringComparer.Ordinal);
        private static readonly Dictionary<string, object> qIsOpen = new Dictionary<string, object>();
        private static readonly Dictionary<string, object> qOpenMenu = new Dictionary<string, object>();
        private static string ownerName, ownerLocation;

        /// <summary>True once the Mod Manager has attached to this assembly.</summary>
        internal static bool HostPresent { get { return host != null; } }

        /// <summary>The Mod Manager's API version (0 without it).</summary>
        internal static int HostApiVersion { get { return host != null ? hostApi : 0; } }

        /// <summary>Whether the Mod Manager panel is open (any page).</summary>
        internal static bool IsOpen { get { object r = Query(qIsOpen, "isOpen"); return r is bool && (bool)r; } }

        /// <summary>Id of the child menu shown right now; null when closed or on a Mod Manager home page.</summary>
        internal static string OpenMenuId { get { return Query(qOpenMenu, "openMenuId") as string; } }

        /// <summary>Your dedicated child menu. Call once per id; calling again returns the same builder.</summary>
        internal static MenuBuilder Menu(string id, string title)
        {
            if (string.IsNullOrEmpty(id)) id = OwnerName;
            MenuBuilder m;
            if (menus.TryGetValue(id, out m)) return m;
            m = new MenuBuilder(id, string.IsNullOrEmpty(title) ? id : title);
            menus[id] = m;
            return m;
        }

        /// <summary>Open the Mod Manager (null = its home), optionally on one of your menus/pages.</summary>
        internal static void Open(string menuId = null, string pageId = null)
        {
            var d = NewMessage("control");
            d["control"] = "open"; d["menu"] = menuId; d["page"] = pageId;
            Send(d, false);
        }

        internal static void Close()
        {
            var d = NewMessage("control");
            d["control"] = "close";
            Send(d, false);
        }

        /// <summary>A short message over the panel (or in the corner while it is closed).</summary>
        internal static void Toast(string text, ToastKind kind = ToastKind.Info, float seconds = 3f)
        {
            var d = NewMessage("control");
            d["control"] = "toast"; d["text"] = text ?? ""; d["kind"] = (int)kind; d["seconds"] = seconds;
            Send(d, false);
        }

        /// <summary>Re-read getters and check DynamicPages revisions now instead of at the next refresh.</summary>
        internal static void Refresh()
        {
            var d = NewMessage("control");
            d["control"] = "refresh";
            Send(d, false);
        }

        /// <summary>Called when the panel opens (with the shown child menu id, null = home) and when it closes.</summary>
        internal static void Events(Action<string> onOpened, Action onClosed)
        {
            var d = NewMessage("control");
            d["control"] = "events"; d["onOpened"] = onOpened; d["onClosed"] = onClosed;
            Send(d, true);
        }

        /// <summary>Auto config pages: show this bool as a trigger button (the mod resets it to false itself).</summary>
        internal static void AsButton(ConfigEntry<bool> entry)
        {
            if (entry == null) return;
            var d = NewMessage("control");
            d["control"] = "asButton"; d["entry"] = entry;
            Send(d, true);
        }

        /// <summary>Auto config pages: leave this entry out.</summary>
        internal static void HideInAutoConfig(ConfigEntryBase entry)
        {
            if (entry == null) return;
            var d = NewMessage("control");
            d["control"] = "hideInAutoConfig"; d["entry"] = entry;
            Send(d, true);
        }

        // ------------------------------------------------------------------ plumbing (not for mod code)

        internal static bool InDynamicBuild { get { return dynamicDepth > 0; } }

        internal static void RunDynamicBuild(MenuBuilder m, Action<MenuBuilder> build)
        {
            dynamicDepth++;
            try { build(m); }
            finally { dynamicDepth--; }
        }

        private static string OwnerName
        {
            get
            {
                if (ownerName == null)
                {
                    try
                    {
                        var a = typeof(ModMenu).Assembly;
                        ownerName = a.GetName().Name;
                        ownerLocation = a.Location ?? "";
                    }
                    catch { ownerName = "?"; ownerLocation = ""; }
                }
                return ownerName;
            }
        }

        internal static Dictionary<string, object> NewMessage(string op)
        {
            var d = new Dictionary<string, object>(16);
            d["api"] = ApiVersion;
            d["op"] = op;
            d["seq"] = System.Threading.Interlocked.Increment(ref seq);
            d["owner"] = OwnerName;
            d["location"] = ownerLocation;
            d["rev"] = 0;
            if (dynamicDepth > 0) d["dyn"] = true;
            return d;
        }

        /// <summary>Marks a sent dictionary as changed so the Mod Manager re-reads it.</summary>
        internal static void Touch(Dictionary<string, object> d)
        {
            if (d == null) return;
            object r;
            d.TryGetValue("rev", out r);
            d["rev"] = (r is int ? (int)r : 0) + 1;
        }

        /// <summary>Delivers a message; registrations (keep = true) wait in the queue until the Mod Manager attaches.</summary>
        internal static object Send(Dictionary<string, object> d, bool keep)
        {
            Func<object, object> h;
            lock (gate)
            {
                h = host;
                // dynamic build messages are never queued: the host only asks for a build while attached
                if (h == null && keep && dynamicDepth == 0 && queue != null) queue.Add(d);
            }
            if (h == null) return null;
            try { return h(d); }
            catch (Exception e) { WarnOnce("AoQMM.ModMenu: Mod Manager call failed: " + e.Message); return null; }
        }

        private static object Query(Dictionary<string, object> q, string what)
        {
            if (host == null) return null;
            q["api"] = ApiVersion; q["op"] = "query"; q["query"] = what; q["owner"] = OwnerName;
            return Send(q, false);
        }

        private static bool warned;
        private static void WarnOnce(string msg)
        {
            if (warned) return;
            warned = true;
            try { Debug.LogWarning(msg); } catch { }
        }

        // Called by the Mod Manager through reflection (name and signature are the contract). Replays the queue and
        // keeps the host for later calls. Returns the number of replayed messages.
        private static int __AoQMMAttach(Func<object, object> hostFn, int hostApiVersion)
        {
            List<Dictionary<string, object>> pending;
            lock (gate)
            {
                if (hostFn == null) return 0;
                host = hostFn;
                hostApi = hostApiVersion;
                pending = queue;
                queue = null;                     // attached: nothing is queued any more
            }
            if (pending == null) return 0;
            foreach (var d in pending)
            {
                try { hostFn(d); }
                catch (Exception e) { WarnOnce("AoQMM.ModMenu: replay failed: " + e.Message); }
            }
            return pending.Count;
        }
    }

    /// <summary>One child menu (a tab column of pages). Every method returns this builder.</summary>
    internal sealed class MenuBuilder
    {
        internal readonly string Id;
        internal readonly Dictionary<string, object> Wire;
        private readonly Dictionary<string, PageBuilder> pages = new Dictionary<string, PageBuilder>(StringComparer.Ordinal);

        internal MenuBuilder(string id, string title)
        {
            Id = id;
            Wire = ModMenu.NewMessage("menu");
            Wire["menu"] = id;
            Wire["title"] = title;
            ModMenu.Send(Wire, true);
        }

        private MenuBuilder Set(string key, object value)
        {
            Wire[key] = value;
            ModMenu.Touch(Wire);
            return this;
        }

        /// <summary>Landing text of the menu (rich text, scrolls).</summary>
        internal MenuBuilder Description(string richText) { return Set("description", richText); }
        /// <summary>Icon in the Mod Manager's tab column.</summary>
        internal MenuBuilder Icon(ImageRef icon) { return Set("icon", icon != null ? icon.Wire : null); }

        /// <summary>Retired: accepted for compatibility and ignored. The Mod Manager adds only its Mods button to the game
        /// menu; your menu opens from the Mods menu (its own tab), your hotkey or ModMenu.Open.</summary>
        internal MenuBuilder Shortcut(string buttonLabel = null, int order = 100)
        {
            Wire["shortcut"] = true; Wire["shortcutLabel"] = buttonLabel; Wire["shortcutOrder"] = order;
            ModMenu.Touch(Wire);
            return this;
        }

        /// <summary>Flat-screen key that opens this menu, a KeyCode name such as "F2"; "" = none. Call again to change.</summary>
        internal MenuBuilder Hotkey(string keyCodeName) { return Set("hotkey", keyCodeName ?? ""); }
        /// <summary>Prefix of this menu's GameObject names (default "MM_"), for test scripts.</summary>
        internal MenuBuilder NamePrefix(string prefix) { return Set("prefix", prefix); }
        /// <summary>Title bar status text while this menu is shown, e.g. "HOST 2/4".</summary>
        internal MenuBuilder Status(Func<string> titleBarText) { return Set("status", titleBarText); }

        /// <summary>Buttons above the tab column (e.g. "Pages" / "Mods"); get/set the selected index.</summary>
        internal MenuBuilder ViewSwitch(string[] views, Func<int> get, Action<int> set)
        {
            Wire["views"] = views; Wire["getView"] = get; Wire["setView"] = set;
            ModMenu.Touch(Wire);
            return this;
        }

        /// <summary>No "All settings" (auto config) tab for this mod.</summary>
        internal MenuBuilder HideAutoConfig() { return Set("hideAutoConfig", true); }

        internal MenuBuilder OnOpen(Action a) { return Set("onOpen", Combine(Wire, "onOpen", a)); }
        internal MenuBuilder OnClose(Action a) { return Set("onClose", Combine(Wire, "onClose", a)); }

        private static Action Combine(Dictionary<string, object> d, string key, Action a)
        {
            object o;
            d.TryGetValue(key, out o);
            return (Action)Delegate.Combine(o as Action, a);
        }

        /// <summary>A page (tab). Calling again with the same id returns the same page (outside DynamicPages).</summary>
        internal PageBuilder Page(string id, string title, EntryFlags flags = EntryFlags.None)
        {
            if (string.IsNullOrEmpty(id)) id = title ?? "page";
            if (ModMenu.InDynamicBuild) return new PageBuilder(this, id, title, flags);
            PageBuilder p;
            if (pages.TryGetValue(id, out p)) { p.Update(title, flags); return p; }
            p = new PageBuilder(this, id, title, flags);
            pages[id] = p;
            return p;
        }

        /// <summary>
        /// Rebuilds every page of this menu when revision() changes (checked about 4x/s while the menu is open, and
        /// once when the Mod Manager attaches). Pages from Page() and from earlier build calls are replaced.
        /// For menus whose structure depends on runtime state.
        /// </summary>
        internal MenuBuilder DynamicPages(Func<int> revision, Action<MenuBuilder> build)
        {
            if (build == null) return this;
            var self = this;
            Wire["dynRevision"] = revision;
            Wire["dynBuild"] = (Action)(() => ModMenu.RunDynamicBuild(self, build));
            ModMenu.Touch(Wire);
            return this;
        }
    }

    /// <summary>A page of rows. Every method returns this builder; modifiers apply to the last entry.</summary>
    internal sealed class PageBuilder
    {
        private readonly MenuBuilder menu;
        internal readonly string PageId;
        internal readonly Dictionary<string, object> Wire;
        private Dictionary<string, object> last;

        internal PageBuilder(MenuBuilder menu, string id, string title, EntryFlags flags)
        {
            this.menu = menu;
            PageId = id;
            Wire = ModMenu.NewMessage("page");
            Wire["menu"] = menu.Id;
            Wire["page"] = id;
            Wire["title"] = title ?? id;
            Wire["flags"] = (int)flags;
            ModMenu.Send(Wire, true);
        }

        internal void Update(string title, EntryFlags flags)
        {
            if (title != null) Wire["title"] = title;
            Wire["flags"] = (int)flags;
            ModMenu.Touch(Wire);
        }

        /// <summary>The dictionary of the last entry (advanced: bridge extensions, tests).</summary>
        internal Dictionary<string, object> LastWire { get { return last; } }

        private PageBuilder Entry(string kind, string label, params object[] kv)
        {
            var d = ModMenu.NewMessage("entry");
            d["menu"] = menu.Id;
            d["page"] = PageId;
            d["kind"] = kind;
            d["label"] = label ?? "";
            d["flags"] = 0;
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            last = d;
            ModMenu.Send(d, true);
            return this;
        }

        private PageBuilder Mod(string key, object value)
        {
            if (last == null) return this;
            last[key] = value;
            ModMenu.Touch(last);
            return this;
        }

        private PageBuilder SetPage(string key, object value)
        {
            Wire[key] = value;
            ModMenu.Touch(Wire);
            return this;
        }

        // ---------------------------------------------------------------- page level

        internal PageBuilder Description(string richText) { return SetPage("description", richText); }
        internal PageBuilder HeaderImage(ImageRef image, float heightMm = 60f)
        {
            Wire["headerImage"] = image != null ? image.Wire : null;
            Wire["headerImageHeight"] = heightMm;
            ModMenu.Touch(Wire);
            return this;
        }

        // ---------------------------------------------------------------- layout and text

        internal PageBuilder Header(string text) { return Entry("header", text); }
        internal PageBuilder Separator() { return Entry("separator", ""); }
        internal PageBuilder Spacer(float mm = 6f) { return Entry("spacer", "", "mm", mm); }
        /// <summary>Rich text that wraps. maxLines 0 = grow; &gt; 0 = scrolls in place after that many lines.</summary>
        internal PageBuilder Text(string richText, int maxLines = 0) { return Entry("text", "", "text", richText ?? "", "maxLines", maxLines); }
        internal PageBuilder Text(Func<string> richText, int maxLines = 0) { return Entry("text", "", "textGetter", richText, "maxLines", maxLines); }
        /// <summary>An image row; heightMm 0 = from the aspect ratio.</summary>
        internal PageBuilder Image(ImageRef image, float heightMm = 0f, string caption = null)
        {
            return Entry("image", caption ?? "", "image", image != null ? image.Wire : null, "height", heightMm, "caption", caption);
        }
        /// <summary>https only; opens the browser after a confirm popup.</summary>
        internal PageBuilder Link(string label, string url) { return Entry("link", label, "url", url); }
        /// <summary>Opens another page of this menu on top of this one (that page is then not shown as a tab).</summary>
        internal PageBuilder SubPage(string label, string pageId) { return Entry("subpage", label, "target", pageId); }

        // ---------------------------------------------------------------- live status

        internal PageBuilder Status(string label, Func<string> value, float refreshSeconds = 0.25f)
        {
            return Entry("status", label, "value", value, "refresh", refreshSeconds);
        }
        internal PageBuilder Progress(string label, Func<float> value01, Func<string> text = null)
        {
            return Entry("progress", label, "value01", value01, "text", text);
        }
        internal PageBuilder Indicator(string label, Func<StatusLevel> level, Func<string> text = null)
        {
            Func<int> lv = null;
            if (level != null) lv = () => (int)level();
            return Entry("indicator", label, "level", lv, "text", text);
        }

        // ---------------------------------------------------------------- bool

        internal PageBuilder Toggle(string label, ConfigEntry<bool> entry) { return Entry("toggle", label, "entry", entry); }
        internal PageBuilder Toggle(string label, Func<bool> get, Action<bool> set) { return Entry("toggle", label, "get", get, "set", set); }
        internal PageBuilder Style(ToggleStyle style) { return Mod("style", (int)style); }

        // ---------------------------------------------------------------- triggers

        internal PageBuilder Trigger(string label, Action run, string buttonText = "Run") { return Entry("trigger", label, "run", run, "button", buttonText); }
        /// <summary>The returned text is shown in the footer.</summary>
        internal PageBuilder Trigger(string label, Func<string> run, string buttonText = "Run") { return Entry("trigger", label, "runText", run, "button", buttonText); }
        /// <summary>A coroutine; the button shows a spinner until it finishes.</summary>
        internal PageBuilder Trigger(string label, Func<IEnumerator> run, string buttonText = "Run") { return Entry("trigger", label, "runCoroutine", run, "button", buttonText); }
        /// <summary>Bool-as-button: a click sets the entry to true; your SettingChanged handler resets it to false.</summary>
        internal PageBuilder Trigger(string label, ConfigEntry<bool> buttonEntry, string buttonText = "Run") { return Entry("trigger", label, "entry", buttonEntry, "button", buttonText); }
        /// <summary>null = the button asks "Confirm?" and needs a second click; text = a confirm popup with that text.</summary>
        internal PageBuilder Confirm(string prompt = null)
        {
            if (last == null) return this;
            last["confirm"] = true; last["confirmPrompt"] = prompt;
            ModMenu.Touch(last);
            return this;
        }
        internal PageBuilder HoldToRepeat(float delay = 0.45f, float interval = 0.1f)
        {
            if (last == null) return this;
            last["repeatDelay"] = delay; last["repeatInterval"] = interval;
            ModMenu.Touch(last);
            return this;
        }
        /// <summary>The trigger must be held this long (a bar fills) before it runs. For dangerous actions.</summary>
        internal PageBuilder HoldToActivate(float seconds = 1f) { return Mod("hold", seconds); }
        internal PageBuilder Cooldown(float seconds) { return Mod("cooldown", seconds); }

        // ---------------------------------------------------------------- numbers

        internal PageBuilder Int(string label, ConfigEntry<int> entry, int min, int max, int step = 1)
        {
            return Entry("int", label, "entry", entry, "min", (double)min, "max", (double)max, "step", (double)step);
        }
        internal PageBuilder Int(string label, Func<int> get, Action<int> set, int min, int max, int step = 1)
        {
            return Entry("int", label, "get", get, "set", set, "min", (double)min, "max", (double)max, "step", (double)step);
        }
        /// <summary>step 0 = derived from the range; format is a .NET number format.</summary>
        internal PageBuilder Float(string label, ConfigEntry<float> entry, float min, float max, float step = 0f, string format = "0.##")
        {
            return Entry("float", label, "entry", entry, "min", (double)min, "max", (double)max, "step", (double)step, "format", format);
        }
        internal PageBuilder Float(string label, Func<float> get, Action<float> set, float min, float max, float step = 0f, string format = "0.##")
        {
            return Entry("float", label, "get", get, "set", set, "min", (double)min, "max", (double)max, "step", (double)step, "format", format);
        }
        /// <summary>Default Auto = stepper + numpad (+ slider when there is a range).</summary>
        internal PageBuilder Inputs(NumberInput methods) { return Mod("inputs", (int)methods); }
        internal PageBuilder Unit(string suffix) { return Mod("unit", suffix); }
        /// <summary>Step precision chooser values (default x10 / /10).</summary>
        internal PageBuilder StepChoices(params float[] steps) { return Mod("stepChoices", steps); }
        internal PageBuilder LogScale() { return Mod("log", true); }

        // ---------------------------------------------------------------- choices

        internal PageBuilder Enum<T>(string label, ConfigEntry<T> entry) where T : struct, System.Enum
        {
            return Entry("enum", label, "type", typeof(T), "entry", entry);
        }
        internal PageBuilder Enum<T>(string label, Func<T> get, Action<T> set) where T : struct, System.Enum
        {
            Func<object> g = null; Action<object> s = null;
            if (get != null) g = () => get();
            if (set != null) s = v => set((T)v);
            return Entry("enum", label, "type", typeof(T), "get", g, "set", s);
        }
        internal PageBuilder Choice(string label, string[] options, ConfigEntry<string> entry)
        {
            return Entry("choice", label, "options", options ?? new string[0], "entry", entry);
        }
        internal PageBuilder Choice(string label, string[] options, Func<int> get, Action<int> set)
        {
            return Entry("choice", label, "options", options ?? new string[0], "get", get, "set", set);
        }
        /// <summary>Default Auto = cycle arrows + dropdown.</summary>
        internal PageBuilder Inputs(ChoiceInput methods) { return Mod("inputs", (int)methods); }
        /// <summary>Display text per option index (the stored value is unchanged).</summary>
        internal PageBuilder OptionText(Func<int, string> display) { return Mod("optionText", display); }

        // ---------------------------------------------------------------- text

        internal PageBuilder TextField(string label, ConfigEntry<string> entry) { return Entry("textfield", label, "entry", entry); }
        internal PageBuilder TextField(string label, Func<string> get, Action<string> set) { return Entry("textfield", label, "get", get, "set", set); }
        internal PageBuilder Presets(params string[] values) { return Mod("presets", values); }
        internal PageBuilder MaxLength(int chars) { return Mod("maxLength", chars); }
        /// <summary>Returns an error text (shown under the field, OK disabled) or null when the text is fine.</summary>
        internal PageBuilder Validate(Func<string, string> errorOrNull) { return Mod("validate", errorOrNull); }
        internal PageBuilder Password() { return Mod("password", true); }
        internal PageBuilder Layout(KeyboardLayout layout) { return Mod("layout", (int)layout); }
        /// <summary>An editable list stored as one separated string.</summary>
        internal PageBuilder StringList(string label, ConfigEntry<string> entry, char separator = ',')
        {
            return Entry("stringlist", label, "entry", entry, "separator", separator.ToString());
        }

        // ---------------------------------------------------------------- color, vectors, binds

        internal PageBuilder Color(string label, ConfigEntry<UnityEngine.Color> entry, bool alpha = false)
        {
            return Entry("color", label, "entry", entry, "alpha", alpha);
        }
        internal PageBuilder Color(string label, Func<UnityEngine.Color> get, Action<UnityEngine.Color> set, bool alpha = false)
        {
            return Entry("color", label, "get", get, "set", set, "alpha", alpha);
        }
        internal PageBuilder Swatches(params UnityEngine.Color[] colors) { return Mod("swatches", colors); }
        internal PageBuilder Vector(string label, ConfigEntry<Vector3> entry, float step = 0.1f)
        {
            return Entry("vector", label, "entry", entry, "dims", 3, "step", step);
        }
        internal PageBuilder Vector(string label, Func<Vector3> get, Action<Vector3> set, float step = 0.1f)
        {
            return Entry("vector", label, "get", get, "set", set, "dims", 3, "step", step);
        }
        internal PageBuilder Vector2(string label, Func<UnityEngine.Vector2> get, Action<UnityEngine.Vector2> set, float step = 0.1f)
        {
            return Entry("vector", label, "get", get, "set", set, "dims", 2, "step", step);
        }
        /// <summary>Per-axis range of the last vector entry.</summary>
        internal PageBuilder Range(Vector3 min, Vector3 max)
        {
            if (last == null) return this;
            last["min"] = min; last["max"] = max;
            ModMenu.Touch(last);
            return this;
        }
        /// <summary>A button next to the vector that copies source() into it (e.g. "Use my position").</summary>
        internal PageBuilder Capture(string buttonLabel, Func<Vector3> source)
        {
            if (last == null) return this;
            last["captureLabel"] = buttonLabel; last["capture"] = source;
            ModMenu.Touch(last);
            return this;
        }
        internal PageBuilder KeyBind(string label, ConfigEntry<KeyCode> entry) { return Entry("keybind", label, "entry", entry); }
        internal PageBuilder KeyBind(string label, ConfigEntry<KeyboardShortcut> entry) { return Entry("keybind", label, "entry", entry); }
        /// <summary>A string entry holding a KeyCode name; "" = off (a common hotkey convention).</summary>
        internal PageBuilder KeyBindName(string label, ConfigEntry<string> keyCodeName) { return Entry("keybindname", label, "entry", keyCodeName); }
        /// <summary>A string entry holding a controller button, e.g. "LTouch:One".</summary>
        internal PageBuilder ControllerBind(string label, ConfigEntry<string> entry) { return Entry("controllerbind", label, "entry", entry); }

        /// <summary>Any ConfigEntry; the widget is chosen exactly like on the auto config page.</summary>
        internal PageBuilder Setting(ConfigEntryBase entry, string label = null)
        {
            if (label == null && entry != null && entry.Definition != null) label = entry.Definition.Key;
            return Entry("setting", label, "entry", entry);
        }

        // ---------------------------------------------------------------- lists and tables

        /// <summary>Selectable items (click to select; the actions appear under it). Items are re-read while visible.</summary>
        internal ListBuilder<T> List<T>(string title, Func<IEnumerable<T>> items, Func<T, string> describe)
        {
            Func<IEnumerable> it = null; Func<object, string> ds = null;
            if (items != null) it = () => items();
            if (describe != null) ds = o => describe((T)o);
            var actions = new System.Collections.Generic.List<object>();
            Entry("list", title, "items", it, "describe", ds, "actions", actions);
            return new ListBuilder<T>(this, last, actions);
        }

        internal TableBuilder<T> Table<T>(string title, string[] columns, Func<IEnumerable<T>> items, Func<T, string[]> cells)
        {
            Func<IEnumerable> it = null; Func<object, string[]> cs = null;
            if (items != null) it = () => items();
            if (cells != null) cs = o => cells((T)o);
            var actions = new System.Collections.Generic.List<object>();
            Entry("table", title, "columns", columns ?? new string[0], "items", it, "cells", cs, "actions", actions);
            return new TableBuilder<T>(this, last, actions);
        }

        /// <summary>
        /// Advanced: an entry of any kind with raw wire keys (see docs/API.md). A kind the Mod Manager doesn't know
        /// is shown as a placeholder row "needs a newer Mod Manager".
        /// </summary>
        internal PageBuilder Raw(string kind, string label, IDictionary<string, object> keys = null)
        {
            Entry(kind ?? "", label);
            if (keys != null && last != null)
            {
                foreach (var kv in keys) last[kv.Key] = kv.Value;
                ModMenu.Touch(last);
            }
            return this;
        }

        // ---------------------------------------------------------------- modifiers for the last entry

        /// <summary>Footer text on hover.</summary>
        internal PageBuilder Tip(string tooltip) { return Mod("tooltip", tooltip); }
        /// <summary>An (i) button opening a scrollable popup with this rich text.</summary>
        internal PageBuilder Info(string richText) { return Mod("info", richText); }
        internal PageBuilder Icon(ImageRef icon) { return Mod("icon", icon != null ? icon.Wire : null); }
        internal PageBuilder Badge(string text, UnityEngine.Color color)
        {
            if (last == null) return this;
            object o;
            last.TryGetValue("badges", out o);
            var list = o as System.Collections.Generic.List<object>;
            if (list == null) { list = new System.Collections.Generic.List<object>(); last["badges"] = list; }
            list.Add(new Dictionary<string, object> { { "text", text ?? "" }, { "color", color } });
            ModMenu.Touch(last);
            return this;
        }
        /// <summary>Adds flags (OR) to the last entry.</summary>
        internal PageBuilder Flags(EntryFlags flags)
        {
            if (last == null) return this;
            object o;
            last.TryGetValue("flags", out o);
            return Mod("flags", (o is int ? (int)o : 0) | (int)flags);
        }
        internal PageBuilder MasterOnly() { return Flags(EntryFlags.MasterOnly); }
        internal PageBuilder InRoomOnly() { return Flags(EntryFlags.InRoomOnly); }
        internal PageBuilder OfflineOnly() { return Flags(EntryFlags.OfflineOnly); }
        /// <summary>Retired: kept so existing code compiles; the Mod Manager ignores it.</summary>
        internal PageBuilder Private() { return Flags(EntryFlags.Private); }
        internal PageBuilder Advanced() { return Flags(EntryFlags.Advanced); }
        /// <summary>The row is shown only while visible() is true.</summary>
        internal PageBuilder When(Func<bool> visible) { return Mod("visible", visible); }
        /// <summary>The row is greyed while interactable() is false; whyNot is shown in the footer on hover.</summary>
        internal PageBuilder EnabledWhen(Func<bool> interactable, string whyNot = null)
        {
            if (last == null) return this;
            last["enabled"] = interactable; last["whyNot"] = whyNot;
            ModMenu.Touch(last);
            return this;
        }
        /// <summary>Called after the user changed the value (or ran the trigger).</summary>
        internal PageBuilder OnChanged(Action changed)
        {
            if (last == null) return this;
            object o;
            last.TryGetValue("changed", out o);
            return Mod("changed", (Action)Delegate.Combine(o as Action, changed));
        }
        /// <summary>Stable GameObject name of the row instead of one derived from the label.</summary>
        internal PageBuilder Id(string stableName) { return Mod("id", stableName); }
    }

    internal sealed class ListBuilder<T>
    {
        private readonly PageBuilder page;
        private readonly Dictionary<string, object> wire;
        private readonly System.Collections.Generic.List<object> actions;

        internal ListBuilder(PageBuilder page, Dictionary<string, object> wire, System.Collections.Generic.List<object> actions)
        {
            this.page = page; this.wire = wire; this.actions = actions;
        }

        /// <summary>An action shown under the selected item. visible hides it per item; null = always.</summary>
        internal ListBuilder<T> Action(string label, Action<T> run, EntryFlags flags = EntryFlags.None,
            Func<T, bool> visible = null, string tooltip = null)
        {
            Action<object> r = null; Func<object, bool> v = null;
            if (run != null) r = o => run((T)o);
            if (visible != null) v = o => visible((T)o);
            actions.Add(new Dictionary<string, object> { { "label", label ?? "" }, { "run", r }, { "flags", (int)flags }, { "visible", v }, { "tooltip", tooltip } });
            ModMenu.Touch(wire);
            return this;
        }

        internal ListBuilder<T> ItemIcon(Func<T, ImageRef> icon)
        {
            Func<object, object> f = null;
            if (icon != null) f = o => { var r = icon((T)o); return r != null ? r.Wire : null; };
            wire["itemIcon"] = f;
            ModMenu.Touch(wire);
            return this;
        }

        /// <summary>Default 200.</summary>
        internal ListBuilder<T> MaxItems(int n) { wire["maxItems"] = n; ModMenu.Touch(wire); return this; }
        internal PageBuilder End() { return page; }
    }

    internal sealed class TableBuilder<T>
    {
        private readonly PageBuilder page;
        private readonly Dictionary<string, object> wire;
        private readonly System.Collections.Generic.List<object> actions;

        internal TableBuilder(PageBuilder page, Dictionary<string, object> wire, System.Collections.Generic.List<object> actions)
        {
            this.page = page; this.wire = wire; this.actions = actions;
        }

        internal TableBuilder<T> RowAction(string label, Action<T> run, EntryFlags flags = EntryFlags.None)
        {
            Action<object> r = null;
            if (run != null) r = o => run((T)o);
            actions.Add(new Dictionary<string, object> { { "label", label ?? "" }, { "run", r }, { "flags", (int)flags } });
            ModMenu.Touch(wire);
            return this;
        }

        /// <summary>Column headers sort on click.</summary>
        internal TableBuilder<T> Sortable() { wire["sortable"] = true; ModMenu.Touch(wire); return this; }
        /// <summary>Default 200.</summary>
        internal TableBuilder<T> MaxRows(int n) { wire["maxRows"] = n; ModMenu.Touch(wire); return this; }
        internal PageBuilder End() { return page; }
    }

    /// <summary>An image for icons, page headers and image rows. Decoded by the Mod Manager on first view.</summary>
    internal sealed class ImageRef
    {
        internal readonly Dictionary<string, object> Wire;

        private ImageRef(string src, string key, object value, string key2 = null, object value2 = null)
        {
            Wire = new Dictionary<string, object>(4);
            Wire["src"] = src;
            Wire[key] = value;
            if (key2 != null) Wire[key2] = value2;
        }

        /// <summary>A PNG/JPG file: absolute, or relative to your DLL's folder.</summary>
        internal static ImageRef File(string path) { return new ImageRef("file", "path", path); }
        /// <summary>An embedded resource (full manifest name) of asm (default: your assembly).</summary>
        internal static ImageRef Resource(string name, Assembly asm = null)
        {
            return new ImageRef("resource", "name", name, "assembly", asm ?? typeof(ImageRef).Assembly);
        }
        /// <summary>A texture you own (never destroyed by the Mod Manager).</summary>
        internal static ImageRef Texture(Texture2D texture) { return new ImageRef("texture", "texture", texture); }
        /// <summary>A sprite you own (never destroyed by the Mod Manager).</summary>
        internal static ImageRef Sprite(UnityEngine.Sprite sprite) { return new ImageRef("sprite", "sprite", sprite); }
    }
}
