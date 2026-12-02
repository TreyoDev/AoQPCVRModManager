// AoQ Mod Manager v2: installed-mod inventory (WP6, spec 6.6; contract Services/IInventory.cs).
// Loaded plugins from Chainloader.PluginInfos; plugins on disk that did not load, disabled plugins and patchers by
// reading the BepInPlugin attribute with Mono.Cecil from bytes (nothing is loaded or locked); registry install
// records from state.json. Rebuilt at Start and after staged operations, never per frame.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AoQModManager.Services;
using AoQModManager.Shared;
using BepInEx.Bootstrap;
using Mono.Cecil;

namespace AoQModManager.Registry
{
    internal sealed class Inventory : IInventory
    {
        private List<InstalledMod> mods = new List<InstalledMod>();
        public IReadOnlyList<InstalledMod> Mods => mods;
        public int Revision { get; private set; }
        public event Action Changed;

        /// Legacy registry "private" ids (kept on InstalledMod.Private for compatibility, never shown), applied on every rebuild.
        internal Func<string, bool> IsPrivate = _ => false;

        public InstalledMod FindByGuid(string guid)
        {
            if (guid == null) return null;
            // a loaded copy wins over a disabled duplicate
            return mods.FirstOrDefault(m => m.Loaded && string.Equals(m.Guid, guid, StringComparison.OrdinalIgnoreCase))
                ?? mods.FirstOrDefault(m => string.Equals(m.Guid, guid, StringComparison.OrdinalIgnoreCase));
        }

        public InstalledMod FindByRegistryId(string id)
        {
            if (id == null) return null;
            return mods.FirstOrDefault(m => string.Equals(m.RegistryId, id, StringComparison.OrdinalIgnoreCase))
                ?? FindByGuid(id);
        }

        public void Rebuild()
        {
            var list = new List<InstalledMod>();
            var seenLocations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string plugins = Engine.PluginsDir, disabled = Engine.DisabledDir, patchers = Engine.PatchersDir;

            foreach (var kv in Chainloader.PluginInfos)
            {
                var info = kv.Value;
                if (info?.Metadata == null) continue;
                var m = new InstalledMod
                {
                    Guid = info.Metadata.GUID, Name = info.Metadata.Name, Version = info.Metadata.Version?.ToString(),
                    Location = info.Location, Loaded = true, Instance = info.Instance,
                };
                m.Folder = TopFolder(plugins, info.Location);
                m.Disabled = false;
                m.IsManager = m.Guid == Plugin.PluginGuid;
                if (info.Location != null) seenLocations.Add(Path.GetFullPath(info.Location));
                list.Add(m);
            }

            ScanPlugins(plugins, false, list, seenLocations);
            ScanPlugins(disabled, true, list, seenLocations);
            ScanPatchers(patchers, list);

            foreach (var m in list)
            {
                InstallRecord rec = null;
                if (m.IsPatcher) rec = Engine.State.Installs.Values.FirstOrDefault(r => r.Files.Any(f => f.Root == Shared.PathPolicy.RootPatchers && m.Location != null && m.Location.Replace('\\', '/').EndsWith("/" + f.Path, StringComparison.OrdinalIgnoreCase)));
                else rec = Engine.State.FindByGuid(m.Guid);
                m.DeclaredVersion = m.Version;
                if (rec != null && !m.IsPatcher && !m.IsManager) m.Version = Compat.VersionByHash(FileSha(m), rec, null) ?? m.DeclaredVersion;
                if (rec != null) { m.RegistryId = rec.Id; m.Source = rec.Source; if (m.IsPatcher) { m.Guid = rec.Guid ?? rec.Id; m.Version = rec.Version ?? m.Version; m.Name = rec.Name ?? m.Name; } }
                try { m.Private = IsPrivate(m.RegistryId ?? m.Guid); } catch { }
            }

            mods = list.OrderBy(x => x.Name ?? x.Guid ?? "", StringComparer.OrdinalIgnoreCase).ToList();
            Revision++;
            var h = Changed;
            if (h != null) foreach (Action a in h.GetInvocationList()) { try { a(); } catch (Exception e) { Plugin.LogOnce("inv.changed:" + a.Method.Name, "inventory change handler threw: " + e); } }
        }

        // SHA-256 of a plugin DLL, cached until the file changes (size + write time). Plugin DLLs are small, and this
        // only runs on a rebuild / recompute, never per frame.
        private static readonly Dictionary<string, string[]> shaCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        internal static string FileSha(InstalledMod m)
        {
            if (m == null || m.Location == null) return null;
            try
            {
                var fi = new FileInfo(m.Location);
                if (!fi.Exists) return null;
                string stamp = fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
                if (shaCache.TryGetValue(m.Location, out var c) && c[0] == stamp) return c[1];
                string sha = Hash.TrySha256File(m.Location);
                if (sha != null) shaCache[m.Location] = new[] { stamp, sha };
                return sha;
            }
            catch { return null; }
        }

        private static string TopFolder(string root, string location)
        {
            string rel = location == null ? null : Engine.RelTo(root, location);
            if (rel == null) return "";
            int i = rel.IndexOf('/');
            return i < 0 ? "" : rel.Substring(0, i);
        }

        private static void ScanPlugins(string root, bool isDisabled, List<InstalledMod> list, HashSet<string> seen)
        {
            if (!Directory.Exists(root)) return;
            string[] dlls;
            try { dlls = Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories); } catch { return; }
            foreach (var dll in dlls)
            {
                string full = Path.GetFullPath(dll);
                if (seen.Contains(full)) continue;
                foreach (var p in ReadPlugins(full))
                {
                    list.Add(new InstalledMod
                    {
                        Guid = p[0], Name = p[1], Version = p[2], Location = full, Folder = TopFolder(root, full),
                        Loaded = false, Disabled = isDisabled, IsManager = p[0] == Plugin.PluginGuid,
                    });
                }
            }
        }

        private static void ScanPatchers(string root, List<InstalledMod> list)
        {
            if (!Directory.Exists(root)) return;
            string[] dlls;
            try { dlls = Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories); } catch { return; }
            foreach (var dll in dlls)
            {
                string ver = null;
                try { using (var a = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(dll)))) ver = a.Name.Version?.ToString(); } catch { }
                list.Add(new InstalledMod
                {
                    Name = Path.GetFileNameWithoutExtension(dll), Version = ver, Location = Path.GetFullPath(dll),
                    Folder = TopFolder(root, dll), IsPatcher = true, Loaded = true,
                });
            }
        }

        /// [guid, name, version] for every BepInPlugin attribute in the assembly (empty when it isn't a plugin).
        internal static List<string[]> ReadPlugins(string path)
        {
            var r = new List<string[]>();
            try
            {
                using (var asm = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(path))))
                {
                    foreach (var t in asm.MainModule.Types)
                    {
                        if (!t.HasCustomAttributes) continue;
                        foreach (var ca in t.CustomAttributes)
                        {
                            if (ca.AttributeType.FullName != "BepInEx.BepInPlugin" || ca.ConstructorArguments.Count < 3) continue;
                            r.Add(new[] { ca.ConstructorArguments[0].Value as string, ca.ConstructorArguments[1].Value as string, ca.ConstructorArguments[2].Value as string });
                        }
                    }
                }
            }
            catch (Exception e) { Plugin.LogOnce("inv.read:" + path, "could not read " + Path.GetFileName(path) + ": " + e.Message); }
            return r;
        }
    }
}
