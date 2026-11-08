// AoQ Mod Manager v2: closes the vanilla high-score board on menu open (WP2, spec 3.9).
// The board is a LeaderboardsDisplay on "Leaderboards", a child of the player rig, not a sibling canvas of
// MainMenuCanvas, so HideSiblings never touches it. Closed, NOT restored on menu close (as requested).
// FindObjectsOfType once per open, never per frame. Type looked up by name (defensive across builds).
using System;
using UnityEngine;

namespace AoQModManager.Host
{
    internal static class LeaderboardCloser
    {
        private static readonly Type BoardType = Type.GetType("LeaderboardsDisplay, Assembly-CSharp", false);
        internal static int LastClosed;   // test hook: boards closed by the last open

        internal static int CloseAll()
        {
            LastClosed = 0;
            if (BoardType == null) return 0;
            try
            {
                foreach (var o in UnityEngine.Object.FindObjectsOfType(BoardType))
                {
                    var c = o as Component;
                    if (c == null || !c.gameObject.activeSelf) continue;
                    c.gameObject.SetActive(false);
                    LastClosed++;
                }
                if (LastClosed > 0) Plugin.Log.LogInfo("closed " + LastClosed + " leaderboard board(s)");
            }
            catch (Exception e) { Plugin.LogOnce("lb-close", "could not close the leaderboard board: " + e.Message); }
            return LastClosed;
        }
    }
}
