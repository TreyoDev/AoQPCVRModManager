// Mod Manager v2 test fixture A (WP8): the "installed 1.0.0, 1.1.0 offered" plugin of the fixture registries.
using BepInEx;
using BepInEx.Configuration;

namespace MMFixtureA
{
    [BepInPlugin(Guid, "MM Fixture A", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "aoq.mmfixture.a";
        private ConfigEntry<bool> _flag;

        private void Awake()
        {
            _flag = Config.Bind("General", "FixtureFlag", true, "Test-only fixture setting (AoQ Mod Manager v2 tests).");
            Logger.LogInfo("MMFixtureA " + BuildInfo.Version + " loaded (FixtureFlag=" + _flag.Value + ")");
        }
    }
}
