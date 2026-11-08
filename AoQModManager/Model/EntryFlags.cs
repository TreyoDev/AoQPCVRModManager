// AoQ Mod Manager v2: entry/page flags (WP1). Same bits as the public API's EntryFlags (Bridge/ModMenuBridge.cs).
// Flags are UI hints only (badges, greying, hiding): actions must still check their own preconditions.
namespace AoQModManager.Model
{
    [System.Flags]
    internal enum EntryFlags
    {
        None = 0,
        MasterOnly = 1,    // HOST badge; greyed with "HOST ONLY" unless we are the master client
        // bit 2 (the old API's "Private") is retired: the bridge reader strips it, it never hides or badges anything
        InRoomOnly = 4,    // MP badge; greyed with "MP ONLY" outside a room
        OfflineOnly = 8,   // SP badge; greyed with "SP ONLY" inside a room
        Advanced = 16,     // hidden unless Display.ShowAdvanced
        ReadOnly = 32,     // value shown, never editable
    }
}
