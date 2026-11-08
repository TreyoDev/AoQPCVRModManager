// AoQ Mod Manager v2: where subsystems find each other (WP1). Each service is set once by its owning subsystem in
// Init (Navigator: WP2, Popups: WP3, Updates + Inventory: WP6). Consumers must handle null: a package may not be
// there yet (parallel development) or may have failed to start.
namespace AoQModManager.Services
{
    internal static class ServiceHub
    {
        internal static INavigator Navigator;
        internal static IPopupHost Popups;
        internal static IUpdateService Updates;
        internal static IInventory Inventory;
    }
}
