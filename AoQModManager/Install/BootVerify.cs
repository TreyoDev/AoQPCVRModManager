// AoQ Mod Manager v2: boot verification (WP6, spec 7.5). At Start: write boot-ok.json for this manager version (the
// core rolls a manager update back automatically when it is missing after 2 launches), and compare
// pending-verify.json with Chainloader.PluginInfos. Loaded with the expected version: cleared. Missing or wrong
// version: "X 1.1.0 did not load. [Roll back] [Keep]" (rollback = a staged restore transaction from backup/).
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Registry;
using AoQModManager.Services;
using AoQModManager.Shared;
using BepInEx.Bootstrap;

namespace AoQModManager.Install
{
    internal static class BootVerify
    {
        /// Updates that did not load this session (Updates page shows Roll back / Keep for each).
        internal static readonly List<VerifyEntry> NotLoaded = new List<VerifyEntry>();
        internal static int Verified;

        internal static void Run()
        {
            try
            {
                StagingIO.WriteJson(Engine.Paths.BootOk, new Dictionary<string, object> { ["version"] = Plugin.PluginVersion, ["when"] = StagingIO.Iso(DateTime.UtcNow) });
                SelfHeal.CoreAfterBootOk();
            }
            catch (Exception e) { Plugin.LogOnce("bootok", "boot-ok.json write failed: " + e.Message); }

            var list = VerifyEntry.LoadAll(Engine.Paths.PendingVerify);
            if (list.Count == 0) return;
            var keep = new List<VerifyEntry>();
            foreach (var v in list)
            {
                string guid = v.Guid ?? v.Id;
                if (v.Manager)
                {
                    if (Plugin.PluginVersion == v.Version || Same(Plugin.PluginVersion, v.Version)) { Verified++; continue; }
                    keep.Add(v);     // the core counts launches for it
                    continue;
                }
                // loaded with the expected version: by the number it declares, or (authors forget to bump it) because the
                // loaded file is the one this update installed, told by its SHA-256 in the install record
                if (Chainloader.PluginInfos.TryGetValue(guid ?? "", out var info) && info?.Metadata != null
                    && (Same(info.Metadata.Version?.ToString(), v.Version) || Same(InstalledAs(guid, info.Location), v.Version)))
                { Verified++; continue; }
                string got = info?.Metadata != null ? "version " + info.Metadata.Version + " loaded" : "not loaded";
                Plugin.Log.LogWarning("update check: " + guid + " " + v.Version + " did not load (" + got + ")");
                NotLoaded.Add(v);
                keep.Add(v);
            }
            VerifyEntry.SaveAll(Engine.Paths.PendingVerify, keep);
            if (Verified > 0) Plugin.Log.LogInfo("update check: " + Verified + " updated mod(s) loaded with the expected version");
            foreach (var v in NotLoaded.ToList()) Offer(v);
        }

        private static string InstalledAs(string guid, string location)
        {
            try { return location == null ? null : Registry.Compat.VersionByHash(Hash.TrySha256File(location), Engine.State.FindByGuid(guid), null); }
            catch { return null; }
        }

        private static bool Same(string a, string b)
            => SemVer.TryParseLoose(a, out var x) && SemVer.TryParseLoose(b, out var y) && x.Equals(y);

        private static void Offer(VerifyEntry v)
        {
            var p = ServiceHub.Popups;
            if (p == null) return;     // the Updates page lists it with buttons
            try
            {
                p.Confirm("Update did not load", (v.Guid ?? v.Id) + " " + v.Version + " did not load.",
                    () => Rollback(v), () => Keep(v), "Roll back", "Keep");
            }
            catch (Exception e) { Plugin.LogOnce("bootverify.popup", "boot verification prompt failed: " + e.Message); }
        }

        internal static OpResult Rollback(VerifyEntry v)
        {
            var r = Stager.StageRollback(v.TxId, "Roll back " + (v.Guid ?? v.Id) + " " + v.Version);
            if (r.Ok) Keep(v);
            UpdateService.I?.RefreshPending();
            UpdateService.I?.Bump();
            UpdateService.Toast(r.Message, r.Ok ? ToastKind.Success : ToastKind.Error);
            return r;
        }

        internal static void Keep(VerifyEntry v)
        {
            NotLoaded.RemoveAll(x => x.TxId == v.TxId && x.Id == v.Id);
            try
            {
                var list = VerifyEntry.LoadAll(Engine.Paths.PendingVerify);
                list.RemoveAll(x => x.TxId == v.TxId && x.Id == v.Id);
                VerifyEntry.SaveAll(Engine.Paths.PendingVerify, list);
            }
            catch { }
            UpdateService.I?.Bump();
        }
    }
}
