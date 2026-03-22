using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "aoq.modManager";
        public const string PluginName = "AoQ Mod Manager";
        public const string PluginVersion = "0.1.0";

        internal static BepInEx.Logging.ManualLogSource Log;
        public static ConfigEntry<bool>   ShowModdedText;
        public static ConfigEntry<bool>   ShowAllMods;
        public static ConfigEntry<string> DisabledPluginsFolder;
        public static ConfigEntry<int>    ModRefreshInterval;

        private void Awake()
        {
            Log = Logger;

            ShowModdedText = Config.Bind(
                "Display",
                "ShowModdedText",
                true,
                "Append a 'MODDED' indicator and mod count to the version text in the main menu."
            );

            ShowAllMods = Config.Bind(
                "Display",
                "ShowAllMods",
                false,
                "Show all loaded mods in the mod list, including those with no configurable settings. Non-configurable mods are greyed out and cannot be selected."
            );

            DisabledPluginsFolder = Config.Bind(
                "Management",
                "DisabledPluginsFolder",
                "disabledPlugins",
                "Folder name (relative to the BepInEx root) where disabled mod DLLs are stored."
            );

            ModRefreshInterval = Config.Bind(
                "Management",
                "ModRefreshInterval",
                0,
                "How often (in seconds) to refresh the mod and manage lists automatically. 0 = never (manual only)."
            );

            Log.LogInfo($"Plugin {PluginName} loaded.");

            GameObject managerObj = new GameObject("AoQModManager");
            DontDestroyOnLoad(managerObj);
            managerObj.AddComponent<ModMenuManager>();
        }
    }
}
