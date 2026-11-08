// AoQ Mod Manager v2: registry list fetch + cache (WP6, spec 6.4, 7.7). UnityWebRequest on the main thread (coroutine),
// 15 s timeout, If-None-Match / If-Modified-Since, 304 = cached copy, max 2 MB, redirects followed manually (max 5)
// so every hop goes through UrlPolicy. Cache: BepInEx/AoQModManager/cache/registry/<sha1(url)>.json + .meta.json.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AoQModManager.Shared;
using UnityEngine.Networking;

namespace AoQModManager.Registry
{
    internal sealed class CacheMeta
    {
        internal string ETag, LastModified;
        internal DateTime FetchedUtc;
    }

    internal static class RegistryCache
    {
        internal static string Dir => Path.Combine(Path.Combine(Engine.Paths.Data, "cache"), "registry");

        internal static string Key(string url)
        {
            using (var sha = SHA1.Create()) return Hash.ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes(url)));
        }

        internal static bool TryLoad(string url, out string text, out CacheMeta meta)
        {
            text = null; meta = null;
            try
            {
                string b = Path.Combine(Dir, Key(url));
                if (!File.Exists(b + ".json")) return false;
                text = File.ReadAllText(b + ".json");
                var d = StagingIO.ReadJson(b + ".meta.json");
                meta = new CacheMeta
                {
                    ETag = Json.GetString(d, "etag"), LastModified = Json.GetString(d, "lastModified"),
                    FetchedUtc = StagingIO.ParseIso(Json.GetString(d, "fetchedAt"), File.GetLastWriteTimeUtc(b + ".json")),
                };
                return true;
            }
            catch { text = null; meta = null; return false; }
        }

        internal static void Save(string url, string text, string etag, string lastModified)
        {
            try
            {
                string b = Path.Combine(Dir, Key(url));
                StagingIO.AtomicWrite(b + ".json", text);
                var d = new Dictionary<string, object> { ["url"] = url, ["fetchedAt"] = StagingIO.Iso(DateTime.UtcNow) };
                StagingIO.Put(d, "etag", etag); StagingIO.Put(d, "lastModified", lastModified);
                StagingIO.WriteJson(b + ".meta.json", d);
            }
            catch (Exception e) { Plugin.LogOnce("cache.save", "registry cache write failed: " + e.Message); }
        }

        internal static void Touch(string url)
        {
            try
            {
                string m = Path.Combine(Dir, Key(url)) + ".meta.json";
                var d = StagingIO.ReadJson(m);
                if (d == null) return;
                d["fetchedAt"] = StagingIO.Iso(DateTime.UtcNow);
                StagingIO.WriteJson(m, d);
            }
            catch { }
        }
    }

    internal sealed class FetchResult
    {
        internal long Code;
        internal string Text, ETag, LastModified, Error;
        internal bool NotModified, Offline;
    }

    internal static class Fetcher
    {
        internal const int TimeoutSeconds = 15;

        internal static IEnumerator Get(string url, CacheMeta meta, Action<FetchResult> done)
        {
            var res = new FetchResult();
            string cur = url;
            for (int hop = 0; hop <= 5; hop++)
            {
                string pe = UrlPolicy.Check(cur);
                if (pe != null) { res.Error = pe; done(res); yield break; }
                using (var req = UnityWebRequest.Get(cur))
                {
                    req.redirectLimit = 0;
                    req.timeout = TimeoutSeconds;
                    if (meta != null && hop == 0)
                    {
                        if (!string.IsNullOrEmpty(meta.ETag)) req.SetRequestHeader("If-None-Match", meta.ETag);
                        if (!string.IsNullOrEmpty(meta.LastModified)) req.SetRequestHeader("If-Modified-Since", meta.LastModified);
                    }
                    var op = req.SendWebRequest();
                    bool tooBig = false;
                    while (!op.isDone)
                    {
                        if ((long)req.downloadedBytes > PathPolicy.MaxRegistryBytes) { tooBig = true; req.Abort(); break; }
                        yield return null;
                    }
                    if (tooBig) { res.Error = "list larger than 2 MB"; done(res); yield break; }
                    res.Code = req.responseCode;
                    if (res.Code >= 300 && res.Code < 400 && res.Code != 304)
                    {
                        string loc = req.GetResponseHeader("Location");
                        string re = UrlPolicy.CheckRedirect(cur, loc, out string next);
                        if (re != null) { res.Error = re; done(res); yield break; }
                        cur = next;
                        continue;
                    }
                    if (res.Code == 304) { res.NotModified = true; done(res); yield break; }
                    if (req.isNetworkError || res.Code == 0)
                    {
                        res.Offline = true;
                        res.Error = string.IsNullOrEmpty(req.error) ? "no connection" : req.error;
                        done(res); yield break;
                    }
                    if (req.isHttpError || res.Code >= 400) { res.Error = "HTTP " + res.Code; done(res); yield break; }
                    var data = req.downloadHandler?.data;
                    if (data == null) { res.Error = "empty response"; done(res); yield break; }
                    if (data.LongLength > PathPolicy.MaxRegistryBytes) { res.Error = "list larger than 2 MB"; done(res); yield break; }
                    res.Text = Encoding.UTF8.GetString(data);
                    res.ETag = req.GetResponseHeader("ETag");
                    res.LastModified = req.GetResponseHeader("Last-Modified");
                    done(res);
                    yield break;
                }
            }
            res.Error = "too many redirects";
            done(res);
        }
    }
}
