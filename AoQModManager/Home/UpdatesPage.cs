// AoQ Mod Manager v2: the Updates home tab (WP6, spec 5.2). Per-source status, available updates (Update per mod,
// Update All with a confirm listing the mods and total size), pending staged transactions with Cancel, Restart now,
// updates that did not load (Roll back / Keep), results of the last apply, Check now. Rebuilt when the update
// service's Revision changes. Names (spec 3.8): MM_CheckNow, MM_Update_<id>, MM_UpdateAll, MM_Cancel_<txid>,
// MM_RestartNow, MM_Rollback_<id>, MM_Keep_<id>.
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Install;
using AoQModManager.Model;
using AoQModManager.Registry;
using AoQModManager.Services;

namespace AoQModManager.Home
{
    /// Small entry builders shared by the WP6 pages.
    internal static class UpdBits
    {
        internal static EntryDef Header(string text) => new EntryDef(EntryKind.Header, text) { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = text } };
        internal static EntryDef Text(string rich, int maxLines = 0) => new EntryDef(EntryKind.Text, "") { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichText = rich, MaxLines = maxLines } };
        internal static EntryDef TextLive(Func<string> rich) => new EntryDef(EntryKind.Text, "") { Origin = EntryOrigin.Builtin, Layout = new LayoutSpec { RichTextGetter = rich } };
        internal static EntryDef Status(string label, Func<string> value, string id = null)
            => new EntryDef(EntryKind.Status, label) { Id = id, Origin = EntryOrigin.Builtin, Status = new StatusSpec { Value = value, RefreshSeconds = 0.5f } };
        internal static EntryDef Indicator(string label, Func<string> value, Func<StatusLevel> level, string id = null)
            => new EntryDef(EntryKind.Indicator, label) { Id = id, Origin = EntryOrigin.Builtin, Status = new StatusSpec { Value = value, Level = level, RefreshSeconds = 0.5f } };
        internal static EntryDef Button(string label, string id, string button, Action run, string tooltip = null, string confirmPrompt = null)
            => new EntryDef(EntryKind.Trigger, label)
            {
                Id = id, Origin = EntryOrigin.Builtin, Tooltip = tooltip,
                Trigger = new TriggerSpec { Run = run, ButtonText = button, Confirm = confirmPrompt != null, ConfirmPrompt = confirmPrompt },
            };

        internal static void Report(OpResult r)
        {
            if (r == null) return;
            var n = ServiceHub.Navigator;
            try
            {
                if (n != null) { if (r.Ok) n.ShowResult(r.Message); else n.ShowError(r.Message); }
                if (!r.Ok) UpdateService.Toast(r.Message, ToastKind.Error);
            }
            catch (Exception e) { Plugin.LogOnce("upd.report", "could not show result: " + e.Message); }
        }

        internal static void Error(string msg)
        {
            try { ServiceHub.Navigator?.ShowError(msg); } catch { }
            UpdateService.Toast(msg, ToastKind.Error);
        }

        /// Asks for confirmation (popup) when the plan needs it or always=true; runs go() on yes.
        internal static void Confirm(string title, string text, Action go)
        {
            var p = ServiceHub.Popups;
            if (p == null) { go(); return; }
            p.Confirm(title, text, go, null, "Yes", "Cancel");
        }

        internal static string Level(SourceState s) => s.ToString();
        internal static StatusLevel LevelOf(SourceState s)
            => s == SourceState.Ok ? StatusLevel.Ok : s == SourceState.Offline ? StatusLevel.Warn : s == SourceState.Unknown ? StatusLevel.None : StatusLevel.Error;
    }

    internal static class UpdatesPage
    {
        internal static PageDef Create()
        {
            var p = new PageDef(HomeMenu.UpdatesId, "Updates")
            {
                Origin = EntryOrigin.Builtin,
                Description = "Updates from your registries. Downloads only start when you click; files are applied the next time the game starts.",
                BadgeGetter = () => { var u = UpdateService.I; int n = u?.Updates.Count ?? 0; return n > 0 ? n.ToString() : null; },
                Revision = () => UpdateService.I?.Revision ?? 0,
                Build = Build,
            };
            return p;
        }

        private static void Build(PageDef p)
        {
            var svc = UpdateService.I;
            if (svc == null) { p.Add(UpdBits.Text("The update engine did not start (see the BepInEx log).")); return; }

            if (svc.BrokenCount > 0)
                p.Add(UpdBits.Text("<color=#ff5050><b>An update could not be applied and its restore failed.</b> The files involved are listed in BepInEx/AoQModManager/updater.log.</color>"));

            p.Add(UpdBits.Header("Sources"));
            foreach (var s in svc.SourceRuntimes)
            {
                var st = s.Status;
                p.Add(UpdBits.Indicator(st.Name ?? st.Url, () => StatusText(st), () => UpdBits.LevelOf(st.State)));
            }
            if (svc.SourceRuntimes.Count == 0) p.Add(UpdBits.Text("No sources configured (Settings > Sources)."));
            p.Add(UpdBits.Button("Check for updates", "CheckNow", "Check now", () => { svc.CheckNow(true); ServiceHub.Navigator?.ShowResult("Checking every source..."); },
                "Fetches every registry list now."));
            p.Add(UpdBits.Status("Last check", () => svc.IsChecking ? "checking..." : svc.LastCheckUtc != null ? Engine.Ago(svc.LastCheckUtc.Value) : "never"));
            p.Add(UpdBits.Status("Game build", () => GameBuild.Label));
            if (svc.Busy)
            {
                var job = svc.ActiveDownload;
                p.Add(new EntryDef(EntryKind.Progress, "Downloading " + (svc.BusyLabel ?? ""))
                {
                    Origin = EntryOrigin.Builtin,
                    Status = new StatusSpec
                    {
                        Value01 = () => svc.ActiveDownload?.Progress01 ?? 0f,
                        Value = () => { var j = svc.ActiveDownload; return j == null ? "verifying..." : Downloader.Mb(j.Done) + " / " + Downloader.Mb(j.Total) + " MB"; },
                    },
                });
            }

            var ups = svc.Updates;
            p.Add(UpdBits.Header("Available updates (" + ups.Count + ")"));
            foreach (var u in ups)
            {
                var e = UpdBits.Button(u.Name + "  " + u.InstalledVersion + " -> " + u.NewVersion, "Update_" + u.Id, "Update",
                    () => UpdateOne(u.Id), Engine.Size(u.SizeBytes) + (u.Disabled ? ", disabled: stays disabled after the update" : "") +
                    (string.IsNullOrEmpty(u.Changelog) ? "" : ". (i) shows the changelog."));
                e.Info = string.IsNullOrEmpty(u.Changelog) ? null : u.Changelog;
                if (u.Disabled) e.AddBadge(new BadgeDef("DISABLED"));
                if (u.IsManager) e.AddBadge(new BadgeDef("MANAGER"));
                if (svc.IsBetaRelease(u.Id, u.NewVersion)) e.AddBadge(new BadgeDef("BETA"));
                e.Enabled = () => !svc.Busy;
                e.WhyNot = "A download is running";
                p.Add(e);
            }
            if (ups.Count == 0) p.Add(UpdBits.Text(svc.IsChecking ? "Checking..." : "Everything is up to date."));
            else
            {
                var all = ups.Where(u => !u.Disabled || RegistrySubsystem.UpdateDisabledMods.Value).ToList();
                long total = all.Sum(u => u.SizeBytes);
                string list = string.Join("\n", all.Select(u => u.Name + " " + u.InstalledVersion + " -> " + u.NewVersion).ToArray());
                var ua = UpdBits.Button("Update all (" + all.Count + ")", "UpdateAll", "Update All", () => svc.UpdateAll(UpdBits.Report),
                    "Downloads every update (" + Engine.Size(total) + "). Disabled mods are " + (RegistrySubsystem.UpdateDisabledMods.Value ? "included." : "skipped."),
                    "Update " + all.Count + " mod(s), " + Engine.Size(total) + ":\n" + list);
                ua.Enabled = () => !svc.Busy && all.Count > 0;
                ua.WhyNot = all.Count == 0 ? "Only disabled mods have updates (Updates.UpdateDisabledMods is off)" : "A download is running";
                p.Add(ua);
            }

            if (BootVerify.NotLoaded.Count > 0)
            {
                p.Add(UpdBits.Header("Updates that did not load"));
                foreach (var v in BootVerify.NotLoaded.ToList())
                {
                    string name = (v.Guid ?? v.Id) + " " + v.Version;
                    p.Add(UpdBits.Button(name + " did not load", "Rollback_" + v.Id, "Roll back", () => UpdBits.Report(BootVerify.Rollback(v)),
                        "Restores the previous files at the next start."));
                    p.Add(UpdBits.Button("Keep " + name, "Keep_" + v.Id, "Keep", () => BootVerify.Keep(v)));
                }
            }

            var pend = svc.Pending;
            if (pend.Count > 0)
            {
                p.Add(UpdBits.Header("Ready, applied at the next start (" + pend.Count + ")"));
                foreach (var t in pend)
                    p.Add(UpdBits.Button(t.Summary, "Cancel_" + t.TxId, "Cancel", () => svc.CancelPending(t.TxId, UpdBits.Report), "Staged " + Engine.Ago(t.CreatedUtc)));
                p.Add(UpdBits.Button("Restart the game to apply", "RestartNow", "Restart now", svc.RestartNow,
                    "Quits the game and starts it again (Steam launch when the game was started from Steam).",
                    "Restart the game now? Updates are applied while it starts."));
            }

            var la = svc.LastApply;
            if (la != null && la.Lines.Count > 0)
            {
                p.Add(UpdBits.Header("Last apply (" + (la.WhenUtc > DateTime.MinValue ? Engine.Ago(la.WhenUtc) : "?") + ")"));
                p.Add(UpdBits.Text(string.Join("\n", la.Lines.Select(Registry.RichText.Plain0).ToArray()), 8));
            }
            if (!string.IsNullOrEmpty(svc.LastResult))
                p.Add(UpdBits.TextLive(() => (svc.LastResultOk ? "" : "<color=#ff5050>") + Registry.RichText.Plain0(svc.LastResult) + (svc.LastResultOk ? "" : "</color>")));
        }

        internal static string StatusText(SourceStatus st)
        {
            switch (st.State)
            {
                case SourceState.Ok: return "ok, " + st.Message;
                case SourceState.Unknown: return st.Message ?? "not checked yet";
                default: return st.Message ?? st.State.ToString();
            }
        }

        internal static void UpdateOne(string id)
        {
            var svc = UpdateService.I;
            if (svc == null) return;
            svc.Update(id, UpdBits.Report);
        }
    }
}
