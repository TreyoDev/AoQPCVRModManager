// WP5 probe: no menu API, only ConfigEntries. Covers every row of the spec 4.4 auto config table,
// ConfigurationManagerAttributes (duck-typed, own copy below) and the bool-as-button rules 1-4 plus the 1 s
// self-correction (Actions.Mislabelled is never reset by this mod).
// Harness: get MMLegacyProbe.Plugin.Fired_DoThing   /   call MMLegacyProbe.Plugin Counts
using System;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace MMLegacyProbe
{
    [Flags] public enum Parts { None = 0, Head = 1, Arms = 2, Legs = 4, Tail = 8 }
    public enum Difficulty { Easy, Normal, Hard, Titan }

    /// A custom type with its own TomlTypeConverter ("any other type with a converter" row).
    public struct Pair
    {
        public int A, B;
        public override string ToString() => A + "x" + B;
        public static Pair Parse(string s)
        {
            var p = s.Split('x');
            if (p.Length != 2) throw new FormatException("expected AxB");
            return new Pair { A = int.Parse(p[0].Trim()), B = int.Parse(p[1].Trim()) };
        }
    }

    /// Same shape as BepInEx.ConfigurationManager's class (every mod carries its own copy).
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? Browsable;
        public bool? ReadOnly;
        public int? Order;
        public string DispName;
        public string Category;
        public bool? IsAdvanced;
        public string Description;
        public bool? ShowRangeAsPercent;
    }

    [BepInPlugin("aoqmm.test.legacyprobe", "_MMLegacyProbe", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        public static int Fired_DoThing, Fired_ResetNow, Fired_Beep, Fired_Colon, Fired_Tagged, Fired_Mislabelled;
        public static ConfigEntry<bool> Mislabelled, DoThing, ResetNow, Beep, Colon, Tagged, NotAButton, TrueNow;
        public static ConfigEntry<int> Count;

        private void Awake()
        {
            // ---- values
            Config.Bind("General", "Enabled", true, "A plain toggle.");
            Count = Config.Bind("General", "Count", 5, "An int without a range.");
            Config.Bind("General", "Range", 50, new ConfigDescription("An int with a range.", new AcceptableValueRange<int>(0, 100)));
            Config.Bind("General", "Speed", 1.5f, new ConfigDescription("A float with a range.", new AcceptableValueRange<float>(0.1f, 10f)));
            Config.Bind("General", "Percent", 0.5f, new ConfigDescription("A float shown as percent.", new AcceptableValueRange<float>(0f, 1f),
                new ConfigurationManagerAttributes { ShowRangeAsPercent = true }));
            Config.Bind("General", "Precise", 0.25d, "A double.");
            Config.Bind("General", "Big", 123456789L, "A long.");
            Config.Bind("General", "Small", (byte)7, "A byte.");
            Config.Bind("General", "Preset", 4, new ConfigDescription("An int from a list.", new AcceptableValueList<int>(1, 2, 4, 8)));
            Config.Bind("General", "Name", "hello", "A free string.");
            Config.Bind("General", "Mode", "Normal", new ConfigDescription("A string from a list.", new AcceptableValueList<string>("Easy", "Normal", "Hard")));
            Config.Bind("General", "ToggleKey", "F8", "A hotkey-name string.");
            Config.Bind("General", "EmptyHotkey", "", "A hotkey-name string that is off.");
            Config.Bind("General", "Difficulty", Difficulty.Normal, "An enum.");
            Config.Bind("General", "Parts", Parts.Head | Parts.Legs, "A [Flags] enum.");
            Config.Bind("General", "OpenKey", KeyCode.F7, "A KeyCode.");
            Config.Bind("General", "Shortcut", new KeyboardShortcut(KeyCode.K, KeyCode.LeftControl), "A KeyboardShortcut.");
            Config.Bind("General", "Tint", new Color(0.2f, 0.6f, 0.9f, 1f), "A colour.");
            Config.Bind("General", "Offset2", new Vector2(1, 2), "A Vector2.");
            Config.Bind("General", "Offset3", new Vector3(1, 2, 3), "A Vector3.");
            Config.Bind("General", "Offset4", new Vector4(1, 2, 3, 4), "A Vector4.");
            Config.Bind("General", "Rotation", Quaternion.Euler(0, 90, 0), "A Quaternion (shown as Euler).");
            if (!TomlTypeConverter.CanConvert(typeof(Pair)))
                TomlTypeConverter.AddConverter(typeof(Pair), new TypeConverter
                {
                    ConvertToString = (o, t) => o.ToString(),
                    ConvertToObject = (s, t) => Pair.Parse(s),
                });
            Config.Bind("General", "Size", new Pair { A = 3, B = 4 }, "A custom type with a TomlTypeConverter.");

            // ---- ConfigurationManagerAttributes
            Config.Bind("Attributes", "HiddenOne", 1, new ConfigDescription("Browsable=false: never shown.", null, new ConfigurationManagerAttributes { Browsable = false }));
            Config.Bind("Attributes", "Locked", 3, new ConfigDescription("ReadOnly.", null, new ConfigurationManagerAttributes { ReadOnly = true }));
            Config.Bind("Attributes", "Renamed", 2, new ConfigDescription("Has a DispName and a high Order.", null, new ConfigurationManagerAttributes { DispName = "Pretty Name", Order = 10 }));
            Config.Bind("Attributes", "Moved", 4, new ConfigDescription("Category override.", null, new ConfigurationManagerAttributes { Category = "Custom Category" }));
            Config.Bind("Attributes", "Expert", 5, new ConfigDescription("IsAdvanced: only with Show advanced.", null, new ConfigurationManagerAttributes { IsAdvanced = true }));
            Config.Bind("Attributes", "Described", 6, new ConfigDescription("original", null, new ConfigurationManagerAttributes { Description = "Description from the attribute." }));

            // ---- bool-as-button rules
            DoThing = Button("Actions", "DoThing", "Does a thing (section Actions).", () => Fired_DoThing++);
            Mislabelled = Config.Bind("Actions", "Mislabelled", false, "In Actions, but a real toggle: this mod never resets it.");
            Mislabelled.SettingChanged += (_, __) => { if (Mislabelled.Value) Fired_Mislabelled++; };
            ResetNow = Button("Buttons", "ResetNow", "Key ends in Now.", () => Fired_ResetNow++);
            Beep = Button("Buttons", "Beep", "A button: beeps.", () => Fired_Beep++);
            Colon = Button("Buttons", "Colon", "Button: also a button.", () => Fired_Colon++);
            Tagged = Config.Bind("Buttons", "Tagged", false, new ConfigDescription("Tag \"button\".", null, "button"));
            Hook(Tagged, () => Fired_Tagged++);
            NotAButton = Config.Bind("Buttons", "NotAButton", false, "A plain toggle in a section that has buttons.");
            TrueNow = Config.Bind("Buttons", "StartsTrueNow", true, "Ends in Now but defaults to true: a toggle.");
            Logger.LogInfo("_MMLegacyProbe ready: " + Config.Count + " entries");
        }

        private ConfigEntry<bool> Button(string section, string key, string desc, Action fired)
        {
            var e = Config.Bind(section, key, false, desc);
            Hook(e, fired);
            return e;
        }

        private static void Hook(ConfigEntry<bool> e, Action fired)
        {
            e.SettingChanged += (_, __) =>
            {
                if (!e.Value) return;
                e.Value = false;   // the bool-as-button convention
                fired();
            };
            if (e.Value) e.Value = false;
        }

        public static string Counts() =>
            "DoThing=" + Fired_DoThing + " ResetNow=" + Fired_ResetNow + " Beep=" + Fired_Beep + " Colon=" + Fired_Colon +
            " Tagged=" + Fired_Tagged + " Mislabelled=" + Fired_Mislabelled + " MislabelledValue=" + Mislabelled.Value;
    }
}
