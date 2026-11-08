// WP4 probe that loads BEFORE the Mod Manager (GUID aaa.* < aoq.modManager): everything it registers in Awake waits in
// the bridge queue and is replayed when the manager attaches ("attached to _MMProbeEarly (N queued)").
// C# 7.3 on purpose. Also used for the "Mod Manager not installed" run (everything must be a silent no-op).
using AoQMM;
using BepInEx;
using BepInEx.Configuration;

namespace _MMProbeEarly
{
    [BepInPlugin("aaa.aoqmm.probe.early", "MM Probe Early", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        public static ConfigEntry<bool> Flag;
        public static ConfigEntry<int> Count;
        public static int Clicks, Opened, Closed;
        public static string AwakePresent = "?", StartPresent = "?", StartIsOpen = "?";
        public static bool Present { get { return ModMenu.HostPresent; } }

        private void Awake()
        {
            Flag = Config.Bind("Settings", "EarlyFlag", true, "Early probe flag.");
            Count = Config.Bind("Settings", "EarlyCount", 2, "Early probe count.");
            AwakePresent = ModMenu.HostPresent ? "yes" : "no";
            ModMenu.Events(id => Opened++, () => Closed++);
            ModMenu.Menu("mmearly", "MM Early")
                .Description("Registered before the Mod Manager loaded.")
                .Page("main", "Main")
                .Header("Early")
                .Toggle("Early flag", Flag).Tip("queued tip")
                .Int("Early count", Count, 0, 5)
                .Trigger("Early click", () => { Clicks++; }, "Go").Confirm()
                .Status("Early status", () => "clicks " + Clicks);
            // control calls without a host are dropped silently
            ModMenu.Toast("not delivered");
            ModMenu.Open("mmearly");
            Logger.LogInfo("MMEARLY registered (host present at Awake: " + AwakePresent + ")");
        }

        private void Start()
        {
            StartPresent = ModMenu.HostPresent ? "yes" : "no";
            StartIsOpen = ModMenu.IsOpen ? "yes" : "no";
            Logger.LogInfo("MMEARLY start: host present " + StartPresent + ", api " + ModMenu.HostApiVersion + ", open " + StartIsOpen +
                           ", openMenu " + (ModMenu.OpenMenuId ?? "null"));
        }
    }
}
