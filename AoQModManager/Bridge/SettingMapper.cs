// AoQ Mod Manager v2: ConfigEntry -> EntryDef for PageBuilder.Setting(entry) (WP4), and the auto config hints set
// through the bridge (ModMenu.AsButton / HideInAutoConfig).
//
// Spec 4.2: Setting() chooses the widget "exactly like the auto config page (5.6)". The auto config mapping is WP5's
// (Home/AutoConfig.cs, with ConfigurationManagerAttributes and the bool-as-button heuristics); WP5 plugs it in by
// setting SettingMapper.Override in its Init. Until then (or if Override returns null / throws) Default() maps the
// spec 4.4 table without the heuristics, so Setting() always works.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using AoQModManager.Model;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Bridge
{
    /// Explicit auto config hints from the bridge (rule 1 of spec 4.4) plus the ConfigDescription tag form.
    internal static class AutoConfigHints
    {
        private static readonly HashSet<ConfigEntryBase> buttons = new HashSet<ConfigEntryBase>();
        private static readonly HashSet<ConfigEntryBase> hidden = new HashSet<ConfigEntryBase>();

        /// Bumped on every change; auto config pages rebuild when it differs.
        internal static int Revision { get; private set; }
        internal static int ButtonCount => buttons.Count;
        internal static int HiddenCount => hidden.Count;

        internal static void MarkButton(ConfigEntryBase e) { if (e != null && buttons.Add(e)) Revision++; }
        internal static void MarkHidden(ConfigEntryBase e) { if (e != null && hidden.Add(e)) Revision++; }

        /// ModMenu.AsButton(entry), or a ConfigDescription tag string "button" / "aoqmm:button" (bool entries only).
        internal static bool IsExplicitButton(ConfigEntryBase e)
        {
            if (e == null || e.SettingType != typeof(bool)) return false;
            if (buttons.Contains(e)) return true;
            var tags = e.Description?.Tags;
            if (tags == null) return false;
            foreach (var t in tags)
                if (t is string s && (string.Equals(s, "button", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(s, "aoqmm:button", StringComparison.OrdinalIgnoreCase)))
                    return true;
            return false;
        }

        /// ModMenu.HideInAutoConfig(entry).
        internal static bool IsHidden(ConfigEntryBase e) => e != null && hidden.Contains(e);
    }

    internal static class SettingMapper
    {
        /// WP5's auto config mapper (label may be null = derive it). Return null to fall back to Default.
        internal static Func<ConfigEntryBase, string, EntryDef> Override;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static EntryDef Map(ConfigEntryBase cfg, string label)
        {
            var o = Override;
            if (o != null)
            {
                try
                {
                    var r = o(cfg, label);
                    if (r != null) return r;
                }
                catch (Exception e) { Plugin.LogOnce("bridge:mapper", "auto config mapper failed for " + Key(cfg) + ": " + e.Message); }
            }
            return Default(cfg, label);
        }

        internal static string Key(ConfigEntryBase cfg) => cfg?.Definition != null ? cfg.Definition.Section + "." + cfg.Definition.Key : "?";

        private static bool IsInteger(Type t) =>
            t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(sbyte) ||
            t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort);

        private static bool IsReal(Type t) => t == typeof(float) || t == typeof(double) || t == typeof(decimal);

        /// AcceptableValueRange<T>.MinValue/MaxValue as doubles (false when there is no range).
        internal static bool TryRange(ConfigEntryBase cfg, out double min, out double max)
        {
            min = double.NegativeInfinity; max = double.PositiveInfinity;
            var av = cfg.Description?.AcceptableValues;
            if (av == null) return false;
            var t = av.GetType();
            if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(AcceptableValueRange<>)) return false;
            try
            {
                min = Convert.ToDouble(t.GetProperty("MinValue").GetValue(av, null), Inv);
                max = Convert.ToDouble(t.GetProperty("MaxValue").GetValue(av, null), Inv);
                return true;
            }
            catch { return false; }
        }

        /// AcceptableValueList<T>.AcceptableValues (null when there is no list).
        internal static Array ListValues(ConfigEntryBase cfg)
        {
            var av = cfg.Description?.AcceptableValues;
            if (av == null) return null;
            var t = av.GetType();
            if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(AcceptableValueList<>)) return null;
            try { return t.GetProperty("AcceptableValues").GetValue(av, null) as Array; } catch { return null; }
        }

        /// The spec 4.4 table (without WP5's ConfigurationManagerAttributes and bool-as-button rules 2-4).
        internal static EntryDef Default(ConfigEntryBase cfg, string label)
        {
            var t = cfg.SettingType;
            label = string.IsNullOrEmpty(label) ? (cfg.Definition != null ? cfg.Definition.Key : "?") : label;
            EntryDef e;
            var list = ListValues(cfg);

            if (t == typeof(bool))
            {
                if (AutoConfigHints.IsExplicitButton(cfg))
                {
                    e = new EntryDef(EntryKind.Trigger, label);
                    e.Trigger = new TriggerSpec { ButtonEntry = cfg as ConfigEntry<bool>, ButtonText = "Run", DetectedBy = "explicit" };
                }
                else
                {
                    e = new EntryDef(EntryKind.Toggle, label) { Toggle = new ToggleSpec() };
                }
            }
            else if (list != null && list.Length > 0)
            {
                var names = new string[list.Length];
                for (int i = 0; i < names.Length; i++) names[i] = Convert.ToString(list.GetValue(i), Inv);
                e = new EntryDef(EntryKind.Choice, label);
                var en = e;
                e.Choice = new ChoiceSpec
                {
                    Options = () => names,
                    GetIndex = () => en.Get != null ? Array.IndexOf(list, en.Get()) : -1,
                    SetIndex = i => { if (i >= 0 && i < list.Length) en.Set?.Invoke(list.GetValue(i)); },
                };
            }
            else if (IsInteger(t) || IsReal(t))
            {
                e = new EntryDef(IsInteger(t) ? EntryKind.Int : EntryKind.Float, label);
                var n = new NumberSpec { Integer = IsInteger(t), Format = IsInteger(t) ? "0" : "0.###" };
                if (TryRange(cfg, out var mn, out var mx)) { n.Min = mn; n.Max = mx; }
                e.Number = n;
            }
            else if (t == typeof(string))
            {
                e = new EntryDef(EntryKind.TextField, label) { Text = new TextSpec() };
            }
            else if (t.IsEnum)
            {
                bool flags = t.IsDefined(typeof(FlagsAttribute), false);
                var names = Enum.GetNames(t);
                var values = Enum.GetValues(t);
                e = new EntryDef(flags ? EntryKind.Flags : EntryKind.Choice, label);
                var en = e;
                var ch = new ChoiceSpec { Options = () => names };
                if (flags)
                {
                    ch.FlagValues = new long[values.Length];
                    for (int i = 0; i < values.Length; i++) ch.FlagValues[i] = Convert.ToInt64(values.GetValue(i), Inv);
                }
                else
                {
                    ch.GetIndex = () => en.Get != null ? Array.IndexOf(values, en.Get()) : -1;
                    ch.SetIndex = i => { if (i >= 0 && i < values.Length) en.Set?.Invoke(values.GetValue(i)); };
                }
                e.Choice = ch;
            }
            else if (t == typeof(KeyCode) || t == typeof(KeyboardShortcut))
            {
                e = new EntryDef(EntryKind.KeyBind, label)
                {
                    KeyBind = new KeyBindSpec { Kind = t == typeof(KeyCode) ? KeyBindKind.KeyCode : KeyBindKind.KeyboardShortcut },
                };
            }
            else if (t == typeof(Color))
            {
                e = new EntryDef(EntryKind.Color, label) { Color = new ColorSpec { Alpha = true } };
            }
            else if (t == typeof(Vector2) || t == typeof(Vector3) || t == typeof(Vector4) || t == typeof(Quaternion))
            {
                e = new EntryDef(EntryKind.Vector, label)
                {
                    Vector = new VectorSpec
                    {
                        Dimensions = t == typeof(Vector2) ? 2 : t == typeof(Vector4) ? 4 : 3,
                        IsQuaternion = t == typeof(Quaternion),
                    },
                };
            }
            else if (TomlTypeConverter.CanConvert(t))
            {
                // any other type with a converter: text field over the serialized string, validated by the converter
                e = new EntryDef(EntryKind.TextField, label) { Text = new TextSpec() };
                e.Config = cfg;
                e.ValueType = typeof(string);
                e.Get = WireReader.GuardGet(e, () => TomlTypeConverter.ConvertToString(cfg.BoxedValue, t));
                e.Set = WireReader.GuardSet(e, v => cfg.BoxedValue = TomlTypeConverter.ConvertToValue(v as string ?? "", t));
                e.Text.Validate = s =>
                {
                    try { TomlTypeConverter.ConvertToValue(s ?? "", t); return null; }
                    catch (Exception ex) { return "Not a valid " + t.Name + ": " + WireReader.Unwrap(ex).Message; }
                };
                Finish(e, cfg);
                return e;
            }
            else
            {
                e = new EntryDef(EntryKind.ReadOnlyValue, label) { Flags = EntryFlags.ReadOnly };
                e.Status = new StatusSpec { Value = () => { try { return Convert.ToString(cfg.BoxedValue, Inv); } catch { return "?"; } } };
            }

            e.Config = cfg;
            e.ValueType = t;
            e.Get = WireReader.GuardGet(e, () => cfg.BoxedValue);
            if (e.Kind != EntryKind.ReadOnlyValue)
                e.Set = WireReader.GuardSet(e, v => cfg.BoxedValue = WireReader.Coerce(v, t));
            Finish(e, cfg);
            return e;
        }

        private static void Finish(EntryDef e, ConfigEntryBase cfg)
        {
            var desc = cfg.Description?.Description;
            if (!string.IsNullOrEmpty(desc)) e.Tooltip = desc;
            e.Origin = EntryOrigin.AutoConfig;
        }
    }
}
