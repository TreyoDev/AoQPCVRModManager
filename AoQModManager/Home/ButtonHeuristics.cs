// AoQ Mod Manager v2: bool-as-button detection with the 1 s self-correction (WP5, spec 4.4).
//
// Rules (default value must be false for 2-4):
//   1. explicit: ModMenu.AsButton(entry) or a ConfigDescription tag string "button" / "aoqmm:button"
//      (both read from WP4's Bridge.AutoConfigHints);
//   2. section named "Actions" (common convention);
//   3. description starting with "A button" or "Button:" (common convention);
//   4. key ending in "Now" (e.g. UnRevive RecenterNow).
// A detected trigger sets Value = true on click. If the value is still true one second later the mod does not use the
// convention: the row becomes a normal toggle for the session and one log line names the entry.
// Main thread only. Tick() is driven by HomeRunner.Update.
using System;
using System.Collections.Generic;
using System.Text;
using AoQModManager.Model;
using AoQModManager.Services;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Home
{
    internal static class ButtonHeuristics
    {
        internal const string RuleExplicit = "explicit";
        internal const string RuleSection = "section Actions";
        internal const string RuleDescription = "description";
        internal const string RuleNow = "key ends in Now";
        internal const float CorrectionSeconds = 1f;

        private static readonly HashSet<ConfigEntryBase> converted = new HashSet<ConfigEntryBase>();
        private struct Pending { internal ConfigEntry<bool> Entry; internal float Due; internal string Owner; }
        private static readonly List<Pending> pending = new List<Pending>();

        private static int convertedRevision;
        /// Bumped when an entry is marked explicit (bridge) or converted to a toggle (auto config pages rebuild).
        internal static int Revision => convertedRevision * 131 + Bridge.AutoConfigHints.Revision;

        /// ModMenu.AsButton(entry): the bridge (WP4) keeps the explicit hints in Bridge.AutoConfigHints.
        internal static void MarkExplicit(ConfigEntryBase e) => Bridge.AutoConfigHints.MarkButton(e);

        internal static bool IsConverted(ConfigEntryBase e) => e != null && converted.Contains(e);

        /// The rule that makes this entry a trigger, or null (toggle). Never throws.
        internal static string Detect(ConfigEntryBase e)
        {
            try
            {
                if (!(e is ConfigEntry<bool> b)) return null;
                if (Bridge.AutoConfigHints.IsExplicitButton(e)) return RuleExplicit;   // AsButton or tag "button"/"aoqmm:button"
                if (!(e.DefaultValue is bool d) || d) return null;
                if (string.Equals(e.Definition.Section, "Actions", StringComparison.OrdinalIgnoreCase)) return RuleSection;
                string desc = e.Description?.Description;
                if (desc != null)
                {
                    desc = desc.TrimStart();
                    if (desc.StartsWith("A button", StringComparison.OrdinalIgnoreCase) || desc.StartsWith("Button:", StringComparison.OrdinalIgnoreCase))
                        return RuleDescription;
                }
                string key = e.Definition.Key;
                if (key != null && key.Length > 3 && key.EndsWith("Now", StringComparison.Ordinal)) return RuleNow;
                return null;
            }
            catch { return null; }
        }

        /// Trigger row for a bool-as-button entry. Click: Value = true, then the 1 s check.
        internal static EntryDef MakeTrigger(ConfigEntry<bool> e, string rule, string label, string owner)
        {
            var def = new EntryDef(EntryKind.Trigger, label)
            {
                Origin = EntryOrigin.AutoConfig,
                OwnerName = owner,
                ValueType = typeof(bool),
                Config = e,
                Get = () => e.Value,
                Set = v => e.Value = Convert.ToBoolean(v),
                Trigger = new TriggerSpec
                {
                    Run = () => Fire(e, owner),
                    ButtonText = "Run",
                    DetectedBy = rule,
                },
            };
            return def;
        }

        /// Click on a bool-as-button trigger.
        internal static void Fire(ConfigEntry<bool> e, string owner)
        {
            if (e == null) return;
            e.Value = true;   // the mod's SettingChanged handler runs now and (by convention) resets it to false
            if (converted.Contains(e)) return;
            pending.RemoveAll(p => p.Entry == e);
            pending.Add(new Pending { Entry = e, Due = Time.realtimeSinceStartup + CorrectionSeconds, Owner = owner });
        }

        internal static bool HasPending => pending.Count > 0;

        /// HomeRunner.Update: entries still true one second after the click become toggles for the session.
        internal static void Tick()
        {
            if (pending.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            bool changed = false;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (now < p.Due) continue;
                pending.RemoveAt(i);
                bool still;
                try { still = p.Entry.Value; } catch { still = false; }
                if (!still || !converted.Add(p.Entry)) continue;
                changed = true;
                Plugin.Log.LogInfo("Auto config: " + (p.Owner ?? "?") + " [" + p.Entry.Definition.Section + "] " + p.Entry.Definition.Key +
                                   " stayed true 1 s after a click (not a bool-as-button): shown as a toggle this session");
            }
            if (changed)
            {
                convertedRevision++;
                try { ServiceHub.Navigator?.Refresh(); } catch { }
            }
        }

        /// Spec 4.4: every entry matched by rules 2-4 is listed once in the log at boot (one line per plugin).
        internal static void LogBootMatches()
        {
            int total = 0, plugins = 0;
            foreach (var pi in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
            {
                try
                {
                    var cfg = pi?.Instance != null ? pi.Instance.Config : null;
                    if (cfg == null) continue;
                    var sb = new StringBuilder();
                    int n = 0;
                    foreach (var kv in cfg)
                    {
                        string rule = Detect(kv.Value);
                        if (rule == null || rule == RuleExplicit) continue;
                        if (n++ > 0) sb.Append(", ");
                        sb.Append(kv.Key.Section).Append('.').Append(kv.Key.Key).Append(" (").Append(rule).Append(')');
                    }
                    if (n == 0) continue;
                    total += n; plugins++;
                    Plugin.Log.LogInfo("Auto config bool-as-button: " + pi.Metadata.Name + ": " + sb);
                }
                catch (Exception ex) { Plugin.LogOnce("bootmatch:" + pi?.Metadata?.GUID, "Auto config scan of " + pi?.Metadata?.Name + " failed: " + ex.Message); }
            }
            Plugin.Log.LogInfo("Auto config: " + total + " bool-as-button entr" + (total == 1 ? "y" : "ies") + " detected by convention in " + plugins + " plugin(s)");
        }
    }
}
