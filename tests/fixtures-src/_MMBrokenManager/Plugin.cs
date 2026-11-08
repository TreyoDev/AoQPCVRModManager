// Mod Manager v2 test fixture (WP8): a "manager" build that throws in Awake, for the boot-verify rollback test
// (scenario broken-manager). Same GUID as the real manager and a higher version, so BepInEx loads it instead.
// Never deploy it by hand; the rollback test installs it through the update path.
using System;
using BepInEx;

namespace MMBrokenManager
{
    [BepInPlugin("aoq.modManager", "AoQ Mod Manager (BROKEN test fixture)", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            Logger.LogWarning("MMBrokenManager " + BuildInfo.Version + ": throwing in Awake on purpose");
            throw new InvalidOperationException("MMBrokenManager: intentional Awake failure (Mod Manager v2 rollback test)");
        }
    }
}
