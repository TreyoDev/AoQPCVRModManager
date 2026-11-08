// AoQ Mod Manager v2: flag gates and flag badges (WP1, spec 3.6).
// Gates decide visibility (Advanced, When()) and interactability (MasterOnly/InRoomOnly/OfflineOnly/
// ReadOnly, EnabledWhen()). They are UI hints only: actions must still check their own preconditions.
// Take one GateState snapshot per refresh (GateState.Capture) and evaluate every visible row against it.
using System;
using System.Collections.Generic;
using Photon.Pun;

namespace AoQModManager.Model
{
    internal struct GateState
    {
        internal bool InRoom;
        internal bool IsMaster;       // master client in a room; offline counts as master (single player)
        internal bool ShowAdvanced;   // Display.ShowAdvanced

        /// Live snapshot. Never throws (Photon not ready -> offline).
        internal static GateState Capture()
        {
            var s = new GateState
            {
                ShowAdvanced = Plugin.ShowAdvanced != null && Plugin.ShowAdvanced.Value,
            };
            try
            {
                s.InRoom = PhotonNetwork.InRoom;
                s.IsMaster = !s.InRoom || PhotonNetwork.IsMasterClient;
            }
            catch { s.InRoom = false; s.IsMaster = true; }
            return s;
        }
    }

    internal static class Gates
    {
        internal const string HostOnly = "HOST ONLY: only the room host can use this";
        internal const string MpOnly = "MP ONLY: join or host a multiplayer room first";
        internal const string SpOnly = "SP ONLY: not available in a multiplayer room";
        internal const string ReadOnlyText = "Read only";

        /// Whether the flags alone hide something (Advanced without ShowAdvanced). The legacy Private bit is ignored.
        internal static bool FlagsVisible(EntryFlags f, in GateState g)
            => (f & EntryFlags.Advanced) == 0 || g.ShowAdvanced;

        /// Flag gate for interaction; null = allowed, else the footer reason.
        internal static string FlagsBlock(EntryFlags f, in GateState g)
        {
            if ((f & EntryFlags.ReadOnly) != 0) return ReadOnlyText;
            if ((f & EntryFlags.MasterOnly) != 0 && !g.IsMaster) return HostOnly;
            if ((f & EntryFlags.InRoomOnly) != 0 && !g.InRoom) return MpOnly;
            if ((f & EntryFlags.OfflineOnly) != 0 && g.InRoom) return SpOnly;
            return null;
        }

        internal static bool IsVisible(PageDef p, in GateState g) => p != null && FlagsVisible(p.Flags, g);

        /// Entry visibility: flags, then When(). A throwing When() hides the row and records the failure.
        internal static bool IsVisible(EntryDef e, in GateState g)
        {
            if (e == null || !FlagsVisible(e.Flags, g)) return false;
            if (e.Visible == null) return true;
            try { return e.Visible(); }
            catch (Exception ex) { if (e.Fail(ex)) Plugin.LogOnce("gate:" + e.GetHashCode(), "When() of " + e + " threw: " + ex.Message); return false; }
        }

        /// null = interactable; else the reason shown in the footer on hover.
        internal static string BlockReason(EntryDef e, in GateState g)
        {
            if (e == null) return ReadOnlyText;
            string r = FlagsBlock(e.Flags, g);
            if (r != null) return r;
            if (e.Enabled == null) return null;
            try { return e.Enabled() ? null : (e.WhyNot ?? "Not available right now"); }
            catch (Exception ex) { if (e.Fail(ex)) Plugin.LogOnce("gate:" + e.GetHashCode(), "EnabledWhen() of " + e + " threw: " + ex.Message); return "Not available (error)"; }
        }

        /// Badge texts derived from flags, in display order (colours come from the Theme by text).
        internal static List<string> FlagBadges(EntryFlags f)
        {
            var r = new List<string>(2);
            if ((f & EntryFlags.MasterOnly) != 0) r.Add("HOST");
            if ((f & EntryFlags.InRoomOnly) != 0) r.Add("MP");
            if ((f & EntryFlags.OfflineOnly) != 0) r.Add("SP");
            return r;
        }
    }
}
