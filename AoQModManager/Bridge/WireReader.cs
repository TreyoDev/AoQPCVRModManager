// AoQ Mod Manager v2: ModMenuBridge wire dictionaries -> model (WP4). Key table: docs/API.md.
//
// Every mod delegate is wrapped here (Guard*): a throwing callback never escapes into the UI or Unity. The first
// failure per entry is logged (EntryDef.Fail), the error text is kept in EntryDef.LastError, and user-initiated
// failures (set, run) are shown in the footer through INavigator.ShowError. Getters fall back to the last good value.
// Re-reading (Resync) keeps the runtime state of the spec objects (list selection, cooldowns, sort column).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using AoQModManager.Model;
using AoQModManager.Services;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Bridge
{
    /// One assembly with a ModMenuBridge copy that the host attached to.
    internal sealed class BridgeClient
    {
        internal readonly Assembly Assembly;
        internal readonly string Name;           // assembly simple name
        internal readonly string Location;       // DLL path ("" when loaded from bytes)
        internal readonly string BaseDir;        // folder for relative ImageRef.File paths
        internal string PluginGuid, PluginName;  // first [BepInPlugin] in the assembly
        internal int Replayed, Received;
        internal Func<object, object> Sink;

        internal BridgeClient(Assembly asm)
        {
            Assembly = asm;
            Name = asm.GetName().Name;
            try { Location = asm.Location ?? ""; } catch { Location = ""; }
            try { BaseDir = Location.Length > 0 ? System.IO.Path.GetDirectoryName(Location) : null; } catch { BaseDir = null; }
        }

        internal string DisplayName => PluginName ?? Name;
    }

    internal static class WireReader
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ dictionary access (never throws)

        internal static object Raw(IDictionary<string, object> d, string k)
        {
            object o;
            return d != null && k != null && d.TryGetValue(k, out o) ? o : null;
        }

        internal static bool Has(IDictionary<string, object> d, string k) => Raw(d, k) != null;
        internal static string Str(IDictionary<string, object> d, string k) => Raw(d, k) as string;

        internal static int Int(IDictionary<string, object> d, string k, int def = 0)
        {
            var o = Raw(d, k);
            if (o is int i) return i;
            if (o is IConvertible && !(o is string))
            {
                try { return Convert.ToInt32(o, Inv); } catch { }
            }
            return def;
        }

        internal static double Dbl(IDictionary<string, object> d, string k, double def)
        {
            var o = Raw(d, k);
            if (o is double x) return x;
            if (o is IConvertible && !(o is string) && !(o is bool))
            {
                try { return Convert.ToDouble(o, Inv); } catch { }
            }
            return def;
        }

        internal static float Flt(IDictionary<string, object> d, string k, float def) => (float)Dbl(d, k, def);
        internal static bool Bool(IDictionary<string, object> d, string k, bool def = false) => Raw(d, k) is bool b ? b : def;
        internal static int Rev(IDictionary<string, object> d) => Int(d, "rev", 0);

        // ------------------------------------------------------------------ failure reporting

        internal static Exception Unwrap(Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            return e;
        }

        /// Records a callback failure of an entry: logged once per entry, footer error for user actions.
        internal static void Report(EntryDef e, string what, Exception ex, bool userAction)
        {
            ex = Unwrap(ex);
            bool first = e.Fail(ex);
            if (first)
                Plugin.Log?.LogWarning(e + " threw in " + what + ": " + ex.GetType().Name + ": " + ex.Message +
                                       " (logged once per entry)");
            if (userAction || first) ShowError(e.Label + ": " + e.LastError);
        }

        /// Failure of a menu-level callback (status, views, open/close handlers, dynamic pages). Logged once per key.
        internal static void ReportMenu(string key, string what, Exception ex)
        {
            ex = Unwrap(ex);
            Plugin.LogOnce("bridge:" + key + ":" + what, "menu " + key + " threw in " + what + ": " + ex.GetType().Name +
                                                         ": " + ex.Message + " (logged once)");
        }

        internal static void ShowError(string text)
        {
            var nav = ServiceHub.Navigator;
            if (nav == null) return;
            try { nav.ShowError(text); } catch { }
        }

        // ------------------------------------------------------------------ guards for mod delegates

        internal static Func<object> GuardGet<T>(EntryDef e, Func<T> f)
        {
            if (f == null) return null;
            object last = default(T);
            return () =>
            {
                try { last = f(); }
                catch (Exception ex) { Report(e, "get", ex, false); }
                return last;
            };
        }

        internal static Action<object> GuardSet(EntryDef e, Action<object> f)
        {
            if (f == null) return null;
            return v =>
            {
                try { f(v); }
                catch (Exception ex) { Report(e, "set", ex, true); }
            };
        }

        internal static Func<bool> GuardBool(EntryDef e, Func<bool> f, string what, bool onError)
        {
            if (f == null) return null;
            return () =>
            {
                try { return f(); }
                catch (Exception ex) { Report(e, what, ex, false); return onError; }
            };
        }

        internal static Action GuardAction(EntryDef e, Action f, string what)
        {
            if (f == null) return null;
            return () =>
            {
                try { f(); }
                catch (Exception ex) { Report(e, what, ex, true); }
            };
        }

        internal static Func<string> GuardText(EntryDef e, Func<string> f, string what, bool userAction)
        {
            if (f == null) return null;
            string last = null;
            return () =>
            {
                try { last = f(); }
                catch (Exception ex) { Report(e, what, ex, userAction); if (userAction) return null; }
                return last;
            };
        }

        internal static Func<T> GuardValue<T>(EntryDef e, Func<T> f, string what)
        {
            if (f == null) return null;
            T last = default(T);
            return () =>
            {
                try { last = f(); }
                catch (Exception ex) { Report(e, what, ex, false); }
                return last;
            };
        }

        internal static Func<IEnumerator> GuardCoroutine(EntryDef e, Func<IEnumerator> f)
        {
            if (f == null) return null;
            return () =>
            {
                IEnumerator inner;
                try { inner = f(); }
                catch (Exception ex) { Report(e, "run", ex, true); return Empty(); }
                return inner == null ? Empty() : new SafeEnumerator(e, inner);
            };
        }

        private static IEnumerator Empty() { yield break; }

        /// Runs a mod coroutine step by step; an exception ends it (reported once) instead of reaching Unity.
        private sealed class SafeEnumerator : IEnumerator
        {
            private readonly EntryDef e;
            private readonly IEnumerator inner;
            internal SafeEnumerator(EntryDef e, IEnumerator inner) { this.e = e; this.inner = inner; }
            public object Current { get { try { return inner.Current; } catch { return null; } } }
            public bool MoveNext()
            {
                try { return inner.MoveNext(); }
                catch (Exception ex) { Report(e, "coroutine", ex, true); return false; }
            }
            public void Reset() { }
        }

        // ------------------------------------------------------------------ value conversion

        internal static object Coerce(object v, Type t)
        {
            if (v == null || t == null) return v;
            if (t.IsInstanceOfType(v)) return v;
            if (t.IsEnum)
            {
                if (v is string s) return Enum.Parse(t, s.Replace("|", ","), true);
                return Enum.ToObject(t, Convert.ToInt64(v, Inv));
            }
            if (t == typeof(string)) return Convert.ToString(v, Inv);
            if (v is IConvertible && typeof(IConvertible).IsAssignableFrom(t)) return Convert.ChangeType(v, t, Inv);
            return v;
        }

        private static double Clamp(double x, double min, double max)
        {
            if (!double.IsNaN(min) && x < min) x = min;
            if (!double.IsNaN(max) && x > max) x = max;
            return x;
        }

        /// Value access: a ConfigEntry ("entry") or a getter/setter pair ("get"/"set") of type T. No setter = ReadOnly.
        private static void BindValue<T>(EntryDef e, IDictionary<string, object> d, Func<object, object> convert)
        {
            var cfg = Raw(d, "entry") as ConfigEntryBase;
            if (cfg != null)
            {
                e.Config = cfg;
                e.ValueType = cfg.SettingType;
                e.Get = GuardGet(e, () => cfg.BoxedValue);
                e.Set = GuardSet(e, v =>
                {
                    var x = convert != null ? convert(v) : v;
                    cfg.BoxedValue = Coerce(x, cfg.SettingType);
                });
                return;
            }
            e.Config = null;
            e.ValueType = typeof(T);
            var get = Raw(d, "get") as Func<T>;
            var set = Raw(d, "set") as Action<T>;
            e.Get = get != null ? GuardGet(e, get) : (() => default(T));
            if (set != null)
                e.Set = GuardSet(e, v => set((T)Coerce(convert != null ? convert(v) : v, typeof(T))));
            else
            {
                e.Set = null;
                e.Flags |= EntryFlags.ReadOnly;
            }
        }

        // ------------------------------------------------------------------ images, badges

        private static readonly ConditionalWeakTable<object, ImageRef> imageCache = new ConditionalWeakTable<object, ImageRef>();

        internal static ImageRef Image(object wire, BridgeClient c)
        {
            var d = wire as IDictionary<string, object>;
            if (d == null) return null;
            ImageRef r;
            if (imageCache.TryGetValue(d, out r)) return r;
            switch (Str(d, "src"))
            {
                case "file": r = ImageRef.File(Str(d, "path"), c != null ? c.BaseDir : null); break;
                case "resource": r = ImageRef.Resource(Str(d, "name"), (Raw(d, "assembly") as Assembly) ?? c?.Assembly); break;
                case "texture": r = ImageRef.FromTexture(Raw(d, "texture") as Texture2D); break;
                case "sprite": r = ImageRef.FromSprite(Raw(d, "sprite") as Sprite); break;
                case "url":
                    var u = Str(d, "url");
                    if (u != null && u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) r = ImageRef.FromUrl(u);
                    else Plugin.LogOnce("bridge:imgurl:" + u, "image url ignored (https only): " + u);
                    break;
                default:
                    Plugin.LogOnce("bridge:imgsrc:" + Str(d, "src"), "unknown image source '" + Str(d, "src") + "' (newer bridge?) ignored");
                    break;
            }
            if (r != null) imageCache.Add(d, r);
            return r;
        }

        private static List<BadgeDef> Badges(object wire)
        {
            var list = wire as IList;
            if (list == null || list.Count == 0) return null;
            var r = new List<BadgeDef>(list.Count);
            foreach (var o in list)
            {
                var b = o as IDictionary<string, object>;
                if (b == null) continue;
                var t = Str(b, "text") ?? "";
                var col = Raw(b, "color");
                r.Add(col is Color cc ? new BadgeDef(t, cc) : new BadgeDef(t));
            }
            return r;
        }

        // ------------------------------------------------------------------ entries

        private static readonly Dictionary<string, EntryKind> Kinds = new Dictionary<string, EntryKind>(StringComparer.Ordinal)
        {
            { "header", EntryKind.Header }, { "separator", EntryKind.Separator }, { "spacer", EntryKind.Spacer },
            { "text", EntryKind.Text }, { "image", EntryKind.Image }, { "link", EntryKind.Link },
            { "subpage", EntryKind.SubPage }, { "status", EntryKind.Status }, { "progress", EntryKind.Progress },
            { "indicator", EntryKind.Indicator }, { "toggle", EntryKind.Toggle }, { "trigger", EntryKind.Trigger },
            { "int", EntryKind.Int }, { "float", EntryKind.Float }, { "choice", EntryKind.Choice },
            { "textfield", EntryKind.TextField }, { "stringlist", EntryKind.StringList }, { "color", EntryKind.Color },
            { "vector", EntryKind.Vector }, { "keybind", EntryKind.KeyBind }, { "keybindname", EntryKind.KeyBindName },
            { "controllerbind", EntryKind.ControllerBind }, { "list", EntryKind.List }, { "table", EntryKind.Table },
        };

        internal static bool IsKnownKind(string kind) => kind == "enum" || kind == "setting" || (kind != null && Kinds.ContainsKey(kind));

        /// Builds the model entry for an "entry" message and installs Resync (re-read when the bridge bumps "rev").
        internal static EntryDef CreateEntry(IDictionary<string, object> d, BridgeClient c)
        {
            string kind = Str(d, "kind") ?? "";
            string label = Str(d, "label") ?? "";
            EntryDef e;
            bool mapped = false;
            EntryFlags baseFlags = EntryFlags.None;
            if (kind == "setting")
            {
                var cfg = Raw(d, "entry") as ConfigEntryBase;
                if (cfg != null)
                {
                    e = SettingMapper.Map(cfg, label);
                    mapped = true;
                    baseFlags = e.Flags;
                }
                else e = new EntryDef(EntryKind.Unknown, label) { UnknownKind = "setting (no entry)" };
            }
            else if (kind == "enum")
            {
                var t = Raw(d, "type") as Type;
                e = new EntryDef(t != null && t.IsEnum && t.IsDefined(typeof(FlagsAttribute), false) ? EntryKind.Flags : EntryKind.Choice, label);
            }
            else if (Kinds.TryGetValue(kind, out var k)) e = new EntryDef(k, label);
            else
            {
                e = new EntryDef(EntryKind.Unknown, label) { UnknownKind = kind };
                Plugin.LogOnce("bridge:kind:" + c.Name + ":" + kind,
                    c.DisplayName + ": entry kind '" + kind + "' (bridge api " + Int(d, "api", 0) +
                    ") needs a newer Mod Manager; shown as a placeholder row");
            }
            e.Origin = EntryOrigin.Bridge;
            e.OwnerName = c.DisplayName;
            e.Wire = d;

            int seen = Rev(d);
            Read(e, d, c, mapped, baseFlags);
            e.Resync = x =>
            {
                int r = Rev(d);
                if (r == seen) return;
                seen = r;
                try { Read(x, d, c, mapped, baseFlags); }
                catch (Exception ex) { Plugin.LogOnce("bridge:resync:" + x.GetHashCode(), "re-reading " + x + " failed: " + ex.Message); }
            };
            return e;
        }

        /// (Re)reads every definitional field of an entry from its wire dictionary.
        internal static void Read(EntryDef e, IDictionary<string, object> d, BridgeClient c, bool mapped, EntryFlags baseFlags)
        {
            // common modifiers
            var label = Str(d, "label");
            if (label != null && (label.Length > 0 || !mapped)) e.Label = label;
            e.Id = Str(d, "id");
            var tip = Str(d, "tooltip");
            if (tip != null || !mapped) e.Tooltip = tip ?? (mapped ? e.Tooltip : null);
            e.Info = Str(d, "info");
            e.Icon = Image(Raw(d, "icon"), c);
            e.Badges = Badges(Raw(d, "badges"));
            e.Flags = (WireFlags(Int(d, "flags")) | baseFlags) & ~RetiredFlags;
            e.Visible = GuardBool(e, Raw(d, "visible") as Func<bool>, "When", false);
            e.Enabled = GuardBool(e, Raw(d, "enabled") as Func<bool>, "EnabledWhen", false);
            e.WhyNot = Str(d, "whyNot");
            e.OnChanged = GuardAction(e, Raw(d, "changed") as Action, "OnChanged");
            if (mapped) return;   // the setting mapper owns the kind-specific part

            switch (e.Kind)
            {
                case EntryKind.Header:
                case EntryKind.Separator:
                case EntryKind.Spacer:
                case EntryKind.Text:
                case EntryKind.Image:
                case EntryKind.Link:
                case EntryKind.SubPage:
                    ReadLayout(e, d, c);
                    break;
                case EntryKind.Status:
                case EntryKind.Progress:
                case EntryKind.Indicator:
                    ReadStatus(e, d);
                    break;
                case EntryKind.Toggle:
                    BindValue<bool>(e, d, null);
                    (e.Toggle ?? (e.Toggle = new ToggleSpec())).Style = (ToggleStyle)Int(d, "style");
                    break;
                case EntryKind.Trigger:
                    ReadTrigger(e, d);
                    break;
                case EntryKind.Int:
                case EntryKind.Float:
                    ReadNumber(e, d);
                    break;
                case EntryKind.Choice:
                case EntryKind.Flags:
                    if (Str(d, "kind") == "enum") ReadEnum(e, d); else ReadChoice(e, d);
                    break;
                case EntryKind.TextField:
                case EntryKind.StringList:
                case EntryKind.KeyBindName:
                case EntryKind.ControllerBind:
                    ReadText(e, d);
                    break;
                case EntryKind.Color:
                    BindValue<Color>(e, d, null);
                    var cs = e.Color ?? (e.Color = new ColorSpec());
                    cs.Alpha = Bool(d, "alpha");
                    cs.Swatches = Raw(d, "swatches") as Color[];
                    break;
                case EntryKind.Vector:
                    ReadVector(e, d);
                    break;
                case EntryKind.KeyBind:
                    BindValue<KeyCode>(e, d, null);
                    (e.KeyBind ?? (e.KeyBind = new KeyBindSpec())).Kind =
                        e.ValueType == typeof(KeyboardShortcut) ? KeyBindKind.KeyboardShortcut : KeyBindKind.KeyCode;
                    break;
                case EntryKind.List:
                    ReadList(e, d, c);
                    break;
                case EntryKind.Table:
                    ReadTable(e, d);
                    break;
                default:
                    break;   // Unknown: placeholder row, nothing else to read
            }
        }

        private static void ReadLayout(EntryDef e, IDictionary<string, object> d, BridgeClient c)
        {
            var l = e.Layout ?? (e.Layout = new LayoutSpec());
            switch (e.Kind)
            {
                case EntryKind.Header: l.RichText = e.Label; break;
                case EntryKind.Spacer: l.HeightMm = Flt(d, "mm", 6f); break;
                case EntryKind.Text:
                    l.RichText = Str(d, "text");
                    l.RichTextGetter = GuardText(e, Raw(d, "textGetter") as Func<string>, "text", false);
                    l.MaxLines = Int(d, "maxLines");
                    break;
                case EntryKind.Image:
                    l.Image = Image(Raw(d, "image"), c);
                    l.HeightMm = Flt(d, "height", 0f);
                    l.Caption = Str(d, "caption");
                    if (l.Image == null) Plugin.LogOnce("bridge:noimg:" + e.GetHashCode(), e + ": image row without an image");
                    break;
                case EntryKind.Link:
                    var url = Str(d, "url");
                    if (url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) l.Url = url;
                    else
                    {
                        l.Url = null;
                        e.Enabled = () => false;
                        e.WhyNot = "Link disabled: only https:// links are allowed";
                        Plugin.LogOnce("bridge:link:" + url, e + ": link '" + url + "' ignored (https only)");
                    }
                    break;
                case EntryKind.SubPage: l.PageId = Str(d, "target"); break;
            }
        }

        private static void ReadStatus(EntryDef e, IDictionary<string, object> d)
        {
            var s = e.Status ?? (e.Status = new StatusSpec());
            switch (e.Kind)
            {
                case EntryKind.Status:
                    s.Value = GuardText(e, Raw(d, "value") as Func<string>, "status", false);
                    s.RefreshSeconds = Mathf.Max(0.05f, Flt(d, "refresh", 0.25f));
                    break;
                case EntryKind.Progress:
                    var f = Raw(d, "value01") as Func<float>;
                    s.Value01 = f != null ? GuardValue(e, () => Mathf.Clamp01(f()), "progress") : null;
                    s.Value = GuardText(e, Raw(d, "text") as Func<string>, "progress text", false);
                    break;
                case EntryKind.Indicator:
                    var lv = Raw(d, "level") as Func<int>;
                    s.Level = lv != null ? GuardValue(e, () => (StatusLevel)lv(), "indicator") : null;
                    s.Value = GuardText(e, Raw(d, "text") as Func<string>, "indicator text", false);
                    break;
            }
        }

        private static void ReadTrigger(EntryDef e, IDictionary<string, object> d)
        {
            var t = e.Trigger ?? (e.Trigger = new TriggerSpec());
            t.Run = GuardAction(e, Raw(d, "run") as Action, "run");
            t.RunText = GuardText(e, Raw(d, "runText") as Func<string>, "run", true);
            t.RunCoroutine = GuardCoroutine(e, Raw(d, "runCoroutine") as Func<IEnumerator>);
            t.ButtonEntry = Raw(d, "entry") as ConfigEntry<bool>;
            if (t.ButtonEntry != null)
            {
                var be = t.ButtonEntry;
                e.Config = be;
                e.ValueType = typeof(bool);
                e.Get = GuardGet(e, () => be.Value);
            }
            t.ButtonText = Str(d, "button") ?? "Run";
            t.Confirm = Bool(d, "confirm");
            t.ConfirmPrompt = Str(d, "confirmPrompt");
            t.RepeatDelay = Mathf.Max(0f, Flt(d, "repeatDelay", 0f));
            t.RepeatInterval = Mathf.Max(0f, Flt(d, "repeatInterval", 0f));
            if (t.RepeatDelay > 0f && t.RepeatInterval <= 0f) t.RepeatInterval = 0.1f;
            t.HoldSeconds = Mathf.Max(0f, Flt(d, "hold", 0f));
            t.CooldownSeconds = Mathf.Max(0f, Flt(d, "cooldown", 0f));
            if (t.Run == null && t.RunText == null && t.RunCoroutine == null && t.ButtonEntry == null)
            {
                e.Enabled = () => false;
                e.WhyNot = "No action";
            }
        }

        private static void ReadNumber(EntryDef e, IDictionary<string, object> d)
        {
            var n = e.Number ?? (e.Number = new NumberSpec());
            n.Integer = e.Kind == EntryKind.Int;
            n.Min = Dbl(d, "min", double.NegativeInfinity);
            n.Max = Dbl(d, "max", double.PositiveInfinity);
            if (n.Min > n.Max) { var x = n.Min; n.Min = n.Max; n.Max = x; }
            n.Step = Math.Max(0d, Dbl(d, "step", 0d));
            n.Format = Str(d, "format") ?? (n.Integer ? "0" : "0.##");
            n.Unit = Str(d, "unit");
            n.Inputs = (NumberInput)Int(d, "inputs");
            n.StepChoices = Raw(d, "stepChoices") as float[];
            n.LogScale = Bool(d, "log");
            double min = n.Min, max = n.Max;
            if (n.Integer) BindValue<int>(e, d, v => (int)Math.Round(Clamp(Convert.ToDouble(v, Inv), min, max)));
            else BindValue<float>(e, d, v => (float)Clamp(Convert.ToDouble(v, Inv), min, max));
        }

        private static void ReadEnum(EntryDef e, IDictionary<string, object> d)
        {
            var t = Raw(d, "type") as Type;
            if (t == null || !t.IsEnum) { e.Kind = EntryKind.Unknown; e.UnknownKind = "enum (no type)"; return; }
            var names = Enum.GetNames(t);
            var values = Enum.GetValues(t);
            BindValue<object>(e, d, v => Coerce(v, t));
            e.ValueType = t;
            var ch = e.Choice ?? (e.Choice = new ChoiceSpec());
            ch.Options = () => names;
            ch.Inputs = (ChoiceInput)Int(d, "inputs");
            ch.OptionText = GuardOptionText(e, Raw(d, "optionText") as Func<int, string>);
            if (e.Kind == EntryKind.Flags)
            {
                var fv = new long[values.Length];
                for (int i = 0; i < fv.Length; i++) fv[i] = Convert.ToInt64(values.GetValue(i), Inv);
                ch.FlagValues = fv;
                ch.GetIndex = null;
                ch.SetIndex = null;
            }
            else
            {
                ch.GetIndex = () => e.Get != null ? Array.IndexOf(values, e.Get()) : -1;
                ch.SetIndex = i => { if (i >= 0 && i < values.Length) e.Set?.Invoke(values.GetValue(i)); };
            }
        }

        private static void ReadChoice(EntryDef e, IDictionary<string, object> d)
        {
            var opts = Raw(d, "options") as string[] ?? new string[0];
            var ch = e.Choice ?? (e.Choice = new ChoiceSpec());
            ch.Options = () => opts;
            ch.Inputs = (ChoiceInput)Int(d, "inputs");
            ch.OptionText = GuardOptionText(e, Raw(d, "optionText") as Func<int, string>);
            ch.FlagValues = null;
            if (Raw(d, "entry") is ConfigEntryBase)
            {
                BindValue<string>(e, d, null);
                ch.GetIndex = () => e.Get != null ? Array.IndexOf(opts, e.Get() as string) : -1;
                ch.SetIndex = i => { if (i >= 0 && i < opts.Length) e.Set?.Invoke(opts[i]); };
            }
            else
            {
                BindValue<int>(e, d, v => Convert.ToInt32(v, Inv));
                ch.GetIndex = () => e.Get != null && e.Get() is int i ? i : -1;
                ch.SetIndex = i => { if (i >= 0 && i < opts.Length) e.Set?.Invoke(i); };
            }
        }

        private static Func<int, string> GuardOptionText(EntryDef e, Func<int, string> f)
        {
            if (f == null) return null;
            return i =>
            {
                try { return f(i); }
                catch (Exception ex) { Report(e, "OptionText", ex, false); return i.ToString(Inv); }
            };
        }

        private static void ReadText(EntryDef e, IDictionary<string, object> d)
        {
            BindValue<string>(e, d, v => v as string ?? Convert.ToString(v, Inv));
            var t = e.Text ?? (e.Text = new TextSpec());
            t.Presets = Raw(d, "presets") as string[];
            t.MaxLength = Math.Max(0, Int(d, "maxLength"));
            var val = Raw(d, "validate") as Func<string, string>;
            t.Validate = val == null ? null : (Func<string, string>)(s =>
            {
                try { return val(s); }
                catch (Exception ex) { Report(e, "Validate", ex, false); return "Validator error: " + Unwrap(ex).Message; }
            });
            t.Password = Bool(d, "password");
            t.Layout = (KeyboardLayout)Int(d, "layout");
            var sep = Str(d, "separator");
            t.Separator = string.IsNullOrEmpty(sep) ? ',' : sep[0];
        }

        private static void ReadVector(EntryDef e, IDictionary<string, object> d)
        {
            int dims = Int(d, "dims", 3);
            var v = e.Vector ?? (e.Vector = new VectorSpec());
            if (Raw(d, "entry") is ConfigEntryBase cfg)
            {
                BindValue<Vector3>(e, d, null);
                var st = cfg.SettingType;
                dims = st == typeof(Vector2) ? 2 : st == typeof(Vector4) ? 4 : 3;
                v.IsQuaternion = st == typeof(Quaternion);
            }
            else if (dims == 2) BindValue<Vector2>(e, d, null);
            else BindValue<Vector3>(e, d, null);
            v.Dimensions = dims;
            v.Step = Flt(d, "step", 0.1f);
            const float inf = float.PositiveInfinity;
            v.Min = Raw(d, "min") is Vector3 mn ? new Vector4(mn.x, mn.y, mn.z, -inf) : new Vector4(-inf, -inf, -inf, -inf);
            v.Max = Raw(d, "max") is Vector3 mx ? new Vector4(mx.x, mx.y, mx.z, inf) : new Vector4(inf, inf, inf, inf);
            v.CaptureLabel = Str(d, "captureLabel");
            v.Capture = GuardValue(e, Raw(d, "capture") as Func<Vector3>, "capture");
        }

        private static Func<IEnumerable> GuardItems(EntryDef e, Func<IEnumerable> f)
        {
            if (f == null) return () => new object[0];
            return () =>
            {
                try { return f() ?? new object[0]; }
                catch (Exception ex) { Report(e, "items", ex, false); return new object[0]; }
            };
        }

        private static List<ListActionDef> Actions(EntryDef e, object wire)
        {
            var r = new List<ListActionDef>();
            if (!(wire is IList list)) return r;
            foreach (var o in list)
            {
                var a = o as IDictionary<string, object>;
                if (a == null) continue;
                var run = Raw(a, "run") as Action<object>;
                var vis = Raw(a, "visible") as Func<object, bool>;
                string label = Str(a, "label") ?? "";
                r.Add(new ListActionDef
                {
                    Label = label,
                    Flags = WireFlags(Int(a, "flags")),
                    Tooltip = Str(a, "tooltip"),
                    Run = run == null ? null : (Action<object>)(item =>
                    {
                        try { run(item); }
                        catch (Exception ex) { Report(e, "action '" + label + "'", ex, true); }
                    }),
                    Visible = vis == null ? null : (Func<object, bool>)(item =>
                    {
                        try { return vis(item); }
                        catch (Exception ex) { Report(e, "visible of '" + label + "'", ex, false); return false; }
                    }),
                });
            }
            return r;
        }

        private static void ReadList(EntryDef e, IDictionary<string, object> d, BridgeClient c)
        {
            var l = e.List ?? (e.List = new ListSpec());
            l.Items = GuardItems(e, Raw(d, "items") as Func<IEnumerable>);
            var ds = Raw(d, "describe") as Func<object, string>;
            l.Describe = item =>
            {
                if (ds == null) return item != null ? item.ToString() : "null";
                try { return ds(item) ?? ""; }
                catch (Exception ex) { Report(e, "describe", ex, false); return "?"; }
            };
            l.Actions.Clear();
            l.Actions.AddRange(Actions(e, Raw(d, "actions")));
            var icon = Raw(d, "itemIcon") as Func<object, object>;
            l.ItemIcon = icon == null ? null : (Func<object, ImageRef>)(item =>
            {
                try { return Image(icon(item), c); }
                catch (Exception ex) { Report(e, "ItemIcon", ex, false); return null; }
            });
            l.MaxItems = Math.Max(1, Int(d, "maxItems", 200));
        }

        private static void ReadTable(EntryDef e, IDictionary<string, object> d)
        {
            var t = e.Table ?? (e.Table = new TableSpec());
            t.Columns = Raw(d, "columns") as string[] ?? new string[0];
            t.Items = GuardItems(e, Raw(d, "items") as Func<IEnumerable>);
            var cells = Raw(d, "cells") as Func<object, string[]>;
            int n = t.Columns.Length;
            t.Cells = item =>
            {
                string[] r = null;
                try { if (cells != null) r = cells(item); }
                catch (Exception ex) { Report(e, "cells", ex, false); }
                if (r == null) r = new string[0];
                if (r.Length != n) Array.Resize(ref r, n);
                return r;
            };
            t.RowActions.Clear();
            t.RowActions.AddRange(Actions(e, Raw(d, "actions")));
            t.Sortable = Bool(d, "sortable");
            t.MaxRows = Math.Max(1, Int(d, "maxRows", 200));
        }

        // ------------------------------------------------------------------ pages and menus

        /// Bit 2 was the old "Private" flag: still accepted on the wire so older mods keep working, silently ignored.
        private const EntryFlags RetiredFlags = (EntryFlags)2;
        private static EntryFlags WireFlags(int v) => (EntryFlags)v & ~RetiredFlags;

        internal static void ReadPage(PageDef p, IDictionary<string, object> d, BridgeClient c)
        {
            p.Title = Str(d, "title") ?? p.Id;
            p.Flags = WireFlags(Int(d, "flags"));
            p.Description = Str(d, "description");
            p.HeaderImage = Image(Raw(d, "headerImage"), c);
            p.HeaderImageHeightMm = Flt(d, "headerImageHeight", 60f);
        }

        internal static void ReadMenu(BridgeMenu st)
        {
            var m = st.Menu;
            var d = st.Wire;
            var c = st.Client;
            string key = m.Id;
            m.Title = Str(d, "title") ?? m.Id;
            m.Description = Str(d, "description");
            m.Icon = Image(Raw(d, "icon"), c);
            var prefix = Str(d, "prefix");
            m.NamePrefix = string.IsNullOrEmpty(prefix) ? MenuDef.DefaultNamePrefix : prefix;
            var status = Raw(d, "status") as Func<string>;
            m.Status = status == null ? null : (Func<string>)(() =>
            {
                try { return status(); }
                catch (Exception ex) { ReportMenu(key, "Status", ex); return null; }
            });
            m.Views = Raw(d, "views") as string[];
            var gv = Raw(d, "getView") as Func<int>;
            var sv = Raw(d, "setView") as Action<int>;
            m.GetView = gv == null ? null : (Func<int>)(() =>
            {
                try { return gv(); }
                catch (Exception ex) { ReportMenu(key, "ViewSwitch get", ex); return 0; }
            });
            m.SetView = sv == null ? null : (Action<int>)(i =>
            {
                try { sv(i); }
                catch (Exception ex) { ReportMenu(key, "ViewSwitch set", ex); ShowError(m.Title + ": " + Unwrap(ex).Message); }
            });
            m.HideAutoConfig = Bool(d, "hideAutoConfig");
            m.Shortcut = Bool(d, "shortcut");
            m.ShortcutLabel = Str(d, "shortcutLabel");
            m.ShortcutOrder = Int(d, "shortcutOrder", 100);
            m.Hotkey = Str(d, "hotkey") ?? "";
            m.OwnerPluginGuid = c.PluginGuid;
            // OnOpen/OnClose stay off the MenuDef: BridgeHost calls them itself (it watches the navigator), so a
            // navigator that also calls MenuDef.OnOpen/OnClose never runs a mod's handler twice.
            st.OnOpen = Raw(d, "onOpen") as Action;
            st.OnClose = Raw(d, "onClose") as Action;
            var rev = Raw(d, "dynRevision") as Func<int>;
            st.DynBuild = Raw(d, "dynBuild") as Action;
            if (st.DynBuild != null)
            {
                m.PagesRevision = () =>
                {
                    if (rev == null) return 0;
                    try { return rev(); }
                    catch (Exception ex) { ReportMenu(key, "DynamicPages revision", ex); return m.BuiltPagesRevision; }
                };
                m.RebuildPages = mm => BridgeHost.Rebuild(st);
            }
            else
            {
                m.PagesRevision = null;
                m.RebuildPages = null;
            }
        }
    }
}
