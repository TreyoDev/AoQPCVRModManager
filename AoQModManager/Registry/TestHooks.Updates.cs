// AoQ Mod Manager v2: WP6 test hooks (test builds only, spec 11.2). From a harness script:
//   call AoQModManager.TestHooks UpdateState            sources, updates, pending, catalog, busy, last result
//   call AoQModManager.TestHooks Inventory              installed mods (guid version flags)
//   call AoQModManager.TestHooks ForceGameBuild pcvr-dev-0.5.0h      ("" = detect again)
//   call AoQModManager.TestHooks AllowLoopback false    (tests the http:// rejection)
//   call AoQModManager.TestHooks CheckNow | MenuOpened | Update <id> | UpdateAll | Install <id> [version|""] |
//        Uninstall <id> | Cancel <txid|first> | Restart | Pin <id> <url|""> | Rollback <id> | Keep <id> |
//        Page Updates|Browse|Detail:<id> (entry labels/ids of a WP6 page, built without the UI) | LastOp | SelfHeal
// Async operations return "started"; poll LastOp / UpdateState.
#if AOQMM_TESTBUILD
using System;
using System.Linq;
using AoQModManager.Home;
using AoQModManager.Install;
using AoQModManager.Model;
using AoQModManager.Registry;
using AoQModManager.Services;

namespace AoQModManager
{
    public static partial class TestHooks
    {
        private static string lastOp = "none";

        private static UpdateService Svc => UpdateService.I;

        private static string Safe(Func<string> f)
        {
            try { return f(); } catch (Exception e) { return "ERROR " + e.GetType().Name + ": " + e.Message; }
        }

        private static void Done(OpResult r) { lastOp = (r.Ok ? "OK " : "FAILED ") + r.Message + (r.TxId != null ? " tx=" + r.TxId : ""); }

        public static string UpdateState() => Safe(() =>
        {
            var s = Svc;
            if (s == null) return "no update service";
            string src = string.Join(" | ", s.SourceRuntimes.Select(x => x.Status.Name + "=" + x.Status.State + ":" + x.Status.Message).ToArray());
            string ups = string.Join(",", s.Updates.Select(u => u.Id + " " + u.InstalledVersion + "->" + u.NewVersion + (u.Disabled ? "(disabled)" : "")).ToArray());
            string pend = string.Join(",", s.Pending.Select(p => p.TxId + (p.Ready ? ":ready" : ":locked") + ":" + p.Summary).ToArray());
            return "checking=" + (s.IsChecking ? 1 : 0) + " busy=" + (s.Busy ? 1 : 0) + " last=" + (s.LastCheckUtc?.ToString("HH:mm:ss") ?? "never") +
                   " build=" + GameBuild.Id + " sources=[" + src + "] updates=[" + ups + "] pending=[" + pend + "] catalog=" + s.Catalog.Count +
                   " notloaded=" + BootVerify.NotLoaded.Count + " verified=" + BootVerify.Verified + " selfheal=[" + SelfHeal.Status + "]" +
                   " lastApply=" + (s.LastApply == null ? "none" : s.LastApply.Applied + "/" + s.LastApply.Failed + "/" + s.LastApply.RolledBack) +
                   " loopback=" + (UrlPolicy.AllowLoopbackHttp ? 1 : 0) + " lastOp=" + lastOp;
        });

        public static string Inventory() => Safe(() =>
        {
            var inv = RegistrySubsystem.Inv;
            if (inv == null) return "no inventory";
            inv.Rebuild();
            return string.Join("; ", inv.Mods.Select(m => (m.Guid ?? m.Name) + " " + m.Version + (m.Loaded ? " L" : "") + (m.Disabled ? " D" : "") +
                (m.IsPatcher ? " P" : "") + (m.RegistryId != null ? " reg" : "") + (m.Folder != "" ? " [" + m.Folder + "]" : " [flat]")).ToArray());
        });

        public static string ForceGameBuild(string id) => Safe(() =>
        {
            GameBuild.ForcedId = string.IsNullOrEmpty(id) || id == "null" ? null : id;
            Svc?.Recompute();
            return "build=" + GameBuild.Id;
        });

        public static string AllowLoopback(bool on) { UrlPolicy.AllowLoopbackHttp = on; return "loopback=" + on; }

        public static string CheckNow() => Safe(() => { Svc.CheckNow(true); return "started"; });
        public static string MenuOpened() => Safe(() => { Svc.NotifyMenuOpened(); return Svc.IsChecking ? "checking" : "skipped (recent check)"; });
        public static string Update(string id) => Safe(() => { lastOp = "running"; Svc.Update(id, Done); return "started"; });
        public static string UpdateAll() => Safe(() => { lastOp = "running"; Svc.UpdateAll(Done); return "started"; });
        public static string Uninstall(string id) => Safe(() => { lastOp = "running"; Svc.Uninstall(id, Done); return lastOp; });
        public static string Restart() => Safe(() => { Svc.RestartNow(); return "quitting"; });
        public static string LastOp() => lastOp;
        public static string SelfHealStatus() => SelfHeal.Status;

        /// Install with every confirm accepted (the plan's confirm texts are returned, like the popup would show them).
        public static string Install(string id, string version) => Safe(() =>
        {
            string v = string.IsNullOrEmpty(version) || version == "null" ? null : version;
            var plan = Svc.PlanInstall(id, v);
            if (!plan.Ok) { lastOp = "FAILED " + string.Join("; ", plan.Errors.ToArray()); return lastOp + (plan.NeedsManagerUpdate ? " [needsManagerUpdate]" : ""); }
            lastOp = "running";
            Svc.Execute(plan, Done);
            return "started: " + UpdateService.Describe(plan) + (plan.Confirms.Count > 0 ? " confirms=[" + string.Join(" | ", plan.Confirms.ToArray()) + "]" : "");
        });

        public static string Plan(string id, string version) => Safe(() =>
        {
            var plan = Svc.PlanInstall(id, string.IsNullOrEmpty(version) || version == "null" ? null : version);
            return (plan.Ok ? "ok: " + UpdateService.Describe(plan) : "blocked: " + string.Join("; ", plan.Errors.ToArray())) +
                   (plan.Confirms.Count > 0 ? " confirms=[" + string.Join(" | ", plan.Confirms.ToArray()) + "]" : "");
        });

        public static string Cancel(string txid) => Safe(() =>
        {
            string t = txid == "first" ? Svc.Pending.FirstOrDefault()?.TxId : txid;
            Svc.CancelPending(t, Done);
            return lastOp;
        });

        public static string Pin(string id, string url) => Safe(() => { Svc.SetPin(id, string.IsNullOrEmpty(url) || url == "null" ? null : url); return "pin " + id + "=" + (UpdateService.Pin(id) ?? "none"); });

        public static string Rollback(string id) => Safe(() =>
        {
            var v = BootVerify.NotLoaded.FirstOrDefault(x => x.Id == id || x.Guid == id);
            if (v == null) return "not in the did-not-load list";
            var r = BootVerify.Rollback(v);
            Done(r);
            return lastOp;
        });

        public static string Keep(string id) => Safe(() =>
        {
            var v = BootVerify.NotLoaded.FirstOrDefault(x => x.Id == id || x.Guid == id);
            if (v == null) return "not in the did-not-load list";
            BootVerify.Keep(v);
            return "kept";
        });

        /// Builds a WP6 page off-screen and lists its rows: "Kind:Label[#Id]".
        public static string Page(string which) => Safe(() =>
        {
            PageDef p = which == "Updates" ? UpdatesPage.Create() : which == "Browse" ? BrowsePage.Create()
                : which.StartsWith("Detail:") ? ModDetailPage.Create(which.Substring(7)) : null;
            if (p == null) return "unknown page " + which;
            string err = null;
            p.EnsureBuilt(true, e => err = e.ToString());
            if (err != null) return "BUILD FAILED " + err;
            return p.Title + " (" + p.Entries.Count + "): " + string.Join(" ; ", p.Entries.Select(e =>
                e.Kind + ":" + Registry.RichText.Plain0(e.Label ?? "") + (e.Id != null ? "#" + e.Id : "") +
                (e.Badges != null && e.Badges.Count > 0 ? "[" + string.Join(",", e.Badges.Select(b => b.Text).ToArray()) + "]" : "") +
                (e.Status?.Value != null ? "=" + Registry.RichText.Plain0(SafeGet(e.Status.Value)) : "") +
                (e.Kind == EntryKind.Text ? "=" + Registry.RichText.Plain0(e.Layout?.RichText ?? SafeGet(e.Layout?.RichTextGetter)).Replace("\n", " / ") : "")).ToArray());
        });

        /// Runs a page row's trigger (the UI's click on its button), by Id.
        public static string PageClick(string which, string id) => Safe(() =>
        {
            PageDef p = which == "Updates" ? UpdatesPage.Create() : which == "Browse" ? BrowsePage.Create()
                : which.StartsWith("Detail:") ? ModDetailPage.Create(which.Substring(7)) : null;
            if (p == null) return "unknown page " + which;
            p.EnsureBuilt(true);
            var e = p.Entries.FirstOrDefault(x => x.Id == id);
            if (e?.Trigger?.Run == null) return "no trigger " + id + " on " + which;
            lastOp = "running";
            e.Trigger.Run();
            return "clicked " + id + (e.Trigger.ConfirmPrompt != null ? " (UI confirm: " + Registry.RichText.Plain0(e.Trigger.ConfirmPrompt).Replace("\n", " / ") + ")" : "");
        });

        private static string SafeGet(Func<string> f) { try { return f?.Invoke() ?? ""; } catch (Exception e) { return "!" + e.Message; } }

        // ---- usage stats / download counter (Registry/Telemetry.cs) ----
        //   call AoQModManager.TestHooks Telemetry          share/notice/id/sent/failed/pings/runtime/os/last result
        //   call AoQModManager.TestHooks TelemetryPayload   the last payload sent, or what would be sent to the first source
        //   call AoQModManager.TestHooks TelemetryServices  per source: download template + telemetry URL (or none)
        public static string Telemetry() => Safe(() => Registry.Telemetry.Status() + " lastUrl=" + (Registry.Telemetry.LastUrl ?? "-") + " lastPing=" + (Registry.Telemetry.LastPingUrl ?? "-"));

        public static string TelemetryPayload() => Safe(() =>
        {
            if (Registry.Telemetry.LastPayload != null) return "sent: " + Registry.Telemetry.LastPayload;
            var doc = Svc?.SourceRuntimes.Select(x => x.Doc).FirstOrDefault(d => d != null);
            return "preview: " + AoQModManager.Shared.Json.Write(Registry.Telemetry.Payload(doc), null, true);
        });

        public static string TelemetryServices() => Safe(() => string.Join(" | ", Svc.SourceRuntimes.Select(x =>
            x.Url + " dl=" + (x.Doc?.DownloadTemplate ?? "none") + " stats=" + (x.Doc?.TelemetryUrl ?? "none")).ToArray()));
    }
}
#endif
