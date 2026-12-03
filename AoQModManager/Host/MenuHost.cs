// AoQ Mod Manager v2: panel lifecycle (WP2, spec 1.1 steps 4-5, 3.2, 3.9). Lives on the DontDestroyOnLoad host object.
// - every second: (re)find the game menu and lay out the Mods button (GameMenuInjector)
// - Display.DesktopKey (F5) and child-menu hotkeys toggle the panel; Actions.OpenModManager (bool-as-button) opens it
// - open: the game's own MenuToggle when the game menu is closed (the laser only exists while it is open), hide the
//   menu's other canvases (every frame while open), close the leaderboard board, flat placement without a headset
// - close: restore, toggle the game menu back only if we opened it. The game menu closed underneath, a scene change
//   or focus loss close the panel softly (nothing is toggled). Chrome buttons: "Close Menu" (CloseEverything: the
//   game menu closes too) and "Game Menu" (BackToGameMenu: the game menu stays open).
using System;
using AoQModManager.Model;
using AoQModManager.Services;
using AoQModManager.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AoQModManager.Host
{
    internal sealed class MenuHost : MonoBehaviour
    {
        internal static MenuHost Instance;

        internal readonly GameMenuState Gm = new GameMenuState();
        internal readonly GameMenuInjector Injector = new GameMenuInjector();
        private readonly FlatPlacement flat = new FlatPlacement();
        internal Navigator Nav;
        internal Panel Panel;

        private bool isOpen, openedGameMenu;
        private bool reopenFloating, restoringFloat;   // a floating panel that was up at a scene change comes back by itself
        private static readonly System.Reflection.FieldInfo EsFocus = HarmonyLib.AccessTools.Field(typeof(UnityEngine.EventSystems.EventSystem), "m_HasFocus");
        private float nextInject;
        internal bool IsOpen => isOpen;
        internal bool OpenedGameMenu => openedGameMenu;
        internal string LastCloseReason;
        internal int Opens, Closes;

        private void Awake()
        {
            Instance = this;
            Nav = new Navigator(this);
            ServiceHub.Navigator = Nav;
            if (HostSubsystem.OpenModManager != null)
                HostSubsystem.OpenModManager.SettingChanged += (_, __) => OnOpenSetting();
        }

        private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnOpenSetting()
        {
            var e = HostSubsystem.OpenModManager;
            if (e == null || !e.Value) return;
            e.Value = false;   // bool-as-button: reset first (raises SettingChanged again with false)
            Nav.Open();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive) return;
            // the player rig (and our panel/buttons) usually dies with the scene: never toggle the game menu here
            if (isOpen && Panel != null && Panel.Floating) reopenFloating = true;
            if (isOpen) SoftClose("scene change");
            if (Panel != null && Panel.Alive && Panel.Parent == null) Panel.Destroy();
            Gm.Forget();
            Injector.Forget();
            nextInject = 0f;
        }

        private void OnApplicationFocus(bool focus)
        {
            // in a headset the desktop window's focus says nothing (the SteamVR dashboard takes it): stay open
            if (!focus && isOpen && !Feedback.HeadsetActive) { Plugin.Log.LogInfo("Mod Manager closed: game window lost focus"); HidePanel("focus lost"); }
        }

        /// Test builds: the same path as a real focus loss.
        internal void FocusLost() => OnApplicationFocus(false);

        private void Update()
        {
            try
            {
                float now = Time.unscaledTime;
                if (now >= nextInject)
                {
                    nextInject = now + 1f;
                    Injector.Poll(Gm);
                }
                PollKeys();
                KeepUiAlive();
                KeepLaser();
                FloatLaser();
                if (reopenFloating && !isOpen && now >= nextFloatTry)
                {
                    nextFloatTry = now + 0.5f;
                    if (Gm.Find() && UnityEngine.Object.FindObjectOfType<OVRCameraRig>() != null)
                    {
                        reopenFloating = false;
                        restoringFloat = true;
                        try { Nav.Open(); } finally { restoringFloat = false; }
                    }
                }
                if (!isOpen) return;
                if (Panel == null || !Panel.ActiveInHierarchy) { SoftClose("game menu closed"); return; }
                if (!Panel.Floating) Gm.HideSiblings(Panel.Go, true);
                Panel.Frame(Nav, now);
            }
            catch (Exception e)
            {
                Plugin.LogOnce("host-update:" + e.GetType().Name, "Mod Manager update error: " + e);
            }
        }

        private float nextFloatTry;
        private bool uiFocusLogged;

        /// Unity's EventSystem stops handling input while the desktop window is unfocused, and under SteamVR the window
        /// often stays unfocused after the dashboard closes: the laser then freezes or disappears. In a headset the
        /// window focus is irrelevant, so keep the EventSystem running.
        private void KeepUiAlive()
        {
            if (EsFocus == null || !Feedback.HeadsetActive) return;
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.isFocused) return;
            EsFocus.SetValue(es, true);
            if (!uiFocusLogged) { uiFocusLogged = true; Plugin.Log.LogInfo("game window lost focus in VR: kept the menu laser's input running"); }
        }

        private bool floatLaserOn;
        private const float FloatLaserPadMm = 90f;

        /// A floating panel stays up while the game menu is closed, where the game keeps the laser off. Show the laser
        /// only while the hand points at the panel (or a little around it, so the handles can be found), and give it
        /// back to the game otherwise. The hut's customisation screen and the game menu own the laser when they are up.
        private void FloatLaser()
        {
            var pc = Gm.Pc;
            if (pc == null || pc.laserPointer == null) { floatLaserOn = false; return; }
            bool gameOwns = Gm.GameMenuOpen || (pc.customizeCanvas != null && pc.customizeCanvas.activeInHierarchy);
            if (gameOwns) { floatLaserOn = false; return; }
            bool want = isOpen && Panel != null && Panel.Floating && (Panel.Grabbing || Panel.LaserNear(FloatLaserPadMm));
            if (want == floatLaserOn && pc.laserPointer.activeSelf == want) return;
            if (!want && !floatLaserOn) return;   // not ours to switch off
            floatLaserOn = want;
            pc.laserPointer.SetActive(want);
            if (pc.reticleLeft != null) pc.reticleLeft.enabled = !want;
            if (pc.reticleRight != null) pc.reticleRight.enabled = !want;
        }

        private bool laserLogged;

        /// Game bug: leaving the hut's avatar customisation area (AvatarCustomization.OnTriggerExit) switches the laser
        /// off even while the game menu is open, which leaves every menu unusable. While the game menu is open the
        /// laser belongs on, exactly as OVRPlayerController.MenuToggle leaves it.
        private void KeepLaser()
        {
            var pc = Gm.Pc;
            if (pc == null || pc.nonInteractMenu == null || !pc.nonInteractMenu.activeInHierarchy) return;
            if (pc.laserPointer == null || pc.laserPointer.activeSelf) return;
            pc.laserPointer.SetActive(true);
            if (pc.reticleLeft != null) pc.reticleLeft.enabled = false;
            if (pc.reticleRight != null) pc.reticleRight.enabled = false;
            if (!laserLogged) { laserLogged = true; Plugin.Log.LogInfo("the game switched the menu laser off while the game menu was open: switched it back on"); }
        }

        private void PollKeys()
        {
            // a popup (key capture, keyboard, ...) owns the keyboard: F5 or a child hotkey must not toggle the panel and cancel it
            try { if (ServiceHub.Popups != null && ServiceHub.Popups.IsOpen) return; } catch { }
            var dk = HostSubsystem.DesktopKey != null ? HostSubsystem.DesktopKey.Value : KeyCode.F5;
            if (HostInput.Down(dk)) Toggle(null);
            var menus = MenuRegistry.All;
            for (int i = 0; i < menus.Count; i++)
            {
                var m = menus[i];
                if (m == null || string.IsNullOrEmpty(m.Hotkey)) continue;
                var k = HostInput.Parse(m.Hotkey);
                if (k != KeyCode.None && k != dk && HostInput.Down(k)) { Toggle(m.Id); break; }
            }
        }

        /// Hotkeys: closes when open on that menu (null = any), else opens it.
        internal void Toggle(string menuId)
        {
            if (isOpen && (menuId == null || (Nav.CurrentMenu != null && Nav.CurrentMenu.Id == menuId))) Nav.Close();
            else Nav.Open(menuId, null);
        }

        /// Opens the panel (Navigator.Open calls this). False when the game menu doesn't exist yet.
        internal bool ShowPanel()
        {
            if (isOpen) return true;
            try
            {
                if (!Gm.Find())
                {
                    Plugin.LogOnce("open-nomenu", "Mod Manager: the game menu isn't loaded yet");
                    return false;
                }
                if (Panel == null || !Panel.Alive || (!Panel.Floating && Panel.Parent != Gm.MainCanvas) || Mathf.Abs(UI.Panel.W - UI.Panel.WantedW) > 0.5f)
                {
                    Panel?.Destroy();
                    Panel = new Panel();
                    if (!Panel.Build(Gm.MainCanvas, Gm.InteractMenu)) { Panel = null; return false; }
                }
                if (Panel.FloatWantedNow && !Panel.Floating) Panel.Float(true);
                if (!Gm.GameMenuOpen && !(restoringFloat && Panel.Floating))
                {
                    Gm.ToggleGameMenu();   // the game's own MenuToggle: laser on, movement halted (dev rig: grapples blocked)
                    openedGameMenu = true;
                }
                else openedGameMenu = false;
                if (!Panel.Floating) Gm.HideSiblings(Panel.Go, false);
                LeaderboardCloser.CloseAll();
                Panel.ApplyScale();
                Panel.Show(true);
                isOpen = true;
                Opens++;
                Feedback.FindLaserHand();
                if (!Panel.Floating) flat.Apply(Gm.NonInteract, Panel.Root);
                Plugin.Log.LogInfo("Mod Manager opened" + (openedGameMenu ? " (opened the game menu)" : "") + (Gm.IsDevRig ? " [dev rig]" : ""));
                return true;
            }
            catch (Exception e)
            {
                Plugin.LogOnce("open-ex", "Mod Manager open failed: " + e);
                return false;
            }
        }

        /// Explicit close (Close button, hotkey, focus loss): restores the game menu, toggles it back if we opened it.
        internal void HidePanel(string reason = "closed")
        {
            if (!isOpen) return;
            isOpen = false;
            try
            {
                try { ServiceHub.Popups?.CloseAll(); } catch (Exception e) { Plugin.LogOnce("popups-close", "closing popups threw: " + e.Message); }
                Panel?.Show(false);
                Gm.RestoreHidden();
                flat.Restore();
                if (openedGameMenu && Gm.GameMenuOpen) Gm.ToggleGameMenu();
            }
            catch (Exception e) { Plugin.LogOnce("close-ex", "Mod Manager close failed: " + e); }
            openedGameMenu = false;
            Closed(reason);
        }

        /// "Close Menu" (panel chrome): closes the Mod Manager AND the game menu, back to playing, whoever opened it.
        internal void CloseEverything()
        {
            if (!isOpen) return;
            HidePanel("close menu");
            try { if (Gm.GameMenuOpen) Gm.ToggleGameMenu(); }
            catch (Exception e) { Plugin.LogOnce("close-gm-ex", "closing the game menu failed: " + e.Message); }
        }

        /// "Game Menu" (panel chrome): closes the Mod Manager and leaves the game's own menu open (opening it when it
        /// was closed underneath), so the player is back on the left-hand game menu.
        internal void BackToGameMenu()
        {
            if (!isOpen) return;
            openedGameMenu = false;   // never toggle the game menu closed on this path
            HidePanel("back to game menu");
            try { if (!Gm.GameMenuOpen) Gm.ToggleGameMenu(); }
            catch (Exception e) { Plugin.LogOnce("back-gm-ex", "reopening the game menu failed: " + e.Message); }
        }

        /// The game menu went away underneath us (menu button) or the scene changed: put InteractMenu back, toggle nothing.
        private void SoftClose(string reason)
        {
            if (!isOpen) return;
            isOpen = false;
            openedGameMenu = false;
            try
            {
                try { ServiceHub.Popups?.CloseAll(); } catch { }
                Panel?.Show(false);
                Gm.RestoreHidden();
                flat.Restore();
            }
            catch (Exception e) { Plugin.LogOnce("softclose-ex", "Mod Manager soft close failed: " + e); }
            Closed(reason);
        }

        private void Closed(string reason)
        {
            LastCloseReason = reason;
            Closes++;
            Plugin.Log.LogInfo("Mod Manager closed (" + reason + ")");
            Nav.OnPanelClosed();
        }

        /// The panel left (true) or rejoined (false) the hand menu: a floating panel leaves the game's own menu visible
        /// on the hand and stays up when that menu closes; a docked one hides the game menu's pages again.
        internal void OnFloatChanged(bool floating)
        {
            try
            {
                if (floating) { flat.Restore(); Gm.RestoreHidden(); }
                else if (isOpen && Panel != null) { Gm.HideSiblings(Panel.Go, false); flat.Apply(Gm.NonInteract, Panel.Root); }
                Plugin.Log.LogInfo(floating ? "Mod Manager floating" : "Mod Manager docked");
            }
            catch (Exception e) { Plugin.LogOnce("float-host", "float change failed: " + e.Message); }
        }

        /// PanelScale changed while placed for the flat screen: place again so the resized panel stays in view.
        internal void Replace()
        {
            if (!flat.Moved || Panel == null) return;
            flat.Restore();
            flat.Apply(Gm.NonInteract, Panel.Root);
        }
    }
}
