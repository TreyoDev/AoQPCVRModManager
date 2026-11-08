// AoQ Mod Manager v2: test hooks for the hand-test fixes of the widgets/rendering package (test builds only):
//   call AoQModManager.TestHooks DescPinState            -> pinned card state (item 11)
//   call AoQModManager.TestHooks Occluder on|off          -> panel depth occluder on/off (item 2, before/after shots)
//   call AoQModManager.TestHooks GhostBlade dx dy dz tag   -> a free copy of the player's highlighted blade at the panel
//                                                             (canvas units, panel axes; dz > 0 behind, < 0 in front)
//   call AoQModManager.TestHooks RenderInfo / BladeHighlight on|off -> cameras, layers, the blades' HighlightEffect
//   call AoQModManager.TestHooks OpenMenu <menu> <page|->  -> Navigator.Open
//   call AoQModManager.TestHooks DescProbe                -> registers + opens menu "descp" (rows with short/long
//                                                             tooltips, Info, no description, a text field, 20 fillers)
#if AOQMM_TESTBUILD
using System;
using System.Linq;
using System.Reflection;
using System.Text;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI;
using UnityEngine;

namespace AoQModManager
{
    public static partial class TestHooks
    {
        public static float DpShort = 1f, DpNone = 2f;
        public static bool DpLong;
        public static string DpTyped = "";
        public static int DpFill;

        private static EntryDef Dv(EntryKind k, string label, Type t, Func<object> get, Action<object> set, string tip) =>
            new EntryDef(k, label) { ValueType = t, Get = get, Set = set, Origin = EntryOrigin.Builtin, OwnerName = "Desc probe", Tooltip = tip };

        public static string DescProbe()
        {
            try
            {
                var m = new MenuDef("descp", "Desc Probe") { Origin = EntryOrigin.Builtin };
                var p = new PageDef("rows", "Rows");
                var a = Dv(EntryKind.Float, "Short tip", typeof(float), () => DpShort, v => DpShort = (float)v, "A short tooltip: one line.");
                a.Number = new NumberSpec { Min = 0, Max = 10, Step = 1, Format = "0" };
                p.Add(a);
                string longTip = string.Join(" ", Enumerable.Range(1, 24).Select(i => "Sentence " + i + " of a deliberately long description that must scroll inside the pinned card.").ToArray());
                var b = Dv(EntryKind.Toggle, "Long tip", typeof(bool), () => DpLong, v => DpLong = (bool)v, longTip);
                b.Toggle = new ToggleSpec();
                p.Add(b);
                var c = Dv(EntryKind.TextField, "Typed", typeof(string), () => DpTyped, v => DpTyped = (string)v, "Free text: click the value for the keyboard; on the flat screen type on the real keyboard (Enter = OK, Esc = cancel).");
                c.Text = new TextSpec { Layout = KeyboardLayout.Full, MaxLength = 20 };
                p.Add(c);
                p.Add(new EntryDef(EntryKind.Trigger, "Info row") { Id = "InfoRow", Origin = EntryOrigin.Builtin, Tooltip = "Runs nothing.",
                    Info = "<b>More info</b>\nThe (i) text of this row, shown under its tooltip.", Trigger = new TriggerSpec { Run = () => { } } });
                var n = Dv(EntryKind.Float, "No desc", typeof(float), () => DpNone, v => DpNone = (float)v, null);
                n.Number = new NumberSpec { Min = 0, Max = 10, Step = 1, Format = "0" };
                p.Add(n);
                for (int i = 1; i <= 20; i++)
                {
                    var f = Dv(EntryKind.Int, "Filler " + i, typeof(int), () => DpFill, v => DpFill = (int)v, "Filler row " + i + ".");
                    f.Number = new NumberSpec { Integer = true, Min = 0, Max = 100, Step = 1, Format = "0" };
                    p.Add(f);
                }
                m.AddPage(p);
                MenuRegistry.Register(m);
                ServiceHub.Navigator?.Open("descp", "rows");
                return "ok descp registered and opened";
            }
            catch (Exception e) { return "err " + e; }
        }

        public static string OpenMenu(string menu, string page)
        {
            if (ServiceHub.Navigator == null) return "err no navigator";
            ServiceHub.Navigator.Open(menu, page == "-" ? null : page);
            return "ok";
        }

        public static string DescPinState()
        {
            var p = Panel.Current;
            if (p == null || p.Pin == null) return "err no panel";
            var d = p.Pin;
            var a = d.Area;
            string body = Theme.StripTags(d.BodyText ?? "").Replace("\n", " / ");
            if (body.Length > 90) body = body.Substring(0, 90) + "...";
            return "ok pinned=" + (d.Pinned ? 1 : 0) + " title='" + Theme.StripTags(d.TitleText) + "' h=" + d.Height.ToString("0")
                + " viewTop=" + p.ViewTop.ToString("0") + " viewH=" + p.ViewHeight.ToString("0")
                + " scroll=" + (a != null ? a.Scroll.ToString("0") : "-") + "/" + (a != null ? a.Max.ToString("0") : "-")
                + " body='" + body + "'";
        }

        public static string Occluder(string on)
        {
            var p = Panel.Current;
            if (p == null || p.Root == null) return "err no panel";
            bool v = on == "on" || on == "1" || on == "true" || on == "show";
            int n = UI.Occluder.SetEnabled(p.Root, v);
            // show: move it in front of the UI (proves it renders); anything else puts it back behind
            foreach (var mr in p.Root.GetComponentsInChildren<MeshRenderer>(true))
                if (mr.name == UI.Occluder.ObjName) { var lp = mr.transform.localPosition; lp.z = on == "show" ? -UI.Occluder.Depth : UI.Occluder.Depth; mr.transform.localPosition = lp; }
            return (n > 0 ? "ok" : "err") + " occluders=" + n + " on=" + v + " shader=" + UI.Occluder.ShaderUsed;
        }

        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        /// Every active blade with a HighlightEffect (the player's swords, spares, menu previews...), in hierarchy order.
        private static System.Collections.Generic.List<GameObject> Blades()
        {
            var r = new System.Collections.Generic.List<GameObject>();
            var ht = Type.GetType("HighlightPlus.HighlightEffect, Assembly-CSharp");
            if (ht == null) return r;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(ht))
            {
                var c = o as Component;
                if (c != null && c.gameObject.activeInHierarchy && c.name.IndexOf("Blade", StringComparison.OrdinalIgnoreCase) >= 0) r.Add(c.gameObject);
            }
            return r;
        }

        private static GameObject Blade(string side)
        {
            var all = Blades();
            if (int.TryParse(side, out int i)) return i >= 0 && i < all.Count ? all[i] : null;
            var t = Type.GetType("Cosmetics, Assembly-CSharp");
            if (t == null) return null;
            var cos = UnityEngine.Object.FindObjectOfType(t);
            if (cos == null) return null;
            return t.GetField(side == "right" ? "rightBlade" : "leftBlade", All)?.GetValue(cos) as GameObject;
        }

        /// Cameras, canvas, panel/blade layers and the blades' HighlightEffect settings (diagnosis of item 2).
        public static string RenderInfo()
        {
            var sb = new StringBuilder("ok");
            foreach (var c in Camera.allCameras)
                sb.Append("\n cam ").Append(c.name).Append(" depth=").Append(c.depth).Append(" clear=").Append(c.clearFlags)
                  .Append(" mask=").Append(c.cullingMask.ToString("X")).Append(" stereo=").Append(c.stereoTargetEye).Append(" rt=").Append(c.targetTexture != null);
            var p = Panel.Current;
            if (p?.Root != null)
            {
                var cv = p.Root.GetComponent<Canvas>();
                sb.Append("\n panel layer=").Append(p.Root.gameObject.layer).Append(" scale=").Append(p.Root.lossyScale.x.ToString("0.#####"))
                  .Append(" canvas root=").Append(cv != null && cv.isRootCanvas).Append(" mode=").Append(cv != null ? cv.renderMode.ToString() : "-")
                  .Append(" order=").Append(cv != null ? cv.sortingOrder : 0);
            }
            var t = Type.GetType("Cosmetics, Assembly-CSharp");
            if (t != null) sb.Append("\n cosmetics=").Append(UnityEngine.Object.FindObjectsOfType(t).Length);
            var cam = Camera.main;
            if (cam != null) sb.Append("\n main=").Append(cam.name).Append(" at ").Append(cam.transform.position.ToString("F2"));
            var blades = Blades();
            for (int bi = 0; bi < blades.Count; bi++)
            {
                var go = blades[bi];
                sb.Append("\n #").Append(bi).Append(" ").Append(go.transform.position.ToString("F2"))
                  .Append(p?.Root != null ? " panelLocalZ=" + p.Root.InverseTransformPoint(go.transform.position).z.ToString("0") : "").Append(" layer=").Append(go.layer).Append(" path=").Append(PathOf(go.transform));
                var he = go.GetComponent("HighlightEffect");
                if (he == null) continue;
                var ht = he.GetType();
                foreach (var f in new[] { "overlay", "overlayColor", "outline", "outlineVisibility", "glow", "glowVisibility", "innerGlow", "seeThrough",
                    "seeThroughIntensity", "seeThroughTintAlpha", "seeThroughOccluderMask", "seeThroughDepthOffset", "targetFX", "hitFxInitialIntensity", "_highlighted" })
                {
                    var fi = ht.GetField(f, All);
                    if (fi != null) sb.Append(" ").Append(f).Append("=").Append(fi.GetValue(he));
                }
            }
            return sb.ToString();
        }

        private static string PathOf(Transform t)
        {
            string s = t.name;
            for (var x = t.parent; x != null; x = x.parent) s = x.name + "/" + s;
            return s;
        }

        /// on|off: HighlightEffect.SetHighlighted on both blades (is the see-through part the highlight or the mesh?).
        public static string BladeHighlight(string on)
        {
            bool v = on == "on";
            int n = 0;
            foreach (var b in Blades())
            {
                var he = b.GetComponent("HighlightEffect");
                var m = he?.GetType().GetMethod("SetHighlighted", All);
                if (m == null) continue;
                m.Invoke(he, new object[] { v }); n++;
            }
            return "ok blades=" + n + " highlighted=" + v;
        }

        /// A free copy of the player's highlighted blade (no game scripts, HighlightEffect on) placed at the panel:
        /// dx, dy, dz in canvas units along the panel axes (dz > 0 behind the panel, < 0 in front). The game re-poses
        /// the real blades every frame, so the test uses copies.
        public static string GhostBlade(float dx, float dy, float dz, string tag)
        {
            var p = Panel.Current;
            if (p == null || p.Root == null) return "err no panel";
            var all = Blades();
            if (all.Count == 0) return "err no highlighted blade";
            var src = all[0];
            var old = GameObject.Find("MMW_GhostBlade_" + tag);
            if (old != null) UnityEngine.Object.Destroy(old);
            var go = UnityEngine.Object.Instantiate(src);
            go.name = "MMW_GhostBlade_" + tag;
            go.transform.localScale = src.transform.lossyScale;
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name != "HighlightEffect") mb.enabled = false;
            var r = p.Root;
            var mf = go.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return "err blade has no mesh";
            var b = mf.sharedMesh.bounds;
            Vector3 sz = b.size;
            Vector3 axis = sz.x >= sz.y && sz.x >= sz.z ? Vector3.right : sz.y >= sz.z ? Vector3.up : Vector3.forward;
            Vector3 diag = (r.right + r.up * 0.5f).normalized;
            go.transform.rotation = Quaternion.FromToRotation(mf.transform.TransformDirection(axis), diag) * go.transform.rotation;
            float k = r.lossyScale.x;
            Vector3 target = r.position + (r.right * dx + r.up * dy + r.forward * dz) * k;
            go.transform.position += target - mf.transform.TransformPoint(b.center);
            var he = go.GetComponent("HighlightEffect");
            he?.GetType().GetMethod("SetHighlighted", All)?.Invoke(he, new object[] { true });
            var c = mf.transform.TransformPoint(b.center);
            return "ok " + go.name + " centreLocalZ=" + r.InverseTransformPoint(c).z.ToString("0") + " len=" + (Vector3.Scale(sz, mf.transform.lossyScale).magnitude / k).ToString("0") + " highlight=" + (he != null);
        }
    }
}
#endif
