// AoQ Mod Manager v2: Bridge subsystem (WP4). Starts BridgeHost in Awake (spec 1.1 step 2: scan the loaded assemblies
// and subscribe to AppDomain.AssemblyLoad), so mods loaded before the manager are replayed and later ones attach as
// they load. Start (chainloader finished): rescan, resolve plugin GUIDs, apply everything received.
using AoQModManager.Services;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Bridge
{
    internal sealed class BridgeSubsystem : ManagerSubsystem
    {
        internal override string Name => "Bridge";
        internal override void Bind(ConfigFile c) { }
        internal override void Init(GameObject host) => BridgeHost.Start(host);
        internal override void Start() => BridgeHost.OnPluginsLoaded();
    }
}
