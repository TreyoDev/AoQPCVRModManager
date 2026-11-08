// AoQ Mod Manager v2: self-heal of the preloader shim and the Updater core (WP6, spec 7.6). Runs in Awake.
// The shim and the core are embedded resources of this DLL. The core (loaded from bytes, never locked) is replaced
// directly; a missing shim is written directly (a plain DLL drop works after one restart); a different shim is
// staged as a patcher put (the core renames the loaded file aside).
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AoQModManager.Registry;
using AoQModManager.Shared;

namespace AoQModManager.Install
{
    internal static class SelfHeal
    {
        internal static string ShimPath => Path.Combine(Path.Combine(Engine.PatchersDir, PathPolicy.ManagerDir), "AoQModManager.Preloader.dll");
        internal static string CorePath => Path.Combine(Engine.Paths.Bin, "AoQModManager.Updater.dll");
        internal static bool ShimInstalled => File.Exists(ShimPath);
        internal static string Status = "not run";

        internal static byte[] Embedded(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var b = new byte[s.Length];
                int off = 0, r;
                while (off < b.Length && (r = s.Read(b, off, b.Length - off)) > 0) off += r;
                return b;
            }
        }

        /// Awake: a missing core is installed at once. A DIFFERENT core is only replaced at Start, after boot-ok.json was
        /// written for this version (CoreAfterBootOk): a new manager that fails before Start must leave the previous,
        /// working core in place so its ManagerWatch can roll the manager back.
        internal static void Run()
        {
            var parts = new System.Collections.Generic.List<string>();
            parts.Add(InstallCore(onlyIfMissing: true));
            try
            {
                byte[] shim = Embedded(InstallSubsystem.EmbeddedPreloader);
                if (shim == null) parts.Add("shim: no embedded copy");
                else
                {
                    string have = Hash.TrySha256File(ShimPath), want = Hash.Sha256Hex(shim);
                    if (have == null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(ShimPath));
                        File.WriteAllBytes(ShimPath, shim);
                        Plugin.Log.LogInfo("installed the preloader shim (" + ShimPath + "); updates are applied from the next start on");
                        parts.Add("shim installed");
                    }
                    else if (!Hash.HexEquals(have, want))
                    {
                        // already staged? (same bytes in a pending selfheal transaction)
                        bool staged = Stager.ListPending().Any(m => m.Kind == "selfheal" && m.Ops.Any(o => Hash.HexEquals(o.Sha256, want)));
                        if (!staged)
                        {
                            foreach (var m in Stager.ListPending().Where(m => m.Kind == "selfheal")) Stager.Cancel(m.TxId);
                            var r = Stager.StageFile("Update the AoQ Mod Manager preloader", "selfheal", shim, PathPolicy.RootPatchers, PathPolicy.ManagerDir + "/AoQModManager.Preloader.dll");
                            Plugin.Log.LogInfo("preloader shim differs from this build: " + r.Message);
                        }
                        parts.Add("shim update staged");
                    }
                    else parts.Add("shim ok");
                }
            }
            catch (Exception e) { parts.Add("shim FAILED"); Plugin.Log.LogWarning("could not install the preloader shim: " + e.Message); }
            Status = string.Join(", ", parts.ToArray());
        }

        private static bool coreDeferred;

        /// Called by BootVerify right after boot-ok.json was written for this version.
        internal static void CoreAfterBootOk()
        {
            if (!coreDeferred) return;
            coreDeferred = false;
            string r = InstallCore(onlyIfMissing: false);
            Status = Status.Replace("core update deferred", r);
        }

        private static string InstallCore(bool onlyIfMissing)
        {
            try
            {
                byte[] core = Embedded(InstallSubsystem.EmbeddedUpdater);
                if (core == null) return "core: no embedded copy";
                string have = Hash.TrySha256File(CorePath), want = Hash.Sha256Hex(core);
                if (Hash.HexEquals(have, want)) return "core ok";
                if (have != null && onlyIfMissing) { coreDeferred = true; return "core update deferred"; }
                Directory.CreateDirectory(Path.GetDirectoryName(CorePath));
                string tmp = CorePath + ".tmp";
                File.WriteAllBytes(tmp, core);
                if (File.Exists(CorePath)) File.Delete(CorePath);
                File.Move(tmp, CorePath);
                Plugin.Log.LogInfo((have == null ? "installed" : "updated") + " the Updater core (" + CorePath + ")");
                return have == null ? "core installed" : "core updated";
            }
            catch (Exception e) { Plugin.Log.LogWarning("could not install the Updater core: " + e.Message); return "core FAILED"; }
        }
    }
}
