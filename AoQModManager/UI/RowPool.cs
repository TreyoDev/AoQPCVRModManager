// AoQ Mod Manager v2: pooled row views per widget kind (WP2, spec 3.3).
// Views scrolled out are Unbind()ed, deactivated and kept per PoolKey; the number of live views is bounded by the
// viewport, so a 500-row page costs the same as 10 rows. Everything is dropped with the panel (scene change).
using System;
using System.Collections.Generic;
using AoQModManager.Services;
using UnityEngine;

namespace AoQModManager.UI
{
    internal sealed class RowPool
    {
        private readonly Dictionary<string, Stack<IWidget>> free = new Dictionary<string, Stack<IWidget>>();
        internal int Created { get; private set; }
        internal int Pooled { get { int n = 0; foreach (var s in free.Values) n += s.Count; return n; } }

        internal IWidget Take(string key, Func<IWidget> create)
        {
            if (free.TryGetValue(key, out var s))
                while (s.Count > 0)
                {
                    var w = s.Pop();
                    if (w?.Rect != null) { w.Rect.gameObject.SetActive(true); return w; }
                }
            var made = create();
            if (made != null) Created++;
            return made;
        }

        internal void Return(string key, IWidget w)
        {
            if (w == null) return;
            try { w.Unbind(); }
            catch (Exception e) { Plugin.LogOnce("unbind:" + key, "row view '" + key + "' Unbind threw: " + e.Message); }
            if (w.Rect == null) return;              // destroyed with its scene
            w.Rect.gameObject.SetActive(false);
            if (!free.TryGetValue(key, out var s)) free[key] = s = new Stack<IWidget>();
            if (s.Count >= 48) { UnityEngine.Object.Destroy(w.Rect.gameObject); return; }   // cap per kind
            s.Push(w);
        }

        internal void Clear()
        {
            foreach (var s in free.Values)
                foreach (var w in s)
                    if (w?.Rect != null) UnityEngine.Object.Destroy(w.Rect.gameObject);
            free.Clear();
        }
    }
}
