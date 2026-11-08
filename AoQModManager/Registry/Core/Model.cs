// AoQ Mod Manager v2: registry document model (WP6, spec 6.2). Unity-free (compiled into the unit runner too).
// Clients ignore unknown fields; everything a source writes is data (sanitised text, URLs checked by UrlPolicy).
using System;
using System.Collections.Generic;
using AoQModManager.Shared;

namespace AoQModManager.Registry
{
    internal sealed class RegistryDoc
    {
        internal int Schema;
        internal string Id, Name, Homepage, Updated;
        internal string SourceUrl;
        /// "services" (optional server features of this source, resolved against SourceUrl, same host only, see
        /// ServiceUrls): the download-counter template ({id} {version} {platform} {n} {reason}) and the usage-stats
        /// endpoint. Null when the list has none (static hosting): downloads go straight to the artifact URL.
        internal string DownloadTemplate, TelemetryUrl;
        internal readonly List<GameBuildDef> GameBuilds = new List<GameBuildDef>();
        internal readonly List<RegMod> Mods = new List<RegMod>();
        internal readonly List<string> Warnings = new List<string>();
        internal string DisplayName => string.IsNullOrEmpty(Id) ? (Name ?? SourceUrl) : Id;
    }

    internal sealed class GameBuildDef
    {
        internal string Id, Platform, Label;
        internal readonly List<string> AssemblySha256 = new List<string>();
        internal readonly List<string> HasType = new List<string>();
        internal readonly List<string> LacksType = new List<string>();
        internal readonly List<string> LibIl2cppSha256 = new List<string>();
    }

    internal sealed class RegImage { internal string Url, Caption, Sha256; }

    internal sealed class RegMod
    {
        internal string Id, Name, Summary, Description;
        internal readonly List<string> Authors = new List<string>();
        internal readonly List<string> Tags = new List<string>();
        internal readonly Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal RegImage Icon;
        internal readonly List<RegImage> Images = new List<RegImage>();
        internal bool Private;
        internal string DeprecatedMessage, ReplacedBy;
        internal readonly List<RegRelease> Releases = new List<RegRelease>();   // newest first (sorted by the parser)
        internal string Link(string k) => Links.TryGetValue(k, out var v) ? v : null;
        public override string ToString() => Id + " (" + Releases.Count + " releases)";
    }

    internal sealed class RegRelease
    {
        internal string Version;
        internal SemVer V;
        internal string Date, Channel = "stable", Changelog;
        internal string RequiresManager, RequiresBepInEx;
        internal readonly Dictionary<string, PlatformRelease> Platforms = new Dictionary<string, PlatformRelease>(StringComparer.OrdinalIgnoreCase);
        internal bool IsBeta => string.Equals(Channel, "beta", StringComparison.OrdinalIgnoreCase) || (V != null && V.IsPrerelease);
        internal PlatformRelease For(string platform) => platform != null && Platforms.TryGetValue(platform, out var p) ? p : null;
        public override string ToString() => Version + (IsBeta ? " (beta)" : "");
    }

    internal sealed class PlatformRelease
    {
        internal readonly List<string> Games = new List<string>();
        internal readonly List<RegDependency> Dependencies = new List<RegDependency>();
        internal readonly List<RegConflict> Conflicts = new List<RegConflict>();
        internal string InstallDir;
        internal readonly List<RegArtifact> Artifacts = new List<RegArtifact>();
        internal long TotalSize { get { long n = 0; foreach (var a in Artifacts) n += Math.Max(0, a.Size); return n; } }
    }

    internal sealed class RegDependency { internal string Id, Version; internal bool Optional; public override string ToString() => Id + " " + (Version ?? "*"); }
    internal sealed class RegConflict { internal string Id, Version; }

    internal sealed class RegArtifact
    {
        internal string Kind, Url, Sha256, Format = "file", Path, Strip, InstallMode = "auto", Instructions;
        internal long Size;
        internal int Index;            // position in its platform release's artifacts[] (the /dl/ counter's {n})
        internal bool IsZip => string.Equals(Format, "zip", StringComparison.OrdinalIgnoreCase);
        internal bool IsManual => string.Equals(InstallMode, "manual", StringComparison.OrdinalIgnoreCase);
    }

    internal static class ArtifactKinds
    {
        internal const string Plugin = "plugin", Patcher = "patcher", Manager = "manager", Asset = "asset", QuestMod = "quest-mod", QuestModloader = "quest-modloader";
        internal static string PlatformOf(string kind) => kind == QuestMod || kind == QuestModloader ? "quest" : "pcvr";
        internal static bool Known(string kind) => kind == Plugin || kind == Patcher || kind == Manager || kind == Asset || kind == QuestMod || kind == QuestModloader;
    }
}
