// AoQ Mod Manager v2: Manage Mods operations (WP5, spec 5.4 and 10).
//
//  - Enable/disable by moving files between plugins/ and the disabled folder (Management.DisabledPluginsFolder,
//    default "disabledPlugins"); the manager itself can't be disabled.
//  - Folder-aware: a plugin alone in its own plugins/<Dir>/ moves as that folder and comes back to the same relative
//    path; a plugin sharing a folder with other plugins moves only its own files (DLL + pdb/mdb), keeping the
//    relative path. v1's flat disabled DLLs (disabledPlugins/X.dll) are listed and re-enabled to plugins/X.dll.
//  - Staged when the preloader shim + Updater core are installed (applied at the next launch, no locked files):
//    a "manage" transaction in AoQModManager/staging/<txid>/manifest.json (WP6's manifest format, Shared/StagingModel.cs,
//    applied by the Updater core).
//    Without the shim: v1's immediate File.Move, file by file (moving a folder that holds a loaded DLL fails on
//    Windows, renaming the files works), rolled back on the first failure, which is reported (never swallowed).
//  - Duplicate copies of a GUID (flat + folder) are flagged; Clean up moves the copies BepInEx did not load to
//    <disabled>/_duplicates/<time>/.
//  - Roll back last update: stages {"op":"rollback","txid":<newest backup/<txid>>} (needs the shim).
//  - Disabled-folder rename migration (setting changed live, or changed in the cfg while the game was off): moves
//    the contents of the previous folder only (v1 scanned every BepInEx subfolder, which would now include the
//    manager's data root).
//  - v1 cleanup: plugins/AoQModManager.dll with GUID aoq.modManager and version < 2 (not loaded: BepInEx loads the
//    highest version) moves to AoQModManager/backup/v1-<time>/ on the first v2 boot.
//
// Disk I/O happens only on natural boundaries (page shown, button clicked, Start), never per frame.
//
// Manage transaction (WP6 manifest schema 1, ops from Shared/StagingModel.cs):
//   { "schema": 1, "kind": "manage", "txid": "...", "created": "...Z", "state": "ready", "summary": "Disable X",
//     "ops": [ { "op": "move", "root": "plugins", "path": "X", "toRoot": "disabled", "to": "X" },          // folder
//              { "op": "move", "root": "plugins", "path": "Shared/X.dll", "toRoot": "disabled", "to": "Shared/X.dll" },
//              { "op": "rollback", "txid": "<backup txid>" } ] }
//   Paths are relative to the root with '/' separators; root "disabled" is resolved by the core from state.json's
//   disabledFolder (kept in sync with Management.DisabledPluginsFolder by WP6's plugin side).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using AoQModManager.Services;
using AoQModManager.Shared;
using BepInEx;
using BepInEx.Bootstrap;

namespace AoQModManager.Install
{
    internal sealed class PendingManageOp
    {
        internal string TxId;
        internal string Summary;
        internal string Dir;
        internal List<string> Paths = new List<string>();   // "<root>:<path>" of each move op
        internal bool Rollback;
    }

    internal static class ManageOps
    {
        internal const string DefaultDisabledFolder = "disabledPlugins";
        internal const string DataFolder = "AoQModManager";
        private static readonly string[] Reserved = { "plugins", "patchers", "config", "core", "cache", DataFolder, "aoq-test", "monomod", "scripts" };
        private static readonly string[] Sidecars = { ".pdb", ".dll.mdb", ".mdb", ".xml" };

        // ------------------------------------------------------------------ paths

        internal static string BepInExRoot => Paths.BepInExRootPath;
        internal static string PluginsDir => Paths.PluginPath;
        internal static string DataDir => Path.Combine(BepInExRoot, DataFolder);
        internal static string DisabledFolderName => ValidFolderName(Plugin.DisabledPluginsFolder?.Value, true) ?? DefaultDisabledFolder;
        internal static string DisabledDir => Path.Combine(BepInExRoot, DisabledFolderName);
        internal static string ShimPath => Path.Combine(Path.Combine(Paths.PatcherPluginPath, DataFolder), "AoQModManager.Preloader.dll");
        internal static string CorePath => Path.Combine(Path.Combine(DataDir, "bin"), "AoQModManager.Updater.dll");

        /// Staged moves need the preloader shim and the Updater core (spec 5.4).
        internal static bool ShimInstalled => SafeExists(ShimPath) && SafeExists(CorePath);

        private static bool SafeExists(string p) { try { return File.Exists(p); } catch { return false; } }

        /// A plain folder name under BepInEx/, or null. logInvalid: warn once.
        internal static string ValidFolderName(string name, bool logInvalid)
        {
            string n = name?.Trim();
            bool ok = !string.IsNullOrEmpty(n) && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && n.IndexOfAny(new[] { '/', '\\', ':' }) < 0 &&
                      n != "." && n != ".." && !Reserved.Any(r => string.Equals(r, n, StringComparison.OrdinalIgnoreCase));
            if (ok) return n;
            if (logInvalid && name != null) Plugin.LogOnce("badDisabledFolder:" + name, "Management.DisabledPluginsFolder '" + name + "' is not a plain folder name under BepInEx/ (or is reserved); using '" + DefaultDisabledFolder + "'");
            return null;
        }

        internal static string Rel(string root, string full)
        {
            string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string f = Path.GetFullPath(full);
            return f.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? f.Substring(r.Length) : null;
        }

        private static string Slash(string p) => p?.Replace('\\', '/');

        // ------------------------------------------------------------------ scan

        private static List<InstalledMod> mods = new List<InstalledMod>();
        private static float lastScan = -999f;
        private static string lastSignature;
        private static bool dirty = true;

        /// Bumped when a rescan finds a different set of mods or an op changed something.
        internal static int Revision { get; private set; }

        /// Session state of mods moved this session (immediate mode): key = Location at scan time -> note.
        private static readonly Dictionary<string, string> sessionNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal static void Invalidate() { dirty = true; }

        /// Current list (rescans if dirty or older than maxAgeSeconds). Natural boundaries only.
        internal static IReadOnlyList<InstalledMod> Mods(float maxAgeSeconds = 5f)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (dirty || now - lastScan > maxAgeSeconds) Rescan();
            return mods;
        }

        internal static void Rescan()
        {
            dirty = false;
            lastScan = UnityEngine.Time.realtimeSinceStartup;
            var list = new List<InstalledMod>();
            var loadedLocations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var kv in Chainloader.PluginInfos)
                {
                    var pi = kv.Value;
                    if (pi?.Metadata == null) continue;
                    string loc = pi.Location;
                    if (loc != null) loadedLocations.Add(Path.GetFullPath(loc));
                    // moved away this session (immediate disable): the copy in the disabled folder represents it
                    if (loc != null && !File.Exists(loc) && pi.Metadata.GUID != Plugin.PluginGuid) continue;
                    list.Add(new InstalledMod
                    {
                        Guid = pi.Metadata.GUID,
                        Name = pi.Metadata.Name,
                        Version = pi.Metadata.Version?.ToString(),
                        Location = loc,
                        Folder = FolderOf(PluginsDir, loc),
                        Loaded = true,
                        IsManager = pi.Metadata.GUID == Plugin.PluginGuid,
                        Instance = pi.Instance,
                    });
                }
            }
            catch (Exception e) { Plugin.LogOnce("scan:loaded", "Manage: reading the loaded plugins failed: " + e.Message); }

            // plugins/ copies BepInEx did not load (duplicates, failed loads, staged-but-not-restarted enables)
            foreach (var dll in Dlls(PluginsDir))
            {
                if (loadedLocations.Contains(Path.GetFullPath(dll))) continue;
                foreach (var p in PluginPeek.Read(dll))
                {
                    list.Add(new InstalledMod
                    {
                        Guid = p.Guid, Name = p.Name ?? Path.GetFileNameWithoutExtension(dll), Version = p.Version, Location = dll,
                        Folder = FolderOf(PluginsDir, dll), Loaded = false, IsManager = p.Guid == Plugin.PluginGuid,
                    });
                }
            }

            // the disabled folder: plugins read with Cecil; flat DLLs without a readable plugin are listed by file name (v1)
            string dis = DisabledDir;
            foreach (var dll in Dlls(dis))
            {
                var infos = PluginPeek.Read(dll);
                string folder = FolderOf(dis, dll);
                if (infos.Count == 0)
                {
                    if (folder.Length > 0) continue;   // a library inside a disabled plugin's folder
                    list.Add(new InstalledMod { Name = Path.GetFileNameWithoutExtension(dll), Location = dll, Folder = "", Disabled = true });
                    continue;
                }
                foreach (var p in infos)
                    list.Add(new InstalledMod
                    {
                        Guid = p.Guid, Name = p.Name ?? Path.GetFileNameWithoutExtension(dll), Version = p.Version, Location = dll,
                        Folder = folder, Disabled = true, IsManager = p.Guid == Plugin.PluginGuid,
                    });
            }

            // enrich from the WP6 inventory when present (registry id, source, private flag)
            var inv = ServiceHub.Inventory;
            if (inv != null)
            {
                try
                {
                    foreach (var m in list)
                    {
                        if (m.Guid == null) continue;
                        var x = inv.FindByGuid(m.Guid);
                        if (x == null) continue;
                        m.RegistryId = x.RegistryId; m.Source = x.Source; m.Private = x.Private;
                    }
                }
                catch (Exception e) { Plugin.LogOnce("scan:inv", "Manage: inventory lookup failed: " + e.Message); }
            }

            list.Sort((a, b) =>
            {
                if (a.IsManager != b.IsManager) return a.IsManager ? -1 : 1;   // the manager's own page first (v1)
                int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Location, b.Location, StringComparison.OrdinalIgnoreCase);
            });
            string sig = string.Join("|", list.Select(m => m.Guid + "@" + m.Location + "@" + m.Version + "@" + m.Loaded + m.Disabled).ToArray()) + "#" + PendingSignature();
            mods = list;
            if (sig != lastSignature) { lastSignature = sig; Revision++; }
        }

        private static string FolderOf(string root, string dll)
        {
            if (dll == null) return "";
            string rel = Rel(root, dll);
            if (rel == null) return "";
            string dir = Path.GetDirectoryName(rel);
            return string.IsNullOrEmpty(dir) ? "" : Slash(dir);
        }

        private static IEnumerable<string> Dlls(string root)
        {
            string[] files;
            try { files = Directory.Exists(root) ? Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories) : new string[0]; }
            catch (Exception e) { Plugin.LogOnce("scan:" + root, "Manage: can't list " + root + ": " + e.Message); files = new string[0]; }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// Other plugin copies of the same GUID (flat + folder etc.).
        internal static List<InstalledMod> DuplicatesOf(InstalledMod m)
        {
            var r = new List<InstalledMod>();
            if (m?.Guid == null) return r;
            foreach (var x in mods) if (x != m && x.Guid == m.Guid && !x.Disabled) r.Add(x);
            return r;
        }

        internal static string SessionNote(InstalledMod m) => m?.Location != null && sessionNotes.TryGetValue(Path.GetFullPath(m.Location), out var n) ? n : null;

        // ------------------------------------------------------------------ move units

        private sealed class MoveSet
        {
            internal readonly List<KeyValuePair<string, string>> Files = new List<KeyValuePair<string, string>>();   // abs from -> abs to
            internal string CleanupDir;   // folder moves: the source folder (deleted when empty; staged as one move op)
            internal string FromRoot, ToRoot, FromName, ToName, ToSubdir;
            internal string What;
        }

        /// True when m lives in a top-level folder (plugins/<Dir>/ or disabled/<Dir>/) that holds no other plugin, i.e. the
        /// whole folder belongs to m (the same test Plan uses). False for flat installs and shared folders.
        internal static bool AloneInFolder(InstalledMod m)
        {
            if (m?.Location == null || string.IsNullOrEmpty(m.Folder)) return false;
            string root = m.Disabled ? DisabledDir : PluginsDir;
            string rel = Rel(root, m.Location);
            if (rel == null) return false;
            string[] parts = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return false;
            string topDir = Path.Combine(root, parts[0]);
            foreach (var dll in Dlls(topDir))
            {
                if (string.Equals(Path.GetFullPath(dll), Path.GetFullPath(m.Location), StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var p in PluginPeek.Read(dll)) if (p.Guid != m.Guid) return false;
            }
            return true;
        }

        /// The files that move for m: its whole folder when it is alone in a top-level folder, else its own files.
        private static MoveSet Plan(InstalledMod m, string fromRoot, string toRoot, string toSubdir = null)
        {
            string rel = Rel(fromRoot, m.Location);
            if (rel == null) throw new InvalidOperationException(m.Name + " is not under " + fromRoot);
            string[] parts = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            string target = toSubdir != null ? Path.Combine(toRoot, toSubdir) : toRoot;
            var set = new MoveSet { FromRoot = fromRoot, ToRoot = toRoot, ToSubdir = toSubdir,
                FromName = SameDir(fromRoot, PluginsDir) ? "plugins" : "disabled", ToName = SameDir(toRoot, PluginsDir) ? "plugins" : "disabled" };
            bool alone = false;
            string topDir = null;
            if (parts.Length > 1)
            {
                topDir = Path.Combine(fromRoot, parts[0]);
                alone = true;
                foreach (var dll in Dlls(topDir))
                {
                    if (string.Equals(Path.GetFullPath(dll), Path.GetFullPath(m.Location), StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var p in PluginPeek.Read(dll)) if (p.Guid != m.Guid) { alone = false; break; }
                    if (!alone) break;
                }
            }
            if (alone)
            {
                foreach (var f in Directory.GetFiles(topDir, "*", SearchOption.AllDirectories))
                    set.Files.Add(new KeyValuePair<string, string>(f, Path.Combine(target, Rel(fromRoot, f))));
                set.CleanupDir = topDir;
                set.What = "folder " + parts[0];
            }
            else
            {
                string dir = Path.GetDirectoryName(m.Location);
                string baseName = Path.GetFileNameWithoutExtension(m.Location);
                set.Files.Add(new KeyValuePair<string, string>(m.Location, Path.Combine(target, rel)));
                foreach (var ext in Sidecars)
                {
                    string side = Path.Combine(dir, baseName + ext);
                    if (ext == ".dll.mdb") side = m.Location + ".mdb";
                    if (File.Exists(side)) set.Files.Add(new KeyValuePair<string, string>(side, Path.Combine(target, Rel(fromRoot, side))));
                }
                set.What = Slash(rel);
            }
            foreach (var kv in set.Files)
                if (File.Exists(kv.Value)) throw new IOException(Slash(Rel(BepInExRoot, kv.Value) ?? kv.Value) + " already exists (remove it first)");
            return set;
        }

        // ------------------------------------------------------------------ operations

        internal static OpResult Disable(InstalledMod m)
        {
            if (m == null) return OpResult.Failure("nothing selected");
            if (m.IsManager && m.Loaded) return OpResult.Failure("The Mod Manager can't disable itself");
            if (m.Disabled) return OpResult.Failure(m.Name + " is already disabled");
            return Run("Disable " + m.Name, () => Plan(m, PluginsDir, DisabledDir), m, "disabled: unloads after a restart");
        }

        internal static OpResult Enable(InstalledMod m)
        {
            if (m == null) return OpResult.Failure("nothing selected");
            if (!m.Disabled) return OpResult.Failure(m.Name + " is already enabled");
            return Run("Enable " + m.Name, () => Plan(m, DisabledDir, PluginsDir), m, "enabled: loads after a restart");
        }

        /// Moves a copy BepInEx did not load out of plugins/ (duplicate GUID cleanup).
        internal static OpResult CleanupCopy(InstalledMod copy)
        {
            if (copy == null || copy.Loaded || copy.Disabled) return OpResult.Failure("only copies that are not loaded can be cleaned up");
            string sub = Path.Combine("_duplicates", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
            return Run("Clean up duplicate " + copy.Name + " (" + Slash(Rel(PluginsDir, copy.Location)) + ")",
                       () => Plan(copy, PluginsDir, DisabledDir, sub), copy, "moved to " + DisabledFolderName + "/_duplicates");
        }

        private static OpResult Run(string summary, Func<MoveSet> plan, InstalledMod m, string note)
        {
            MoveSet set;
            try { set = plan(); }
            catch (Exception e) { return Fail(summary, e.Message); }
            if (set.Files.Count == 0) return Fail(summary, "no files found");
            dirty = true;
            if (ShimInstalled)
            {
                try
                {
                    string tx = Stage(summary, StagedOps(set));
                    Plugin.Log.LogInfo("Manage: staged " + summary + " (" + set.What + ", " + set.Files.Count + " file(s)) as " + tx + ", applied at the next launch");
                    Revision++;
                    return OpResult.Success(summary + ": applied when the game restarts", tx);
                }
                catch (Exception e) { return Fail(summary, "staging failed: " + e.Message); }
            }
            // immediate v1-style move, file by file, rolled back on the first failure
            var done = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (var kv in set.Files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(kv.Value));
                    File.Move(kv.Key, kv.Value);
                    done.Add(kv);
                }
            }
            catch (Exception e)
            {
                string undo = "";
                for (int i = done.Count - 1; i >= 0; i--)
                {
                    try { File.Move(done[i].Value, done[i].Key); }
                    catch (Exception u) { undo = " (and moving back " + Path.GetFileName(done[i].Value) + " failed: " + u.Message + ")"; }
                }
                return Fail(summary, e.Message + undo);
            }
            if (set.CleanupDir != null) DeleteEmptyDirs(set.CleanupDir);
            DeleteEmptyParents(set.Files[0].Key);
            foreach (var kv in set.Files) if (kv.Key.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) sessionNotes[Path.GetFullPath(kv.Value)] = note;
            Plugin.Log.LogInfo("Manage: " + summary + ": moved " + set.What + " (" + set.Files.Count + " file(s)) to " + Slash(Rel(BepInExRoot, Path.GetDirectoryName(set.Files[0].Value))));
            Revision++;
            return new OpResult { Ok = true, Message = summary + ": done, takes effect after a restart", NeedsRestart = true };
        }

        private static OpResult Fail(string summary, string why)
        {
            Plugin.Log.LogWarning("Manage: " + summary + " failed: " + why);
            return OpResult.Failure(summary + " failed: " + why);
        }

        private static bool SameDir(string a, string b)
            => string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                             Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

        /// WP6 "move" ops: one per folder unit, else one per file.
        private static List<object> StagedOps(MoveSet set)
        {
            var ops = new List<object>();
            string prefix = set.ToSubdir != null ? Slash(set.ToSubdir).TrimEnd('/') + "/" : "";
            if (set.CleanupDir != null)
            {
                string rel = Slash(Rel(set.FromRoot, set.CleanupDir));
                ops.Add(MoveOp(set.FromName, rel, set.ToName, prefix + rel));
            }
            else
                foreach (var kv in set.Files)
                {
                    string rel = Slash(Rel(set.FromRoot, kv.Key));
                    ops.Add(MoveOp(set.FromName, rel, set.ToName, prefix + rel));
                }
            return ops;
        }

        private static Dictionary<string, object> MoveOp(string root, string path, string toRoot, string to) => new Dictionary<string, object>
        {
            { "op", "move" }, { "root", root }, { "path", path }, { "toRoot", toRoot }, { "to", to },
        };

        private static void DeleteEmptyDirs(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (var d in Directory.GetDirectories(dir)) DeleteEmptyDirs(d);
                if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
            }
            catch (Exception e) { Plugin.LogOnce("rmdir:" + dir, "Manage: couldn't remove empty folder " + dir + ": " + e.Message); }
        }

        private static void DeleteEmptyParents(string file)
        {
            try
            {
                string root = Path.GetFullPath(PluginsDir).TrimEnd(Path.DirectorySeparatorChar);
                string droot = Path.GetFullPath(DisabledDir).TrimEnd(Path.DirectorySeparatorChar);
                string d = Path.GetDirectoryName(Path.GetFullPath(file));
                while (d != null && !string.Equals(d, root, StringComparison.OrdinalIgnoreCase) && !string.Equals(d, droot, StringComparison.OrdinalIgnoreCase) &&
                       (Rel(PluginsDir, d) != null || Rel(DisabledDir, d) != null) && Directory.Exists(d) && Directory.GetFileSystemEntries(d).Length == 0)
                {
                    Directory.Delete(d);
                    d = Path.GetDirectoryName(d);
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ staging (manage transactions)

        internal static string NewTxId()
        {
            var b = new byte[2];
            new System.Random().NextBytes(b);
            return DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + b[0].ToString("x2") + b[1].ToString("x2");
        }

        private static string Stage(string summary, List<object> ops)
        {
            string staging = Path.Combine(DataDir, "staging");
            string tx, dir;
            do { tx = NewTxId(); dir = Path.Combine(staging, tx); } while (Directory.Exists(dir));
            Directory.CreateDirectory(dir);
            var man = new Dictionary<string, object>
            {
                { "schema", 1L }, { "kind", "manage" }, { "txid", tx },
                { "created", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) },
                { "state", "ready" }, { "summary", summary }, { "ops", ops },
            };
            string tmp = Path.Combine(dir, "manifest.json.tmp");
            File.WriteAllText(tmp, Json.Write(man, "  "));
            File.Move(tmp, Path.Combine(dir, "manifest.json"));   // a transaction exists only once its manifest exists
            return tx;
        }

        /// Ready manage transactions waiting for the next launch.
        internal static List<PendingManageOp> Pending()
        {
            var r = new List<PendingManageOp>();
            string staging = Path.Combine(DataDir, "staging");
            try
            {
                if (!Directory.Exists(staging)) return r;
                foreach (var dir in Directory.GetDirectories(staging))
                {
                    string mf = Path.Combine(dir, "manifest.json");
                    if (!File.Exists(mf)) continue;
                    var o = Json.ParseObject(File.ReadAllText(mf));
                    if (o == null || Json.GetString(o, "kind") != "manage" || Json.GetString(o, "state") != "ready") continue;
                    var p = new PendingManageOp { TxId = Json.GetString(o, "txid", Path.GetFileName(dir)), Summary = Json.GetString(o, "summary", "?"), Dir = dir };
                    foreach (var op in Json.GetArray(o, "ops") ?? new List<object>())
                    {
                        var d = op as Dictionary<string, object>;
                        if (Json.GetString(d, "op") == "rollback") p.Rollback = true;
                        string path = Json.GetString(d, "path");
                        if (path != null) p.Paths.Add((Json.GetString(d, "root") ?? "") + ":" + path);
                    }
                    r.Add(p);
                }
            }
            catch (Exception e) { Plugin.LogOnce("pending:" + e.Message, "Manage: reading staged operations failed: " + e.Message); }
            r.Sort((a, b) => string.CompareOrdinal(a.TxId, b.TxId));
            return r;
        }

        private static string PendingSignature()
        {
            try
            {
                string staging = Path.Combine(DataDir, "staging");
                return Directory.Exists(staging) ? string.Join(",", Directory.GetDirectories(staging).Select(Path.GetFileName).ToArray()) : "";
            }
            catch { return ""; }
        }

        /// The pending manage op that moves m's DLL (or its folder), or null.
        internal static PendingManageOp PendingFor(InstalledMod m, List<PendingManageOp> pending)
        {
            if (m?.Location == null || pending == null) return null;
            string rel = Rel(PluginsDir, m.Location), root = "plugins";
            if (rel == null) { rel = Rel(DisabledDir, m.Location); root = "disabled"; }
            if (rel == null) return null;
            string key = root + ":" + Slash(rel);
            foreach (var p in pending)
                foreach (var path in p.Paths)
                    if (string.Equals(path, key, StringComparison.OrdinalIgnoreCase) || key.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        internal static OpResult CancelPending(PendingManageOp p)
        {
            if (p == null) return OpResult.Failure("nothing to cancel");
            try
            {
                string mf = Path.Combine(p.Dir, "manifest.json");
                if (File.Exists(mf)) File.Delete(mf);   // without its manifest the transaction no longer exists
                Directory.Delete(p.Dir, true);
                dirty = true; Revision++;
                Plugin.Log.LogInfo("Manage: cancelled staged " + p.TxId + " (" + p.Summary + ")");
                return OpResult.Success("Cancelled: " + p.Summary);
            }
            catch (Exception e) { return Fail("Cancel " + p.Summary, e.Message); }
        }

        /// Newest backup/<txid> folder (the last applied transaction), or null.
        internal static string LastBackupTx()
        {
            try
            {
                string b = Path.Combine(DataDir, "backup");
                if (!Directory.Exists(b)) return null;
                var names = Directory.GetDirectories(b).Select(Path.GetFileName).Where(n => n.Length >= 15 && char.IsDigit(n[0])).ToList();
                names.Sort(StringComparer.Ordinal);
                return names.Count > 0 ? names[names.Count - 1] : null;
            }
            catch { return null; }
        }

        internal static OpResult RollbackLast()
        {
            string tx = LastBackupTx();
            if (tx == null) return OpResult.Failure("There is no update to roll back");
            if (!ShimInstalled) return OpResult.Failure("Roll back needs the updater (it is installed on the next restart)");
            try
            {
                string staged = Stage("Roll back update " + tx, new List<object> { new Dictionary<string, object> { { "op", "rollback" }, { "txid", tx } } });
                dirty = true; Revision++;
                Plugin.Log.LogInfo("Manage: staged roll back of " + tx + " as " + staged);
                return OpResult.Success("Roll back of " + tx + " is applied when the game restarts", staged);
            }
            catch (Exception e) { return Fail("Roll back " + tx, e.Message); }
        }

        // ------------------------------------------------------------------ disabled folder rename migration

        private static string currentDisabled;

        /// Start: migrate from the folder recorded last session (setting edited while the game was off), then follow
        /// live changes of the setting.
        internal static void InitDisabledFolder()
        {
            currentDisabled = DisabledFolderName;
            string recorded = ReadRecordedFolder();
            if (recorded != null && !string.Equals(recorded, currentDisabled, StringComparison.OrdinalIgnoreCase)) MigrateDisabledFolder(recorded, currentDisabled);
            WriteRecordedFolder(currentDisabled);
            if (Plugin.DisabledPluginsFolder != null) Plugin.DisabledPluginsFolder.SettingChanged += (_, __) => OnDisabledFolderChanged();
        }

        private static void OnDisabledFolderChanged()
        {
            try
            {
                string now = DisabledFolderName;
                if (currentDisabled != null && !string.Equals(now, currentDisabled, StringComparison.OrdinalIgnoreCase)) MigrateDisabledFolder(currentDisabled, now);
                currentDisabled = now;
                WriteRecordedFolder(now);
                dirty = true; Revision++;
            }
            catch (Exception e) { Plugin.LogOnce("migrate:" + e.Message, "Manage: disabled folder migration failed: " + e.Message); }
        }

        /// Moves everything from BepInEx/<from> to BepInEx/<to> (file by file, existing targets are kept and reported),
        /// then removes <from> if it is empty. Only the previous disabled folder is touched.
        internal static int MigrateDisabledFolder(string from, string to)
        {
            if (ValidFolderName(from, false) == null || ValidFolderName(to, false) == null) return 0;
            string src = Path.Combine(BepInExRoot, from), dst = Path.Combine(BepInExRoot, to);
            if (!Directory.Exists(src)) return 0;
            int moved = 0, kept = 0;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(dst, Rel(src, f));
                try
                {
                    if (File.Exists(target)) { kept++; continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Move(f, target);
                    moved++;
                }
                catch (Exception e) { kept++; Plugin.Log.LogWarning("Manage: migrating " + f + " failed: " + e.Message); }
            }
            DeleteEmptyDirs(src);
            Plugin.Log.LogInfo("Manage: disabled folder renamed '" + from + "' -> '" + to + "': moved " + moved + " file(s)" + (kept > 0 ? ", " + kept + " left in place (already present or failed)" : ""));
            return moved;
        }

        private static string StateFile => Path.Combine(DataDir, "manage.json");

        private static string ReadRecordedFolder()
        {
            try { return File.Exists(StateFile) ? Json.GetString(Json.ParseObject(File.ReadAllText(StateFile)), "disabledFolder") : null; }
            catch { return null; }
        }

        private static void WriteRecordedFolder(string name)
        {
            try
            {
                if (ReadRecordedFolder() == name) return;
                Directory.CreateDirectory(DataDir);
                string tmp = StateFile + ".tmp";
                File.WriteAllText(tmp, Json.Write(new Dictionary<string, object> { { "schema", 1L }, { "disabledFolder", name } }, "  "));
                if (File.Exists(StateFile)) File.Delete(StateFile);
                File.Move(tmp, StateFile);
            }
            catch (Exception e) { Plugin.LogOnce("manage.json", "Manage: can't write " + StateFile + ": " + e.Message); }
        }

        // ------------------------------------------------------------------ v1 cleanup (spec 10)

        /// plugins/AoQModManager.dll (v1, not loaded because v2 wins) -> AoQModManager/backup/v1-<time>/.
        internal static void CleanupV1()
        {
            try
            {
                string v1 = Path.Combine(PluginsDir, "AoQModManager.dll");
                if (!File.Exists(v1)) return;
                string own = typeof(ManageOps).Assembly.Location;
                if (!string.IsNullOrEmpty(own) && string.Equals(Path.GetFullPath(own), Path.GetFullPath(v1), StringComparison.OrdinalIgnoreCase)) return;
                var infos = PluginPeek.Read(v1);
                var mm = infos.FirstOrDefault(p => p.Guid == Plugin.PluginGuid);
                if (mm == null) { Plugin.LogOnce("v1:other", "plugins/AoQModManager.dll is not the Mod Manager; left alone"); return; }
                if (!SemVer.TryParseLoose(mm.Version, out var ver) || ver.Major >= 2)
                {
                    Plugin.LogOnce("v1:newer", "plugins/AoQModManager.dll is Mod Manager " + mm.Version + " (not v1): left in place, flagged as a duplicate in Changes");
                    return;
                }
                string dir = Path.Combine(Path.Combine(DataDir, "backup"), "v1-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(dir);
                File.Move(v1, Path.Combine(dir, "AoQModManager.dll"));
                Plugin.Log.LogInfo("Moved the old Mod Manager " + mm.Version + " (plugins/AoQModManager.dll) to " + Slash(Rel(BepInExRoot, dir)) + "/");
                dirty = true;
            }
            catch (Exception e) { Plugin.LogOnce("v1:fail", "Moving the old Mod Manager v1 DLL aside failed (it is not loaded, harmless): " + e.Message); }
        }
    }

    /// Reads [BepInPlugin] attributes with Mono.Cecil (already loaded by BepInEx; reached by reflection so this
    /// project needs no Cecil reference). The DLL is read into memory first: nothing is loaded or locked.
    internal static class PluginPeek
    {
        internal sealed class Info { internal string Guid, Name, Version; }

        private struct CacheKey { internal DateTime Mtime; internal long Length; }
        private static readonly Dictionary<string, KeyValuePair<CacheKey, List<Info>>> cache = new Dictionary<string, KeyValuePair<CacheKey, List<Info>>>(StringComparer.OrdinalIgnoreCase);
        private static MethodInfo readAssembly;
        private static bool resolved, unavailable;

        internal static List<Info> Read(string path)
        {
            var empty = new List<Info>();
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return empty;
                var key = new CacheKey { Mtime = fi.LastWriteTimeUtc, Length = fi.Length };
                if (cache.TryGetValue(path, out var c) && c.Key.Mtime == key.Mtime && c.Key.Length == key.Length) return c.Value;
                var r = ReadCore(path);
                cache[path] = new KeyValuePair<CacheKey, List<Info>>(key, r);
                return r;
            }
            catch (Exception e) { Plugin.LogOnce("peek:" + path, "Can't read plugin info of " + path + ": " + e.Message); return empty; }
        }

        private static List<Info> ReadCore(string path)
        {
            var r = new List<Info>();
            if (!Resolve()) return r;
            object ad = null;
            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                {
                    ad = readAssembly.Invoke(null, new object[] { ms });
                    var module = Prop(ad, "MainModule");
                    foreach (var td in (IEnumerable)Prop(module, "Types"))
                    {
                        foreach (var ca in (IEnumerable)Prop(td, "CustomAttributes"))
                        {
                            var at = Prop(ca, "AttributeType");
                            if ((string)Prop(at, "FullName") != "BepInEx.BepInPlugin") continue;
                            var args = (IList)Prop(ca, "ConstructorArguments");
                            if (args == null || args.Count < 3) continue;
                            r.Add(new Info { Guid = Prop(args[0], "Value") as string, Name = Prop(args[1], "Value") as string, Version = Prop(args[2], "Value") as string });
                        }
                    }
                }
            }
            catch (TargetInvocationException e) when (e.InnerException is BadImageFormatException) { }   // native DLL
            finally { (ad as IDisposable)?.Dispose(); }
            return r;
        }

        private static object Prop(object o, string name) => o?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(o, null);

        private static bool Resolve()
        {
            if (resolved) return !unavailable;
            resolved = true;
            try
            {
                var cecil = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Mono.Cecil");
                var t = cecil?.GetType("Mono.Cecil.AssemblyDefinition");
                readAssembly = t?.GetMethod("ReadAssembly", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Stream) }, null);
            }
            catch { readAssembly = null; }
            unavailable = readAssembly == null;
            if (unavailable) Plugin.LogOnce("cecil", "Mono.Cecil not found: disabled mods are listed by file name only");
            return !unavailable;
        }
    }
}
