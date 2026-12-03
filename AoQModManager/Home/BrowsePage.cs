// AoQ Mod Manager v2: the Browse home tab (WP6, spec 5.3). Mods from every source that are not installed: icon,
// name, authors, summary (tooltip), a Refresh button, an ON RESTART badge for staged installs, tag filter, compatibility badge for this game build, source name. A row opens the detail view
// (ModDetailPage). Names: MM_BrowseTag (filter), MM_ShowIncompatible, MM_Mod_<name>.
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Registry;
using AoQModManager.Services;

namespace AoQModManager.Home
{
    internal static class BrowsePage
    {
        private static string tag = "All";
        private static int localRev;

        internal static PageDef Create()
        {
            return new PageDef(HomeMenu.BrowseId, "Browse")
            {
                Origin = EntryOrigin.Builtin,
                Description = "Mods listed by your registries that are not installed yet. Installing always asks first.",
                Revision = () => unchecked((UpdateService.I?.Revision ?? 0) * 31 + localRev + (RegistrySubsystem.ShowIncompatible.Value ? 7 : 0) +
                                           (RegistrySubsystem.Inv?.Revision ?? 0) * 17),
                Build = Build,
            };
        }

        internal static bool IsInstalled(CatalogMod c)
        {
            var m = RegistrySubsystem.Inv?.FindByRegistryId(c.Id);
            return m != null && (m.Loaded || m.Disabled);
        }

        internal static List<CatalogMod> Visible(out List<string> tags)
        {
            var svc = UpdateService.I;
            var all = svc == null ? new List<CatalogMod>() : svc.Catalog.Where(c => !IsInstalled(c)).ToList();
            tags = all.SelectMany(c => c.Tags).GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(12).Select(g => g.Key).ToList();
            bool showInc = RegistrySubsystem.ShowIncompatible.Value;
            string t = tag;
            return all.Where(c => (showInc || c.Compatible) && (t == "All" || c.Tags.Contains(t))).ToList();
        }

        private static void Build(PageDef p)
        {
            var svc = UpdateService.I;
            if (svc == null) { p.Add(UpdBits.Text("The update engine did not start (see the BepInEx log).")); return; }
            var list = Visible(out var tags);
            var options = new[] { "All" }.Concat(tags).ToArray();
            if (Array.IndexOf(options, tag) < 0) tag = "All";
            if (tags.Count > 0)
            {
                p.Add(new EntryDef(EntryKind.Choice, "Tag")
                {
                    Id = "BrowseTag", Origin = EntryOrigin.Builtin, ValueType = typeof(string),
                    Choice = new ChoiceSpec
                    {
                        Options = () => options,
                        GetIndex = () => Math.Max(0, Array.IndexOf(options, tag)),
                        SetIndex = i => { tag = i >= 0 && i < options.Length ? options[i] : "All"; localRev++; },
                    },
                });
            }
            p.Add(new EntryDef(EntryKind.Toggle, "Show mods not marked for this game build")
            {
                Id = "ShowIncompatible", Origin = EntryOrigin.Builtin, ValueType = typeof(bool),
                Get = () => RegistrySubsystem.ShowIncompatible.Value,
                Set = v => { RegistrySubsystem.ShowIncompatible.Value = (bool)v; localRev++; },
                Config = RegistrySubsystem.ShowIncompatible,
                Toggle = new ToggleSpec(),
                Tooltip = "Game build: " + GameBuild.Label,
            });
            p.Add(UpdBits.Button("Refresh the mod list", "BrowseRefresh", "Refresh", () => { svc.CheckNow(true); ServiceHub.Navigator?.ShowResult("Checking every source..."); },
                "Fetches every registry list now (the same as Updates > Check now)."));
            int sources = svc.SourceRuntimes.Count(s => s.Doc != null);
            var staged = new HashSet<string>(svc.Pending.SelectMany(t => t.ModIds), StringComparer.OrdinalIgnoreCase);
            p.Add(UpdBits.Status("Listed", () => list.Count + " mod(s) from " + sources + " source(s)" + (svc.IsChecking ? ", checking..." : "")));
            if (list.Count == 0)
            {
                p.Add(UpdBits.Text(sources == 0 ? "No registry list available yet. Check the Updates tab for the source status." : "Nothing new to install here."));
                return;
            }
            foreach (var c in list)
            {
                var mod = c;
                string authors = mod.Authors.Count > 0 ? "by " + string.Join(", ", mod.Authors.ToArray()) : "";
                var e = UpdBits.Button(mod.Name + (authors.Length > 0 ? "  <i>" + authors + "</i>" : ""), "Mod_" + mod.Name, staged.Contains(mod.Id) ? "Pending" : "Details",
                    () => ModDetailPage.Open(mod.Id),
                    (mod.Summary ?? "") + (string.IsNullOrEmpty(mod.Summary) ? "" : " ") + "(" + mod.LatestVersion + ", from " + mod.SourceName + ")");
                if (!string.IsNullOrEmpty(mod.IconUrl)) e.Icon = ImageRef.FromUrl(mod.IconUrl);
                if (staged.Contains(mod.Id)) e.AddBadge(new BadgeDef("ON RESTART", UI.Theme.UpdateBadge));
                if (!mod.Compatible) e.AddBadge(new BadgeDef("INCOMPATIBLE"));
                if (UpdateService.I != null && UpdateService.I.IsBetaRelease(mod.Id, mod.LatestVersion)) e.AddBadge(new BadgeDef("BETA"));
                foreach (var t in mod.Tags.Take(staged.Contains(mod.Id) ? 0 : 1)) e.AddBadge(new BadgeDef(t.ToUpperInvariant()));
                p.Add(e);
            }
        }
    }
}
