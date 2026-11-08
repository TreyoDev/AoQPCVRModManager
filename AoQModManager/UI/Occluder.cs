// AoQ Mod Manager v2: depth occluder behind the panel (hand-test item 2: "blades visible through the menu, ghostly").
//
// Why: uGUI never writes depth (UI/Default and TMP shaders are ZWrite Off), so the panel only hides what was drawn
// BEFORE it. The game's blades carry a HighlightPlus HighlightEffect (Cosmetics sets it highlighted for the blade
// colour overlay); HighlightPlus draws its overlay/outline passes from OnRenderObject, i.e. after every regular
// queue including the world-space UI, with a normal LEqual depth test against the scene's depth. Behind the panel the
// depth buffer still holds the far scene, so the translucent overlay is painted on top of the panel: only the blades
// show through, tinted and see-through.
//
// Fix: an opaque rounded-rect mesh 2 canvas units (2 mm) behind the panel face, in the Geometry queue with ZWrite On.
// It writes the panel's depth before anything transparent or OnRenderObject runs, so whatever is behind the panel
// (blade overlays, trails, particles, other transparent geometry) fails the depth test, while the UI itself (2 mm
// in front of it) and anything in front of the panel (laser, cursor, a blade held in front) still draws normally.
// The colour matches the panel body, so nothing changes visually where the UI is opaque anyway.
// It does not help against effects drawn with ZTest Always (by design they ignore every occluder).
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AoQModManager.UI
{
    internal static class Occluder
    {
        internal const string ObjName = "MM_Occluder";
        internal const float Depth = 2f;          // canvas units behind the face (+Z of the canvas is away from the viewer)
        private static Material mat;
        private static string shaderUsed;
        private static bool warned;
        private static Mesh meshCache;
        private static Vector4 meshKey;
        private static Color meshColor;

        internal static string ShaderUsed => shaderUsed ?? "(none)";

        /// Adds (or re-uses) an occluder under <paramref name="rt"/> covering its rect (w x h canvas units, pivot-aware),
        /// with rounded corners of radius r. Returns null (logged once) when no depth-writing shader is available.
        internal static GameObject Attach(RectTransform rt, float w, float h, float r, Color color)
        {
            if (rt == null) return null;
            try
            {
                var m = Mat();
                if (m == null) return null;
                var old = rt.Find(ObjName);
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                var go = new GameObject(ObjName);
                go.layer = rt.gameObject.layer;
                var t = go.transform;
                t.SetParent(rt, false);
                // centre of the rect in the parent's local space, pushed back along +Z
                var p = rt.pivot;
                t.localPosition = new Vector3((0.5f - p.x) * w, (0.5f - p.y) * h, Depth);
                t.localRotation = Quaternion.identity;
                t.localScale = Vector3.one;
                go.AddComponent<MeshFilter>().sharedMesh = CachedMesh(w, h, r, color);
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = m;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                mr.allowOcclusionWhenDynamic = false;
                return go;
            }
            catch (Exception e)
            {
                if (!warned) { warned = true; Plugin.Log.LogWarning("panel occluder failed: " + e.Message); }
                return null;
            }
        }

        private static Material Mat()
        {
            if (mat != null) return mat;
            // Hidden/Internal-Colored is always in a player build (GL/line drawing) and exposes _ZWrite/_Cull/_ZTest.
            // The others are fallbacks: any opaque shader writes depth.
            string[] names = { "Hidden/Internal-Colored", "Unlit/Color", "Legacy Shaders/Diffuse", "Mobile/Diffuse", "Standard" };
            foreach (var n in names)
            {
                Shader s = null;
                try { s = Shader.Find(n); } catch { }
                if (s == null || !s.isSupported) continue;
                mat = new Material(s) { name = "AoQMMOccluder", hideFlags = HideFlags.DontSave };
                if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 1);
                if (mat.HasProperty("_ZTest")) mat.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
                if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.One);
                if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.Zero);
                if (mat.HasProperty("_Color")) mat.color = n == "Hidden/Internal-Colored" ? Color.white : Theme.PanelColor;
                mat.renderQueue = (int)RenderQueue.Geometry;
                shaderUsed = n;
                Plugin.Log.LogInfo("panel occluder: shader " + n);
                return mat;
            }
            if (!warned) { warned = true; Plugin.Log.LogWarning("panel occluder: no depth-writing shader found; objects behind the panel may show through"); }
            return null;
        }

        /// The panel is rebuilt on every open: re-use the mesh while the size is unchanged (meshes are not freed with
        /// their GameObject).
        private static Mesh CachedMesh(float w, float h, float r, Color color)
        {
            var key = new Vector4(w, h, r, 0f);
            if (meshCache != null && meshKey == key && meshColor == color) return meshCache;
            if (meshCache != null) UnityEngine.Object.Destroy(meshCache);
            meshCache = RoundedRect(w, h, r, color); meshKey = key; meshColor = color;
            return meshCache;
        }

        /// Fan-triangulated rounded rectangle centred on the origin (x right, y up), vertex colour = color.
        private static Mesh RoundedRect(float w, float h, float r, Color color)
        {
            r = Mathf.Clamp(r, 0f, Mathf.Min(w, h) / 2f);
            const int seg = 6;   // per corner
            var verts = new Vector3[1 + 4 * (seg + 1)];
            float hw = w / 2f, hh = h / 2f;
            verts[0] = Vector3.zero;
            // corners counter-clockwise starting top-right
            var centres = new[] { new Vector2(hw - r, hh - r), new Vector2(-hw + r, hh - r), new Vector2(-hw + r, -hh + r), new Vector2(hw - r, -hh + r) };
            int k = 1;
            for (int c = 0; c < 4; c++)
                for (int i = 0; i <= seg; i++)
                {
                    float a = (c * 90f + 90f * i / seg) * Mathf.Deg2Rad;
                    verts[k++] = new Vector3(centres[c].x + Mathf.Cos(a) * r, centres[c].y + Mathf.Sin(a) * r, 0f);
                }
            int n = verts.Length - 1;
            var tris = new int[n * 3];
            for (int i = 0; i < n; i++)
            {
                tris[i * 3] = 0;
                tris[i * 3 + 1] = 1 + i;
                tris[i * 3 + 2] = 1 + (i + 1) % n;
            }
            var cols = new Color[verts.Length];
            for (int i = 0; i < cols.Length; i++) cols[i] = color;
            var mesh = new Mesh { name = "AoQMMOccluder", hideFlags = HideFlags.DontSave };
            mesh.vertices = verts;
            mesh.colors = cols;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// Test builds: switch every occluder under the panel on/off (before/after screenshots).
        internal static int SetEnabled(Transform root, bool on)
        {
            if (root == null) return 0;
            int n = 0;
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
                if (mr != null && mr.name == ObjName) { mr.enabled = on; n++; }
            return n;
        }
    }
}
