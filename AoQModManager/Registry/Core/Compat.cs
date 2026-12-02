// AoQ Mod Manager v2: game build detection rules and release compatibility (WP6, spec 6.5). Unity-free.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using AoQModManager.Shared;

namespace AoQModManager.Registry
{
    internal sealed class GameBuildInfo
    {
        internal string Id, Label;
        internal bool Known;           // matched by assembly hash (false = feature fallback, "untested")
        internal string AssemblySha256;
        public override string ToString() => Id + (Known ? "" : " (untested)");
    }

    internal static class Compat
    {
        internal const string Platform = "pcvr";
        internal const string DevUnknown = "pcvr-dev-unknown", PublicUnknown = "pcvr-unknown";

        /// '*' = any run of characters, '?' = one; case-insensitive.
        internal static bool Glob(string pattern, string value)
        {
            if (pattern == null || value == null) return false;
            if (pattern == "*") return true;
            string re = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(value, re, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal static bool GamesMatch(IList<string> games, string buildId)
        {
            if (games == null || games.Count == 0) return true;
            foreach (var g in games) if (Glob(g, buildId)) return true;
            return false;
        }

        /// Assembly hash first (gameBuilds tables of every source, priority order), then the feature fallback.
        internal static GameBuildInfo Detect(IEnumerable<GameBuildDef> builds, string asmSha256, Func<string, bool> hasType)
        {
            if (asmSha256 != null && builds != null)
                foreach (var b in builds)
                    if ((b.Platform ?? Platform) == Platform && b.AssemblySha256.Contains(asmSha256.ToLowerInvariant()))
                        return new GameBuildInfo { Id = b.Id, Label = b.Label ?? b.Id, Known = true, AssemblySha256 = asmSha256 };
            bool dev = false;
            try { dev = hasType != null && hasType("PlayerMovement"); } catch { }
            return dev
                ? new GameBuildInfo { Id = DevUnknown, Label = "Dev build (unknown)", AssemblySha256 = asmSha256 }
                : new GameBuildInfo { Id = PublicUnknown, Label = "Unknown game build", AssemblySha256 = asmSha256 };
        }

        internal static bool ChannelOk(RegRelease r, bool beta) => beta || !r.IsBeta;

        internal static bool IsCompatible(RegRelease r, string buildId)
        {
            var p = r.For(Platform);
            return p != null && GamesMatch(p.Games, buildId);
        }

        /// requires.manager / requires.bepinex. Returns null when OK, else the reason.
        internal static string RequirementsProblem(RegRelease r, SemVer manager, SemVer bepinex)
        {
            if (r.RequiresManager != null && manager != null && SemVerRange.TryParse(r.RequiresManager, out var mr) && !mr.IsSatisfiedBy(manager, true))
                return "needs AoQ Mod Manager " + r.RequiresManager;
            if (r.RequiresBepInEx != null && bepinex != null && SemVerRange.TryParse(r.RequiresBepInEx, out var br) && !br.IsSatisfiedBy(bepinex, true))
                return "needs BepInEx " + r.RequiresBepInEx;
            return null;
        }

        /// Newest release with a pcvr platform, allowed by the channel and (optionally) compatible with buildId,
        /// satisfying range (null = any).
        internal static RegRelease Pick(RegMod m, string buildId, bool beta, bool requireCompatible, SemVerRange range = null)
        {
            if (m == null) return null;
            foreach (var r in m.Releases)    // newest first
            {
                if (r.For(Platform) == null || !ChannelOk(r, beta)) continue;
                if (requireCompatible && !IsCompatible(r, buildId)) continue;
                if (range != null && !range.IsSatisfiedBy(r.V, beta)) continue;
                return r;
            }
            return null;
        }

        /// The version an installed plugin file really is, told by its SHA-256 instead of the version number the DLL
        /// declares (authors forget to bump it: a "1.1.0" release whose DLL still says 1.0.0 would be offered as an
        /// update forever). First the install record (the file is still the one this manager installed), then any
        /// release of the list whose plugin file has the same hash (a manual install of a listed file). Null when the
        /// hash is unknown: the caller falls back to the declared version. Zip artifacts cannot be matched (the list
        /// only has the zip's hash); those are covered by the install record.
        internal static string VersionByHash(string fileSha256, InstallRecord rec, RegMod mod)
        {
            if (string.IsNullOrEmpty(fileSha256)) return null;
            if (rec != null && !string.IsNullOrEmpty(rec.Version))
                foreach (var f in rec.Files) if (f != null && Hash.HexEquals(f.Sha256, fileSha256)) return rec.Version;
            if (mod != null)
                foreach (var r in mod.Releases)    // newest first
                {
                    var p = r.For(Platform);
                    if (p == null) continue;
                    foreach (var a in p.Artifacts)
                        if (!a.IsZip && (a.Kind == ArtifactKinds.Plugin || a.Kind == ArtifactKinds.Manager) && Hash.HexEquals(a.Sha256, fileSha256)) return r.Version;
                }
            return null;
        }

        internal static RegRelease Find(RegMod m, string version)
        {
            if (m == null || version == null) return null;
            SemVer.TryParse(version, out var v);
            foreach (var r in m.Releases) if (r.Version == version || (v != null && r.V.Equals(v))) return r;
            return null;
        }
    }
}
