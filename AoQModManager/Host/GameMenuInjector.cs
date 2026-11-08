// AoQ Mod Manager v2: game-menu buttons (WP2, spec 3.2).
// Only the "Mods" button (named ModManagerButton exactly like v1, so older mods that look for it keep finding it),
// placed above Exit Menu: a clone of an InteractMenu button, the buttons above move up one 0.04 slot and the menu
// background (MenuFront/MenuBack) grows by the same amount (relative, so other mods can add their own after us).
// Child menus are reached from inside the Mod Manager only: MenuDef.Shortcut is accepted from the API but no longer
// adds a game-menu button (one entry point, no per-mod clutter on the game menu); MM_Shortcut_* buttons left by an
// older layout pass are removed. Polled about once a second (scene loads, respawned rigs).
using System;
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.Host
{
    internal sealed class GameMenuInjector
    {
        internal const float Step = 0.04f;   // one button slot (as in v1)
        private const string ShortcutPrefix = "MM_Shortcut_";

        private Transform menu;              // InteractMenu we laid out
        private string signature;
        private int failures;
        internal int Injections;             // test hook: layout passes that changed something

        internal void Forget() { menu = null; signature = null; }

        internal void Poll(GameMenuState gm)
        {
            if (failures >= 3) return;
            if (!gm.Find()) return;
            var im = gm.InteractMenu;
            var wanted = Wanted();
            string sig = string.Join("|", wanted.Select(m => m == null ? "mods" : m.Id + "=" + Label(m)).ToArray());
            if (im == menu && sig == signature && Ours(im).Count == wanted.Count) return;
            try
            {
                Layout(im, wanted);
                menu = im;
                signature = sig;
            }
            catch (Exception e)
            {
                failures++;
                Plugin.LogOnce("inject:" + failures, "could not add the Mods button to the game menu: " + e);
            }
        }

        /// null = the Mods button. Shortcut requests (MenuDef.Shortcut) are ignored on purpose: one game-menu entry.
        private static List<MenuDef> Wanted()
        {
            int asked = MenuRegistry.All.Count(m => m != null && m.Shortcut);
            if (asked > 0) Plugin.LogOnce("shortcuts-ignored", asked + " child menu(s) asked for a game-menu shortcut: not added, they are opened from the Mods menu");
            return new List<MenuDef> { null };
        }

        private static string Label(MenuDef m) => m == null ? "Mods" : !string.IsNullOrEmpty(m.ShortcutLabel) ? m.ShortcutLabel : m.Title ?? m.Id;
        private static string NameOf(MenuDef m) => m == null ? Naming.GameMenuButton : Naming.Shortcut(m);
        private static bool IsOurs(Transform c) => c.name == Naming.GameMenuButton || c.name.StartsWith(ShortcutPrefix, StringComparison.Ordinal);
        private static bool IsBackground(Transform c) => c.name == "MenuFront" || c.name == "MenuBack";

        private static List<Transform> Ours(Transform im)
        {
            var r = new List<Transform>();
            foreach (Transform c in im) if (IsOurs(c)) r.Add(c);
            return r;
        }

        private void Layout(Transform im, List<MenuDef> wanted)
        {
            Transform exit = null, template = null;
            foreach (Transform c in im)
            {
                if (IsOurs(c) || IsBackground(c)) continue;
                if (c.name.ToLowerInvariant().Contains("exit")) exit = c;
                else if (template == null && c.GetComponent<Button>() != null) template = c;   // first in sibling order = a vanilla button
            }
            var ours = Ours(im);
            if (template == null && ours.Count > 0) template = ours[0];
            if (template == null) { Plugin.LogOnce("inject-tpl", "no button template in InteractMenu"); return; }
            var trt = (RectTransform)template;
            var ert = exit != null ? exit as RectTransform : null;
            float ex = ert != null ? ert.anchoredPosition.x : trt.anchoredPosition.x;

            // the lowest of our buttons stays where it is (foreign buttons below it, added by other mods, stay too)
            float baseY = ours.Count > 0 ? ours.Min(t => ((RectTransform)t).anchoredPosition.y)
                : (ert != null ? ert.anchoredPosition.y : trt.anchoredPosition.y - 0.32f) + Step;
            int delta = wanted.Count - ours.Count;
            if (delta != 0)
            {
                float top = ours.Count > 0 ? ours.Max(t => ((RectTransform)t).anchoredPosition.y) : baseY - Step * 0.5f;
                foreach (Transform c in im)
                {
                    if (c == exit || IsOurs(c) || IsBackground(c)) continue;
                    if (c is RectTransform crt && crt.anchoredPosition.y > top - Step * 0.25f)
                        crt.anchoredPosition += new Vector2(0f, Step * delta);
                }
                GrowBackground(im, delta);
            }

            // create missing, drop unwanted, then position top (Mods) to bottom
            var byName = new Dictionary<string, Transform>();
            foreach (var t in ours) { if (byName.ContainsKey(t.name)) UnityEngine.Object.Destroy(t.gameObject); else byName[t.name] = t; }
            var keep = new HashSet<string>(wanted.Select(NameOf));
            foreach (var kv in byName) if (!keep.Contains(kv.Key)) UnityEngine.Object.Destroy(kv.Value.gameObject);
            for (int i = 0; i < wanted.Count; i++)
            {
                var m = wanted[i];
                string name = NameOf(m);
                if (!byName.TryGetValue(name, out var t) || t == null)
                {
                    var go = UnityEngine.Object.Instantiate(template.gameObject, im);
                    go.name = name;
                    t = go.transform;
                }
                t.gameObject.SetActive(true);
                foreach (var x in t.GetComponentsInChildren<TMP_Text>(true)) x.text = Label(m);
                foreach (var x in t.GetComponentsInChildren<Text>(true)) x.text = Label(m);
                ((RectTransform)t).anchoredPosition = new Vector2(ex, baseY + (wanted.Count - 1 - i) * Step);
                var b = t.GetComponent<Button>();
                if (b != null)
                {
                    b.onClick = new Button.ButtonClickedEvent();   // the template's listeners (incl. its sound) are dropped
                    string id = m?.Id;
                    b.onClick.AddListener(() =>
                    {
                        Feedback.Click();
                        Theme.Guard("gamemenu:" + name, () => ServiceHub.Navigator?.Open(id, null));
                    });
                }
            }
            Injections++;
            Plugin.Log.LogInfo("game menu: " + string.Join(", ", wanted.Select(Label).ToArray()) + " button(s) above Exit Menu");
        }

        /// MenuFront/MenuBack (in InteractMenu or its parent) grow one slot upwards per added button.
        private static void GrowBackground(Transform im, int slots)
        {
            foreach (var bgName in new[] { "MenuFront", "MenuBack" })
            {
                var bg = im.Find(bgName) ?? (im.parent != null ? im.parent.Find(bgName) : null);
                if (bg == null) continue;
                var s = bg.localScale;
                if (s.y <= 0.0001f) continue;
                bg.localScale = new Vector3(s.x, s.y + Step * slots, s.z);
                bg.localPosition += new Vector3(0f, Step * slots / 2f, 0f);
            }
        }
    }
}
