// AoQ Mod Manager v2: flat-screen placement (WP2).
// Without a headset (Display.FlatScreenPlacement), the whole game menu is moved in front of the camera so the panel is
// usable with the mouse; restored on close.
using UnityEngine;

namespace AoQModManager.Host
{
    internal sealed class FlatPlacement
    {
        private bool moved;
        private Vector3 pos;
        private Quaternion rot;
        private Transform movedT;

        internal bool Moved => moved;

        internal void Apply(GameObject nonInteract, RectTransform panelRoot)
        {
            if (HostSubsystem.FlatScreenPlacement != null && !HostSubsystem.FlatScreenPlacement.Value) return;
            if (Feedback.HeadsetActive || nonInteract == null || panelRoot == null || moved) return;
            var t = nonInteract.transform;
            Camera cam = Camera.main;
            if (cam == null)
            {
                var rig = Object.FindObjectOfType<OVRCameraRig>();
                if (rig != null && rig.centerEyeAnchor != null) cam = rig.centerEyeAnchor.GetComponent<Camera>();
            }
            if (cam == null) return;
            pos = t.localPosition; rot = t.localRotation; movedT = t;
            // ahead of the camera and above eye level (flat mode hand models sit at the camera, lower middle);
            // distance follows the panel size so it always fits the view
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            t.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Inverse(Quaternion.Inverse(t.rotation) * panelRoot.rotation);
            float k = panelRoot.lossyScale.x / 0.001f * Mathf.Max(1f, UI.Panel.W / UI.Panel.BaseW);
            Vector3 target = cam.transform.position + fwd * (0.40f * k) + Vector3.up * (0.17f * k);
            t.position += target - panelRoot.position;
            moved = true;
        }

        internal void Restore()
        {
            if (!moved) return;
            moved = false;
            if (movedT == null) return;
            movedT.localPosition = pos;
            movedT.localRotation = rot;
            movedT = null;
        }
    }
}
