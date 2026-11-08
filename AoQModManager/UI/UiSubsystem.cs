// AoQ Mod Manager v2: UI subsystem (WP3: advanced widgets, popups, text effects, images).
// Init (after Host, which registered WP2's core widgets and the Navigator): registers the advanced widget factories,
// the popup host (ServiceHub.Popups), the per-frame driver (popups, toasts, marquee) and the stick routing for
// popups and scrollable text (Panel.StickOverride). No settings of its own.
using AoQModManager.Services;
using AoQModManager.UI.Popups;
using AoQModManager.UI.Widgets;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.UI
{
    internal sealed class UiSubsystem : ManagerSubsystem
    {
        internal override string Name => "UI";
        internal override void Bind(ConfigFile c) { }

        internal override void Init(GameObject host)
        {
            AdvancedWidgets.Register();
            ServiceHub.Popups = new PopupHost();
            var driver = host.GetComponent<PopupDriver>() ?? host.AddComponent<PopupDriver>();
            Images.Runner = driver;
            Panel.StickOverride = TextFx.Stick;
        }
    }
}
