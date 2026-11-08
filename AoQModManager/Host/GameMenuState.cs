// AoQ Mod Manager v2: the player's game menu (WP2, spec 3.2).
// Finds OVRPlayerController.nonInteractMenu/MainMenuCanvas/InteractMenu (or the dev 0.5.0h PlayerMovement rig),
// toggles it with the game's own MenuToggle, and hides/restores the menu's other canvases while the panel is open.
// Re-found after every scene load; never trusted across scenes.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AoQModManager.Host
{
    internal sealed class GameMenuState
    {
        // dev 0.5.0h: PlayerMovement has its own private MenuToggle (laser, reticle, grapple BlockFiring). By name:
        // the type doesn't exist on public 0.5.0.
        private static readonly Type DevRigType = Type.GetType("PlayerMovement, Assembly-CSharp", false);   // quiet: null on public 0.5.0
        private static readonly FieldInfo DevRigMenuField = DevRigType != null ? AccessTools.Field(DevRigType, "_nonInteractMenu") : null;
        private static readonly MethodInfo DevRigToggle = DevRigType != null ? AccessTools.Method(DevRigType, "MenuToggle", Type.EmptyTypes) : null;
        private static readonly FieldInfo MenuToggleField = AccessTools.Field(typeof(OVRPlayerController), "menuToggle");

        internal OVRPlayerController Pc;
        internal Component DevRig;
        internal GameObject NonInteract;
        internal Transform MainCanvas, InteractMenu;

        private readonly List<GameObject> hidden = new List<GameObject>(), reshown = new List<GameObject>();

        internal bool IsDevRig => DevRig != null;
        internal bool GameMenuOpen => NonInteract != null && NonInteract.activeSelf;
        internal int HiddenCount => hidden.Count + reshown.Count;

        internal void Forget()
        {
            Pc = null; DevRig = null; NonInteract = null; MainCanvas = InteractMenu = null;
            hidden.Clear(); reshown.Clear();
        }

        /// (Re)finds the menu. Cheap when the cached refs are alive.
        internal bool Find()
        {
            if (InteractMenu != null && MainCanvas != null && NonInteract != null && (Pc != null || DevRig != null)) return true;
            Pc = UnityEngine.Object.FindObjectOfType<OVRPlayerController>();
            DevRig = null; NonInteract = null;
            var dev = FindDevRig();   // first: when it exists it owns the menu, its toggle blocks the grapples
            if (dev != null) { DevRig = dev; NonInteract = DevRigMenuField.GetValue(dev) as GameObject; }
            if (NonInteract == null && Pc != null && Pc.nonInteractMenu != null) { DevRig = null; NonInteract = Pc.nonInteractMenu; }
            if (NonInteract == null) { MainCanvas = InteractMenu = null; return false; }
            MainCanvas = NonInteract.transform.Find("MainMenuCanvas");
            InteractMenu = MainCanvas != null ? MainCanvas.Find("InteractMenu") : null;
            return InteractMenu != null;
        }

        private static Component FindDevRig()
        {
            if (DevRigType == null || DevRigMenuField == null || DevRigToggle == null) return null;
            try
            {
                var c = UnityEngine.Object.FindObjectOfType(DevRigType) as Component;
                return c != null && DevRigMenuField.GetValue(c) is GameObject g && g != null ? c : null;
            }
            catch { return null; }
        }

        /// The game's own toggle: laser on/off, movement halted, dev rig: grapples blocked.
        internal void ToggleGameMenu()
        {
            if (DevRig != null)
            {
                DevRigToggle.Invoke(DevRig, null);
                return;
            }
            if (Pc == null) Pc = UnityEngine.Object.FindObjectOfType<OVRPlayerController>();
            if (Pc == null || Pc.nonInteractMenu == null) return;
            // the flag can disagree with what's on screen (menu starts open on first load): fix it so the toggle goes the right way
            if (MenuToggleField != null) MenuToggleField.SetValue(Pc, Pc.nonInteractMenu.activeSelf);
            Pc.MenuToggle();
        }

        /// Hides the game menu's other canvases (InteractMenu, other mods' panels). Called on open and every frame while
        /// open: a canvas its owner turns back on meanwhile is hidden again and remembered as the owner's latest wish.
        internal void HideSiblings(GameObject panel, bool whileOpen)
        {
            if (MainCanvas == null) return;
            for (int i = 0; i < MainCanvas.childCount; i++)
            {
                var g = MainCanvas.GetChild(i).gameObject;
                if (g == panel || !g.activeSelf) continue;
                if (g.GetComponent<Canvas>() == null) continue;   // keep plain text like DevVersion
                g.SetActive(false);
                if (!whileOpen) hidden.Add(g);
                else if (!reshown.Contains(g)) reshown.Add(g);
            }
        }

        /// Puts back what the game menu should show now (an owner's re-shown canvas wins over our first snapshot).
        internal void RestoreHidden()
        {
            var back = reshown.Count > 0 ? reshown : hidden;
            foreach (var g in back) if (g != null) g.SetActive(true);
            hidden.Clear();
            reshown.Clear();
        }
    }
}
