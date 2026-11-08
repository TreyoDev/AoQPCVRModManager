// AoQ Mod Manager v2: the Settings home tab (WP5, spec 5.5): the registry Sources editor (list with per-source status,
// move up/down, remove, add via keyboard, reset to default) placed before the Updates section of the manager's own
// auto config page (Display, Controls, Privacy, Updates, Advanced).
// Writes Updates.Sources only on a user action. Names: MM_Sources (list), MM_AddSource, MM_ResetSources.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Registry;
using AoQModManager.Services;
using BepInEx.Bootstrap;

namespace AoQModManager.Home
{
    internal static class SettingsPage
    {
        private static PageDef page;

        internal static PageDef Page
        {
            get
            {
                if (page == null)
                {
                    page = new PageDef(HomeMenu.SettingsId, "Settings")
                    {
                        Origin = EntryOrigin.Builtin,
                        Description = "Settings of the Mod Manager itself.",
                        Build = Build,
                        Revision = Revision,
                    };
                }
                return page;
            }
        }

        private static int Revision()
        {
            unchecked
            {
                var own = OwnPage();
                int r = own?.Revision != null ? own.Revision() : 0;
                return r * 31 + (RegistrySubsystem.Sources?.Value?.GetHashCode() ?? 0);
            }
        }

        private static PageDef OwnPage() => Chainloader.PluginInfos.TryGetValue(Plugin.PluginGuid, out var pi) ? AutoConfig.PageFor(pi) : null;

        // ------------------------------------------------------------------ sources

        internal static List<string> Sources()
        {
            var v = RegistrySubsystem.Sources?.Value ?? "";
            return v.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        }

        private static void Save(List<string> list)
        {
            var e = RegistrySubsystem.Sources;
            if (e == null) return;
            string v = string.Join(";", list.ToArray());
            if (v == e.Value) return;
            e.Value = v;   // user action; BepInEx persists it
            Plugin.Log.LogInfo("Updates.Sources set to: " + (v.Length == 0 ? "(none)" : v));
            try { ServiceHub.Navigator?.Refresh(); } catch { }
        }

        /// null = acceptable; else the error text shown under the keyboard field.
        internal static string ValidateSource(string url)
        {
            url = url?.Trim();
            if (string.IsNullOrEmpty(url)) return "Enter a registry URL (https://...)";
            if (url.IndexOf(';') >= 0) return "One URL at a time (no ';')";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "Not a valid URL";
            bool https = u.Scheme == Uri.UriSchemeHttps;
#if AOQMM_TESTBUILD
            bool loop = u.Scheme == Uri.UriSchemeHttp && (u.Host == "127.0.0.1" || u.Host == "localhost" || u.Host == "[::1]" || u.Host == "::1");
            if (!https && !loop) return "Only https:// sources are allowed (test build: also http://127.0.0.1)";
#else
            if (!https) return "Only https:// sources are allowed";
#endif
            if (Sources().Any(s => string.Equals(s, url, StringComparison.OrdinalIgnoreCase))) return "Already in the list";
            return null;
        }

        private static string StatusText(string url)
        {
            var us = ServiceHub.Updates;
            if (us == null) return "not checked (update engine missing)";
            try
            {
                var s = us.Sources?.FirstOrDefault(x => string.Equals(x.Url, url, StringComparison.OrdinalIgnoreCase));
                if (s == null) return "not checked yet";
                switch (s.State)
                {
                    case SourceState.Ok: return "<color=#2E7D32>ok</color>" + (s.Name != null ? " (" + s.Name + ")" : "");
                    case SourceState.Offline: return "<color=#E07A1F>offline</color>" + (s.CachedUtc.HasValue ? ", cached from " + s.CachedUtc.Value.ToLocalTime().ToString("g") : "");
                    case SourceState.Error: return "<color=#B71C1C>error</color>" + (s.Message != null ? ": " + s.Message : "");
                    case SourceState.NeedsNewerManager: return "<color=#B71C1C>needs a newer Mod Manager</color>";
                    default: return "not checked yet";
                }
            }
            catch { return "?"; }
        }

        private static void Move(object item, int delta)
        {
            var list = Sources();
            int i = list.FindIndex(s => s == item as string);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= list.Count) return;
            var t = list[i]; list[i] = list[j]; list[j] = t;
            Save(list);
        }

        private static void Build(PageDef p)
        {
            // order: the manager's own sections (Display, Controls, Privacy, Updates, Advanced) with the registry
            // sources editor placed just before Updates
            var src = new PageDef("settings-sources", "Sources");
            BuildSources(src);
            var own = OwnPage();
            bool placed = false;
            if (own != null)
            {
                own.EnsureBuilt(false, ex => Plugin.LogOnce("settings:own", "Settings page: own config page failed: " + ex.Message));
                foreach (var e in own.Entries)
                {
                    // Updates.Sources is edited by the Registry sources list: don't show it a second time as raw text
                    if (RegistrySubsystem.Sources != null && e.Config == RegistrySubsystem.Sources) continue;
                    if (!placed && e.Kind == EntryKind.Header && e.Id == "Section_Updates") { p.Entries.AddRange(src.Entries); placed = true; }
                    p.Entries.Add(e);
                }
            }
            if (!placed) p.Entries.AddRange(src.Entries);
        }

        private static void BuildSources(PageDef p)
        {
            if (RegistrySubsystem.Sources != null)
            {
                p.Add(new EntryDef(EntryKind.Header, "Registry sources") { Id = "Section_Sources", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = "Registry sources" } });
                p.Add(new EntryDef(EntryKind.Text, "SourcesHelp")
                {
                    Id = "SourcesHelp", Origin = EntryOrigin.Builtin,
                    Layout = new LayoutSpec { RichText = "Where the Mod Manager looks for mods and updates. The first source has the highest priority. https only." },
                });
                var list = new EntryDef(EntryKind.List, "Sources")
                {
                    Id = "Sources", Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName,
                    Tooltip = "Click a source for Up / Down / Remove.",
                    List = new ListSpec
                    {
                        Items = () => (IEnumerable)Sources(),
                        Describe = o => { var l = Sources(); int i = l.IndexOf(o as string); return (i + 1) + ". " + o + "  -  " + StatusText(o as string); },
                        MaxItems = 32,
                    },
                };
                list.List.Actions.Add(new ListActionDef { Label = "Up", Run = o => Move(o, -1), Visible = o => Sources().IndexOf(o as string) > 0, Tooltip = "Higher priority" });
                list.List.Actions.Add(new ListActionDef { Label = "Down", Run = o => Move(o, +1), Visible = o => { var l = Sources(); int i = l.IndexOf(o as string); return i >= 0 && i < l.Count - 1; }, Tooltip = "Lower priority" });
                list.List.Actions.Add(new ListActionDef { Label = "Remove", Run = o => { var l = Sources(); l.Remove(o as string); Save(l); }, Tooltip = "Remove this source" });
                p.Add(list);

                p.Add(new EntryDef(EntryKind.TextField, "Add source")
                {
                    Id = "AddSource", Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName, ValueType = typeof(string),
                    Tooltip = "Type a registry URL (https://.../registry.json); it is added at the end.",
                    Get = () => "",
                    Set = v =>
                    {
                        string url = (v as string ?? "").Trim();
                        if (url.Length == 0) return;
                        string err = ValidateSource(url);
                        if (err != null) throw new ArgumentException(err);
                        var l = Sources(); l.Add(url); Save(l);
                    },
                    Text = new TextSpec { Layout = KeyboardLayout.Full, Validate = s => string.IsNullOrEmpty(s) ? null : ValidateSource(s), MaxLength = 512 },
                });
                p.Add(new EntryDef(EntryKind.Trigger, "Reset to default")
                {
                    Id = "ResetSources", Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName,
                    Tooltip = "Use only " + RegistrySubsystem.DefaultSource + ".",
                    Enabled = () => RegistrySubsystem.Sources.Value != RegistrySubsystem.DefaultSource,
                    WhyNot = "Already the default",
                    Trigger = new TriggerSpec
                    {
                        Run = () => Save(new List<string> { RegistrySubsystem.DefaultSource }),
                        ButtonText = "Reset", Confirm = true, ConfirmPrompt = "Replace every source with " + RegistrySubsystem.DefaultSource + "?",
                    },
                });
            }

        }
    }
}
