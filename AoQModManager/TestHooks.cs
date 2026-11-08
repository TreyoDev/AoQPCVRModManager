// AoQ Mod Manager v2: test-only hooks for the headless harness (WP1 skeleton). Compiled ONLY into test builds
// (build.sh --test -> AOQMM_TESTBUILD); package.sh refuses any DLL carrying the test marker.
//
// Call from a harness script:  call AoQModManager.TestHooks Ping
// Each work package adds its hooks in its own partial file, e.g. Host/TestHooks.Host.cs:
//   #if AOQMM_TESTBUILD
//   namespace AoQModManager { public static partial class TestHooks { public static string Hover(string name) {...} } }
//   #endif
// Spec 11.2 list: Hover, Hold, SetSlider, DumpRows (WP2/WP3), UpdateState, Inventory, ForceGameBuild,
// AllowLoopback (WP6). Hooks return a short string (the harness prints it) and never throw.
#if AOQMM_TESTBUILD
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Services;

namespace AoQModManager
{
    public static partial class TestHooks
    {
        public static string Ping() => Plugin.PluginName + " " + Plugin.PluginVersion + " TEST BUILD";

        /// "Host=ok UI=ok ... Home=FAILED"
        public static string Subsystems()
            => string.Join(" ", Plugin.Subsystems.Select(s => s.Name + "=" + (s.Failed ? "FAILED" : "ok")).ToArray());

        /// Which services are registered: "nav=1 popups=0 updates=0 inventory=0 widgets=0 menus=0".
        public static string Services()
            => "nav=" + (ServiceHub.Navigator != null ? 1 : 0) + " popups=" + (ServiceHub.Popups != null ? 1 : 0) +
               " updates=" + (ServiceHub.Updates != null ? 1 : 0) + " inventory=" + (ServiceHub.Inventory != null ? 1 : 0) +
               " widgets=" + WidgetCatalog.All.Count + " menus=" + MenuRegistry.All.Count;
    }
}
#endif
