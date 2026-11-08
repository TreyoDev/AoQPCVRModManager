// AoQ Mod Manager v2: input polling for the host (WP2): desktop key, child-menu hotkeys, thumbstick scroll axis.
// No OVRInput patches (UnRevive compatibility): only reads, like the game.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace AoQModManager.Host
{
    internal static class HostInput
    {
        private static readonly Dictionary<string, KeyCode> parsed = new Dictionary<string, KeyCode>(StringComparer.OrdinalIgnoreCase);

        /// KeyCode from a name ("F2", "Insert"); "" / null / unknown = None. Cached.
        internal static KeyCode Parse(string name)
        {
            if (string.IsNullOrEmpty(name)) return KeyCode.None;
            if (parsed.TryGetValue(name, out var k)) return k;
            k = Enum.TryParse(name.Trim(), true, out KeyCode kc) ? kc : KeyCode.None;
            parsed[name] = k;
            return k;
        }

        internal static bool Down(KeyCode k)
        {
            if (k == KeyCode.None) return false;
            try { return UnityEngine.Input.GetKeyDown(k); } catch { return false; }
        }

        /// Vertical scroll input in [-1, 1] (push up = positive): the right stick, or the secondary stick of the
        /// active controller, whichever is deflected more.
        internal static float StickY()
        {
            try
            {
                Vector2 a = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch);
                Vector2 b = OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick);
                return Mathf.Abs(a.y) >= Mathf.Abs(b.y) ? a.y : b.y;
            }
            catch { return 0f; }
        }
    }
}
