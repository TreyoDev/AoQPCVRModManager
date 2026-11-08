// AoQ Mod Manager v2: auto config pages built from a plugin's ConfigFile (WP5, spec 4.4).
//
// Every loaded plugin gets a page; sections (or ConfigurationManagerAttributes.Category) become headers. The page
// is rebuilt when the ConfigFile gains entries or an entry is marked/converted (PageDef.Revision), never per frame.
//
// Contract for the other packages:
//   AutoConfig.PageFor(PluginInfo) / PageForGuid(guid)   the cached auto config page ("All settings" tab, WP4)
//   AutoConfig.EntryFor(ConfigEntryBase, ownerName)       one row for a ConfigEntry (bridge .Setting(entry), WP4)
//   SettingMapper.Override = AutoConfig.MapForBridge      installed in HomeSubsystem.Init: the bridge's
//                                                         .Setting(entry) maps exactly like this page (WP4)
//   Bridge.AutoConfigHints (WP4)                          AsButton / HideInAutoConfig hints, read here
//   AutoConfig.CountVisible(ConfigFile)                   rows a page would show (Mods list hides plugins with 0)
//
// Writes: Set() assigns entry.BoxedValue (BepInEx's SaveOnConfigSet persists it). The manager never calls
// ConfigFile.Save() and never writes a value the user didn't change (another mod may change a value in memory only;
// the manager must not be what persists that).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using AoQModManager.Model;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Home
{
    internal static class AutoConfig
    {
        internal const string PageIdPrefix = "autoconfig:";

        private static readonly Dictionary<string, PageDef> pages = new Dictionary<string, PageDef>();
        /// ModMenu.HideInAutoConfig (kept by WP4 in Bridge.AutoConfigHints).
        internal static void HideInAutoConfig(ConfigEntryBase e) => Bridge.AutoConfigHints.MarkHidden(e);
        internal static bool IsHidden(ConfigEntryBase e) => Bridge.AutoConfigHints.IsHidden(e);

        internal static PageDef PageForGuid(string guid)
        {
            if (guid == null) return null;
            return Chainloader.PluginInfos.TryGetValue(guid, out var pi) ? PageFor(pi) : null;
        }

        /// The cached auto config page of a loaded plugin (null when it isn't loaded / has no ConfigFile).
        internal static PageDef PageFor(PluginInfo pi)
        {
            if (pi == null || pi.Metadata == null) return null;
            string guid = pi.Metadata.GUID;
            if (pages.TryGetValue(guid, out var cached)) return cached;
            var page = new PageDef(PageIdPrefix + guid, pi.Metadata.Name)
            {
                Origin = EntryOrigin.AutoConfig,
                IsSubPage = true,
                Description = null,
            };
            page.Revision = () => RevisionOf(pi);
            page.Build = p => BuildInto(p, pi);
            pages[guid] = page;
            return page;
        }

        private static ConfigFile ConfigOf(PluginInfo pi)
        {
            try { return pi?.Instance != null ? pi.Instance.Config : null; } catch { return null; }
        }

        private static int RevisionOf(PluginInfo pi)
        {
            var cfg = ConfigOf(pi);
            int n = cfg != null ? cfg.Count : -1;
            return unchecked(n * 7919 + ButtonHeuristics.Revision);
        }

        /// Visible rows (excluding headers) of a plugin's page: 0 = "no settings" (hidden unless ShowAllMods).
        internal static int CountVisible(PluginInfo pi)
        {
            var cfg = ConfigOf(pi);
            if (cfg == null) return 0;
            int n = 0;
            try { foreach (var kv in cfg) if (!IsHidden(kv.Value) && Browsable(kv.Value)) n++; } catch { }
            return n;
        }

        private sealed class Item
        {
            internal ConfigEntryBase Entry;
            internal string Category;
            internal int Order;
            internal int Index;
        }

        /// Section (Category) order of the manager's own settings page.
        internal static readonly string[] ManagerSections = { "Display", "Controls", "Privacy", "Updates", "Advanced" };

        /// Adds the auto config rows of pi to page (also used by the Mods list's per-mod page, under the manager block).
        internal static void BuildInto(PageDef page, PluginInfo pi)
        {
            var cfg = ConfigOf(pi);
            string owner = pi.Metadata.Name;
            if (cfg == null)
            {
                page.Add(TextRow("<i>This mod is not loaded, so its settings can't be shown.</i>", "NoSettings"));
                return;
            }
            var items = new List<Item>();
            int idx = 0;
            foreach (var kv in cfg)
            {
                var e = kv.Value;
                idx++;
                if (e == null || IsHidden(e) || !Browsable(e)) continue;
                var cm = CmAttributes.Of(e);
                items.Add(new Item { Entry = e, Category = cm.Category ?? e.Definition.Section ?? "", Order = cm.Order ?? 0, Index = idx });
            }
            if (items.Count == 0)
            {
                page.Add(TextRow("<i>" + Rich(owner) + " has no settings.</i>", "NoSettings"));
                return;
            }
            // Sections in first-seen order (the order the mod bound them), entries by Order (desc, like
            // ConfigurationManager) and then binding order.
            var sectionOrder = new List<string>();
            foreach (var it in items) if (!sectionOrder.Contains(it.Category)) sectionOrder.Add(it.Category);
            if (pi.Metadata.GUID == Plugin.PluginGuid)
            {
                // the manager's own page: a fixed section order (its subsystems bind in load order, not reading order)
                sectionOrder.Sort((a, b) =>
                {
                    int ia = Array.IndexOf(ManagerSections, a), ib = Array.IndexOf(ManagerSections, b);
                    return (ia < 0 ? 99 : ia).CompareTo(ib < 0 ? 99 : ib);
                });
            }
            items.Sort((a, b) =>
            {
                int c = sectionOrder.IndexOf(a.Category).CompareTo(sectionOrder.IndexOf(b.Category));
                if (c != 0) return c;
                c = b.Order.CompareTo(a.Order);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
            // Duplicate keys across sections get a section-qualified Id so harness names stay unique.
            var keyCount = new Dictionary<string, int>();
            foreach (var it in items) { string l = RawName(it.Entry); keyCount[l] = keyCount.TryGetValue(l, out int k) ? k + 1 : 1; }

            string current = null;
            foreach (var it in items)
            {
                if (it.Category != current)
                {
                    current = it.Category;
                    if (current.Length > 0)
                    {
                        string cat = current;
                        bool allAdvanced = items.TrueForAll(x => x.Category != cat || CmAttributes.Of(x.Entry).IsAdvanced == true);
                        page.Add(new EntryDef(EntryKind.Header, current)
                        {
                            Origin = EntryOrigin.AutoConfig, OwnerName = owner, Id = "Section_" + current, Layout = new LayoutSpec { RichText = Rich(current) },
                            Flags = allAdvanced ? EntryFlags.Advanced : EntryFlags.None,   // no empty header while advanced rows are hidden
                        });
                    }
                }
                EntryDef row;
                try { row = EntryFor(it.Entry, owner); }
                catch (Exception ex)
                {
                    Plugin.LogOnce("autocfg:" + owner + ":" + it.Entry.Definition, "Auto config: can't map " + owner + " " + it.Entry.Definition + ": " + ex.Message);
                    row = ReadOnlyRow(it.Entry, owner);
                }
                if (keyCount.TryGetValue(RawName(it.Entry), out int cnt) && cnt > 1 && (row.Id == null || row.Id == it.Entry.Definition.Key))
                    row.Id = it.Category + "_" + RawName(it.Entry);
                page.Add(row);
            }
        }

        private static bool Browsable(ConfigEntryBase e)
        {
            var cm = CmAttributes.Of(e);
            return cm.Browsable != false;
        }

        /// The pre-humanize name (DispName or raw key): row names and duplicate detection use it.
        private static string RawName(ConfigEntryBase e) => CmAttributes.Of(e).DispName ?? e.Definition.Key;

        /// Raw key -> readable label for entries without a DispName: CamelCase / snake_case split into words
        /// ("FlareColour" -> "Flare Colour", "VRBoost" -> "VR Boost", "max_titans" -> "Max titans"); bool-as-button
        /// keys lose a trailing "Now" ("RedFlareNow" -> "Red Flare"). Row names keep the raw key (stable for scripts).
        internal static string Humanize(string key, bool trigger)
        {
            if (string.IsNullOrEmpty(key)) return key ?? "";
            string k = key.Trim();
            if (trigger && k.Length > 3 && k.EndsWith("Now", StringComparison.Ordinal)) k = k.Substring(0, k.Length - 3).TrimEnd('_', ' ');
            if (k.IndexOf(' ') >= 0) return k;   // already words
            var sb = new System.Text.StringBuilder(k.Length + 8);
            for (int i = 0; i < k.Length; i++)
            {
                char c = k[i];
                if (c == '_' || c == '-' || c == '.') { if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' '); continue; }
                if (i > 0 && sb.Length > 0 && sb[sb.Length - 1] != ' ')
                {
                    char p = k[i - 1];
                    bool next = i + 1 < k.Length && char.IsLower(k[i + 1]);
                    if ((char.IsUpper(c) && (char.IsLower(p) || char.IsDigit(p))) ||          // fooBar, 2Bar
                        (char.IsUpper(c) && char.IsUpper(p) && next) ||                       // VRBoost -> VR Boost
                        (char.IsDigit(c) && char.IsLetter(p)))                                // Slot2
                        sb.Append(' ');
                }
                sb.Append(c);
            }
            string r = sb.ToString().Trim();
            if (r.Length == 0) return key;
            return char.ToUpperInvariant(r[0]) + r.Substring(1);
        }

        internal static string Rich(string s) => s == null ? "" : s.Replace("<", "<​");   // shows tags literally

        private static EntryDef TextRow(string rich, string id) => new EntryDef(EntryKind.Text, id)
        {
            Id = id, Origin = EntryOrigin.AutoConfig, Layout = new LayoutSpec { RichText = rich },
        };

        /// SettingMapper.Override (WP4): label null = derive it like the auto config page.
        internal static EntryDef MapForBridge(ConfigEntryBase e, string label)
        {
            if (e == null) return null;
            var d = EntryFor(e, OwnerOf(e.ConfigFile));
            if (!string.IsNullOrEmpty(label)) { d.Label = label; if (d.Id == e.Definition.Key) d.Id = null; }   // named by the bridge label, as before
            return d;
        }

        private static string OwnerOf(ConfigFile cfg)
        {
            if (cfg == null) return null;
            try { foreach (var pi in Chainloader.PluginInfos.Values) if (pi?.Instance != null && ReferenceEquals(pi.Instance.Config, cfg)) return pi.Metadata.Name; }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------ one entry -> one row

        /// One row for a ConfigEntry, following the spec 4.4 table. Throws only on BepInEx/reflection surprises
        /// (BuildInto catches and falls back to a read-only row).
        internal static EntryDef EntryFor(ConfigEntryBase e, string owner)
        {
            var cm = CmAttributes.Of(e);
            Type t = e.SettingType;
            string label = cm.DispName ?? Humanize(e.Definition.Key, false);
            EntryDef d;

            if (t == typeof(bool))
            {
                var b = (ConfigEntry<bool>)e;
                string rule = ButtonHeuristics.Detect(e);
                if (rule != null && !ButtonHeuristics.IsConverted(e) && cm.ReadOnly != true)
                    d = ButtonHeuristics.MakeTrigger(b, rule, cm.DispName ?? Humanize(e.Definition.Key, true), owner);
                else
                    d = Value(EntryKind.Toggle, label, e, owner, v => Convert.ToBoolean(v, CultureInfo.InvariantCulture));
                if (d.Kind == EntryKind.Toggle) d.Toggle = new ToggleSpec { Style = ToggleStyle.Switch };
            }
            else if (IsInteger(t) || IsReal(t))
            {
                var list = AcceptableList(e);
                if (list != null) d = ListChoice(label, e, owner, list);
                else
                {
                    bool integer = IsInteger(t);
                    d = Value(integer ? EntryKind.Int : EntryKind.Float, label, e, owner, v => ConvertNumber(v, t, e));
                    var ns = new NumberSpec { Integer = integer, Format = integer ? "0" : "0.###", Percent = cm.ShowRangeAsPercent == true };
                    if (TryRange(e, out double min, out double max)) { ns.Min = min; ns.Max = max; }
                    else
                    {
                        // keep values representable in the target type even without a range
                        TypeLimits(t, out ns.Min, out ns.Max);
                        if (double.IsInfinity(ns.Min) || double.IsInfinity(ns.Max) || ns.Max - ns.Min > 1e15) { ns.Min = double.NegativeInfinity; ns.Max = double.PositiveInfinity; }
                    }
                    if (integer) ns.Step = 1;
                    if (ns.Percent) ns.Format = "0%";
                    d.Number = ns;
                }
            }
            else if (t == typeof(string))
            {
                var list = AcceptableList(e);
                if (list != null) d = ListChoice(label, e, owner, list);
                else if (IsKeyNameEntry(e))
                {
                    d = Value(EntryKind.KeyBindName, label, e, owner, v => v == null ? "" : v.ToString());
                    d.Text = new TextSpec { Layout = KeyboardLayout.Name, Validate = ValidateKeyName };
                }
                else
                {
                    d = Value(EntryKind.TextField, label, e, owner, v => v == null ? "" : v.ToString());
                    d.Text = new TextSpec { Layout = KeyboardLayout.Full };
                }
            }
            else if (t == typeof(KeyCode))   // before the enum branch: KeyCode is an enum
            {
                d = Value(EntryKind.KeyBind, label, e, owner, v => v is KeyCode k ? k : v is string s ? (KeyCode)Enum.Parse(typeof(KeyCode), s, true) : (KeyCode)Convert.ToInt32(v, CultureInfo.InvariantCulture));
                d.KeyBind = new KeyBindSpec { Kind = KeyBindKind.KeyCode };
            }
            else if (t.IsEnum)
            {
                if (t.IsDefined(typeof(FlagsAttribute), false)) d = FlagsChoice(label, e, owner, t);
                else d = ListChoice(label, e, owner, AcceptableList(e) ?? (IList)Enum.GetValues(t));
            }
            else if (t == typeof(KeyboardShortcut))
            {
                d = Value(EntryKind.KeyBind, label, e, owner, v => v is KeyboardShortcut ks ? ks : v is KeyCode k ? new KeyboardShortcut(k) : v is string s ? KeyboardShortcut.Deserialize(s) : KeyboardShortcut.Empty);
                d.KeyBind = new KeyBindSpec { Kind = KeyBindKind.KeyboardShortcut };
            }
            else if (t == typeof(Color))
            {
                d = Value(EntryKind.Color, label, e, owner, v => (Color)v);
                d.Color = new ColorSpec { Alpha = true };
            }
            else if (t == typeof(Vector2) || t == typeof(Vector3) || t == typeof(Vector4))
            {
                d = Value(EntryKind.Vector, label, e, owner, v => ConvertVector(v, t));
                d.Vector = new VectorSpec { Dimensions = t == typeof(Vector2) ? 2 : t == typeof(Vector3) ? 3 : 4 };
            }
            else if (t == typeof(Quaternion))
            {
                // shown as Euler angles: the row's value type is Vector3, Set accepts a Vector3 (Euler) or a Quaternion
                d = new EntryDef(EntryKind.Vector, label)
                {
                    Origin = EntryOrigin.AutoConfig, OwnerName = owner, Config = e, ValueType = typeof(Vector3),
                    Get = () => ((Quaternion)e.BoxedValue).eulerAngles,
                    Set = v => e.BoxedValue = v is Quaternion q ? q : Quaternion.Euler((Vector3)ConvertVector(v, typeof(Vector3))),
                    Vector = new VectorSpec { Dimensions = 3, IsQuaternion = true, Step = 1f },
                };
            }
            else if (TomlTypeConverter.CanConvert(t))
            {
                // any other type with a TomlTypeConverter: text field over the serialized string
                d = new EntryDef(EntryKind.TextField, label)
                {
                    Origin = EntryOrigin.AutoConfig, OwnerName = owner, Config = e, ValueType = typeof(string),
                    Get = () => TomlTypeConverter.ConvertToString(e.BoxedValue, t),
                    Set = v => e.BoxedValue = TomlTypeConverter.ConvertToValue(v == null ? "" : v.ToString(), t),
                    Text = new TextSpec
                    {
                        Layout = KeyboardLayout.Full,
                        Validate = s => { try { TomlTypeConverter.ConvertToValue(s ?? "", t); return null; } catch (Exception ex) { return "Not a valid " + t.Name + ": " + ex.Message; } },
                    },
                };
            }
            else d = ReadOnlyRow(e, owner);

            Decorate(d, e, cm);
            // humanized label: keep the row name on the raw key so harness/script names don't change
            if (cm.DispName == null && d.Id == null && d.Label != e.Definition.Key) d.Id = e.Definition.Key;
            return d;
        }

        private static EntryDef Value(EntryKind kind, string label, ConfigEntryBase e, string owner, Func<object, object> convert)
            => new EntryDef(kind, label)
            {
                Origin = EntryOrigin.AutoConfig,
                OwnerName = owner,
                Config = e,
                ValueType = e.SettingType,
                Get = () => e.BoxedValue,
                Set = v => e.BoxedValue = convert(v),
            };

        private static EntryDef ReadOnlyRow(ConfigEntryBase e, string owner) => new EntryDef(EntryKind.ReadOnlyValue, CmAttributes.Of(e).DispName ?? Humanize(e.Definition.Key, false))
        {
            Id = CmAttributes.Of(e).DispName == null ? e.Definition.Key : null,
            Origin = EntryOrigin.AutoConfig, OwnerName = owner, Config = e, ValueType = e.SettingType,
            Get = () => e.BoxedValue,
            Flags = EntryFlags.ReadOnly,
            Status = new StatusSpec { Value = () => { var v = e.BoxedValue; return v == null ? "(null)" : Convert.ToString(v, CultureInfo.InvariantCulture); } },
        };

        /// Choice over a fixed list of values (AcceptableValueList<T> or enum values). Get/Set carry the real value.
        private static EntryDef ListChoice(string label, ConfigEntryBase e, string owner, IList values)
        {
            var arr = new object[values.Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = values[i];
            var names = new string[arr.Length];
            for (int i = 0; i < arr.Length; i++) names[i] = arr[i] == null ? "(none)" : Convert.ToString(arr[i], CultureInfo.InvariantCulture);
            var d = new EntryDef(EntryKind.Choice, label)
            {
                Origin = EntryOrigin.AutoConfig, OwnerName = owner, Config = e, ValueType = e.SettingType,
                Get = () => e.BoxedValue,
                Set = v => e.BoxedValue = ConvertTo(v, e.SettingType),
            };
            d.Choice = new ChoiceSpec
            {
                Options = () => names,
                GetIndex = () => { var cur = e.BoxedValue; for (int i = 0; i < arr.Length; i++) if (Equals(arr[i], cur)) return i; return -1; },
                SetIndex = i => { if (i >= 0 && i < arr.Length) e.BoxedValue = arr[i]; },
            };
            return d;
        }

        private static EntryDef FlagsChoice(string label, ConfigEntryBase e, string owner, Type t)
        {
            var names = new List<string>();
            var vals = new List<long>();
            foreach (var v in Enum.GetValues(t))
            {
                long l = Convert.ToInt64(v, CultureInfo.InvariantCulture);
                if (l == 0 || vals.Contains(l)) continue;
                names.Add(Enum.GetName(t, v)); vals.Add(l);
            }
            var na = names.ToArray();
            return new EntryDef(EntryKind.Flags, label)
            {
                Origin = EntryOrigin.AutoConfig, OwnerName = owner, Config = e, ValueType = t,
                Get = () => e.BoxedValue,
                Set = v => e.BoxedValue = v != null && v.GetType() == t ? v : Enum.ToObject(t, Convert.ToInt64(v, CultureInfo.InvariantCulture)),
                Choice = new ChoiceSpec { Options = () => na, FlagValues = vals.ToArray() },
            };
        }

        private static void Decorate(EntryDef d, ConfigEntryBase e, CmAttributes cm)
        {
            string desc = cm.Description ?? e.Description?.Description;
            string defText = DefaultText(e);
            string range = RangeText(e);
            if (!string.IsNullOrEmpty(desc)) d.Tooltip = desc.Trim();
            var info = new System.Text.StringBuilder();
            if (!string.IsNullOrEmpty(desc)) info.Append(Rich(desc.Trim())).Append("\n\n");
            info.Append("<b>Setting:</b> [").Append(Rich(e.Definition.Section)).Append("] ").Append(Rich(e.Definition.Key));
            if (defText != null) info.Append("\n<b>Default:</b> ").Append(Rich(defText));
            if (range != null) info.Append("\n<b>Allowed:</b> ").Append(Rich(range));
            if (d.Trigger != null && d.Trigger.DetectedBy != null) info.Append("\n<i>Shown as a button (").Append(d.Trigger.DetectedBy).Append(").</i>");
            // (i) only where the tooltip can't hold it all (2 footer lines)
            if (desc != null && desc.Length > 110) d.Info = info.ToString();
            if (cm.ReadOnly == true) d.Flags |= EntryFlags.ReadOnly;
            if (cm.IsAdvanced == true) d.Flags |= EntryFlags.Advanced;
            if (d.Trigger != null && d.Tooltip == null) d.Tooltip = "Runs once when clicked.";
        }

        private static string DefaultText(ConfigEntryBase e)
        {
            try
            {
                var v = e.DefaultValue;
                if (v == null) return null;
                if (v is string s) return s.Length == 0 ? "(empty)" : s;
                return TomlTypeConverter.CanConvert(e.SettingType) ? TomlTypeConverter.ConvertToString(v, e.SettingType) : v.ToString();
            }
            catch { return null; }
        }

        private static string RangeText(ConfigEntryBase e)
        {
            try { return e.Description?.AcceptableValues?.ToDescriptionString()?.TrimStart('#', ' '); } catch { return null; }
        }

        // ------------------------------------------------------------------ type helpers

        private static bool IsInteger(Type t) => t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) ||
                                                 t == typeof(sbyte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort);
        private static bool IsReal(Type t) => t == typeof(float) || t == typeof(double) || t == typeof(decimal);

        private static void TypeLimits(Type t, out double min, out double max)
        {
            min = double.NegativeInfinity; max = double.PositiveInfinity;
            if (t == typeof(byte)) { min = byte.MinValue; max = byte.MaxValue; }
            else if (t == typeof(sbyte)) { min = sbyte.MinValue; max = sbyte.MaxValue; }
            else if (t == typeof(short)) { min = short.MinValue; max = short.MaxValue; }
            else if (t == typeof(ushort)) { min = ushort.MinValue; max = ushort.MaxValue; }
            else if (t == typeof(uint) || t == typeof(ulong)) { min = 0; }
        }

        private static object ConvertNumber(object v, Type t, ConfigEntryBase e)
        {
            double x = v is string s ? double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture) : Convert.ToDouble(v, CultureInfo.InvariantCulture);
            if (double.IsNaN(x) || double.IsInfinity(x)) throw new ArgumentException("not a number");
            if (TryRange(e, out double min, out double max)) x = Math.Max(min, Math.Min(max, x));
            TypeLimits(t, out double tmin, out double tmax);
            x = Math.Max(tmin, Math.Min(tmax, x));
            if (IsInteger(t)) x = Math.Round(x, MidpointRounding.AwayFromZero);
            if (t == typeof(long) && (x > long.MaxValue || x < long.MinValue)) throw new ArgumentException("out of range");
            return Convert.ChangeType(x, t, CultureInfo.InvariantCulture);
        }

        private static object ConvertTo(object v, Type t)
        {
            if (v == null) return null;
            if (t.IsInstanceOfType(v)) return v;
            if (t.IsEnum) return v is string s ? Enum.Parse(t, s, true) : Enum.ToObject(t, Convert.ToInt64(v, CultureInfo.InvariantCulture));
            if (v is string str && TomlTypeConverter.CanConvert(t)) return TomlTypeConverter.ConvertToValue(str, t);
            return Convert.ChangeType(v, t, CultureInfo.InvariantCulture);
        }

        private static object ConvertVector(object v, Type t)
        {
            Vector4 x;
            if (v is Vector2 a) x = a; else if (v is Vector3 b) x = b; else if (v is Vector4 c) x = c;
            else if (v is Quaternion q) x = q.eulerAngles;
            else throw new ArgumentException("not a vector: " + (v?.GetType().Name ?? "null"));
            if (t == typeof(Vector2)) return (Vector2)x;
            if (t == typeof(Vector3)) return (Vector3)x;
            return x;
        }

        /// AcceptableValueList<T>.AcceptableValues as an IList, or null.
        private static IList AcceptableList(ConfigEntryBase e)
        {
            var av = e.Description?.AcceptableValues;
            if (av == null) return null;
            var at = av.GetType();
            if (!at.IsGenericType || at.GetGenericTypeDefinition() != typeof(AcceptableValueList<>)) return null;
            var p = at.GetProperty("AcceptableValues", BindingFlags.Public | BindingFlags.Instance);
            var list = p?.GetValue(av, null) as IList;
            return list != null && list.Count > 0 ? list : null;
        }

        /// AcceptableValueRange<T> limits.
        internal static bool TryRange(ConfigEntryBase e, out double min, out double max)
        {
            min = double.NegativeInfinity; max = double.PositiveInfinity;
            var av = e.Description?.AcceptableValues;
            if (av == null) return false;
            var at = av.GetType();
            if (!at.IsGenericType || at.GetGenericTypeDefinition() != typeof(AcceptableValueRange<>)) return false;
            try
            {
                min = Convert.ToDouble(at.GetProperty("MinValue").GetValue(av, null), CultureInfo.InvariantCulture);
                max = Convert.ToDouble(at.GetProperty("MaxValue").GetValue(av, null), CultureInfo.InvariantCulture);
                return min <= max;
            }
            catch { min = double.NegativeInfinity; max = double.PositiveInfinity; return false; }
        }

        /// string entries whose key ends with Key/Hotkey and whose value is empty or a KeyCode name (string hotkeys).
        private static bool IsKeyNameEntry(ConfigEntryBase e)
        {
            string key = e.Definition.Key ?? "";
            if (!key.EndsWith("Key", StringComparison.OrdinalIgnoreCase) && !key.EndsWith("Hotkey", StringComparison.OrdinalIgnoreCase)) return false;
            return ValidateKeyName(e.BoxedValue as string) == null;
        }

        private static string ValidateKeyName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Trim().Length == 0) return null;
            try { Enum.Parse(typeof(KeyCode), s.Trim(), true); return null; }
            catch { return "Not a key name (examples: F8, Insert, Keypad5); empty = off"; }
        }

        // ------------------------------------------------------------------ ConfigurationManagerAttributes (duck-typed)

        /// Any tag object whose type is named ConfigurationManagerAttributes (each mod has its own copy). Fields or
        /// properties: Browsable, ReadOnly, Order, DispName, Category, IsAdvanced, Description, ShowRangeAsPercent.
        internal sealed class CmAttributes
        {
            internal bool? Browsable, ReadOnly, IsAdvanced, ShowRangeAsPercent;
            internal int? Order;
            internal string DispName, Category, Description;

            private static readonly CmAttributes None = new CmAttributes();
            private static readonly Dictionary<ConfigEntryBase, CmAttributes> cache = new Dictionary<ConfigEntryBase, CmAttributes>();

            internal static CmAttributes Of(ConfigEntryBase e)
            {
                if (e == null) return None;
                if (cache.TryGetValue(e, out var c)) return c;
                c = None;
                try
                {
                    var tags = e.Description?.Tags;
                    if (tags != null)
                        foreach (var t in tags)
                            if (t != null && t.GetType().Name == "ConfigurationManagerAttributes") { c = Read(t); break; }
                }
                catch (Exception ex) { Plugin.LogOnce("cmattr:" + e.Definition, "ConfigurationManagerAttributes of " + e.Definition + " unreadable: " + ex.Message); }
                cache[e] = c;
                return c;
            }

            private static CmAttributes Read(object o)
            {
                var r = new CmAttributes();
                r.Browsable = Get(o, "Browsable") as bool?;
                r.ReadOnly = Get(o, "ReadOnly") as bool?;
                r.IsAdvanced = Get(o, "IsAdvanced") as bool?;
                r.ShowRangeAsPercent = Get(o, "ShowRangeAsPercent") as bool?;
                var ord = Get(o, "Order");
                if (ord != null) try { r.Order = Convert.ToInt32(ord, CultureInfo.InvariantCulture); } catch { }
                r.DispName = NonEmpty(Get(o, "DispName") as string);
                r.Category = NonEmpty(Get(o, "Category") as string);
                r.Description = NonEmpty(Get(o, "Description") as string);
                return r;
            }

            private static string NonEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

            private static object Get(object o, string name)
            {
                const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                var t = o.GetType();
                var f = t.GetField(name, F);
                if (f != null) return f.GetValue(o);
                var p = t.GetProperty(name, F);
                return p != null && p.GetIndexParameters().Length == 0 ? p.GetValue(o, null) : null;
            }
        }
    }
}
