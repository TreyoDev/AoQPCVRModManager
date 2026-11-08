// AoQ Mod Manager v2: shared runtime state of the update engine (WP6): data paths, state.json, versions, game build.
// Main thread only unless noted. state.json is written by the Updater core in the preloader (installs) and by the
// plugin while the game runs (pins, disabled folder name, game-assembly hash cache); they never run at the same time.
using System;
using System.IO;
using System.Linq;
using AoQModManager.Shared;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;

namespace AoQModManager.Registry
{
    internal static class Engine
    {
        internal static DataPaths Paths;
        internal static InstallState State = new InstallState();
        internal static SemVer ManagerVersion = SemVer.ParseLoose(Plugin.PluginVersion);
        internal static SemVer BepInExVersion;

        internal static void Init()
        {
            Paths = new DataPaths(BepInEx.Paths.BepInExRootPath);
            try { Directory.CreateDirectory(Paths.Data); } catch (Exception e) { Plugin.LogOnce("data.mkdir", "cannot create " + Paths.Data + ": " + e.Message); }
            State = InstallState.Load(Paths.State);
            try { BepInExVersion = SemVer.FromSystemVersion(typeof(BaseUnityPlugin).Assembly.GetName().Version); } catch { }
        }

        internal static void SaveState()
        {
            try { State.Save(Paths.State); }
            catch (Exception e) { Plugin.LogOnce("state.save:" + e.Message, "state.json write failed: " + e.Message); }
        }

        internal static string DisabledFolderName
        {
            get
            {
                string v = Plugin.DisabledPluginsFolder?.Value;
                return string.IsNullOrEmpty(v) ? "disabledPlugins" : v.Trim().Trim('/', '\\');
            }
        }

        internal static string PluginsDir => BepInEx.Paths.PluginPath;
        internal static string PatchersDir => BepInEx.Paths.PatcherPluginPath;
        internal static string DisabledDir => Path.Combine(BepInEx.Paths.BepInExRootPath, DisabledFolderName);

        internal static bool IsPluginLoaded(string guid) => guid != null && Chainloader.PluginInfos.ContainsKey(guid);

        /// Test builds only: the headless test harness plugin (any GUID ending in ".testharness") is loaded.
        internal static bool TestHarnessLoaded
        {
            get
            {
                foreach (var k in Chainloader.PluginInfos.Keys)
                    if (k != null && k.EndsWith(".testharness", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }

        internal static string RelTo(string root, string full)
        {
            try
            {
                string r = Path.GetFullPath(root).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
                string f = Path.GetFullPath(full);
                return f.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? f.Substring(r.Length).Replace('\\', '/') : null;
            }
            catch { return null; }
        }

        internal static string Ago(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalSeconds < 90) return "just now";
            if (d.TotalMinutes < 90) return (int)d.TotalMinutes + " min ago";
            if (d.TotalHours < 48) return (int)d.TotalHours + " h ago";
            return (int)d.TotalDays + " days ago";
        }

        internal static string Size(long bytes)
        {
            if (bytes <= 0) return "?";
            if (bytes < 1024 * 1024) return Math.Max(1, bytes / 1024) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        }
    }

    /// spec 6.5: hash Assembly-CSharp.dll once on a worker thread (cached in state.json by size + mtime), match the
    /// merged gameBuilds tables, fall back to the feature rules.
    internal static class GameBuild
    {
        internal static string AssemblySha256;
        internal static bool HashDone;
        internal static string ForcedId;              // TestHooks.ForceGameBuild
        internal static GameBuildInfo Current = new GameBuildInfo { Id = Compat.PublicUnknown, Label = "Unknown game build" };
        private static bool devTypes;

        internal static string Id => ForcedId ?? Current.Id;

        internal static void StartHash(Action done)
        {
            devTypes = AppDomain.CurrentDomain.GetAssemblies().Any(a =>
            {
                try { return a.GetName().Name == "Assembly-CSharp" && a.GetType("PlayerMovement", false) != null; } catch { return false; }
            });
            string path = Path.Combine(Path.Combine(Application.dataPath, "Managed"), "Assembly-CSharp.dll");
            long size = 0, mtime = 0;
            try { var fi = new FileInfo(path); size = fi.Length; mtime = fi.LastWriteTimeUtc.Ticks; } catch { }
            var st = Engine.State;
            if (st.GameAsmSha256 != null && st.GameAsmSize == size && st.GameAsmMtime == mtime)
            {
                AssemblySha256 = st.GameAsmSha256; HashDone = true; done?.Invoke(); return;
            }
            string sha = null;
            Runner.Worker("gamehash", () => sha = Hash.TrySha256File(path), err =>
            {
                AssemblySha256 = sha; HashDone = true;
                if (sha != null) { st.GameAsmSha256 = sha; st.GameAsmSize = size; st.GameAsmMtime = mtime; Engine.SaveState(); }
                done?.Invoke();
            });
        }

        internal static void Match(Catalog c)
        {
            Current = Compat.Detect(c?.GameBuilds, AssemblySha256, t => devTypes && t == "PlayerMovement");
        }

        internal static string Label => ForcedId != null ? ForcedId + " (forced)" : Current.Label + (Current.Known ? "" : " (untested)");
    }
}
