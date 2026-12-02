// AoQ Mod Manager v2: opt-out anonymous usage stats + the anonymous download counter (docs/TELEMETRY.md).
//
// Download counter (always on, no identifiers): before downloading a mod the manager GETs the source's
// services.download URL once (/dl/<id>/<version>/<platform>/<n>?r=install|update|dependency) and ignores the answer;
// the artifact itself is always fetched from the URL in the list. Lists without "services" (static hosting) get no
// request at all.
//
// Usage stats (Privacy.ShareAnonymousUsageStats, default on): at most once per game start and source, after an update
// check that fetched that source, a POST of the payload below to the source's services.telemetry URL (same host as
// the list, see ServiceUrls). Nothing is sent before the one-time notice has been shown in the panel. Turning the
// setting off stops it immediately. Payload: random install id (Privacy.ResetInstallId makes a new one), Mod Manager
// version, update channel, BepInEx version, game build id + Assembly-CSharp SHA-256, headset model (XR device name),
// VR runtime (OpenComposite / OpenVR / Oculus / none), OS (Windows / Proton / Wine), and the installed mods that this
// source lists (id, version, enabled). Never names, Steam/Photon ids, IP addresses or file paths.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.Shared;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Networking;

namespace AoQModManager.Registry
{
    internal static class Telemetry
    {
        internal const int Schema = 1;
        internal const int TimeoutSeconds = 10;

        internal static ConfigEntry<bool> Share;      // Privacy.ShareAnonymousUsageStats
        internal static ConfigEntry<bool> ResetId;    // Privacy.ResetInstallId (bool-as-button)

        internal const string ShareDescription =
            "Once per game start, after the update check, send anonymous usage stats to registries that collect them " +
            "(aoqmods.treyo.dev does): a random install ID, Mod Manager version, update channel, BepInEx version, game build " +
            "(id and Assembly-CSharp hash), headset model, VR runtime (OpenComposite/OpenVR/Oculus), OS (Windows/Proton/Wine) " +
            "and the mods from that registry you have installed (id, version, enabled). Never names, Steam IDs, Photon IDs, " +
            "IP addresses or file paths; the server does not store IP addresses. Off: nothing is sent. Mod downloads are " +
            "always counted anonymously (mod and version only). Details: docs/TELEMETRY.md.";

        private static string installId;
        private static bool noticeShown, loaded, noticePending, noticeShownThisLaunch, noticeAnswered;
        private static readonly HashSet<string> sentThisLaunch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string runtime, headset, os;
        private static bool envDone, envRunning;

        // test hooks / status
        internal static string LastPayload, LastResult = "none", LastUrl;
        internal static int SentCount, FailedCount, PingCount;
        internal static string LastPingUrl;

        private static string StatePath => Path.Combine(Engine.Paths.Data, "telemetry.json");

        internal static string InstallId { get { Load(); return installId; } }
        internal static bool NoticeShown { get { Load(); return noticeShown; } }

        internal static void Bind(ConfigFile c)
        {
            Share = c.Bind("Privacy", "ShareAnonymousUsageStats", true, new ConfigDescription(ShareDescription, null,
                new ConfigurationManagerAttributes { DispName = "Share anonymous usage stats", Order = 10, Category = "Privacy" }));
            ResetId = c.Bind("Privacy", "ResetInstallId", false, new ConfigDescription(
                "A button: forget the random install ID sent with the usage stats and make a new one.", null,
                new ConfigurationManagerAttributes { DispName = "Reset install ID", Order = 9, Category = "Privacy" }));
        }

        internal static void Start()
        {
            Load();
            ResetId.SettingChanged += (s, e) =>
            {
                if (!ResetId.Value) return;
                ResetId.Value = false;      // bool-as-button
                NewId();
                UpdateService.Toast("Usage stats: new install ID", ToastKind.Info);
            };
            Share.SettingChanged += (s, e) => { if (!Share.Value) Plugin.Log.LogInfo("usage stats turned off: nothing is sent"); };
        }

        // ---------------- state file ----------------

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                var d = StagingIO.ReadJson(StatePath);
                installId = NormalizeId(Json.GetString(d, "installId"));
                noticeShown = d != null && Json.Get(d, "noticeShown") is bool b && b;
            }
            catch { installId = null; }
            if (installId == null) NewId();
        }

        private static string NormalizeId(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            try { return new Guid(s).ToString("D"); } catch { return null; }
        }

        private static void NewId()
        {
            installId = Guid.NewGuid().ToString("D");
            Save();
        }

        private static void Save()
        {
            try
            {
                StagingIO.WriteJson(StatePath, new Dictionary<string, object> { ["installId"] = installId, ["noticeShown"] = noticeShown });
            }
            catch (Exception e) { Plugin.LogOnce("telemetry.save", "usage stats state not saved: " + e.Message); }
        }

        // ---------------- one-time notice ----------------

        /// Panel opened: the first time stats would be sent, say so (once, ever). Shown a moment later so the panel is up.
        internal static void OnMenuOpened()
        {
            try
            {
                if (Share == null || !Share.Value || NoticeShown || noticePending) return;
                noticePending = true;
                Runner.Go(NoticeLater());
            }
            catch (Exception e) { Plugin.LogOnce("telemetry.notice", "usage stats notice failed: " + e.Message); }
        }

        private static IEnumerator NoticeLater()
        {
            float until = Time.realtimeSinceStartup + 0.6f;
            while (Time.realtimeSinceStartup < until) yield return null;
            noticePending = false;
            if (!Share.Value || NoticeShown) yield break;
            var nav = ServiceHub.Navigator; var pop = ServiceHub.Popups;
            if (nav == null || pop == null || !nav.IsOpen) yield break;     // shown the next time the panel opens
            noticeShown = true; noticeShownThisLaunch = true;
            Save();
            Action turnOff = () => { Share.Value = false; UpdateService.Toast("Usage stats turned off", ToastKind.Info); };
            Action ok = () => { noticeAnswered = true; TrySendPending(); };
            const string title = "Anonymous usage stats";
            string text = "To count how many people use the mod downloader, the Mod Manager sends <b>anonymous usage stats</b> once per " +
                "game start to registries that collect them (aoqmods.treyo.dev): a random install ID, the Mod Manager version and " +
                "update channel, BepInEx version, game build, headset model, VR runtime, OS, and the registry mods you have installed.\n" +
                "Never names, Steam IDs, Photon IDs, IP addresses or file paths.\n\n" +
                "Turn it off any time: Settings > Privacy > <b>Share anonymous usage stats</b>.";
            // OK is the highlighted button (it is what closing the notice does too); Turn off is the plain one
            if (pop is UI.Popups.PopupHost ph) ph.ConfirmNoPrimary(title, text, turnOff, ok, "Turn off", "OK");
            else pop.Confirm(title, text, turnOff, ok, "Turn off", "OK");
            // nothing is sent until the notice is answered: OK (also X / closing the menu) sends, Turn off never does
            Plugin.Log.LogInfo("usage stats notice shown");
        }

        // ---------------- sending ----------------

        private static List<SourceRuntime> lastSources;

        /// After an update check: send to every freshly fetched source that collects stats (once per launch each).
        internal static void AfterCheck(IReadOnlyList<SourceRuntime> sources)
        {
            try
            {
                lastSources = sources.ToList();
                TrySendPending();
            }
            catch (Exception e) { Plugin.LogOnce("telemetry.after", "usage stats failed: " + e.Message); }
        }

        private static void TrySendPending()
        {
            // shown in an earlier game start, or answered "OK" in this one
            if (lastSources == null || Share == null || !Share.Value || !NoticeShown || (noticeShownThisLaunch && !noticeAnswered)) return;
            foreach (var s in lastSources)
            {
                if (s.Doc == null || s.FromCache || s.Status.State != SourceState.Ok || s.Doc.TelemetryUrl == null) continue;
                if (!sentThisLaunch.Add(s.Url)) continue;
                Runner.Go(SendRoutine(s.Doc));
            }
        }

        private static IEnumerator SendRoutine(RegistryDoc doc)
        {
            if (!envDone)
            {
                if (!envRunning) { envRunning = true; DetectEnvironment(); }
                float until = Time.realtimeSinceStartup + 5f;
                while (!envDone && Time.realtimeSinceStartup < until) yield return null;
            }
            if (!Share.Value) { LastResult = "skipped (turned off)"; yield break; }
            string url = doc.TelemetryUrl;
            string pe = UrlPolicy.Check(url);
            if (pe != null) { LastResult = "refused: " + pe; yield break; }
            string body = Json.Write(Payload(doc), null, true);
            LastPayload = body; LastUrl = url;
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)) { contentType = "application/json" };
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.redirectLimit = 0;
                req.timeout = TimeoutSeconds;
                yield return req.SendWebRequest();
                long code = req.responseCode;
                if (!req.isNetworkError && code >= 200 && code < 300)
                {
                    SentCount++; LastResult = "sent (HTTP " + code + ")";
                    Plugin.Log.LogInfo("usage stats sent to " + doc.DisplayName);
                }
                else
                {
                    FailedCount++;
                    LastResult = "not sent: " + (req.isNetworkError ? (req.error ?? "no connection") : "HTTP " + code);
                    Plugin.LogOnce("telemetry.fail:" + doc.SourceUrl, "usage stats to " + doc.DisplayName + " " + LastResult + " (ignored)");
                }
            }
        }

        /// The exact payload (also shown by TestHooks.Telemetry). Only mods listed by `doc` are included.
        internal static Dictionary<string, object> Payload(RegistryDoc doc)
        {
            Load();
            var listed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (doc != null) foreach (var m in doc.Mods) listed[m.Id] = m.Id;
            var mods = new List<object>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var inv = RegistrySubsystem.Inv;
            if (inv != null)
                foreach (var m in inv.Mods)
                {
                    if (!m.Loaded && !m.Disabled && !m.IsPatcher) continue;
                    string key = m.RegistryId ?? m.Guid;
                    if (key == null || !listed.TryGetValue(key, out string id) || !seen.Add(id)) continue;
                    string ver = m.IsManager ? Plugin.PluginVersion : m.Version;
                    if (string.IsNullOrEmpty(ver)) continue;
                    mods.Add(new Dictionary<string, object> { ["id"] = id, ["version"] = ver, ["enabled"] = !m.Disabled });
                }
            var game = new Dictionary<string, object> { ["build"] = GameBuild.Id };
            if (GameBuild.AssemblySha256 != null) game["assemblySha256"] = GameBuild.AssemblySha256;
            var d = new Dictionary<string, object>
            {
                ["schema"] = (long)Schema,
                ["installId"] = installId,
                ["manager"] = Plugin.PluginVersion,
                ["channel"] = RegistrySubsystem.Channel.Value == UpdateChannel.Beta ? "beta" : "stable",
                ["bepinex"] = Engine.BepInExVersion?.ToString(),
                ["game"] = game,
                ["headset"] = headset,
                ["runtime"] = runtime ?? "none",
                ["os"] = os ?? "other",
                ["mods"] = mods,
            };
            return d;
        }

        // ---------------- environment ----------------

        /// XR names on the main thread, the OpenComposite file check and the OS check on a worker thread.
        internal static void DetectEnvironment()
        {
            string dev = null;
            try
            {
                dev = UnityEngine.XR.XRSettings.enabled ? UnityEngine.XR.XRSettings.loadedDeviceName : null;
#pragma warning disable 618
                if (!string.IsNullOrEmpty(dev) && UnityEngine.XR.XRDevice.isPresent) headset = CleanName(UnityEngine.XR.XRDevice.model);
#pragma warning restore 618
            }
            catch (Exception e) { Plugin.LogOnce("telemetry.xr", "XR device name unavailable: " + e.Message); }
            string dataPath = Application.dataPath;
            Runner.Worker("telemetry-env", () =>
            {
                os = DetectOs();
                if (string.IsNullOrEmpty(dev)) runtime = "none";
                else if (dev.IndexOf("Oculus", StringComparison.OrdinalIgnoreCase) >= 0) runtime = "Oculus";
                else if (dev.IndexOf("OpenVR", StringComparison.OrdinalIgnoreCase) >= 0) runtime = IsOpenComposite(dataPath) ? "OpenComposite" : "OpenVR";
                else if (dev.IndexOf("OpenXR", StringComparison.OrdinalIgnoreCase) >= 0) runtime = "OpenXR";
                else runtime = "other";
            }, err => { envDone = true; envRunning = false; });
        }

        internal static string CleanName(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var sb = new StringBuilder();
            foreach (char c in s) if (c >= 0x20 && c < 0x7f) sb.Append(c);
            string t = sb.ToString().Trim();
            if (t.Length > 64) t = t.Substring(0, 64);
            return t.Length == 0 ? null : t;
        }

        /// OpenComposite ships its own openvr_api.dll (UnRevive copies it into Plugins/x86_64); its binary names itself.
        private static bool IsOpenComposite(string dataPath)
        {
            try
            {
                foreach (var rel in new[] { Path.Combine("Plugins", Path.Combine("x86_64", "openvr_api.dll")), Path.Combine("Plugins", "openvr_api.dll") })
                {
                    string p = Path.Combine(dataPath, rel);
                    if (!File.Exists(p) || new FileInfo(p).Length > 64L * 1024 * 1024) continue;
                    return Contains(File.ReadAllBytes(p), Encoding.ASCII.GetBytes("OpenComposite"));
                }
            }
            catch { }
            return false;
        }

        private static bool Contains(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return true;
            }
            return false;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, EntryPoint = "GetModuleHandleA")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, EntryPoint = "GetProcAddress")] private static extern IntPtr GetProcAddress(IntPtr module, string name);

        private static string DetectOs()
        {
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT) return "other";
                IntPtr nt = GetModuleHandle("ntdll.dll");
                bool wine = nt != IntPtr.Zero && GetProcAddress(nt, "wine_get_version") != IntPtr.Zero;
                if (!wine) return "Windows";
                bool proton = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH")) ||
                              !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_CLIENT_INSTALL_PATH"));
                return proton ? "Proton" : "Wine";
            }
            catch { return "other"; }
        }

        // ---------------- download counter ----------------

        /// Fire-and-forget GET of the source's download counter for one mod (no body is read, nothing is sent but the path).
        internal static void CountDownload(RegistryDoc doc, string id, string version, int artifactIndex, string reason)
        {
            try
            {
                string url = ServiceUrls.Download(doc?.DownloadTemplate, id, version, Compat.Platform, artifactIndex, reason);
                if (url == null || UrlPolicy.Check(url) != null) return;
                PingCount++; LastPingUrl = url;
                Runner.Go(Ping(url));
            }
            catch (Exception e) { Plugin.LogOnce("telemetry.count", "download counter failed: " + e.Message); }
        }

        private static IEnumerator Ping(string url)
        {
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET))
            {
                req.redirectLimit = 0;          // the counter answers 302; the artifact is fetched from the list's URL
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = TimeoutSeconds;
                yield return req.SendWebRequest();
                long code = req.responseCode;
                // with redirectLimit 0 Unity reports the expected 302 as an error ("Redirect limit exceeded"): any
                // 2xx/3xx answer means the server counted it
                bool counted = code >= 200 && code < 400;
                if (!counted)
                    Plugin.LogOnce("telemetry.ping:" + code, "download counter answered " + (code == 0 ? (req.error ?? "nothing") : "HTTP " + code) + " (ignored)");
            }
        }

        internal static string Status()
        {
            Load();
            return "share=" + (Share != null && Share.Value ? 1 : 0) + " notice=" + (noticeShown ? 1 : 0) + " id=" + installId +
                   " sent=" + SentCount + " failed=" + FailedCount + " sources=" + sentThisLaunch.Count + " pings=" + PingCount +
                   " runtime=" + (runtime ?? "?") + " os=" + (os ?? "?") + " headset=" + (headset ?? "-") + " last=" + LastResult;
        }
    }

    /// Duck-typed ConfigurationManager attributes (read by Home/AutoConfig and by ConfigurationManager itself).
    internal sealed class ConfigurationManagerAttributes
    {
        public string DispName;
        public int? Order;
        public bool? IsAdvanced;
        public bool? Browsable;
        public string Category;

        /// The manager's own settings: display name, order (higher first) and section (Home/AutoConfig.ManagerSections).
        internal static ConfigDescription Desc(string text, string name, int order, string category, bool advanced = false, AcceptableValueBase acceptable = null)
            => new ConfigDescription(text, acceptable, new ConfigurationManagerAttributes
            {
                DispName = name, Order = order, Category = category, IsAdvanced = advanced ? true : (bool?)null,
            });
    }
}
