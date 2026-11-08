// AoQ Mod Manager v2: subsystem lifecycle (WP1). Plugin.cs owns the list; each work package owns its subclass file
// (Host/HostSubsystem.cs WP2, UI/UiSubsystem.cs WP3, Bridge/BridgeSubsystem.cs WP4, Home/HomeSubsystem.cs WP5,
// Registry/RegistrySubsystem.cs + Install/InstallSubsystem.cs WP6). Every call is wrapped by Plugin: a throwing
// subsystem is logged once and disabled; the others keep running and the game always boots.
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Services
{
    internal abstract class ManagerSubsystem
    {
        internal abstract string Name { get; }

        /// Plugin.Awake, before Init: bind this subsystem's settings (spec 3.10). No I/O beyond BepInEx's config.
        internal virtual void Bind(ConfigFile config) { }

        /// Plugin.Awake, after every Bind: create components on the DontDestroyOnLoad host object, register services
        /// in ServiceHub, register widget factories.
        internal virtual void Init(GameObject host) { }

        /// Plugin.Start (the chainloader has finished: every plugin is loaded).
        internal virtual void Start() { }

        /// Set by Plugin when Bind/Init/Start threw; later lifecycle calls are skipped.
        internal bool Failed;
    }
}
