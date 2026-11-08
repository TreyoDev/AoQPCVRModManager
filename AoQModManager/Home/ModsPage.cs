// AoQ Mod Manager v2: the Mods home tab, the per-mod page and the installed-mod details view (WP5, spec 5.1).
//
// Mods list: installed plugins (loaded + disabled), filter All / With menu / Updates / Disabled, sort (Display.ModsSort,
// remembered): name A-Z / Z-A, enabled first, recently installed or updated (file time), with settings first. Mods
// without settings and without a menu are hidden unless Display.ShowAllMods (v1).
// A row opens the mod page straight away: a "Mod Manager" block on top (the manager-owned Enabled switch with a
// MANAGER badge, Open menu, Update, About), then a "<mod> settings" header and the mod's own config rows (the
// auto config page's rows). About pushes the old detail view: summary/description (registry when known, else
// BepInEx metadata), authors, source, Update / Versions..., Open GitHub, Uninstall (registry installs only).
// Names: rows MM_Mod_<name>, mod page MM_ModEnabled, MM_OpenMenu (MM_OpenMenu_<menuId> when a mod has several), MM_Update_<id>, MM_Details; details view
// MM_Update_<id>, MM_Versions, MM_OpenGitHub, MM_Uninstall_<id>; list rows MM_Filter, MM_Sort.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Install;
using AoQModManager.Model;
using AoQModManager.Services;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Home
{
    internal static class ModsPage
    {
        internal static readonly string[] Filters = { "All", "With menu", "Updates", "Disabled" };

        internal enum SortMode { NameAZ, NameZA, EnabledFirst, RecentlyChanged, WithSettingsFirst }
        internal static readonly string[] SortLabels = { "Name A-Z", "Name Z-A", "Enabled first", "Recently installed/updated", "With settings first" };
        /// Display.ModsSort (bound by HomeSubsystem; null before Bind = Name A-Z).
        internal static ConfigEntry<SortMode> Sort;
        internal static readonly Color ManagerColor = new Color(0.30f, 0.62f, 0.86f, 1f);   // MANAGER badge (= UI.Theme.ManagerChrome)

        private static int filter;
        private static PageDef page;

        internal static PageDef Page
        {
            get
            {
                if (page == null)
                {
                    page = new PageDef(HomeMenu.ModsId, "Mods")
                    {
                        Origin = EntryOrigin.Builtin,
                        Description = "Installed mods. Pick one for its settings, its on/off switch, its menu and updates.",
                        Build = Build,
                        Revision = Revision,
                    };
                }
                return page;
            }
        }

        internal static int Filter { get => filter; set { filter = Mathf.Clamp(value, 0, Filters.Length - 1); } }

        internal static int SortIndex
        {
            get { int i = Sort != null ? (int)Sort.Value : 0; return i >= 0 && i < SortLabels.Length ? i : 0; }
            set { if (Sort != null) Sort.Value = (SortMode)Mathf.Clamp(value, 0, SortLabels.Length - 1); }
        }

        private static int Revision()
        {
            unchecked
            {
                int h = filter;
                h = h * 31 + SortIndex;
                h = h * 31 + ManageOps.Revision;
                h = h * 31 + MenuRegistry.Revision;
                h = h * 31 + (ServiceHub.Updates?.Revision ?? 0);
                h = h * 31 + (ServiceHub.Inventory?.Revision ?? 0);
                h = h * 31 + (Plugin.ShowAllMods != null && Plugin.ShowAllMods.Value ? 1 : 0);
                return h;
            }
        }

        internal static bool HasMenu(InstalledMod m) => m?.Guid != null && MenuRegistry.ForPlugin(m.Guid).Count > 0;

        private static UpdateInfo UpdateFor(InstalledMod m)
        {
            var u = ServiceHub.Updates;
            if (u == null || m == null) return null;
            try { return u.FindUpdate(m.RegistryId ?? m.Guid); } catch { return null; }
        }

        private static CatalogMod CatalogFor(InstalledMod m)
        {
            var u = ServiceHub.Updates;
            if (u == null || m == null) return null;
            try { return (m.RegistryId != null ? u.FindMod(m.RegistryId) : null) ?? (m.Guid != null ? u.FindByGuid(m.Guid) : null); } catch { return null; }
        }

        private static bool HasSettings(InstalledMod m)
        {
            if (m?.Guid == null || !m.Loaded) return false;
            return Chainloader.PluginInfos.TryGetValue(m.Guid, out var pi) && AutoConfig.CountVisible(pi) > 0;
        }

        /// Mods the list shows (ignoring the filter): loaded ones with settings or a menu (all with ShowAllMods),
        /// disabled ones, never copies BepInEx skipped (those are Manage's duplicates).
        internal static List<InstalledMod> Listed()
        {
            bool all = Plugin.ShowAllMods != null && Plugin.ShowAllMods.Value;
            var r = new List<InstalledMod>();
            foreach (var m in ManageOps.Mods())
            {
                if (!m.Loaded && !m.Disabled && ManageOps.SessionNote(m) == null) continue;
                if (m.Loaded && !all && !m.IsManager && !HasSettings(m) && !HasMenu(m)) continue;
                r.Add(m);
            }
            return r;
        }

        private static bool Passes(InstalledMod m, int f)
        {
            switch (f)
            {
                case 1: return HasMenu(m);
                case 2: return UpdateFor(m) != null;
                case 3: return m.Disabled;
                default: return true;
            }
        }

        /// Install/update time: the newest of the DLL's write and creation time (an update rewrites or recreates it).
        private static DateTime Changed(InstalledMod m)
        {
            try
            {
                if (m?.Location == null || !File.Exists(m.Location)) return DateTime.MinValue;
                var w = File.GetLastWriteTimeUtc(m.Location);
                var c = File.GetCreationTimeUtc(m.Location);
                return w > c ? w : c;
            }
            catch { return DateTime.MinValue; }
        }

        /// Sorted copy (stable; ties by name). Disk reads (file times) only for RecentlyChanged, once per page build.
        internal static List<InstalledMod> Sorted(List<InstalledMod> list, SortMode mode)
        {
            var byName = list.OrderBy(m => m.Name ?? "", StringComparer.OrdinalIgnoreCase);
            switch (mode)
            {
                case SortMode.NameZA:
                    return list.OrderByDescending(m => m.Name ?? "", StringComparer.OrdinalIgnoreCase).ToList();
                case SortMode.EnabledFirst:
                    return byName.OrderBy(m => m.Disabled ? 1 : 0).ToList();
                case SortMode.RecentlyChanged:
                {
                    var t = new Dictionary<InstalledMod, DateTime>();
                    foreach (var m in list) t[m] = Changed(m);
                    return byName.OrderByDescending(m => t[m]).ToList();
                }
                case SortMode.WithSettingsFirst:
                    return byName.OrderBy(m => HasSettings(m) ? 0 : HasMenu(m) ? 1 : 2).ToList();
                default:
                    return byName.ToList();
            }
        }

        internal static List<string> BadgesFor(InstalledMod m)
        {
            var b = new List<string>();
            if (HasMenu(m)) b.Add("MENU");
            if (UpdateFor(m) != null) b.Add("UPDATE");
            if (m.Disabled) b.Add("DISABLED");
            var c = CatalogFor(m);
            if (c != null && !c.Compatible) b.Add("INCOMPATIBLE");
            if (ManageOps.SessionNote(m) != null) b.Add("RESTART");
            return b;
        }

        private static void Build(PageDef p)
        {
            var sort = new EntryDef(EntryKind.Choice, "Sort")
            {
                Id = "Sort", Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName, ValueType = typeof(int),
                Tooltip = "Sort the list by name (A-Z or Z-A), enabled mods first, the most recently installed or updated first, or mods with settings first. Remembered.",
                Get = () => SortIndex, Set = v => SortIndex = Convert.ToInt32(v),
                Choice = new ChoiceSpec { Options = () => SortLabels, GetIndex = () => SortIndex, SetIndex = i => SortIndex = i, Inputs = ChoiceInput.Dropdown },
            };
            // one row: Show [filter v]  Sort [order v]
            p.Add(new EntryDef(EntryKind.Choice, "Show")
            {
                Id = "Filter", Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName, ValueType = typeof(int),
                Tooltip = "Show: all mods, mods with their own menu, mods with an update, disabled mods. Sort: by name, enabled first, " +
                          "recently installed/updated, or with settings first (remembered).",
                Get = () => filter, Set = v => Filter = Convert.ToInt32(v),
                Choice = new ChoiceSpec { Options = () => Filters, GetIndex = () => filter, SetIndex = i => Filter = i, Inputs = ChoiceInput.Dropdown, Pair = sort },
            });
            var list = Sorted(Listed().Where(m => Passes(m, filter)).ToList(), (SortMode)SortIndex);
            if (list.Count == 0)
                p.Add(new EntryDef(EntryKind.Text, "Empty") { Id = "NoMods", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = "<i>No mods match this filter.</i>" } });
            foreach (var m in list) p.Add(Row(m));
        }

        private static EntryDef Row(InstalledMod m)
        {
            string version = string.IsNullOrEmpty(m.Version) ? "" : "v" + m.Version;
            var u = UpdateFor(m);
            var e = new EntryDef(EntryKind.Trigger, version.Length > 0 ? m.Name + "  <size=80%><color=#6B6B6B>" + version + "</color></size>" : m.Name)
            {
                Id = "Mod_" + m.Name,
                Origin = EntryOrigin.Builtin,
                OwnerName = Plugin.PluginName,
                Tooltip = version + (u != null ? "  (update: " + u.NewVersion + ")" : "") + (m.Disabled ? "  disabled" : "") + (ManageOps.SessionNote(m) != null ? "  " + ManageOps.SessionNote(m) : ""),
                Trigger = new TriggerSpec { Run = () => OpenMod(m), ButtonText = "Open", Silent = true },
            };
            foreach (var b in BadgesFor(m)) e.AddBadge(new BadgeDef(b));
            return e;
        }

        /// Opens a mod's page (settings with the manager's Enabled switch on top).
        internal static void OpenMod(InstalledMod m)
        {
            var nav = ServiceHub.Navigator;
            if (nav == null) { Plugin.LogOnce("nonav", "No navigator (UI package missing): can't open the mod page"); return; }
            nav.Push(ModPage(m));
        }

        /// Kept for callers of the old name: the detail view is now behind the mod page's Details... button.
        internal static void OpenDetail(InstalledMod m) => OpenMod(m);

        // ------------------------------------------------------------------ mod page

        /// The page a Mods row opens: manager block (Enabled switch, Open menu, Update, Details...) then the mod's settings.
        internal static PageDef ModPage(InstalledMod m)
        {
            var d = new PageDef("mod:" + (m.Guid ?? m.Location), m.Name + (string.IsNullOrEmpty(m.Version) ? "" : "  v" + m.Version)) { Origin = EntryOrigin.Builtin, IsSubPage = true };
            d.Build = p => BuildModPage(p, m);
            d.Revision = () =>
            {
                int ac = 0;
                if (m.Guid != null && Chainloader.PluginInfos.TryGetValue(m.Guid, out var pi))
                {
                    var acp = AutoConfig.PageFor(pi);
                    try { ac = acp?.Revision != null ? acp.Revision() : 0; } catch { }
                }
                return unchecked(ManageOps.Revision * 31 + (ServiceHub.Updates?.Revision ?? 0) * 7 + MenuRegistry.Revision * 13 + ac);
            };
            return d;
        }

        /// The current scan's copy of m (it may have been enabled/disabled meanwhile).
        private static InstalledMod Current(InstalledMod m)
            => ManageOps.Mods().FirstOrDefault(x => x.Guid != null ? x.Guid == m.Guid && x.Disabled == m.Disabled : x.Location == m.Location)
               ?? ManageOps.Mods().FirstOrDefault(x => x.Guid != null && x.Guid == m.Guid) ?? m;

        private static EntryDef ManagerRow(EntryDef e)
        {
            e.Origin = EntryOrigin.Builtin;
            e.OwnerName = Plugin.PluginName;
            return e;
        }

        private static void BuildModPage(PageDef p, InstalledMod m)
        {
            m = Current(m);
            var upd = UpdateFor(m);

            // ---- the Mod Manager's block: clearly not part of the mod's own config ----
            p.Add(ManagerRow(new EntryDef(EntryKind.Header, "Mod Manager")
            {
                Id = "ManagerSection",
                Layout = new LayoutSpec { RichText = "<color=#4D9EDB>MOD MANAGER</color>" },
            }));

            if (m.IsManager)
            {
                p.Add(ManagerRow(new EntryDef(EntryKind.Status, "Load this mod")
                {
                    Id = "ModEnabled",
                    Tooltip = "The Mod Manager can't disable itself.",
                    Status = new StatusSpec { Value = () => "always on" },
                }).AddBadge(new BadgeDef("MANAGER", ManagerColor)));
            }
            else
            {
                // pending state is read once per build (disk), the page rebuilds when ManageOps.Revision moves
                List<PendingManageOp> pendingAll = null;
                try { pendingAll = ManageOps.Pending(); } catch (Exception e) { Plugin.LogOnce("modpage-pending", "reading staged manage ops failed: " + e.Message); }
                var pending = pendingAll != null ? ManageOps.PendingFor(m, pendingAll) : null;
                bool on = !m.Disabled;
                if (pending != null && pending.Summary != null)
                {
                    if (pending.Summary.StartsWith("Disable ", StringComparison.Ordinal)) on = false;
                    else if (pending.Summary.StartsWith("Enable ", StringComparison.Ordinal)) on = true;
                }
                string note = ManageOps.SessionNote(m);
                bool waiting = pending != null || note != null;
                var mod = m;
                var pend = pending;
                bool shown = on;
                p.Add(ManagerRow(new EntryDef(EntryKind.Toggle, "Load this mod")
                {
                    Id = "ModEnabled",
                    ValueType = typeof(bool),
                    Tooltip = "Mod Manager switch, not one of " + mod.Name + "'s own settings: whether the game loads this mod at all. Off moves the mod to BepInEx/" +
                              ManageOps.DisabledFolderName + "/; changes take effect when the game restarts.",
                    Toggle = new ToggleSpec { Style = ToggleStyle.Switch },
                    Get = () => shown,
                    Set = v => SetEnabled(mod, pend, Convert.ToBoolean(v), shown),
                }).AddBadge(new BadgeDef("MANAGER", ManagerColor)));
                if (waiting)
                    p.Add(ManagerRow(new EntryDef(EntryKind.Text, "Pending")
                    {
                        Id = "EnabledPending",
                        Layout = new LayoutSpec { RichText = "<i>" + (on ? "Enabled" : "Disabled") + ": takes effect when the game restarts.</i>" },
                    }));
            }

            foreach (var menu in m.Guid != null ? MenuRegistry.ForPlugin(m.Guid) : new List<MenuDef>())
            {
                var mid = menu.Id;
                bool several = MenuRegistry.ForPlugin(m.Guid).Count > 1;
                var om = Btn(several ? "OpenMenu_" + menu.Id : "OpenMenu", "Open menu" + (several ? ": " + menu.Title : ""), "Open",
                    () => ServiceHub.Navigator?.Open(mid, null), "Open " + menu.Title + ", the mod's own menu.");
                om.Trigger.Silent = true;
                p.Add(ManagerRow(om));
            }
            var us = ServiceHub.Updates;
            if (us != null && upd != null)
            {
                string id = upd.Id;
                p.Add(Btn("Update_" + id, "Update to " + upd.NewVersion, "Update", () => us.Update(id, Result),
                          upd.Disabled ? "Stays disabled after the update." : "Downloads now, applied the next time the game starts."));
            }
            var mm = m;
            var about = Btn("Details", "About this mod", "About",
                () => ServiceHub.Navigator?.Push(DetailPage(mm)), "Version, source, file, description, other versions, GitHub, uninstall.");
            about.Trigger.Silent = true;
            p.Add(about);

            // ---- the mod's own settings ----
            p.Add(new EntryDef(EntryKind.Separator, "") { Id = "SettingsSeparator", Origin = EntryOrigin.Builtin });
            p.Add(ManagerRow(new EntryDef(EntryKind.Header, m.Name + " settings")
            {
                Id = "ModSettings",
                Layout = new LayoutSpec { RichText = AutoConfig.Rich(m.Name) + " settings" },
            }));
            if (m.Loaded && m.Guid != null && Chainloader.PluginInfos.TryGetValue(m.Guid, out var info))
            {
                if (HasMenu(m) && AutoConfig.CountVisible(info) > 0)
                    p.Add(ManagerRow(new EntryDef(EntryKind.Text, "MenuHint")
                    {
                        Id = "MenuHint",
                        Layout = new LayoutSpec { RichText = "<i>" + AutoConfig.Rich(m.Name) + " also has its own menu (<b>Open menu</b> above), which shows these settings with its own labels and help. Below is its plain config file.</i>" },
                    }));
                try { AutoConfig.BuildInto(p, info); }
                catch (Exception e)
                {
                    Plugin.LogOnce("modpage-ac:" + m.Guid, "settings of " + m.Name + " could not be listed: " + e);
                    p.Add(new EntryDef(EntryKind.Text, "SettingsError") { Id = "SettingsError", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = "<i>The settings of this mod could not be listed (see the log).</i>" } });
                }
            }
            else
                p.Add(new EntryDef(EntryKind.Text, "NotLoaded")
                {
                    Id = "NotLoaded", Origin = EntryOrigin.Builtin,
                    Layout = new LayoutSpec { RichText = "<i>" + AutoConfig.Rich(m.Name) + " is not loaded" + (m.Disabled ? " (disabled)" : "") +
                                                         ", so its settings can't be shown. Enable it and restart the game.</i>" },
                });
        }

        /// The Enabled switch: off asks first and disables; on enables; flipping back while a change is still waiting
        /// for the restart cancels that staged change instead of staging the opposite one.
        private static void SetEnabled(InstalledMod m, PendingManageOp pending, bool want, bool shown)
        {
            if (want == shown) return;
            if (pending != null && !pending.Rollback)
            {
                Result(ManageOps.CancelPending(pending));
                return;
            }
            var cur = Current(m);
            if (want)
            {
                Result(ManageOps.Enable(cur));
                return;
            }
            var popups = ServiceHub.Popups;
            if (popups != null)
                popups.Confirm("Disable " + cur.Name, "Disable " + cur.Name + "? It stops loading when the game restarts.", () => Result(ManageOps.Disable(cur)), null, "Disable", "Cancel");
            else
                Result(ManageOps.Disable(cur));
        }

        // ------------------------------------------------------------------ details view

        internal static PageDef DetailPage(InstalledMod m)
        {
            var d = new PageDef("details:" + (m.Guid ?? m.Location), "About") { Origin = EntryOrigin.Builtin, IsSubPage = true };
            d.Build = p => BuildDetail(p, m);
            d.Revision = () => unchecked(ManageOps.Revision * 31 + (ServiceHub.Updates?.Revision ?? 0) * 7 + MenuRegistry.Revision);
            return d;
        }

        private static EntryDef Btn(string id, string label, string button, Action run, string tip = null, bool confirm = false, string prompt = null)
            => new EntryDef(EntryKind.Trigger, label)
            {
                Id = id, Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName, Tooltip = tip,
                Trigger = new TriggerSpec { Run = run, ButtonText = button, Confirm = confirm, ConfirmPrompt = prompt },
            };

        private static void Result(OpResult r)
        {
            var nav = ServiceHub.Navigator;
            if (r == null) return;
            if (nav != null) { if (r.Ok) nav.ShowResult(r.Message); else nav.ShowError(r.Message); }
            try { ServiceHub.Popups?.Toast(r.Message, r.Ok ? ToastKind.Success : ToastKind.Error); } catch { }
            ManageOps.Invalidate();
            try { nav?.Refresh(); } catch { }
        }

        private static void BuildDetail(PageDef p, InstalledMod m)
        {
            var cat = CatalogFor(m);
            var upd = UpdateFor(m);
            // refresh m from the current scan (it may have been enabled/disabled meanwhile)
            var cur = ManageOps.Mods().FirstOrDefault(x => x.Guid != null ? x.Guid == m.Guid && x.Disabled == m.Disabled : x.Location == m.Location)
                      ?? ManageOps.Mods().FirstOrDefault(x => x.Guid != null && x.Guid == m.Guid) ?? m;
            m = cur;

            var info = new System.Text.StringBuilder();
            if (cat != null && !string.IsNullOrEmpty(cat.Summary)) info.Append("<b>").Append(cat.Summary).Append("</b>\n");
            info.Append("Version ").Append(string.IsNullOrEmpty(m.Version) ? "?" : m.Version);
            if (upd != null) info.Append("  <color=#2E7D32>(update available: ").Append(upd.NewVersion).Append(")</color>");
            if (m.Guid != null) info.Append("\nGUID ").Append(m.Guid);
            if (cat != null && cat.Authors.Count > 0) info.Append("\nBy ").Append(string.Join(", ", cat.Authors.ToArray()));
            info.Append("\nSource: ").Append(cat != null ? (cat.SourceName ?? cat.Source) : m.Source ?? "installed manually");
            string where = m.Location != null ? ManageOps.Rel(ManageOps.BepInExRoot, m.Location) : null;
            if (where != null) info.Append("\nFile: BepInEx/").Append(where.Replace('\\', '/'));
            if (m.Disabled) info.Append("\n<color=#B71C1C>Disabled</color> (in ").Append(ManageOps.DisabledFolderName).Append("/)");
            string note = ManageOps.SessionNote(m);
            if (note != null) info.Append("\n<i>").Append(note).Append("</i>");
            if (cat != null && !string.IsNullOrEmpty(cat.Description)) info.Append("\n\n").Append(cat.Description);
            p.Add(new EntryDef(EntryKind.Text, "About") { Id = "ModInfo", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = info.ToString(), MaxLines = 12 } });
            if (cat?.IconUrl != null) p.HeaderImage = ImageRef.FromUrl(cat.IconUrl);
            foreach (var shot in cat?.Screenshots ?? new List<string>())
                p.Add(new EntryDef(EntryKind.Image, "Screenshot") { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { Image = ImageRef.FromUrl(shot), HeightMm = 90f } });

            var us = ServiceHub.Updates;
            if (us != null && upd != null)
            {
                string id = upd.Id;
                p.Add(Btn("Update_" + id, "Update to " + upd.NewVersion, "Update", () => us.Update(id, Result),
                          upd.Disabled ? "Stays disabled after the update." : "Downloads now, applied the next time the game starts."));
            }
            if (us != null && cat != null && cat.Versions.Count > 1)
            {
                p.Add(Btn("Versions", "Versions...", "Pick", () => PickVersion(us, cat, m), "Install another version (downgrades ask first)."));
            }
            if (cat != null && !string.IsNullOrEmpty(cat.GitHubUrl) && cat.GitHubUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string url = cat.GitHubUrl;
                p.Add(Btn("OpenGitHub", "Open GitHub", "Open", () => Application.OpenURL(url), url, true, "Open " + url + " in your browser?"));
            }

            if (us != null && m.RegistryId != null && !m.IsManager)
            {
                string rid = m.RegistryId;
                p.Add(Btn("Uninstall_" + rid, "Uninstall", "Uninstall", () => us.Uninstall(rid, Result), "Removes the files of this registry install (applied at restart).", true, "Uninstall " + m.Name + "?"));
            }
        }

        private static void PickVersion(IUpdateService us, CatalogMod cat, InstalledMod m)
        {
            var popups = ServiceHub.Popups;
            if (popups == null) { ServiceHub.Navigator?.ShowError("Version picker needs the popup layer"); return; }
            var versions = cat.Versions.ToList();
            popups.Options(new OptionsRequest
            {
                Title = cat.Name + " versions",
                Options = versions.Select(v => v == m.Version ? v + " (installed)" : v).ToList(),
                Selected = versions.IndexOf(m.Version),
                Picked = i =>
                {
                    if (i < 0 || i >= versions.Count || versions[i] == m.Version) return;
                    string v = versions[i];
                    bool down = Shared.SemVer.TryParseLoose(v, out var nv) && Shared.SemVer.TryParseLoose(m.Version, out var ov) && nv.CompareTo(ov) < 0;
                    if (down) popups.Confirm("Downgrade", "Install " + v + " over " + m.Version + "?", () => us.Install(cat.Id, v, Result));
                    else us.Install(cat.Id, v, Result);
                },
            });
        }
    }
}
