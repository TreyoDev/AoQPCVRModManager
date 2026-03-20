using System.Collections;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AoQModManager
{
    public class ModMenuManager : MonoBehaviour
    {
        // ── Layout variables ──────────────────────────────────────────────────────
        // PosX/PosY  = position of the element's centre relative to its parent's centre.
        // Width/Height = element size.
        // These match exactly what Unity's inspector shows when an object has a
        // centre-centre anchor.  Leave Width = 0 to keep an element's original size/pos.
        //
        // Units are whatever the canvas uses — same space as the button anchoredPositions
        // (e.g. buttons are spaced 0.04 apart, so the whole panel is roughly 0.3 wide).

        // Mod-list scroll view (inside the Mods sub-panel)
        static float ModListScrollPosX   = 0.001f;
        static float ModListScrollPosY   = 0.2f;
        static float ModListScrollWidth  = 0f;   // 0 = keep original
        static float ModListScrollHeight = 0f;

        // Config-entry scroll view (inside the Config sub-panel, left side)
        static float CfgListScrollPosX   = 0f;
        static float CfgListScrollPosY   = 0f;
        static float CfgListScrollWidth  = 0f;   // 0 = keep original
        static float CfgListScrollHeight = 0f;

        // Enabled/Disabled toggle button (right side of the Config sub-panel)
        static float BoolTogglePosX   = 0f;
        static float BoolTogglePosY   = 0f;
        static float BoolToggleWidth  = 0.08f;   // must be non-zero — new element has no natural size
        static float BoolToggleHeight = 0.04f;

        // Mod-panel background (BackgroundFront of the cloned Rewards panel)
        // Scale values: 1.0 = original size, 0.5 = half size, 0.0 = hidden.
        // Same approach as MenuFrontScaleY — coordinate-system-agnostic.
        static float PanelBgScaleX = 1.0f;
        static float PanelBgScaleY = 1.0f;

        // InteractMenu background (MenuFront)
        static float MenuFrontPosY   = 0.215f;
        static float MenuFrontScaleY = 0.34f;
        // ─────────────────────────────────────────────────────────────────────────

        private GameObject _modMenuPanel;
        private Transform  _interactMenu;

        private Transform  _modListChild;
        private Transform  _modListContent;
        private GameObject _modListItemTemplate;

        private Transform  _configViewChild;
        private Transform  _configListContent;
        private GameObject _boolToggleBtn;

        private Button     _panelBackBtn;

        private void OnEnable()  { SceneManager.sceneLoaded += OnSceneLoaded; }
        private void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _modMenuPanel = null;
            _interactMenu = null;
            StartCoroutine(InitMenu());
        }

        private IEnumerator InitMenu()
        {
            Transform nonInteractMenu = null;
            int attempts = 0;
            while (nonInteractMenu == null && attempts < 120)
            {
                nonInteractMenu = FindByName("NonInteractMenu");
                if (nonInteractMenu == null) yield return new WaitForSeconds(0.5f);
                attempts++;
            }

            if (nonInteractMenu == null)
            {
                Plugin.Log.LogInfo("[ModMenu] NonInteractMenu not found in this scene, skipping.");
                yield break;
            }

            Transform mainMenuCanvasTr = nonInteractMenu.Find("MainMenuCanvas");
            if (mainMenuCanvasTr == null) { Plugin.Log.LogError("[ModMenu] MainMenuCanvas not found."); yield break; }

            _interactMenu = mainMenuCanvasTr.Find("InteractMenu");
            if (_interactMenu == null) { Plugin.Log.LogError("[ModMenu] InteractMenu not found."); yield break; }

            _modMenuPanel = CloneRewardsAsModPanel(mainMenuCanvasTr);
            if (_modMenuPanel == null) yield break;

            InjectModButton(_interactMenu);
            UpdateDevVersionText(mainMenuCanvasTr);

            Plugin.Log.LogInfo("[ModMenu] Mod menu injected successfully.");
        }

        private static Transform FindByName(string name)
        {
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t.name == name) return t;
            return null;
        }

        // -------------------------------------------------------------------------
        // Panel setup
        // -------------------------------------------------------------------------

        private GameObject CloneRewardsAsModPanel(Transform mainMenuCanvasTr)
        {
            Transform rewardsTr = mainMenuCanvasTr.Find("Rewards");
            if (rewardsTr == null) { Plugin.Log.LogError("[ModMenu] Rewards not found."); return null; }

            GameObject panel = Instantiate(rewardsTr.gameObject, mainMenuCanvasTr);
            panel.name = "ModMenuPanel";
            panel.SetActive(false);

            SetChildActive(panel.transform, "Button_Achievements",    false);
            SetChildActive(panel.transform, "Button_Cosmetics_On_Off", false);
            SetChildActive(panel.transform, "Cosmetics",              false);

            // Scale panel background (coordinate-agnostic, like MenuFrontScaleY)
            Transform panelBg = panel.transform.Find("BackgroundFront");
            if (panelBg != null)
            {
                Vector3 s = panelBg.localScale;
                panelBg.localScale = new Vector3(s.x * PanelBgScaleX, s.y * PanelBgScaleY, s.z);
            }

            _panelBackBtn = panel.transform.Find("Button_Back")?.GetComponent<Button>();
            SetPanelBack(toModList: false);

            SetupModListView(panel.transform);
            SetupConfigView(panel.transform);

            return panel;
        }

        private void SetupModListView(Transform panel)
        {
            _modListChild = panel.Find("Achievements");
            if (_modListChild == null) return;

            var title = _modListChild.Find("AchievementsEarned (TMP)")?.GetComponent<TextMeshProUGUI>();
            if (title != null) title.text = "Mods";

            SetChildActive(_modListChild, "WhiteBackground",   false);
            SetChildActive(_modListChild, "PressToView (TMP)", false);

            // Reposition scroll view
            SetRect(_modListChild.Find("Scroll View")?.GetComponent<RectTransform>(),
                ModListScrollPosX, ModListScrollPosY, ModListScrollWidth, ModListScrollHeight);

            _modListContent = _modListChild.Find("Scroll View/Viewport/Content");
            if (_modListContent != null)
            {
                if (_modListContent.childCount > 0)
                {
                    _modListItemTemplate = Instantiate(_modListContent.GetChild(0).gameObject, panel);
                    _modListItemTemplate.SetActive(false);
                }
                EnsureVerticalLayout(_modListContent);
                ClearChildren(_modListContent);
                PopulateModList(_modListContent);
            }

            _modListChild.gameObject.SetActive(true);
        }

        private void SetupConfigView(Transform panel)
        {
            Transform achievementsTr = panel.Find("Achievements");
            if (achievementsTr == null) return;

            GameObject configView = Instantiate(achievementsTr.gameObject, panel);
            configView.name = "ConfigView";
            configView.SetActive(false);
            _configViewChild = configView.transform;

            // Hide the left-side decorations — scroll view covers that space
            SetChildActive(_configViewChild, "AchievementsEarned (TMP)", false);
            SetChildActive(_configViewChild, "WhiteBackground",           false);
            SetChildActive(_configViewChild, "PressToView (TMP)",         false);

            // Reposition scroll view
            SetRect(_configViewChild.Find("Scroll View")?.GetComponent<RectTransform>(),
                CfgListScrollPosX, CfgListScrollPosY, CfgListScrollWidth, CfgListScrollHeight);

            _configListContent = _configViewChild.Find("Scroll View/Viewport/Content");
            if (_configListContent != null)
            {
                EnsureVerticalLayout(_configListContent);
                ClearChildren(_configListContent);
            }

            // Bool toggle button lives directly in the config panel, positioned on the right
            _boolToggleBtn = _modListItemTemplate != null
                ? Instantiate(_modListItemTemplate, _configViewChild)
                : MakeButton(_configViewChild, "BoolToggle", "", null);
            ZeroLocalZ(_boolToggleBtn);

            _boolToggleBtn.name = "BoolToggle";
            foreach (var t in _boolToggleBtn.GetComponentsInChildren<TextMeshProUGUI>(true))
                t.text = "";
            SetRect(_boolToggleBtn.GetComponent<RectTransform>(),
                BoolTogglePosX, BoolTogglePosY, BoolToggleWidth, BoolToggleHeight);
            _boolToggleBtn.SetActive(false);
        }

        // -------------------------------------------------------------------------
        // Content population
        // -------------------------------------------------------------------------

        private void PopulateModList(Transform content)
        {
            bool any = false;
            foreach (var kv in Chainloader.PluginInfos)
            {
                BaseUnityPlugin inst = kv.Value.Instance;
                if (inst == null) continue;

                bool hasBool = false;
                foreach (ConfigDefinition key in inst.Config.Keys)
                    if (inst.Config[key] is ConfigEntry<bool>) { hasBool = true; break; }
                if (!hasBool) continue;

                var captured = kv.Value;
                CloneListItem(content, kv.Value.Metadata.Name, () => SelectMod(captured));
                any = true;
            }

            if (!any)
                CloneListItem(content, "No configurable mods found.", null);

            LayoutRebuilder.ForceRebuildLayoutImmediate(content.GetComponent<RectTransform>());
        }

        private void SelectMod(PluginInfo pluginInfo)
        {
            if (_configListContent == null) return;

            ClearChildren(_configListContent);
            _boolToggleBtn?.SetActive(false);

            bool firstEntry = true;
            BaseUnityPlugin inst = pluginInfo.Instance;
            if (inst != null)
            {
                foreach (ConfigDefinition key in inst.Config.Keys)
                {
                    if (inst.Config[key] is ConfigEntry<bool> boolEntry)
                    {
                        var capturedEntry = boolEntry;
                        var capturedKey   = key.Key;
                        CloneListItem(_configListContent, key.Key,
                            () => SelectBoolEntry(capturedKey, capturedEntry));

                        // Auto-select the first entry so the toggle is visible immediately
                        if (firstEntry)
                        {
                            SelectBoolEntry(capturedKey, capturedEntry);
                            firstEntry = false;
                        }
                    }
                }
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_configListContent.GetComponent<RectTransform>());

            SetPanelBack(toModList: true);
            _modListChild?.gameObject.SetActive(false);
            _configViewChild?.gameObject.SetActive(true);
        }

        private void SelectBoolEntry(string settingKey, ConfigEntry<bool> entry)
        {
            if (_boolToggleBtn == null) return;

            _boolToggleBtn.SetActive(true);
            RefreshBoolToggle(entry);

            Button btn = _boolToggleBtn.GetComponent<Button>()
                ?? _boolToggleBtn.GetComponentInChildren<Button>();
            if (btn != null)
            {
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() =>
                {
                    entry.Value = !entry.Value;
                    entry.ConfigFile.Save();
                    RefreshBoolToggle(entry);
                });
            }
        }

        private void RefreshBoolToggle(ConfigEntry<bool> entry)
        {
            bool val = entry.Value;
            foreach (var t in _boolToggleBtn.GetComponentsInChildren<TextMeshProUGUI>(true))
                t.text = val ? "Enabled" : "Disabled";
            Image img = _boolToggleBtn.GetComponent<Image>();
            if (img != null)
                img.color = val ? new Color(0.18f, 0.55f, 0.18f) : new Color(0.55f, 0.18f, 0.18f);
        }

        private GameObject CloneListItem(Transform parent, string label, System.Action onClick)
        {
            GameObject row;
            if (_modListItemTemplate != null)
            {
                row = Instantiate(_modListItemTemplate, parent);
                ZeroLocalZ(row);
                row.SetActive(true);
                row.name = label;
                foreach (var t in row.GetComponentsInChildren<TextMeshProUGUI>(true))
                    t.text = label;
                foreach (var t in row.GetComponentsInChildren<Text>(true))
                    t.text = label;
            }
            else
            {
                row = MakeButton(parent, label, label, null);
                SetLayoutSize(row, 42f);
            }

            if (onClick != null)
            {
                Button btn = row.GetComponent<Button>() ?? row.GetComponentInChildren<Button>();
                if (btn == null) btn = row.AddComponent<Button>();
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() => onClick());
            }

            return row;
        }

        // -------------------------------------------------------------------------
        // Mods button injection into InteractMenu
        // -------------------------------------------------------------------------

        private void InjectModButton(Transform interactMenu)
        {
            Transform exitTr = null;
            Transform templateTr = null;
            foreach (Transform child in interactMenu)
            {
                if (child.name.ToLower().Contains("exit"))
                    exitTr = child;
                else if (templateTr == null && child.GetComponent<Button>() != null)
                    templateTr = child;
            }

            if (templateTr == null) { Plugin.Log.LogError("[ModMenu] No template button found."); return; }

            foreach (Transform child in interactMenu)
            {
                if (child == exitTr) continue;
                RectTransform crt = child.GetComponent<RectTransform>();
                if (crt == null) continue;
                crt.anchoredPosition = new Vector2(crt.anchoredPosition.x, crt.anchoredPosition.y + 0.04f);
            }

            GameObject modBtn = Instantiate(templateTr.gameObject, interactMenu);
            modBtn.name = "ModManagerButton";
            foreach (var t in modBtn.GetComponentsInChildren<TextMeshProUGUI>(true))
                t.text = "Mods";
            foreach (var t in modBtn.GetComponentsInChildren<Text>(true))
                t.text = "Mods";

            RectTransform exitRt     = exitTr?.GetComponent<RectTransform>();
            RectTransform templateRt = templateTr.GetComponent<RectTransform>();
            float exitY = exitRt != null ? exitRt.anchoredPosition.y : templateRt.anchoredPosition.y - 0.08f;
            float exitX = exitRt != null ? exitRt.anchoredPosition.x : templateRt.anchoredPosition.x;
            modBtn.GetComponent<RectTransform>().anchoredPosition = new Vector2(exitX, exitY + 0.04f);

            Button btn = modBtn.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(OnModButtonClick);

            FixMenuBackground(interactMenu);
        }

        private static void FixMenuBackground(Transform interactMenu)
        {
            Transform menuFront = interactMenu.Find("MenuFront")
                ?? interactMenu.parent?.Find("MenuFront");
            if (menuFront == null) { Plugin.Log.LogWarning("[ModMenu] MenuFront not found."); return; }

            RectTransform frontRt = menuFront.GetComponent<RectTransform>();
            if (frontRt != null)
                frontRt.anchoredPosition = new Vector2(frontRt.anchoredPosition.x, MenuFrontPosY);

            Vector3 scale = menuFront.localScale;
            menuFront.localScale = new Vector3(scale.x, MenuFrontScaleY, scale.z);
        }

        // -------------------------------------------------------------------------
        // Navigation
        // -------------------------------------------------------------------------

        private void SetPanelBack(bool toModList)
        {
            if (_panelBackBtn == null) return;
            _panelBackBtn.onClick = new Button.ButtonClickedEvent();
            _panelBackBtn.onClick.AddListener(
                toModList
                    ? (UnityEngine.Events.UnityAction)OnBackToModListClick
                    : OnBackToMainClick);
        }

        private void OnModButtonClick()
        {
            _interactMenu.gameObject.SetActive(false);
            _modMenuPanel.SetActive(true);
        }

        private void OnBackToMainClick()
        {
            _configViewChild?.gameObject.SetActive(false);
            _modListChild?.gameObject.SetActive(true);
            SetPanelBack(toModList: false);
            _modMenuPanel.SetActive(false);
            _interactMenu.gameObject.SetActive(true);
        }

        private void OnBackToModListClick()
        {
            _configViewChild?.gameObject.SetActive(false);
            _modListChild?.gameObject.SetActive(true);
            SetPanelBack(toModList: false);
        }

        // -------------------------------------------------------------------------
        // Dev version text
        // -------------------------------------------------------------------------

        private static void UpdateDevVersionText(Transform mainMenuCanvasTr)
        {
            if (!Plugin.ShowModdedText.Value) return;

            Transform devVersionTr = mainMenuCanvasTr.Find("DevVersion (TMP)")
                ?? mainMenuCanvasTr.Find("DevVersion");
            if (devVersionTr == null) { Plugin.Log.LogWarning("[ModMenu] DevVersion text object not found."); return; }

            TextMeshProUGUI tmp = devVersionTr.GetComponent<TextMeshProUGUI>();
            if (tmp == null) return;

            int modCount = Chainloader.PluginInfos.Count;
            tmp.text = $"AoQMM v{Plugin.PluginVersion}  |  MODDED ({modCount} mod{(modCount == 1 ? "" : "s")})";
        }

        // -------------------------------------------------------------------------
        // Helpers
        // -------------------------------------------------------------------------

        // Sets Pos X/Y and Width/Height exactly as Unity's inspector does for a centre-anchored element.
        // Width = 0 or Height = 0  → keep that dimension's current rendered size.
        // All four zeros            → skip entirely (no-op, element keeps its original game layout).
        private static void SetRect(RectTransform rt, float posX, float posY, float width, float height)
        {
            if (rt == null) return;
            if (posX == 0f && posY == 0f && width == 0f && height == 0f) return;

            // Snapshot rendered size now, before we change the anchors.
            // rect.size is the actual computed width/height regardless of anchor type.
            Vector2 currentSize = rt.rect.size;

            rt.anchorMin        = new Vector2(0.5f, 0.5f);
            rt.anchorMax        = new Vector2(0.5f, 0.5f);
            rt.pivot            = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(posX, posY);
            rt.sizeDelta        = new Vector2(
                width  != 0f ? width  : currentSize.x,
                height != 0f ? height : currentSize.y);
        }

        private static void ZeroLocalZ(GameObject go)
        {
            if (go == null) return;
            Vector3 p = go.transform.localPosition;
            go.transform.localPosition = new Vector3(p.x, p.y, 0f);
        }

        private static void SetChildActive(Transform parent, string childName, bool active)
        {
            Transform child = parent.Find(childName);
            if (child != null) child.gameObject.SetActive(active);
        }

        private static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                Destroy(parent.GetChild(i).gameObject);
        }

        private static void EnsureVerticalLayout(Transform content)
        {
            LayoutGroup existing = content.GetComponent<LayoutGroup>();
            if (existing != null && !(existing is VerticalLayoutGroup))
                DestroyImmediate(existing);

            if (content.GetComponent<VerticalLayoutGroup>() == null)
            {
                VerticalLayoutGroup vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
                vlg.spacing = 3f;
                vlg.childAlignment = TextAnchor.UpperCenter;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;
            }
            if (content.GetComponent<ContentSizeFitter>() == null)
                content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private static void SetLayoutSize(GameObject go, float height)
        {
            LayoutElement le = go.AddComponent<LayoutElement>();
            le.preferredHeight = height;
            le.flexibleWidth = 1f;
        }

        private static GameObject MakeTMP(Transform parent, string name, string text, float fontSize)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            return go;
        }

        private static GameObject MakeImage(Transform parent, string name, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            go.AddComponent<Image>().color = color;
            return go;
        }

        private static GameObject MakeButton(Transform parent, string name, string label, System.Action onClick)
        {
            GameObject go = MakeImage(parent, name, new Color(0.25f, 0.25f, 0.25f));
            Button btn = go.AddComponent<Button>();
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            GameObject lbl = MakeTMP(go.transform, "Label", label, 16f);
            StretchFull(lbl.GetComponent<RectTransform>());
            return go;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }
}
