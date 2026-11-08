// AoQ Mod Manager v2: image loader + LRU (WP3, spec 3.7).
// Sources (Model/ImageRef): PNG/JPG file (absolute or relative to the owning mod's DLL folder), embedded resource,
// a mod's Texture2D or Sprite (used as is, never destroyed), and registry https URLs (downloaded once, cached under
// BepInEx/AoQModManager/cache/img/, redirects checked by Registry.UrlPolicy). Decoded with ImageConversion.LoadImage
// on first view, scaled down to at most 2048 px per side, LRU of 32 decoded textures (destroyed when evicted; only
// file/resource/url images, which the manager owns). A failed load returns the grey placeholder and logs once.
// Widgets call Get() from Tick (4 Hz while visible), which also keeps visible images at the front of the LRU.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Model;
using UnityEngine;
using UnityEngine.Networking;

namespace AoQModManager.UI
{
    internal static class Images
    {
        internal const int Capacity = 32, MaxSide = 2048;
        internal const long MaxFileBytes = 16L * 1024 * 1024, MaxDownloadBytes = 8L * 1024 * 1024;

        private sealed class Slot
        {
            internal string Key;
            internal Texture2D Tex;
            internal Sprite Sprite;
            internal float Used;
            internal bool Failed, Pending;
            internal string Error;
        }

        private static readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        private static readonly Dictionary<Texture2D, Sprite> modSprites = new Dictionary<Texture2D, Sprite>();
        private static Texture2D placeholderTex;
        private static Sprite placeholder;
        internal static MonoBehaviour Runner;          // starts URL downloads (the UI host component)
        internal static int Loads, Failures, Evictions, Downloads;
        /// Raised when a pending (downloaded) image becomes ready, so views can re-read it.
        internal static event Action Ready;

        internal static string CacheDir => Path.Combine(Path.Combine(Path.Combine(BepInEx.Paths.BepInExRootPath, Shared.PathPolicy.DataDir), "cache"), "img");

        internal static Sprite Placeholder
        {
            get
            {
                if (placeholder != null) return placeholder;
                placeholderTex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "AoQMM_ImgPlaceholder" };
                var px = new Color32[16];
                for (int i = 0; i < 16; i++) px[i] = new Color32(120, 128, 124, 255);
                placeholderTex.SetPixels32(px);
                placeholderTex.Apply(false, true);
                placeholder = Sprite.Create(placeholderTex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
                placeholder.name = "AoQMM_ImgPlaceholder";
                return placeholder;
            }
        }

        /// The sprite for r, loading it on first use. failed = true when it can't be shown (placeholder returned);
        /// pending = true while a URL image downloads (placeholder returned).
        internal static Sprite Get(ImageRef r, out bool failed, out bool pending)
        {
            failed = false; pending = false;
            if (r == null || r.Source == ImageSource.None) { failed = true; return Placeholder; }
            try
            {
                switch (r.Source)
                {
                    case ImageSource.Sprite:
                        if (r.Sprite != null) return r.Sprite;
                        failed = true; LogFail("sprite:" + r.GetHashCode(), r, "the sprite was destroyed"); return Placeholder;
                    case ImageSource.Texture:
                        if (r.Texture == null) { failed = true; LogFail("tex:" + r.GetHashCode(), r, "the texture was destroyed"); return Placeholder; }
                        return ModSprite(r.Texture);
                }
                string key = r.CacheKey;
                if (key == null) { failed = true; return Placeholder; }
                if (!slots.TryGetValue(key, out var s))
                {
                    s = new Slot { Key = key };
                    slots[key] = s;
                    Load(s, r);
                    Trim();
                }
                s.Used = Time.unscaledTime;
                if (s.Pending) { pending = true; return Placeholder; }
                if (s.Failed || s.Sprite == null)
                {
                    if (!s.Failed && s.Sprite == null) { slots.Remove(key); return Get(r, out failed, out pending); }   // destroyed underneath: reload
                    failed = true;
                    return Placeholder;
                }
                return s.Sprite;
            }
            catch (Exception e)
            {
                failed = true;
                LogFail("ex:" + r, r, e.Message);
                return Placeholder;
            }
        }

        /// Pixel size of a loaded image (zero when unknown, pending or failed). Doesn't load.
        internal static Vector2 Size(ImageRef r)
        {
            if (r == null) return Vector2.zero;
            if (r.Source == ImageSource.Sprite) return r.Sprite != null ? r.Sprite.rect.size : Vector2.zero;
            if (r.Source == ImageSource.Texture) return r.Texture != null ? new Vector2(r.Texture.width, r.Texture.height) : Vector2.zero;
            var key = r.CacheKey;
            if (key != null && slots.TryGetValue(key, out var s) && s.Tex != null && !s.Failed) return new Vector2(s.Tex.width, s.Tex.height);
            return Vector2.zero;
        }

        private static Sprite ModSprite(Texture2D t)
        {
            if (modSprites.TryGetValue(t, out var sp) && sp != null) return sp;
            // drop sprites of mod textures that were destroyed meanwhile (our sprite, their texture)
            var dead = new List<Texture2D>();
            foreach (var kv in modSprites) if (kv.Key == null) dead.Add(kv.Key);
            foreach (var d in dead) { var s = modSprites[d]; modSprites.Remove(d); if (s != null) UnityEngine.Object.Destroy(s); }
            sp = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
            sp.name = "AoQMM_" + t.name;
            modSprites[t] = sp;
            return sp;
        }

        private static void Load(Slot s, ImageRef r)
        {
            byte[] bytes = null;
            string err = null;
            switch (r.Source)
            {
                case ImageSource.File:
                    {
                        string p = r.ResolvedPath;
                        if (string.IsNullOrEmpty(p)) { err = "no path"; break; }
                        var fi = new FileInfo(p);
                        if (!fi.Exists) { err = "file not found: " + p; break; }
                        if (fi.Length > MaxFileBytes) { err = "file too large (" + (fi.Length / 1024) + " KB): " + p; break; }
                        bytes = File.ReadAllBytes(p);
                        break;
                    }
                case ImageSource.Resource:
                    bytes = ReadResource(r, out err);
                    break;
                case ImageSource.Url:
                    StartDownload(s, r);
                    return;
            }
            if (err == null && (bytes == null || bytes.Length == 0)) err = "empty image data";
            if (err == null) Decode(s, bytes, r, out err);
            if (err != null) Fail(s, r, err);
        }

        private static byte[] ReadResource(ImageRef r, out string err)
        {
            err = null;
            var asm = r.Assembly;
            if (asm == null || string.IsNullOrEmpty(r.ResourceName)) { err = "no assembly or resource name"; return null; }
            string name = r.ResourceName;
            var all = asm.GetManifestResourceNames();
            if (Array.IndexOf(all, name) < 0)
            {
                string found = null;
                foreach (var n in all) if (n.EndsWith("." + name, StringComparison.OrdinalIgnoreCase) || string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) { found = n; break; }
                if (found == null) { err = "resource '" + name + "' not found in " + asm.GetName().Name; return null; }
                name = found;
            }
            using (var st = asm.GetManifestResourceStream(name))
            {
                if (st == null) { err = "resource stream missing"; return null; }
                if (st.Length > MaxFileBytes) { err = "resource too large"; return null; }
                var b = new byte[st.Length];
                int off = 0;
                while (off < b.Length) { int n = st.Read(b, off, b.Length - off); if (n <= 0) break; off += n; }
                return b;
            }
        }

        private static void Decode(Slot s, byte[] bytes, ImageRef r, out string err)
        {
            err = null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "AoQMM_" + Path.GetFileName(r.ResolvedPath ?? r.ResourceName ?? "url"), wrapMode = TextureWrapMode.Clamp };
            if (!ImageConversion.LoadImage(tex, bytes, false))
            {
                UnityEngine.Object.Destroy(tex);
                err = "not a PNG/JPG image";
                return;
            }
            if (tex.width > MaxSide || tex.height > MaxSide)
            {
                var small = Downscale(tex);
                UnityEngine.Object.Destroy(tex);
                tex = small;
                if (tex == null) { err = "could not scale the image down"; return; }
            }
            tex.Apply(false, true);   // free the CPU copy
            s.Tex = tex;
            s.Sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            s.Sprite.name = tex.name;
            s.Failed = false;
            Loads++;
        }

        private static Texture2D Downscale(Texture2D src)
        {
            float k = (float)MaxSide / Mathf.Max(src.width, src.height);
            int w = Mathf.Max(1, Mathf.RoundToInt(src.width * k)), h = Mathf.Max(1, Mathf.RoundToInt(src.height * k));
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = src.name, wrapMode = TextureWrapMode.Clamp };
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                return t;
            }
            catch { return null; }
            finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
        }

        private static void Fail(Slot s, ImageRef r, string err)
        {
            s.Failed = true;
            s.Pending = false;
            s.Error = err;
            Failures++;
            LogFail(s.Key, r, err);
        }

        private static void LogFail(string key, ImageRef r, string err) => Plugin.LogOnce("img:" + key, "image " + r + " could not be shown: " + err);

        // ---- URL images ----

        private static string CachePath(string url) => Path.Combine(CacheDir, Shared.Hash.Sha256Hex(url).Substring(0, 32) + ".img");

        private static void StartDownload(Slot s, ImageRef r)
        {
            string url = r.Url;
            string bad = Registry.UrlPolicy.Check(url);
            if (bad != null) { Fail(s, r, bad); return; }
            string cache = CachePath(url);
            if (File.Exists(cache))
            {
                try
                {
                    var b = File.ReadAllBytes(cache);
                    Decode(s, b, r, out string err);
                    if (err == null) return;
                    try { File.Delete(cache); } catch { }
                }
                catch { }
            }
            if (Runner == null) { Fail(s, r, "no downloader"); return; }
            s.Pending = true;
            Runner.StartCoroutine(Download(s, r, url, cache));
        }

        private static IEnumerator Download(Slot s, ImageRef r, string url, string cache)
        {
            string cur = url, err = null;
            byte[] data = null;
            Downloads++;
            for (int hop = 0; hop < 4 && data == null && err == null; hop++)
            {
                using (var req = UnityWebRequest.Get(cur))
                {
                    req.redirectLimit = 0;
                    req.timeout = 20;
                    var op = req.SendWebRequest();
                    bool tooBig = false;
                    while (!op.isDone)
                    {
                        // cap while downloading, not after the whole body is in memory
                        if ((long)req.downloadedBytes > MaxDownloadBytes) { tooBig = true; req.Abort(); break; }
                        yield return null;
                    }
                    if (tooBig) { err = "image too large (over " + (MaxDownloadBytes / 1024) + " KB)"; break; }
                    long code = req.responseCode;
                    if (code >= 300 && code < 400)
                    {
                        err = Registry.UrlPolicy.CheckRedirect(cur, req.GetResponseHeader("Location"), out string next);
                        if (err == null) cur = next;
                        continue;
                    }
                    if (req.isNetworkError || req.isHttpError) { err = (code > 0 ? "HTTP " + code + " " : "") + req.error; break; }
                    var d = req.downloadHandler != null ? req.downloadHandler.data : null;
                    if (d == null || d.Length == 0) { err = "empty response"; break; }
                    if (d.LongLength > MaxDownloadBytes) { err = "image too large (" + (d.LongLength / 1024) + " KB)"; break; }
                    data = d;
                }
            }
            if (data == null && err == null) err = "too many redirects";
            if (!slots.ContainsKey(s.Key)) yield break;   // evicted meanwhile
            s.Pending = false;
            if (err != null) { Fail(s, r, err); Notify(); yield break; }
            Decode(s, data, r, out err);
            if (err != null) { Fail(s, r, err); Notify(); yield break; }
            try
            {
                Directory.CreateDirectory(CacheDir);
                PruneCache();
                string tmp = cache + ".tmp";
                File.WriteAllBytes(tmp, data);
                if (File.Exists(cache)) File.Delete(cache);
                File.Move(tmp, cache);
            }
            catch (Exception e) { Plugin.LogOnce("img-cache", "image cache write failed: " + e.Message); }
            Notify();
        }

        internal const long MaxCacheBytes = 64L * 1024 * 1024;
        private static bool cachePruned;

        /// Keeps cache/img under MaxCacheBytes (oldest files go first); runs once per session before the first write.
        private static void PruneCache()
        {
            if (cachePruned) return;
            cachePruned = true;
            try
            {
                var files = new DirectoryInfo(CacheDir).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
                long total = 0;
                foreach (var f in files)
                {
                    total += f.Length;
                    if (total > MaxCacheBytes || f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)) { try { f.Delete(); } catch { } }
                }
            }
            catch (Exception e) { Plugin.LogOnce("img-prune", "image cache prune failed: " + e.Message); }
        }

        private static void Notify()
        {
            try { Ready?.Invoke(); } catch { }
            Panel.RequestFull();
        }

        // ---- LRU ----

        private static void Trim()
        {
            int guard = 0;
            while (slots.Count > Capacity && guard++ < 64)
            {
                Slot oldest = null;
                foreach (var s in slots.Values) if (!s.Pending && (oldest == null || s.Used < oldest.Used)) oldest = s;
                if (oldest == null) return;
                Evict(oldest);
            }
        }

        private static void Evict(Slot s)
        {
            slots.Remove(s.Key);
            if (s.Sprite != null) UnityEngine.Object.Destroy(s.Sprite);
            if (s.Tex != null) UnityEngine.Object.Destroy(s.Tex);
            s.Sprite = null; s.Tex = null;
            Evictions++;
        }

        internal static string Stats()
        {
            int live = 0, failed = 0, pending = 0;
            foreach (var s in slots.Values) { if (s.Pending) pending++; else if (s.Failed) failed++; else if (s.Tex != null) live++; }
            return "slots=" + slots.Count + " live=" + live + " failed=" + failed + " pending=" + pending + " loads=" + Loads + " failures=" + Failures
                + " evictions=" + Evictions + " downloads=" + Downloads + " modSprites=" + modSprites.Count;
        }
    }
}
