// AoQ Mod Manager v2: install path rules (WP6, spec 6.1 and 7.2). Shared by the plugin (staging), the Updater core
// (re-validation at apply time) and the unit tests. No UnityEngine/BepInEx references.
//
// Install targets are never free paths: an op names a ROOT (below) and a path relative to it. Relative paths are
// normalised to '/' separators and rejected when absolute, drive-lettered, containing "..", ":" or characters
// Windows can't store, or when the extension is not in the allowlist (.cfg only to the config root).
using System;
using System.Collections.Generic;
using System.IO;

namespace AoQModManager.Shared
{
    internal static class PathPolicy
    {
        internal static readonly string[] AllowedExtensions =
            { ".dll", ".png", ".jpg", ".json", ".txt", ".md", ".bundle", ".assetbundle", ".so" };

        internal const int MaxZipEntries = 256;
        internal const long MaxUnpackedBytes = 128L * 1024 * 1024;
        internal const long MaxDownloadBytes = 64L * 1024 * 1024;
        internal const long MaxRegistryBytes = 2L * 1024 * 1024;

        // ---- roots used in staging manifests ----
        internal const string RootPlugins = "plugins";      // BepInEx/plugins
        internal const string RootPatchers = "patchers";    // BepInEx/patchers
        internal const string RootConfig = "config";        // BepInEx/config (.cfg only, never overwrites)
        internal const string RootDisabled = "disabled";    // BepInEx/<DisabledPluginsFolder>
        internal const string RootManager = "manager";      // BepInEx/plugins/AoQModManager
        internal const string RootCore = "core";            // BepInEx/AoQModManager/bin
        internal const string RootModPrefix = "mod:";       // mod:<id> -> plugins/<installDir> or disabled/<installDir>

        internal const string ManagerDir = "AoQModManager";
        internal const string DataDir = "AoQModManager";    // BepInEx/AoQModManager (BepInEx never scans it)

        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// "a\\b/./c.dll" style input -> "a/b/c.dll"; null + error when unsafe. Trailing '/' (zip directory entries) is
        /// kept off the result; isDir tells the caller it was a directory entry.
        internal static string NormalizeRelative(string rel, out string error) => NormalizeRelative(rel, out error, out _);

        internal static string NormalizeRelative(string rel, out string error, out bool isDir)
        {
            error = null; isDir = false;
            if (string.IsNullOrEmpty(rel)) { error = "empty path"; return null; }
            string p = rel.Replace('\\', '/');
            if (p.StartsWith("/")) { error = "absolute path: " + rel; return null; }
            if (p.IndexOf(':') >= 0) { error = "drive letter or ':' in path: " + rel; return null; }
            if (p.EndsWith("/")) { isDir = true; p = p.TrimEnd('/'); if (p.Length == 0) { error = "empty path"; return null; } }
            var parts = p.Split('/');
            var outParts = new List<string>(parts.Length);
            foreach (var s in parts)
            {
                if (s.Length == 0) { error = "empty path segment: " + rel; return null; }
                if (s == ".") continue;
                if (s == "..") { error = "'..' in path: " + rel; return null; }
                foreach (char c in s)
                    if (c < 0x20 || c == '<' || c == '>' || c == '"' || c == '|' || c == '?' || c == '*')
                    { error = "invalid character in path: " + rel; return null; }
                if (s.EndsWith(".") || s.EndsWith(" ") || s.StartsWith(" ")) { error = "invalid file name: " + rel; return null; }
                string stem = s.IndexOf('.') >= 0 ? s.Substring(0, s.IndexOf('.')) : s;
                if (Reserved.Contains(stem)) { error = "reserved file name: " + rel; return null; }
                outParts.Add(s);
            }
            if (outParts.Count == 0) { error = "empty path"; return null; }
            return string.Join("/", outParts.ToArray());
        }

        /// A single folder name (installDir): no separators, otherwise the same rules.
        internal static bool IsSafeDirName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name)) { error = "empty folder name"; return false; }
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0) { error = "folder name with a separator: " + name; return false; }
            return NormalizeRelative(name, out error) != null;
        }

        internal static bool ExtensionAllowed(string rel, string root)
        {
            string ext = Path.GetExtension(rel ?? "").ToLowerInvariant();
            if (root == RootConfig) return ext == ".cfg";
            if (ext == ".cfg") return false;
            return Array.IndexOf(AllowedExtensions, ext) >= 0;
        }

        /// Full validation of a file target: normalised relative path + extension rule for its root.
        internal static string CheckTarget(string root, string rel, out string error)
        {
            string n = NormalizeRelative(rel, out error);
            if (n == null) return null;
            if (!ExtensionAllowed(n, root)) { error = "file type not allowed: " + n; return null; }
            return n;
        }

        /// rootAbs + rel, verified to stay inside rootAbs. Returns null + error otherwise.
        internal static string SafeCombine(string rootAbs, string rel, out string error)
        {
            string n = NormalizeRelative(rel, out error);
            if (n == null) return null;
            string full;
            try { full = Path.GetFullPath(Path.Combine(rootAbs, n.Replace('/', Path.DirectorySeparatorChar))); }
            catch (Exception e) { error = "bad path " + rel + ": " + e.Message; return null; }
            if (!IsInside(rootAbs, full)) { error = "path escapes its root: " + rel; return null; }
            return full;
        }

        internal static bool IsInside(string rootAbs, string fullPath)
        {
            try
            {
                string r = Path.GetFullPath(rootAbs).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
                string f = Path.GetFullPath(fullPath);
                return f.StartsWith(r, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// Zip entry -> path relative to the install root after removing the strip prefix. Returns null when the entry
        /// is outside the prefix (skipped) or a directory entry; sets error when it is inside but unsafe.
        internal static string MapZipEntry(string entryName, string strip, string root, out string error)
        {
            error = null;
            string e = (entryName ?? "").Replace('\\', '/');
            if (e.EndsWith("/")) return null;
            if (!string.IsNullOrEmpty(strip))
            {
                string s = strip.Replace('\\', '/');
                if (!s.EndsWith("/")) s += "/";
                if (!e.StartsWith(s, StringComparison.Ordinal)) return null;
                e = e.Substring(s.Length);
            }
            string n = NormalizeRelative(e, out error);
            if (n == null) return null;
            if (!ExtensionAllowed(n, root)) { error = "file type not allowed in zip: " + n; return null; }
            return n;
        }

        /// The folder for a root (null for mod:/unknown roots; the caller resolves mod:<id> itself).
        internal static string RootDir(string bepinexRoot, string root, string disabledFolder)
        {
            switch (root)
            {
                case RootPlugins: return Path.Combine(bepinexRoot, "plugins");
                case RootPatchers: return Path.Combine(bepinexRoot, "patchers");
                case RootConfig: return Path.Combine(bepinexRoot, "config");
                case RootDisabled: return Path.Combine(bepinexRoot, string.IsNullOrEmpty(disabledFolder) ? "disabledPlugins" : disabledFolder);
                case RootManager: return Path.Combine(Path.Combine(bepinexRoot, "plugins"), ManagerDir);
                case RootCore: return Path.Combine(Path.Combine(bepinexRoot, DataDir), "bin");
                default: return null;
            }
        }

        /// Patchers are Assembly.LoadFile'd before Initialize runs: an existing target there can only be renamed aside.
        internal static bool IsLoadedPatcherTarget(string bepinexRoot, string fullPath)
            => fullPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && IsInside(Path.Combine(bepinexRoot, "patchers"), fullPath);
    }
}
