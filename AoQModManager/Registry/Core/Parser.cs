// AoQ Mod Manager v2: registry.json parser + validation (WP6, spec 6.1/6.2). Unity-free.
// A broken mod/release/artifact is skipped with a warning (the rest of the list stays usable); a broken top level or
// a higher schema major fails the whole source. Unknown fields are ignored.
using System;
using System.Collections.Generic;
using AoQModManager.Shared;

namespace AoQModManager.Registry
{
    internal sealed class ParseResult
    {
        internal RegistryDoc Doc;
        internal string Error;
        internal bool NeedsNewerManager;
        internal bool Ok => Doc != null && Error == null;
    }

    internal static class Parser
    {
        internal const int KnownSchema = 1;

        internal static ParseResult Parse(string json, string sourceUrl)
        {
            var res = new ParseResult();
            Dictionary<string, object> root;
            try { root = Json.ParseObject(json); }
            catch (Exception e) { res.Error = "not valid JSON: " + e.Message; return res; }
            if (root == null) { res.Error = "not a JSON object"; return res; }

            var schemaObj = Json.Get(root, "schema");
            if (!(schemaObj is long schema)) { res.Error = "missing or non-integer 'schema'"; return res; }
            if (schema > KnownSchema) { res.NeedsNewerManager = true; res.Error = "this list needs a newer Mod Manager (schema " + schema + ")"; return res; }
            if (schema < 1) { res.Error = "bad schema " + schema; return res; }

            var doc = new RegistryDoc
            {
                Schema = (int)schema, SourceUrl = sourceUrl,
                Id = RichText.Plain(Json.GetString(root, "id"), 40), Name = RichText.Plain(Json.GetString(root, "name"), RichText.NameMax),
                Homepage = Json.GetString(root, "homepage"), Updated = Json.GetString(root, "updated"),
            };
            if (string.IsNullOrEmpty(doc.Id)) { res.Error = "missing source 'id'"; return res; }
            if (string.IsNullOrEmpty(doc.Name)) doc.Name = doc.Id;
            if (doc.Homepage != null && UrlPolicy.Check(doc.Homepage) != null) doc.Homepage = null;
            var svc = Json.GetObject(root, "services");
            if (svc != null)
            {
                doc.DownloadTemplate = ServiceUrls.Resolve(Json.GetString(svc, "download"), sourceUrl, true, out string dw);
                if (dw != null) doc.Warnings.Add("services.download ignored: " + dw);
                doc.TelemetryUrl = ServiceUrls.Resolve(Json.GetString(svc, "telemetry"), sourceUrl, false, out string tw);
                if (tw != null) doc.Warnings.Add("services.telemetry ignored: " + tw);
            }

            foreach (var o in Json.GetArray(root, "gameBuilds") ?? new List<object>())
            {
                var g = o as Dictionary<string, object>;
                string id = Json.GetString(g, "id");
                if (string.IsNullOrEmpty(id)) { doc.Warnings.Add("game build without id skipped"); continue; }
                var gb = new GameBuildDef { Id = id, Platform = Json.GetString(g, "platform", "pcvr"), Label = RichText.Plain(Json.GetString(g, "label", id), 60) };
                var match = Json.GetObject(g, "match");
                foreach (var s in Json.GetStrings(match, "assemblySha256") ?? new List<string>()) if (Hash.IsSha256Hex(s)) gb.AssemblySha256.Add(s.ToLowerInvariant());
                gb.HasType.AddRange(Json.GetStrings(match, "hasType") ?? new List<string>());
                gb.LacksType.AddRange(Json.GetStrings(match, "lacksType") ?? new List<string>());
                foreach (var s in Json.GetStrings(match, "libil2cppSha256") ?? new List<string>()) if (Hash.IsSha256Hex(s)) gb.LibIl2cppSha256.Add(s.ToLowerInvariant());
                doc.GameBuilds.Add(gb);
            }

            var mods = Json.GetArray(root, "mods");
            if (mods == null) { res.Error = "missing 'mods' array"; return res; }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in mods)
            {
                var m = ParseMod(o as Dictionary<string, object>, doc.Warnings);
                if (m == null) continue;
                if (!seen.Add(m.Id)) { doc.Warnings.Add("duplicate mod id " + m.Id + " skipped"); continue; }
                doc.Mods.Add(m);
            }
            res.Doc = doc;
            return res;
        }

        private static RegMod ParseMod(Dictionary<string, object> d, List<string> warn)
        {
            if (d == null) { warn.Add("mod entry is not an object"); return null; }
            string id = Json.GetString(d, "id");
            if (string.IsNullOrEmpty(id) || id.Length > 128 || id.IndexOfAny(new[] { '/', '\\', ' ', '<', '>', '"' }) >= 0) { warn.Add("mod with a bad id skipped: " + id); return null; }
            var m = new RegMod
            {
                Id = id,
                Name = RichText.Plain(Json.GetString(d, "name", id), RichText.NameMax),
                Summary = RichText.Sanitize(Json.GetString(d, "summary", ""), RichText.SummaryMax),
                Description = RichText.Sanitize(Json.GetString(d, "description"), RichText.DescriptionMax),
                Private = Json.GetBool(d, "private"),
            };
            if (string.IsNullOrEmpty(m.Name)) m.Name = id;
            foreach (var a in Json.GetStrings(d, "authors") ?? new List<string>()) { var p = RichText.Plain(a, 40); if (!string.IsNullOrEmpty(p)) m.Authors.Add(p); }
            foreach (var t in Json.GetStrings(d, "tags") ?? new List<string>()) { var p = RichText.Plain(t, 24); if (!string.IsNullOrEmpty(p) && m.Tags.Count < 16) m.Tags.Add(p.ToLowerInvariant()); }
            var links = Json.GetObject(d, "links");
            if (links != null) foreach (var kv in links) if (kv.Value is string u && UrlPolicy.Check(u) == null) m.Links[kv.Key] = u;
            m.Icon = ParseImage(Json.GetObject(d, "icon"));
            foreach (var o in Json.GetArray(d, "images") ?? new List<object>()) { var im = ParseImage(o as Dictionary<string, object>); if (im != null && m.Images.Count < 12) m.Images.Add(im); }
            var dep = Json.GetObject(d, "deprecated");
            if (dep != null) { m.DeprecatedMessage = RichText.Sanitize(Json.GetString(dep, "message", "deprecated"), 300); m.ReplacedBy = Json.GetString(dep, "replacedBy"); }

            foreach (var o in Json.GetArray(d, "releases") ?? new List<object>())
            {
                var r = ParseRelease(o as Dictionary<string, object>, id, warn);
                if (r != null) m.Releases.Add(r);
            }
            if (m.Releases.Count == 0) { warn.Add("mod " + id + " has no valid release, skipped"); return null; }
            m.Releases.Sort((a, b) => SemVer.Compare(b.V, a.V));    // newest first regardless of the file's order
            return m;
        }

        private static RegImage ParseImage(Dictionary<string, object> d)
        {
            if (d == null) return null;
            string url = Json.GetString(d, "url");
            if (url == null || UrlPolicy.Check(url) != null) return null;
            string sha = Json.GetString(d, "sha256");
            return new RegImage { Url = url, Caption = RichText.Plain(Json.GetString(d, "caption"), 120), Sha256 = Hash.IsSha256Hex(sha) ? sha.ToLowerInvariant() : null };
        }

        private static RegRelease ParseRelease(Dictionary<string, object> d, string modId, List<string> warn)
        {
            if (d == null) return null;
            string ver = Json.GetString(d, "version");
            if (!SemVer.TryParse(ver, out var v)) { warn.Add(modId + ": release with a bad version '" + ver + "' skipped"); return null; }
            var r = new RegRelease
            {
                Version = v.ToString(), V = v, Date = Json.GetString(d, "date"), Channel = Json.GetString(d, "channel", "stable"),
                Changelog = RichText.Sanitize(Json.GetString(d, "changelog"), RichText.ChangelogMax),
            };
            var req = Json.GetObject(d, "requires");
            if (req != null)
            {
                r.RequiresManager = Json.GetString(req, "manager");
                r.RequiresBepInEx = Json.GetString(req, "bepinex");
                if (r.RequiresManager != null && !SemVerRange.TryParse(r.RequiresManager, out _)) { warn.Add(modId + " " + r.Version + ": bad requires.manager, release skipped"); return null; }
                if (r.RequiresBepInEx != null && !SemVerRange.TryParse(r.RequiresBepInEx, out _)) r.RequiresBepInEx = null;
            }
            var plats = Json.GetObject(d, "platforms");
            if (plats != null)
                foreach (var kv in plats)
                {
                    string why;
                    var p = ParsePlatform(kv.Value as Dictionary<string, object>, kv.Key, out why);
                    if (p != null) r.Platforms[kv.Key] = p;
                    else warn.Add(modId + " " + r.Version + " (" + kv.Key + "): " + why);
                }
            if (r.Platforms.Count == 0) { warn.Add(modId + " " + r.Version + ": no valid platform, skipped"); return null; }
            return r;
        }

        private static PlatformRelease ParsePlatform(Dictionary<string, object> d, string platform, out string why)
        {
            why = null;
            if (d == null) { why = "not an object"; return null; }
            var p = new PlatformRelease { InstallDir = Json.GetString(d, "installDir") };
            if (p.InstallDir != null && !PathPolicy.IsSafeDirName(p.InstallDir, out why)) { why = "bad installDir: " + why; return null; }
            var games = Json.GetStrings(d, "games");
            if (games == null || games.Count == 0) p.Games.Add("*"); else p.Games.AddRange(games);
            foreach (var o in Json.GetArray(d, "dependencies") ?? new List<object>())
            {
                var dd = o as Dictionary<string, object>;
                string id = Json.GetString(dd, "id");
                string range = Json.GetString(dd, "version", "*");
                if (string.IsNullOrEmpty(id) || !SemVerRange.TryParse(range, out _)) { why = "bad dependency " + id; return null; }
                p.Dependencies.Add(new RegDependency { Id = id, Version = range, Optional = Json.GetBool(dd, "optional") });
            }
            foreach (var o in Json.GetArray(d, "conflicts") ?? new List<object>())
            {
                var dd = o as Dictionary<string, object>;
                string id = Json.GetString(dd, "id");
                string range = Json.GetString(dd, "version");
                if (string.IsNullOrEmpty(id) || (range != null && !SemVerRange.TryParse(range, out _))) { why = "bad conflict " + id; return null; }
                p.Conflicts.Add(new RegConflict { Id = id, Version = range });
            }
            var arts = Json.GetArray(d, "artifacts");
            if (arts == null || arts.Count == 0) { why = "no artifacts"; return null; }
            foreach (var o in arts)
            {
                var a = ParseArtifact(o as Dictionary<string, object>, platform, out why);
                if (a == null) return null;
                a.Index = p.Artifacts.Count;
                p.Artifacts.Add(a);
            }
            return p;
        }

        private static RegArtifact ParseArtifact(Dictionary<string, object> d, string platform, out string why)
        {
            why = null;
            if (d == null) { why = "artifact is not an object"; return null; }
            var a = new RegArtifact
            {
                Kind = Json.GetString(d, "kind"), Url = Json.GetString(d, "url"), Sha256 = Json.GetString(d, "sha256"),
                Size = Json.GetLong(d, "size"), Format = Json.GetString(d, "format", "file"), Path = Json.GetString(d, "path"),
                Strip = Json.GetString(d, "strip"), InstallMode = Json.GetString(d, "installMode", "auto"),
                Instructions = RichText.Sanitize(Json.GetString(d, "instructions"), 2000),
            };
            if (!ArtifactKinds.Known(a.Kind)) { why = "unknown artifact kind '" + a.Kind + "'"; return null; }
            if (ArtifactKinds.PlatformOf(a.Kind) != platform) { why = "artifact kind " + a.Kind + " under platform " + platform; return null; }
            if (a.Kind == ArtifactKinds.QuestModloader) a.InstallMode = "manual";
            if (a.IsManual) return a;   // manual artifacts are shown with their instructions, never downloaded
            if (a.Format != "file" && a.Format != "zip") { why = "unknown format '" + a.Format + "'"; return null; }
            string ue = UrlPolicy.Check(a.Url);
            if (ue != null) { why = ue; return null; }
            if (!Hash.IsSha256Hex(a.Sha256)) { why = "artifact without a valid sha256"; return null; }
            a.Sha256 = a.Sha256.ToLowerInvariant();
            if (a.Size < 0 || a.Size > PathPolicy.MaxDownloadBytes) { why = "artifact size out of range"; return null; }
            if (!a.IsZip)
            {
                string root = a.Kind == ArtifactKinds.Patcher ? PathPolicy.RootPatchers : PathPolicy.RootPlugins;
                if (string.IsNullOrEmpty(a.Path)) a.Path = FileNameOf(a.Url);
                if (PathPolicy.CheckTarget(root, a.Path, out why) == null) return null;
            }
            return a;
        }

        internal static string FileNameOf(string url)
        {
            try { return System.IO.Path.GetFileName(new Uri(url).AbsolutePath); } catch { return null; }
        }
    }
}
