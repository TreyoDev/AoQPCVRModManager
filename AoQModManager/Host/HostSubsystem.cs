// AoQ Mod Manager v2: Host subsystem (WP2): panel host, game-menu injection, navigation, core widgets.
// Bind: the spec 3.10 display settings that belong to the host. Init: MenuHost on the DontDestroyOnLoad host object
// (publishes ServiceHub.Navigator), core widget factories into Services.WidgetCatalog.
using AoQModManager.Services;
using AoQModManager.Registry;
using BepInEx.Configuration;
using UnityEngine;

namespace AoQModManager.Host
{
    internal sealed class HostSubsystem : ManagerSubsystem
    {
        internal override string Name => "Host";

        internal static ConfigEntry<KeyCode> DesktopKey;
        internal static ConfigEntry<float> PanelScale;
        internal static ConfigEntry<float> PanelWidth;
        internal static ConfigEntry<float> FloatScale, FloatDistance;
        internal static ConfigEntry<bool> RememberFloating;
        internal static ConfigEntry<string> FloatState;   // hidden: "x,y,z,qx,qy,qz,qw" in the tracking space, empty = docked
        internal static ConfigEntry<bool> Haptics;
        internal static ConfigEntry<bool> ThumbstickScroll;
        internal static ConfigEntry<bool> FlatScreenPlacement;
        internal static ConfigEntry<bool> OpenModManager;   // bool-as-button

        internal override void Bind(ConfigFile c)
        {
            DesktopKey = c.Bind("Display", "DesktopKey", KeyCode.F5, ConfigurationManagerAttributes.Desc(
                "Flat-screen key that opens/closes the Mod Manager. Pick a key no other mod uses.", "Keyboard key to open", 100, "Controls"));
            PanelScale = c.Bind("Display", "PanelScale", 1f, ConfigurationManagerAttributes.Desc(
                "Size of the Mod Manager panel (1 = 360 mm tall). Applied live.", "Panel size", 90, "Display", false, new AcceptableValueRange<float>(0.6f, 1.6f)));
            PanelWidth = c.Bind("Display", "PanelWidth", 580f, ConfigurationManagerAttributes.Desc(
                "Width of the Mod Manager panel in mm at size 1. Wider leaves more room for mod and setting names. Applied the next time the menu opens.",
                "Panel width", 89, "Display", false, new AcceptableValueRange<float>(480f, 800f)));
            FloatScale = c.Bind("Display", "FloatScale", 1f, ConfigurationManagerAttributes.Desc(
                "Size of the menu while it floats (Float button). Also set by dragging the corner handle under the floating menu. Applied live.",
                "Floating size", 88, "Display", false, new AcceptableValueRange<float>(0.4f, 3f)));
            FloatDistance = c.Bind("Display", "FloatDistance", 0.65f, ConfigurationManagerAttributes.Desc(
                "How far in front of you the menu appears when you press Float, in metres.",
                "Floating start distance", 87, "Display", false, new AcceptableValueRange<float>(0.3f, 2f)));
            RememberFloating = c.Bind("Display", "RememberFloating", true, ConfigurationManagerAttributes.Desc(
                "Keep the menu floating in the same place after the game restarts. Off: it is only remembered until the game closes.",
                "Remember floating position", 86, "Display"));
            FloatState = c.Bind("Display", "FloatState", "", "Saved position of the floating menu (written by the Mod Manager).");
            Home.AutoConfig.HideInAutoConfig(FloatState);
            Haptics = c.Bind("Display", "Haptics", true, ConfigurationManagerAttributes.Desc(
                "Controller pulse when the laser moves onto a row and on clicks.", "Laser haptics", 90, "Controls"));
            ThumbstickScroll = c.Bind("Display", "ThumbstickScroll", true, ConfigurationManagerAttributes.Desc(
                "Scroll with the right thumbstick while the laser is over the panel.", "Thumbstick scrolling", 80, "Controls"));
            FlatScreenPlacement = c.Bind("Display", "FlatScreenPlacement", true, ConfigurationManagerAttributes.Desc(
                "Without a headset, place the panel in front of the camera so it can be used with the mouse.", "Flat-screen placement", 80, "Display"));
            OpenModManager = c.Bind("Actions", "OpenModManager", false, ConfigurationManagerAttributes.Desc(
                "A button: opens the Mod Manager (for other config tools; not shown inside the Mod Manager itself).", "Open Mod Manager", 0, "Actions"));
            if (OpenModManager.Value) OpenModManager.Value = false;   // never left "pressed" from a previous session
        }

        internal override void Init(GameObject host)
        {
            UI.Widgets.CoreWidgets.Register();
            host.AddComponent<MenuHost>();   // Awake publishes ServiceHub.Navigator
        }
    }
}
