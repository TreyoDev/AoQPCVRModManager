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
        public static ConfigEntry<bool> ShowModdedText;

        private void Awake()
        {
            Log = Logger;

            ShowModdedText = Config.Bind(
                "Display",
                "ShowModdedText",
                true,
                "Append a 'MODDED' indicator and mod count to the version text in the main menu."
            );

            Log.LogInfo($"Plugin {PluginName} loaded.");

            GameObject managerObj = new GameObject("AoQModManager");
            DontDestroyOnLoad(managerObj);
            managerObj.AddComponent<ModMenuManager>();
        }
    }
}
