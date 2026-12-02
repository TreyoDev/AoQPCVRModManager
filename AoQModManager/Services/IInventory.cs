// AoQ Mod Manager v2: installed-mod inventory contract (WP1; implemented by Registry/Inventory.cs, WP6; consumed by
// the Mods/Manage pages WP5, Updates/Browse WP6, the MODDED text). Spec 6.6. Built once in Plugin.Start and after
// staged operations; never scanned per frame.
using System;
using System.Collections.Generic;

namespace AoQModManager.Services
{
    internal sealed class InstalledMod
    {
        internal string Guid;             // BepInPlugin GUID (null for a DLL we couldn't read)
        internal string Name;
        internal string Version;          // the version it is treated as: told by the file's hash when the hash is known
                                          // (install record or a listed release, Compat.VersionByHash), else as declared
        internal string DeclaredVersion;  // what the DLL's BepInPlugin attribute says
        internal string Location;         // DLL path
        internal string Folder;           // plugin folder relative to plugins/ (or disabledPlugins/); "" = flat
        internal bool Loaded;             // in Chainloader.PluginInfos this session
        internal bool Disabled;           // lives in the disabled folder
        internal bool IsManager;          // aoq.modManager itself (can't be disabled)
        internal bool IsPatcher;          // a preloader patcher, not a plugin
        internal string RegistryId;       // when installed/known through a registry
        internal string Source;           // registry source URL it was installed from (pinned), null = manual
        internal object Instance;         // BaseUnityPlugin when loaded (Unity object: check != null before use)
        internal bool Private;            // legacy registry "private" flag: read for compatibility, never shown or used to filter
        public override string ToString() => Name + " " + Version + (Disabled ? " (disabled)" : "");
    }

    internal interface IInventory
    {
        IReadOnlyList<InstalledMod> Mods { get; }
        InstalledMod FindByGuid(string guid);
        InstalledMod FindByRegistryId(string id);
        /// Rescans plugins/, patchers/ and the disabled folder (disk I/O: call on natural boundaries only).
        void Rebuild();
        int Revision { get; }
        event Action Changed;
    }
}
