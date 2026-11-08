// AoQ Mod Manager v2: Home subsystem (WP5): home tabs (Mods, Manage, Settings + the WP6 placeholders), Close Game,
// auto config, bool-as-button self-correction, MODDED text, Manage Mods ops and the v1 compatibility steps.
// The v1 keys (ShowModdedText, ShowAllMods, DisabledPluginsFolder, ModRefreshInterval) and ShowAdvanced are bound in
// Plugin.cs; Display.ModsSort (the Mods list sort, remembered) is bound here and edited on the Mods page only.
using System;
using System.Collections.Generic;
using AoQModManager.Install;
using AoQModManager.Services;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AoQModManager.Home
{
    internal sealed class HomeSubsystem : ManagerSubsystem
    {
        internal override string Name => "Home";

        internal override void Bind(ConfigFile c)
        {
            ModsPage.Sort = c.Bind("Display", "ModsSort", ModsPage.SortMode.NameAZ, Registry.ConfigurationManagerAttributes.Desc(
                "Sort order of the Mods list (changed from the Sort row on the Mods page).", "Mods list sort", 0, "Display"));
        }

        internal override void Init(GameObject host)
        {
            HomeMenu.SetPage(ModsPage.Page, HomeMenu.ModsOrder);
            HomeMenu.SetPage(ManagePage.Page, HomeMenu.ManageOrder);
            HomeMenu.SetPage(SettingsPage.Page, HomeMenu.SettingsOrder);
            Bridge.SettingMapper.Override = AutoConfig.MapForBridge;   // .Setting(entry) maps like the auto config page
            // shown elsewhere, never as rows of the manager's own settings page: the Sort row on the Mods page, and
            // "Open Mod Manager" (an action for other config tools, useless inside the Mod Manager)
            if (ModsPage.Sort != null) AutoConfig.HideInAutoConfig(ModsPage.Sort);
            if (Host.HostSubsystem.OpenModManager != null) AutoConfig.HideInAutoConfig(Host.HostSubsystem.OpenModManager);
            if (host.GetComponent<HomeRunner>() == null) host.AddComponent<HomeRunner>();
        }

        internal override void Start()
        {
            ManageOps.CleanupV1();
            ManageOps.InitDisabledFolder();
            HomeRunner.After(2f, ButtonHeuristics.LogBootMatches);
        }
    }

    /// Per-frame driver of the Home package (cheap: a time check per frame; disk work only on boundaries).
    internal sealed class HomeRunner : MonoBehaviour
    {
        private static HomeRunner instance;
        private static readonly List<KeyValuePair<float, Action>> delayed = new List<KeyValuePair<float, Action>>();

        private float nextModded, nextRefresh, searchUntil;
        private TMP_Text devText;
        private string originalText, writtenText;

        internal static void After(float seconds, Action a) => delayed.Add(new KeyValuePair<float, Action>(Time.realtimeSinceStartup + seconds, a));

        private void Awake() { instance = this; }
        private void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; searchUntil = Time.realtimeSinceStartup + 120f; }
        private void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            // never trust objects across scenes
            devText = null; originalText = null; writtenText = null;
            searchUntil = Time.realtimeSinceStartup + 60f;
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            try { ButtonHeuristics.Tick(); }
            catch (Exception e) { Plugin.LogOnce("heur:tick", "Bool-as-button check failed: " + e.Message); }

            if (delayed.Count > 0)
            {
                for (int i = delayed.Count - 1; i >= 0; i--)
                {
                    if (now < delayed[i].Key) continue;
                    var a = delayed[i].Value; delayed.RemoveAt(i);
                    try { a(); } catch (Exception e) { Plugin.LogOnce("home:after:" + a.Method.Name, "Home: delayed " + a.Method.Name + " failed: " + e); }
                }
            }

            if (now >= nextModded)
            {
                nextModded = now + 1f;
                try { ModdedTick(now); }
                catch (Exception e) { Plugin.LogOnce("modded", "MODDED text update failed: " + e.Message); }
            }

            int interval = Plugin.ModRefreshInterval != null ? Plugin.ModRefreshInterval.Value : 0;
            if (interval > 0 && now >= nextRefresh)
            {
                nextRefresh = now + interval;
                var nav = ServiceHub.Navigator;
                try
                {
                    var cur = nav != null && nav.IsOpen ? nav.CurrentPage : null;
                    if (cur != null && (cur.Id == HomeMenu.ModsId || cur.Id == HomeMenu.ManageId)) { ManageOps.Invalidate(); nav.Refresh(); }
                }
                catch (Exception e) { Plugin.LogOnce("home:refresh", "Mod list auto refresh failed: " + e.Message); }
            }
        }

        // ------------------------------------------------------------------ MODDED text (v1, spec 3.2)

        internal static string CurrentModdedText => instance != null && instance.devText != null ? instance.devText.text : null;

        internal static string ComposeModdedText()
        {
            int n = Chainloader.PluginInfos.Count;
            string s = "AoQMM v" + Plugin.PluginVersion + " | MODDED (" + n + " mod" + (n == 1 ? "" : "s") + ")";
            int u = 0;
            try { u = ServiceHub.Updates?.Updates?.Count ?? 0; } catch { }
            if (u > 0) s += " | " + u + " update" + (u == 1 ? "" : "s");
            return s;
        }

        private void ModdedTick(float now)
        {
            bool show = Plugin.ShowModdedText == null || Plugin.ShowModdedText.Value;
            if (devText == null)
            {
                if (!show || now > searchUntil) return;
                devText = FindDevText();
                if (devText == null) return;
                originalText = devText.text;
                writtenText = null;
            }
            if (!show)
            {
                if (writtenText != null && devText.text == writtenText && originalText != null) devText.text = originalText;
                writtenText = null;
                return;
            }
            string want = ComposeModdedText();
            if (devText.text != want) { devText.text = want; writtenText = want; }
        }

        private static TMP_Text FindDevText()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    var nim = FindDeep(root.transform, "NonInteractMenu", 0);
                    if (nim == null) continue;
                    var canvas = nim.Find("MainMenuCanvas");
                    var dv = canvas != null ? (canvas.Find("DevVersion (TMP)") ?? canvas.Find("DevVersion")) : null;
                    var tmp = dv != null ? dv.GetComponent<TMP_Text>() : null;
                    if (tmp != null) return tmp;
                }
            }
            return null;
        }

        private static Transform FindDeep(Transform t, string name, int depth)
        {
            if (t.name == name) return t;
            if (depth > 12) return null;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name, depth + 1);
                if (r != null) return r;
            }
            return null;
        }
    }
}
