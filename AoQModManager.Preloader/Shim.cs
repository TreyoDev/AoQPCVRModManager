// AoQ Mod Manager v2: preloader shim (WP6, spec 1, 7.3, 7.6). FROZEN CONTRACT: keep this file tiny and stable.
// BepInEx 5 loads every patcher in patchers/ before the chainloader; Initialize() runs before any plugin is loaded.
// It loads BepInEx/AoQModManager/bin/AoQModManager.Updater.dll from BYTES (so the plugin can replace the core while
// the game runs) and calls AoQModManager.Updater.Core.Apply(string bepinexRoot, Action<string,int> log).
// Everything is caught: the game always boots. Patches no assembly (TargetDLLs is empty).
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;

namespace AoQModManager.Preloader
{
    public static class Shim
    {
        public static IEnumerable<string> TargetDLLs { get; } = new string[0];

        public static void Patch(AssemblyDefinition assembly) { }

        public static void Initialize()
        {
            ManualLogSource log = null;
            try
            {
                log = Logger.CreateLogSource("AoQMM.Updater");
                string root = Paths.BepInExRootPath;
                string core = Path.Combine(Path.Combine(Path.Combine(root, "AoQModManager"), "bin"), "AoQModManager.Updater.dll");
                if (!File.Exists(core)) { log.LogWarning("Updater core not installed (" + core + "), nothing applied"); return; }
                Assembly asm = Assembly.Load(File.ReadAllBytes(core));
                Type t = asm.GetType("AoQModManager.Updater.Core", true);
                MethodInfo apply = t.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(string), typeof(Action<string, int>) }, null);
                if (apply == null) { log.LogError("Updater core has no Apply(string, Action<string,int>)"); return; }
                ManualLogSource l = log;
                Action<string, int> sink = (msg, level) =>
                {
                    if (level >= 2) l.LogError(msg);
                    else if (level == 1) l.LogWarning(msg);
                    else l.LogInfo(msg);
                };
                apply.Invoke(null, new object[] { root, sink });
            }
            catch (Exception e)
            {
                try
                {
                    if (log != null) log.LogError("Updater failed, the game starts unchanged: " + e);
                    else Console.WriteLine("[AoQMM.Updater] failed: " + e);
                }
                catch { }
            }
        }
    }
}
