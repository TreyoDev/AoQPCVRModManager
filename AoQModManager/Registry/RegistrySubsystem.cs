// AoQ Mod Manager v2: Registry subsystem (WP6): sources, fetch/cache, inventory, IUpdateService (spec 3.10, 6, 7).
// Init: data paths + state.json, the main-thread Runner, ServiceHub.Inventory / ServiceHub.Updates.
// Start: test-build loopback allowance (only while the TestHarness is loaded), inventory, caches, boot check (+5 s).
using AoQModManager.Services;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Registry
{
    internal enum UpdateChannel { Stable, Beta }

    internal sealed class RegistrySubsystem : ManagerSubsystem
    {
        internal override string Name => "Registry";

        internal const string DefaultSource = "https://aoqmods.treyo.dev/registry.json";

        internal static ConfigEntry<string> Sources;
        internal static ConfigEntry<bool> CheckOnBoot;
        internal static ConfigEntry<bool> CheckOnMenuOpen;
        internal static ConfigEntry<int> MinCheckIntervalMinutes;
        internal static ConfigEntry<UpdateChannel> Channel;
        internal static ConfigEntry<bool> UpdateDisabledMods;
        internal static ConfigEntry<bool> ShowIncompatible;
        internal static ConfigEntry<bool> OfferRestart;
        internal static ConfigEntry<bool> CheckForUpdatesNow;   // bool-as-button

        internal override void Bind(ConfigFile c)
        {
            Sources = c.Bind("Updates", "Sources", DefaultSource, ConfigurationManagerAttributes.Desc(
                "Registry URLs (https only), separated by ';'. The first one has the highest priority.", "Registry sources", 0, "Updates"));
            Channel = c.Bind("Updates", "Channel", UpdateChannel.Stable, ConfigurationManagerAttributes.Desc(
                "Stable: only stable releases are offered. Beta: also beta releases (marked BETA; registry channel \"beta\" or a " +
                "prerelease version such as 1.2.0-beta.1). Switching back to Stable never downgrades what is installed.", "Update channel", 100, "Updates"));
            CheckOnBoot = c.Bind("Updates", "CheckOnBoot", true, ConfigurationManagerAttributes.Desc(
                "Check the registries for updates a few seconds after the game starts.", "Check when the game starts", 90, "Updates"));
            CheckOnMenuOpen = c.Bind("Updates", "CheckOnMenuOpen", true, ConfigurationManagerAttributes.Desc(
                "Check again when the Mod Manager is opened (at most once per 'Minutes between checks').", "Check when the menu opens", 80, "Updates"));
            MinCheckIntervalMinutes = c.Bind("Updates", "MinCheckIntervalMinutes", 10, ConfigurationManagerAttributes.Desc(
                "Menu-open checks are skipped if the last check is newer than this many minutes.", "Minutes between checks", 70, "Updates", false,
                new AcceptableValueRange<int>(1, 1440)));
            UpdateDisabledMods = c.Bind("Updates", "UpdateDisabledMods", false, ConfigurationManagerAttributes.Desc(
                "Whether Update All also updates disabled mods.", "Update disabled mods too", 60, "Updates"));
            ShowIncompatible = c.Bind("Updates", "ShowIncompatible", false, ConfigurationManagerAttributes.Desc(
                "Browse also lists mods that are not marked for this game build.", "Show incompatible mods in Browse", 50, "Updates"));
            OfferRestart = c.Bind("Updates", "OfferRestart", true, ConfigurationManagerAttributes.Desc(
                "After an update is downloaded, offer to restart the game now.", "Offer to restart after updates", 40, "Updates"));
            CheckForUpdatesNow = c.Bind("Actions", "CheckForUpdatesNow", false, ConfigurationManagerAttributes.Desc(
                "A button: checks every registry for updates now (inside the Mod Manager: Updates > Check now).", "Check for updates now", 0, "Actions"));
            Home.AutoConfig.HideInAutoConfig(CheckForUpdatesNow);   // the Updates tab has 'Check now'
            Telemetry.Bind(c);
        }

        internal static Inventory Inv;
        internal static UpdateService Service;

        internal override void Init(GameObject host)
        {
            Engine.Init();
            Runner.Create(host);
            Inv = new Inventory();
            Service = new UpdateService(Inv);
            ServiceHub.Inventory = Inv;
            ServiceHub.Updates = Service;
            // the real Updates / Browse tabs replace WP5's placeholders (same ids)
            Home.HomeMenu.SetPage(Home.UpdatesPage.Create(), Home.HomeMenu.UpdatesOrder);
            Home.HomeMenu.SetPage(Home.BrowsePage.Create(), Home.HomeMenu.BrowseOrder);
            // state.json's disabledFolder is what the Updater core resolves the "disabled" root with
            Plugin.DisabledPluginsFolder.SettingChanged += (s, e) =>
            {
                Engine.State.DisabledFolder = Engine.DisabledFolderName;
                Engine.SaveState();
            };
        }

        internal override void Start()
        {
#if AOQMM_TESTBUILD
            if (Engine.TestHarnessLoaded)
            {
                UrlPolicy.AllowLoopbackHttp = true;
                Plugin.Log.LogWarning("TEST BUILD: loopback http allowed");
            }
#endif
            Telemetry.Start();
            Service.Start();
        }
    }
}
