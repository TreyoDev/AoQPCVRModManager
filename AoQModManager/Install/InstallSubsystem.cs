// AoQ Mod Manager v2: Install subsystem (OWNED BY WP6: downloader, staging, self-heal of shim + core, boot verify,
// restart) (spec 7.4-7.6). Init (Awake): self-heal of shim + core. Start: boot-ok.json + boot verification. The shim and core are embedded resources of this DLL (see AoQModManager.csproj):
//   AoQModManager.Embedded.AoQModManager.Preloader.dll, AoQModManager.Embedded.AoQModManager.Updater.dll
using AoQModManager.Services;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Install
{
    internal sealed class InstallSubsystem : ManagerSubsystem
    {
        internal override string Name => "Install";
        internal const string EmbeddedPreloader = "AoQModManager.Embedded.AoQModManager.Preloader.dll";
        internal const string EmbeddedUpdater = "AoQModManager.Embedded.AoQModManager.Updater.dll";
        internal override void Bind(ConfigFile c) { }
        internal override void Init(GameObject host) { SelfHeal.Run(); }
        internal override void Start() { BootVerify.Run(); }
    }
}
