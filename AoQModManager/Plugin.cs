// AoQ Mod Manager v2: plugin entry (WP1).
// Awake: bind config (v1 keys with v1 semantics + core display keys), then each subsystem's Bind and Init, create the
// single DontDestroyOnLoad host object. Start (chainloader finished): each subsystem's Start.
// Every subsystem call is wrapped: a failing subsystem is logged once and skipped, the game always boots.
using System;
using System.Collections.Generic;
using AoQModManager.Services;
using AoQModManager.Registry;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace AoQModManager
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "aoq.modManager";
        public const string PluginName = "AoQ Mod Manager";
        public const string PluginVersion = BuildInfo.Version;   // from <Version> in Directory.Build.props (2.0.0)

        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static ConfigFile Cfg;
        /// The single DontDestroyOnLoad object subsystems add their components to (named like v1's).
        internal static GameObject HostObject;

        // ---- v1 keys, unchanged names, defaults and descriptions (spec 3.10, 10) ----
        public static ConfigEntry<bool> ShowModdedText;
        public static ConfigEntry<bool> ShowAllMods;
        public static ConfigEntry<string> DisabledPluginsFolder;
        public static ConfigEntry<int> ModRefreshInterval;

        // ---- core display keys read by the model (Model/Gates.cs) ----
        public static ConfigEntry<bool> ShowAdvanced;

        /// Lifecycle order = list order. Each work package owns its subclass (see Services/ManagerSubsystem.cs).
        internal static readonly List<ManagerSubsystem> Subsystems = new List<ManagerSubsystem>
        {
            new Host.HostSubsystem(),          // WP2 panel host, injection, navigation
            new UI.UiSubsystem(),              // WP3 advanced widgets, popups, images
            new Bridge.BridgeSubsystem(),      // WP4 ModMenuBridge host
            new Registry.RegistrySubsystem(),  // WP6 registry, inventory, update service
            new Install.InstallSubsystem(),    // WP6 staging, self-heal, boot verify, restart
            new Home.HomeSubsystem(),          // WP5 home pages, auto config, Manage, legacy compat
        };

        private void Awake()
        {
            if (Instance != null) { Logger.LogWarning("second AoQ Mod Manager instance ignored"); return; }
            Instance = this;
            Log = Logger;
            Cfg = Config;
            Log.LogInfo(PluginName + " " + PluginVersion + " (GUID " + PluginGuid + ")");
#if AOQMM_TESTBUILD
            Log.LogWarning("TEST BUILD: this AoQ Mod Manager build is for headless tests only, never distribute it " +
                               "(TestHooks enabled, loopback http allowed while the TestHarness is loaded)");
#endif

            BindCore(Config);

            foreach (var s in Subsystems) Run(s, "Bind", () => s.Bind(Config));

            if (HostObject == null)
            {
                HostObject = new GameObject("AoQModManager");
                DontDestroyOnLoad(HostObject);
            }
            foreach (var s in Subsystems) Run(s, "Init", () => s.Init(HostObject));
        }

        private void Start()
        {
            if (Instance != this) return;
            foreach (var s in Subsystems) Run(s, "Start", () => s.Start());
            int failed = Subsystems.FindAll(s => s.Failed).Count;
            Log.LogInfo(PluginName + " " + PluginVersion + " started (" + Subsystems.Count + " subsystems" +
                        (failed > 0 ? ", " + failed + " FAILED" : "") + ")");
        }

        private static void Run(ManagerSubsystem s, string phase, Action a)
        {
            if (s.Failed) return;
            try { a(); }
            catch (Exception e)
            {
                s.Failed = true;
                Log.LogError(s.Name + "." + phase + " failed, subsystem disabled for this session: " + e);
            }
        }

        private static void BindCore(ConfigFile c)
        {
            ShowModdedText = c.Bind("Display", "ShowModdedText", true, ConfigurationManagerAttributes.Desc(
                "Append a 'MODDED' indicator and mod count to the version text in the main menu.", "Show 'MODDED' in the main menu", 100, "Display"));
            ShowAllMods = c.Bind("Display", "ShowAllMods", false, ConfigurationManagerAttributes.Desc(
                "Show all loaded mods in the Mods list, including those with no settings and no menu.", "List mods without settings", 70, "Display"));
            ShowAdvanced = c.Bind("Display", "ShowAdvanced", false, ConfigurationManagerAttributes.Desc(
                "Show settings that mods mark as advanced (and the Mod Manager's own Advanced section).", "Show advanced settings", 60, "Display"));
            DisabledPluginsFolder = c.Bind("Management", "DisabledPluginsFolder", "disabledPlugins", ConfigurationManagerAttributes.Desc(
                "Folder (inside the BepInEx folder) where disabled mods are moved. Change it only with the game closed or before disabling anything.",
                "Disabled mods folder", 20, "Advanced", true));
            ModRefreshInterval = c.Bind("Management", "ModRefreshInterval", 0, ConfigurationManagerAttributes.Desc(
                "Seconds between automatic rescans of the installed mods (0 = off; the list is rescanned when you open the Mod Manager).",
                "Mod list rescan (seconds, 0 = off)", 10, "Advanced", true, new AcceptableValueRange<int>(0, 3600)));
        }

        // ---- logging helpers shared by every subsystem ----

        private static readonly HashSet<string> logged = new HashSet<string>();

        /// Logs a warning only the first time key is seen this session. Returns true if it logged.
        internal static bool LogOnce(string key, string message)
        {
            lock (logged) { if (!logged.Add(key)) return false; }
            if (Log != null) Log.LogWarning(message); else Console.WriteLine("[AoQModManager] " + message);
            return true;
        }
    }
}
