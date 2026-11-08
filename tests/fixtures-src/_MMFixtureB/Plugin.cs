// Mod Manager v2 test fixture B (WP8): depends on fixture A >= 1.1.0 (BepInEx skips B while A is older).
using BepInEx;

namespace MMFixtureB
{
    [BepInPlugin(Guid, "MM Fixture B", BuildInfo.Version)]
    [BepInDependency("aoq.mmfixture.a", "1.1.0")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "aoq.mmfixture.b";

        private void Awake()
        {
            Logger.LogInfo("MMFixtureB " + BuildInfo.Version + " loaded");
        }
    }
}
