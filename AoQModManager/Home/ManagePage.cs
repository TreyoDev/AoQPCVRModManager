// AoQ Mod Manager v2: the Manage home tab (WP5, spec 5.4): only what needs attention (the Mods page has each mod's
// on/off switch): changes waiting for a restart with Cancel, disabled mods with Enable (folder-aware, v1 flat DLLs),
// duplicate-GUID cleanup, staged operations with Cancel, Roll back last update. The operations are Install/ManageOps.
// Names: MM_Enable_<name>, MM_Cleanup_<name>, MM_Cancel_<txid>, MM_RollbackLast, MM_Refresh.
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Install;
using AoQModManager.Model;
using AoQModManager.Services;

namespace AoQModManager.Home
{
    internal static class ManagePage
    {
        private static PageDef page;
        private static List<PendingManageOp> pending = new List<PendingManageOp>();

        internal static PageDef Page
        {
            get
            {
                if (page == null)
                {
                    page = new PageDef(HomeMenu.ManageId, "Changes")
                    {
                        Origin = EntryOrigin.Builtin,
                        Description = "Changes waiting for a restart, disabled mods, duplicate copies and update rollback. Turn a mod on or off on its page in Mods.",
                        DescriptionGetter = () => "Changes waiting for a restart, disabled mods (in BepInEx/" + ManageOps.DisabledFolderName +
                                                  "), duplicate copies and update rollback. Turn a mod on or off on its page in Mods.",
                        Build = Build,
                        Revision = () => ManageOps.Revision,
                    };
                }
                return page;
            }
        }

        private static string V(InstalledMod m) => string.IsNullOrEmpty(m.Version) ? "" : "  <size=80%><color=#6B6B6B>v" + m.Version + "</color></size>";

        private static EntryDef Btn(string id, string label, string button, Action run, string tip, bool confirm = false, string prompt = null)
            => new EntryDef(EntryKind.Trigger, label)
            {
                Id = id, Origin = EntryOrigin.Builtin, OwnerName = Plugin.PluginName, Tooltip = tip,
                Trigger = new TriggerSpec { Run = run, ButtonText = button, Confirm = confirm, ConfirmPrompt = prompt },
            };

        private static EntryDef Header(string text) => new EntryDef(EntryKind.Header, text)
        {
            Id = "Section_" + text, Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = text },
        };

        internal static void Report(OpResult r)
        {
            if (r == null) return;
            var nav = ServiceHub.Navigator;
            if (nav != null) { if (r.Ok) nav.ShowResult(r.Message); else nav.ShowError(r.Message); }
            try { ServiceHub.Popups?.Toast(r.Message, r.Ok ? ToastKind.Success : ToastKind.Error); } catch { }
            ManageOps.Invalidate();
            try { nav?.Refresh(); } catch { }
        }

        private static void Build(PageDef p)
        {
            var mods = ManageOps.Mods(1f);
            pending = ManageOps.Pending();
            var dupGuids = new HashSet<string>(mods.Where(m => m.Guid != null && !m.Disabled).GroupBy(m => m.Guid).Where(g => g.Count() > 1).Select(g => g.Key));

            // Mods already has a per-mod "Load this mod" switch: Manage only lists what needs attention
            // (changes waiting for a restart, disabled mods, duplicates, update rollback), not every mod a second time
            var waiting = mods.Where(m => !m.Disabled && !m.IsManager && (ManageOps.PendingFor(m, pending) != null || ManageOps.SessionNote(m) != null)).ToList();
            p.Add(Header("Waiting for a restart"));
            if (waiting.Count == 0)
                p.Add(new EntryDef(EntryKind.Text, "None") { Id = "NoWaiting", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = "<i>No changes are waiting for a restart.</i>" } });
            foreach (var m in waiting)
            {
                var pend = ManageOps.PendingFor(m, pending);
                string note = ManageOps.SessionNote(m);
                if (pend != null)
                {
                    var pp = pend;
                    p.Add(Btn("Cancel_" + m.Name, m.Name + V(m) + "  <i>(" + Short(pp) + " at restart)</i>", "Cancel", () => Report(ManageOps.CancelPending(pp)),
                              "Staged: " + pp.Summary + ". Cancel keeps it as it is."));
                }
                else
                    p.Add(new EntryDef(EntryKind.Status, m.Name + V(m)) { Id = "Note_" + m.Name, Origin = EntryOrigin.Builtin, Status = new StatusSpec { Value = () => note } });
            }

            var disabled = mods.Where(m => m.Disabled).ToList();
            p.Add(Header("Disabled"));
            if (disabled.Count == 0)
                p.Add(new EntryDef(EntryKind.Text, "None") { Id = "NoDisabled", Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = "<i>No disabled mods.</i>" } });
            foreach (var m in disabled)
            {
                var pend = ManageOps.PendingFor(m, pending);
                string note = ManageOps.SessionNote(m);
                if (pend != null)
                {
                    var pp = pend;
                    p.Add(Btn("Cancel_" + m.Name, m.Name + V(m) + "  <i>(" + Short(pp) + " at restart)</i>", "Cancel", () => Report(ManageOps.CancelPending(pp)),
                              "Staged: " + pp.Summary + ". Cancel keeps it as it is."));
                    continue;
                }
                var mm = m;
                string tip = (m.Folder.Length == 0 ? "v1-style disabled DLL: " : "") + "Move " + m.Name + " back to plugins/" + (m.Folder.Length > 0 ? m.Folder.Split('/')[0] + "/" : "") + " (it loads after a restart).";
                var e = Btn("Enable_" + m.Name, m.Name + V(m) + (note != null ? "  <i>(" + note + ")</i>" : ""), "Enable", () => Report(ManageOps.Enable(mm)), tip);
                p.Add(e);
            }

            if (dupGuids.Count > 0)
            {
                p.Add(Header("Duplicates"));
                foreach (var g in dupGuids)
                {
                    var copies = mods.Where(m => m.Guid == g && !m.Disabled).ToList();
                    var extra = copies.Where(m => !m.Loaded && ManageOps.SessionNote(m) == null).ToList();
                    string name = copies[0].Name;
                    string where = string.Join(", ", copies.Select(c => (c.Loaded ? "<b>" : "") + (ManageOps.Rel(ManageOps.PluginsDir, c.Location) ?? c.Location).Replace('\\', '/') + " " + c.Version + (c.Loaded ? " (loaded)</b>" : "")).ToArray());
                    p.Add(new EntryDef(EntryKind.Text, "Copies of " + name) { Id = "Dup_" + name, Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = "<b>" + AutoConfig.Rich(name) + "</b> is installed " + copies.Count + " times: " + where } });
                    if (extra.Count == 0) continue;
                    p.Add(Btn("Cleanup_" + name, "Clean up " + name, "Clean up", () =>
                    {
                        OpResult last = null;
                        foreach (var c in extra) { last = ManageOps.CleanupCopy(c); if (!last.Ok) break; }
                        Report(last);
                    }, "Moves the copies BepInEx did not load to " + ManageOps.DisabledFolderName + "/_duplicates/.", true,
                    "Move " + extra.Count + " unused cop" + (extra.Count == 1 ? "y" : "ies") + " of " + name + " out of plugins/?"));
                }
            }

            var other = pending.Where(x => x.Rollback || !mods.Any(m => ManageOps.PendingFor(m, new List<PendingManageOp> { x }) != null)).ToList();
            p.Add(Header("Updates"));
            foreach (var x in other)
            {
                var xx = x;
                p.Add(Btn("Cancel_" + x.TxId, x.Summary + "  <i>(at restart)</i>", "Cancel", () => Report(ManageOps.CancelPending(xx)), "Staged " + x.TxId + "."));
            }
            string last = ManageOps.LastBackupTx();
            var rb = Btn("RollbackLast", "Roll back last update", "Roll back", () => Report(ManageOps.RollbackLast()),
                         last != null ? "Restores the files replaced by update " + last + " (at the next restart)." : "Restores the files of the last applied update.",
                         true, "Roll back update " + last + "? The previous files are restored the next time the game starts.");
            rb.Enabled = () => last != null && ManageOps.ShimInstalled;
            rb.WhyNot = last == null ? "No update has been applied yet" : "Needs the updater (installed with the next restart)";
            p.Add(rb);
            p.Add(Btn("Refresh", "Refresh the list", "Refresh", () => { ManageOps.Rescan(); ServiceHub.Inventory?.Rebuild(); ServiceHub.Navigator?.Refresh(); }, "Scan plugins/ and " + ManageOps.DisabledFolderName + "/ again."));
        }

        private static string Short(PendingManageOp p)
        {
            string s = p.Summary ?? "";
            int sp = s.IndexOf(' ');
            return (sp > 0 ? s.Substring(0, sp) : s).ToLowerInvariant();
        }
    }
}
