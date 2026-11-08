// AoQ Mod Manager v2: click sound/pulse and hover haptics (WP2, spec 3.3).
// Click(): the game's own menu feedback (PlayerManager.buttonPressFeedback: click sound + right-hand pulse), always,
// like every game button. Pulse(): our hover/scroll pulse, an OVRHaptics clip MIXED into the laser hand's channel
// (never cuts the game's own pulse), only with Display.Haptics and a headset.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;

namespace AoQModManager.Host
{
    internal static class Feedback
    {
        private static OVRInput.Controller laserHand = OVRInput.Controller.RTouch;
        private static bool hapticsBroken;
        private static readonly Dictionary<int, OVRHapticsClip> clips = new Dictionary<int, OVRHapticsClip>();

        internal static bool HeadsetActive
        {
            get { try { return XRSettings.enabled && XRDevice.isPresent; } catch { return false; } }
        }

        /// The hand the game's laser is on (OVRInputModule.rayTransform under a "Left" object = left hand).
        internal static void FindLaserHand()
        {
            laserHand = OVRInput.Controller.RTouch;
            try
            {
                var es = EventSystem.current;
                var mod = es != null ? es.currentInputModule as OVRInputModule : null;
                if (mod == null) mod = UnityEngine.Object.FindObjectOfType<OVRInputModule>();
                for (var t = mod != null ? mod.rayTransform : null; t != null; t = t.parent)
                    if (t.name.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0) { laserHand = OVRInput.Controller.LTouch; break; }
            }
            catch { }
        }

        internal static void Pulse(float amp)
        {
            if (HostSubsystem.Haptics != null && !HostSubsystem.Haptics.Value) return;
            if (hapticsBroken || !HeadsetActive) return;
            try
            {
                int rate = OVRHaptics.Config.SampleRateHz;
                if (rate <= 0 || OVRHaptics.Config.SampleSizeInBytes <= 0) return;
                int level = Mathf.Clamp(Mathf.RoundToInt(amp * 255f * 2.5f), 1, 255);
                if (!clips.TryGetValue(level, out var clip))
                {
                    int n = Mathf.Max(2, Mathf.RoundToInt(rate * 0.035f));   // 35 ms
                    clip = new OVRHapticsClip(n);
                    for (int i = 0; i < n; i++) clip.WriteSample((byte)level);
                    clips[level] = clip;
                }
                (laserHand == OVRInput.Controller.LTouch ? OVRHaptics.LeftChannel : OVRHaptics.RightChannel).Mix(clip);
            }
            catch (Exception e)
            {
                hapticsBroken = true;
                Plugin.LogOnce("haptics", "controller haptics unavailable: " + e.Message);
            }
        }

        internal static int Clicks;   // test hook counter

        internal static void Click()
        {
            Clicks++;
            try { GameButtonFeedback(); }
            catch (Exception e) { Plugin.LogOnce("click-fb", "game button feedback unavailable: " + e.Message); }
        }

        // separate method: a member missing on another build throws here (at JIT), inside Click's try
        private static void GameButtonFeedback()
        {
            var pm = PlayerManager.instance;
            if (pm == null || pm.buttonPressFeedback == null || !pm.buttonPressFeedback.isActiveAndEnabled) return;
            pm.buttonPressFeedback.OnPress_ButtonFeedback();
        }
    }
}
