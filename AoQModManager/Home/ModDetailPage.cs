// AoQ Mod Manager v2: registry detail view of one mod (WP6, spec 5.1 / 5.3). Pushed by Browse rows and usable by the
// Mods page (WP5) for installed mods that a registry knows: ModDetailPage.Open(registryId) or
// ModDetailPage.AppendRegistryEntries(page, registryIdOrGuid) to add the registry part to another page.
// Content: icon, summary, description, screenshots, authors, version (installed / latest / other sources), source,
// compatibility, dependencies (and which ones get installed), buttons Install / Update / Versions... / Uninstall /
// Open GitHub / Use source <name> / Open menu. Every install asks first (confirm popup with the whole plan).
// Names: MM_Install_<id>, MM_Update_<id>, MM_Versions_<id>, MM_Uninstall_<id>, MM_OpenGitHub, MM_Source_<name>,
// MM_OpenMenu.
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Registry;
using AoQModManager.Services;
using UnityEngine;

namespace AoQModManager.Home
{
    internal static class ModDetailPage
    {
        internal static PageDef Create(string registryId)
        {
            var c = UpdateService.I?.FindMod(registryId);
            var p = new PageDef("detail:" + registryId, c?.Name ?? registryId)
            {
                Origin = EntryOrigin.Builtin, IsSubPage = true,
                Revision = () => unchecked((UpdateService.I?.Revision ?? 0) * 31 + (RegistrySubsystem.Inv?.Revision ?? 0)),
                Build = pg => { AppendRegistryEntries(pg, registryId, true); },
            };
            return p;
        }

        internal static void Open(string registryId)
        {
            var nav = ServiceHub.Navigator;
            if (nav == null) { Plugin.LogOnce("detail.nonav", "no navigator: detail view of " + registryId + " not shown"); return; }
            nav.Push(Create(registryId));
        }

        /// Adds the registry part of a detail view. full=false skips header/description (for a page that has its own).
        internal static void AppendRegistryEntries(PageDef p, string idOrGuid, bool full)
        {
            var svc = UpdateService.I;
            if (svc == null) { p.Add(UpdBits.Text("The update engine did not start.")); return; }
            var c = svc.FindMod(idOrGuid) ?? svc.FindByGuid(idOrGuid);
            var inst = RegistrySubsystem.Inv?.FindByRegistryId(idOrGuid);
            if (c == null)
            {
                if (full) p.Add(UpdBits.Text("Not listed by any source" + (svc.IsChecking ? " (checking...)" : "") + "."));
                return;
            }
            string id = c.Id;
            if (full)
            {
                if (!string.IsNullOrEmpty(c.IconUrl))
                    p.Add(new EntryDef(EntryKind.Image, "") { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Image = ImageRef.FromUrl(c.IconUrl), HeightMm = 40f } });
                p.Add(UpdBits.Header(c.Name));
                if (!string.IsNullOrEmpty(c.Summary)) p.Add(UpdBits.Text(c.Summary));
                if (!string.IsNullOrEmpty(c.Description)) p.Add(UpdBits.Text(c.Description, 10));
            }
            bool installed = inst != null && (inst.Loaded || inst.Disabled || inst.IsPatcher);
            string iv = installed ? (inst.IsManager ? Plugin.PluginVersion : inst.Version) : null;
            p.Add(UpdBits.Status("Version", () => (installed ? "installed " + iv + (inst.Disabled ? " (disabled)" : "") + ", " : "") + "latest " + c.LatestVersion +
                (svc.IsBetaRelease(id, c.LatestVersion) ? " (beta)" : "")));
            string note = svc.Notes.TryGetValue(id, out var nt) ? nt : null;
            var merged = svc.CurrentCatalog.Find(id);
            string others = merged == null ? "" : string.Join(", ", merged.Offers.Where(o => o.Source.Url != c.Source).Select(o => o.Source.Name).ToArray());
            p.Add(UpdBits.Status("Source", () => "from " + c.SourceName + (others.Length > 0 ? " (also in " + others + ")" : "") +
                                                 (inst?.Source == null && installed ? ", installed manually" : "")));
            if (note != null) p.Add(UpdBits.Status("Note", () => note));
            if (c.Authors.Count > 0) p.Add(UpdBits.Status("Authors", () => string.Join(", ", c.Authors.ToArray())));
            if (c.Tags.Count > 0) p.Add(UpdBits.Status("Tags", () => string.Join(", ", c.Tags.ToArray())));
            p.Add(UpdBits.Status("Game build", () => c.Compatible ? "marked for " + GameBuild.Label : "<color=#ff9a2e>not marked for " + GameBuild.Label + "</color>"));
            if (c.Dependencies.Count > 0)
            {
                var plan = installed ? null : svc.PlanInstall(id, null);
                string auto = plan == null || !plan.Ok ? "" : string.Join(", ", plan.Steps.Where(s => s.RequestedBy != null).Select(s => s.Action + " " + s.Name).ToArray());
                p.Add(UpdBits.Text("<b>Requires:</b> " + string.Join(", ", c.Dependencies.ToArray()) + (auto.Length > 0 ? "\n<b>Installs with it:</b> " + auto : "")));
            }

            // ---- actions ----
            var upd = svc.FindUpdate(id);
            if (!installed)
            {
                bool staged = svc.Pending.Any(t => t.ModIds.Any(m => string.Equals(m, id, StringComparison.OrdinalIgnoreCase)));
                var e = UpdBits.Button(staged ? c.Name + " installs when the game restarts" : "Install " + c.Name + " " + c.LatestVersion, "Install_" + id,
                    staged ? "Pending" : "Install", () => InstallFlow(id, null), "Downloads it now; it is applied the next time the game starts.");
                e.Enabled = () => !svc.Busy && !staged; e.WhyNot = staged ? "Already downloaded: restart the game to finish (cancel it in Updates)" : "A download is running";
                e.PinBottom = true;
                p.Add(e);
            }
            else if (upd != null)
            {
                var e = UpdBits.Button("Update to " + upd.NewVersion, "Update_" + id, "Update", () => svc.Update(id, UpdBits.Report), Engine.Size(upd.SizeBytes));
                e.Info = upd.Changelog;
                e.Enabled = () => !svc.Busy; e.WhyNot = "A download is running";
                e.PinBottom = true;
                p.Add(e);
            }
            if (c.Versions.Count > 1 || (installed && c.Versions.Count > 0))
                p.Add(UpdBits.Button("Install another version", "Versions_" + id, "Versions...", () => VersionsFlow(id, iv)));
            if (installed && Registry.Engine.State.Installs.ContainsKey(id) && !inst.IsManager)
                p.Add(UpdBits.Button("Uninstall " + c.Name, "Uninstall_" + id, "Uninstall", () => svc.Uninstall(id, UpdBits.Report),
                    "Removes the files this registry installed, at the next start.", "Uninstall " + c.Name + "? Its files are removed the next time the game starts."));
            if (merged != null && merged.Offers.Count > 1)
                foreach (var o in merged.Offers.Where(x => x.Source.Url != c.Source))
                {
                    var off = o;
                    var orel = Compat.Pick(off.Mod, GameBuild.Id, RegistrySubsystem.Channel.Value == UpdateChannel.Beta, false);
                    p.Add(UpdBits.Button("Get updates from " + off.Source.Name + (orel != null ? " (" + orel.Version + ")" : ""), "Source_" + off.Source.Name, "Use source",
                        () => { svc.SetPin(id, off.Source.Url); UpdBits.Report(new OpResult { Ok = true, Message = c.Name + " now updates from " + off.Source.Name }); },
                        "Sources are trust roots: the manager never switches them on its own.",
                        "Get " + c.Name + " from " + off.Source.Name + " from now on?"));
                }
            if (!string.IsNullOrEmpty(c.GitHubUrl) && UrlPolicy.Check(c.GitHubUrl) == null)
            {
                string url = c.GitHubUrl;
                var gh = UpdBits.Button("Open GitHub", "OpenGitHub", "Open", () => Application.OpenURL(url), url, "Open " + url + " in your browser?");
                gh.PinBottom = true;
                p.Add(gh);
            }
            if (installed && inst.Guid != null)
            {
                var menus = MenuRegistry.ForPlugin(inst.Guid);
                if (menus.Count > 0)
                {
                    string mid = menus[0].Id;
                    p.Add(UpdBits.Button("Open its menu", "OpenMenu", "Open menu", () => ServiceHub.Navigator?.Open(mid)));
                }
            }
        }

        /// Plan -> errors / confirm (always: shows the plan) -> download + stage.
        internal static void InstallFlow(string id, string version)
        {
            var svc = UpdateService.I;
            if (svc == null) return;
            var plan = svc.PlanInstall(id, version);
            if (!plan.Ok)
            {
                string msg = string.Join("\n", plan.Errors.ToArray());
                if (plan.NeedsManagerUpdate && svc.FindUpdate(Plugin.PluginGuid) != null && ServiceHub.Popups != null)
                {
                    ServiceHub.Popups.Confirm("Update AoQ Mod Manager first", msg, () => svc.Update(Plugin.PluginGuid, UpdBits.Report), null, "Update AoQ Mod Manager", "Cancel");
                    return;
                }
                UpdBits.Error(msg);
                return;
            }
            string text = UpdateService.Describe(plan) + " (" + Engine.Size(plan.TotalSize) + ")";
            if (plan.Confirms.Count > 0) text += "\n\n" + string.Join("\n", plan.Confirms.ToArray());
            UpdBits.Confirm(plan.Root?.Action == StepAction.Downgrade ? "Install an older version?" : "Install?", text, () => svc.Execute(plan, UpdBits.Report));
        }

        internal static void VersionsFlow(string id, string installedVersion)
        {
            var svc = UpdateService.I;
            var c = svc?.FindMod(id);
            if (c == null) return;
            var vers = c.Versions.ToList();
            var labels = vers.Select(v => v + (svc.IsBetaRelease(id, v) ? " (beta)" : "") + (v == installedVersion ? " (installed)" : "")).ToList();
            var pop = ServiceHub.Popups;
            if (pop == null) { UpdBits.Error("Versions: popups are not available"); return; }
            pop.Options(new OptionsRequest
            {
                Title = c.Name + ": versions",
                Options = labels,
                Selected = Math.Max(0, vers.IndexOf(installedVersion)),
                Picked = i => { if (i >= 0 && i < vers.Count && vers[i] != installedVersion) InstallFlow(id, vers[i]); },
            });
        }
    }
}
