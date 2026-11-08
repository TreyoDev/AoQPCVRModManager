// AoQ Mod Manager v2: artifact download (WP6, spec 7.2 step 2, 7.7). UnityWebRequest + DownloadHandlerFile to
// staging/<txid>/dl/<n>.part, started on the main thread. 120 s stall timeout, max 64 MB, refused when the declared
// size and Content-Length disagree, redirects followed manually through UrlPolicy (max 5). The .part file is deleted
// on every failure.
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using AoQModManager.Registry;
using AoQModManager.Shared;
using UnityEngine;
using UnityEngine.Networking;

namespace AoQModManager.Install
{
    internal sealed class DownloadJob
    {
        internal string Url, PartPath, Label;
        internal long DeclaredSize;
        internal long Done, Total;
        internal bool Ok;
        internal string Error;
        internal float Progress01 => Total > 0 ? Mathf.Clamp01((float)Done / Total) : 0f;
    }

    internal static class Downloader
    {
        internal const float StallSeconds = 120f;

        internal static string Mb(long b) => (Math.Max(0, b) / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);

        /// "2.1 of 4.5 MB" / "1.2 of 4.5 KB" (small files would all read 0.0 MB)
        internal static string Of(long done, long total)
        {
            long t = Math.Max(total, done);
            if (t >= 1024 * 1024) return Mb(done) + " of " + Mb(total) + " MB";
            return (Math.Max(0, done) / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " of " + (Math.Max(0, total) / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        }

        internal static IEnumerator Run(DownloadJob j)
        {
            string cur = j.Url;
            j.Total = j.DeclaredSize;
            for (int hop = 0; hop <= 5; hop++)
            {
                string pe = UrlPolicy.Check(cur);
                if (pe != null) { Fail(j, pe); yield break; }
                Directory.CreateDirectory(Path.GetDirectoryName(j.PartPath));
                TryDelete(j.PartPath);
                var req = new UnityWebRequest(cur, UnityWebRequest.kHttpVerbGET);
                try
                {
                    req.redirectLimit = 0;
                    req.downloadHandler = new DownloadHandlerFile(j.PartPath) { removeFileOnAbort = true };
                    var op = req.SendWebRequest();
                    ulong lastBytes = 0;
                    float lastT = Time.realtimeSinceStartup;
                    bool headerChecked = false;
                    string abortWhy = null;
                    while (!op.isDone)
                    {
                        if (req.downloadedBytes != lastBytes) { lastBytes = req.downloadedBytes; lastT = Time.realtimeSinceStartup; }
                        else if (Time.realtimeSinceStartup - lastT > StallSeconds) abortWhy = "download stalled for " + (int)StallSeconds + " s";
                        j.Done = (long)req.downloadedBytes;
                        if (!headerChecked)
                        {
                            string cl = req.GetResponseHeader("Content-Length");
                            if (cl != null && req.responseCode >= 200 && req.responseCode < 300)
                            {
                                headerChecked = true;
                                if (long.TryParse(cl, NumberStyles.Integer, CultureInfo.InvariantCulture, out long len))
                                {
                                    if (j.DeclaredSize > 0 && len != j.DeclaredSize)
                                        abortWhy = "size mismatch: the list says " + j.DeclaredSize + " bytes, the server sends " + len;
                                    else if (len > PathPolicy.MaxDownloadBytes) abortWhy = "file larger than 64 MB";
                                    if (j.Total <= 0) j.Total = len;
                                }
                            }
                        }
                        if (j.Done > PathPolicy.MaxDownloadBytes) abortWhy = "file larger than 64 MB";
                        if (abortWhy != null) { req.Abort(); break; }
                        yield return null;
                    }
                    if (abortWhy != null) { Fail(j, abortWhy); yield break; }

                    long code = req.responseCode;
                    if (code >= 300 && code < 400)
                    {
                        string re = UrlPolicy.CheckRedirect(cur, req.GetResponseHeader("Location"), out string next);
                        if (re != null) { Fail(j, re); yield break; }
                        cur = next;
                        continue;
                    }
                    j.Done = (long)req.downloadedBytes;
                    if (req.isNetworkError || code == 0)
                    {
                        Fail(j, "Download failed (" + Of(j.Done, j.Total) + "): " + (req.error ?? "connection lost"));
                        yield break;
                    }
                    if (req.isHttpError || code >= 400) { Fail(j, "Download failed: HTTP " + code + " for " + cur); yield break; }
                    long actual = File.Exists(j.PartPath) ? new FileInfo(j.PartPath).Length : -1;
                    if (j.DeclaredSize > 0 && actual != j.DeclaredSize)
                    {
                        Fail(j, "Download failed (" + Of(actual, j.DeclaredSize) + "): incomplete file");
                        yield break;
                    }
                    j.Done = actual; j.Total = actual;
                    j.Ok = true;
                    yield break;
                }
                finally { req.Dispose(); }
            }
            Fail(j, "too many redirects");
        }

        private static void Fail(DownloadJob j, string why)
        {
            j.Ok = false;
            j.Error = why;
            TryDelete(j.PartPath);
        }

        internal static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    }
}
