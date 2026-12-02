// WP6: registry parser, merge + pins, compat (globs, build matching, channels), UrlPolicy, rich-text sanitiser.
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Registry;
using AoQModManager.Shared;

namespace MMUnit
{
    internal static class Reg
    {
        internal const string ShaA = "1111111111111111111111111111111111111111111111111111111111111111";
        internal const string ShaB = "2222222222222222222222222222222222222222222222222222222222222222";
        internal const string AsmPub = "b12863dbf5e73d620f85bec147c465b41462238aa927b277a3c796d2a8ae46b0";

        internal static string Art(string url, string sha = ShaA, string kind = "plugin", string extra = "")
            => "{\"kind\":\"" + kind + "\",\"format\":\"file\",\"url\":\"" + url + "\",\"sha256\":\"" + sha + "\",\"size\":10" + extra + "}";

        internal static string Rel(string ver, string games = "[\"*\"]", string deps = "[]", string channel = "stable", string requires = "{}", string art = null, string conflicts = "[]")
            => "{\"version\":\"" + ver + "\",\"channel\":\"" + channel + "\",\"requires\":" + requires + ",\"platforms\":{\"pcvr\":{\"games\":" + games +
               ",\"dependencies\":" + deps + ",\"conflicts\":" + conflicts + ",\"artifacts\":[" + (art ?? Art("https://x.example/" + ver + "/Mod.dll")) + "]}}}";

        internal static string Mod(string id, params string[] releases)
            => "{\"id\":\"" + id + "\",\"name\":\"" + id + " name\",\"summary\":\"s\",\"authors\":[\"T\"],\"releases\":[" + string.Join(",", releases) + "]}";

        internal static string Doc(string id, params string[] mods)
            => "{\"schema\":1,\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"updated\":\"2026-11-07T00:00:00Z\",\"gameBuilds\":[" +
               "{\"id\":\"pcvr-public-0.5.0\",\"platform\":\"pcvr\",\"label\":\"Public 0.5.0\",\"match\":{\"assemblySha256\":[\"" + AsmPub + "\"]}}]," +
               "\"mods\":[" + string.Join(",", mods) + "]}";

        internal static RegistryDoc Parse(string json, string url = "https://a.example/registry.json")
        {
            var r = Parser.Parse(json, url);
            Assert.True(r.Ok, "parse: " + r.Error);
            return r.Doc;
        }

        internal static Catalog Cat(params RegistryDoc[] docs)
            => Catalog.Merge(docs.Select((d, i) => new SourceDoc { Url = d.SourceUrl, Priority = i, Doc = d }));
    }

    internal static class RegistryTests
    {
        [Test] static void ParsesSpecShapeAndSortsReleases()
        {
            var d = Reg.Parse(Reg.Doc("treyo", Reg.Mod("a.mod", Reg.Rel("1.0.0"), Reg.Rel("1.2.0"), Reg.Rel("1.1.0"))));
            Assert.Equal("treyo", d.Id);
            Assert.Equal(1, d.GameBuilds.Count);
            var m = d.Mods.Single();
            Assert.Equal(new[] { "1.2.0", "1.1.0", "1.0.0" }, m.Releases.Select(r => r.Version).ToArray());
            var a = m.Releases[0].For("pcvr").Artifacts[0];
            Assert.Equal("Mod.dll", a.Path, "file path derived from the URL");
            Assert.Equal(10L, a.Size);
        }

        [Test] static void SchemaTooNewNeedsNewerManager()
        {
            var r = Parser.Parse("{\"schema\":2,\"id\":\"x\",\"mods\":[]}", "https://a.example/r.json");
            Assert.False(r.Ok);
            Assert.True(r.NeedsNewerManager);
            Assert.False(Parser.Parse("{\"id\":\"x\",\"mods\":[]}", "u").Ok, "missing schema");
            Assert.False(Parser.Parse("{\"schema\":1,\"id\":\"x\"}", "u").Ok, "missing mods");
            Assert.False(Parser.Parse("not json", "u").Ok, "garbage");
        }

        [Test] static void BadEntriesAreSkippedNotFatal()
        {
            var d = Reg.Parse(Reg.Doc("s",
                Reg.Mod("http.mod", Reg.Rel("1.0.0", art: Reg.Art("http://x.example/Mod.dll"))),
                Reg.Mod("badhash.mod", Reg.Rel("1.0.0", art: Reg.Art("https://x.example/Mod.dll", "abc"))),
                Reg.Mod("badver.mod", Reg.Rel("one")),
                Reg.Mod("evil.mod", Reg.Rel("1.0.0", art: Reg.Art("https://x.example/Mod.dll", extra: ",\"path\":\"../../evil.dll\""))),
                Reg.Mod("ok.mod", Reg.Rel("1.0.0")),
                Reg.Mod("ok.mod", Reg.Rel("2.0.0"))));
            Assert.Equal(new[] { "ok.mod" }, d.Mods.Select(m => m.Id).ToArray());
            Assert.Equal("1.0.0", d.Mods[0].Releases[0].Version, "first duplicate wins");
            Assert.True(d.Warnings.Any(w => w.Contains("https")), "http artifact warning: " + string.Join(";", d.Warnings.ToArray()));
            Assert.True(d.Warnings.Any(w => w.Contains("duplicate")));
        }

        [Test] static void QuestOnlyAndManualArtifacts()
        {
            string quest = "{\"version\":\"1.0.0\",\"platforms\":{\"quest\":{\"games\":[\"quest-0.5.0\"],\"artifacts\":[{\"kind\":\"quest-mod\",\"format\":\"file\",\"path\":\"libx.so\",\"url\":\"https://e.example/libx.so\",\"sha256\":\"" + Reg.ShaA + "\",\"size\":1}]}}}";
            string manual = "{\"version\":\"1.0.0\",\"platforms\":{\"pcvr\":{\"artifacts\":[{\"kind\":\"plugin\",\"installMode\":\"manual\",\"instructions\":\"<sprite=1>copy it\"}]}}}";
            var d = Reg.Parse(Reg.Doc("s", Reg.Mod("q", quest), Reg.Mod("m", manual)));
            Assert.Null(d.Mods.First(m => m.Id == "q").Releases[0].For("pcvr"));
            var ma = d.Mods.First(m => m.Id == "m").Releases[0].For("pcvr").Artifacts[0];
            Assert.True(ma.IsManual);
            Assert.Equal("copy it", ma.Instructions, "sprite tag stripped");
        }

        [Test] static void RichTextSanitizer()
        {
            Assert.Equal("<b>bold</b> <color=#ff0000>red</color> x", RichText.Sanitize("<b>bold</b> <color=#ff0000>red</color> <sprite=3>x", 0));
            Assert.Equal("<size=90%>a</size>b", RichText.Sanitize("<size=90%>a</size><size=300%>b", 0));
            Assert.Equal("link", RichText.Sanitize("<link=\"https://evil\">link</link>", 0));
            Assert.Equal("ax<b>c", RichText.Sanitize("a<x<b>c", 0), "stray brackets");
            Assert.Equal(160, RichText.Sanitize(new string('x', 500), RichText.SummaryMax).Length);
            Assert.Equal("Name", RichText.Plain("<b>Name</b>\n", 80));
        }

        [Test] static void MergeOffersAndChoosePinned()
        {
            var a = Reg.Parse(Reg.Doc("treyo", Reg.Mod("m", Reg.Rel("1.0.0")), Reg.Mod("onlya", Reg.Rel("1.0.0"))), "https://a.example/r.json");
            var b = Reg.Parse(Reg.Doc("homelab", Reg.Mod("m", Reg.Rel("2.1.0")), Reg.Mod("onlyb", Reg.Rel("1.0.0"))), "https://b.example/r.json");
            var c = Reg.Cat(a, b);
            Assert.Equal(3, c.Mods.Count);
            var m = c.Find("M");
            Assert.Equal(2, m.Offers.Count);
            Assert.Equal("treyo", Catalog.Choose(m, null, null).Source.Name, "manual install: highest priority");
            Assert.Equal("homelab", Catalog.Choose(m, "https://b.example/r.json", null).Source.Name, "install source");
            Assert.Equal("treyo", Catalog.Choose(m, "https://b.example/r.json", "https://a.example/r.json").Source.Name, "pin beats install source");
            Assert.Null(Catalog.Choose(m, "https://gone.example/r.json", null), "never switches silently");
            Assert.Equal(1, Catalog.Others(m, m.Primary).Count);
            Assert.Equal(1, c.GameBuilds.Count, "same build id merged once");
        }

        [Test] static void CompatGlobsBuildsChannels()
        {
            Assert.True(Compat.Glob("pcvr-*", "pcvr-dev-0.5.0h"));
            Assert.True(Compat.Glob("*", "anything"));
            Assert.False(Compat.Glob("pcvr-public-0.5.0", "pcvr-dev-0.5.0h"));
            Assert.True(Compat.Glob("PCVR-dev-?.5.0h", "pcvr-dev-0.5.0h"));
            var d = Reg.Parse(Reg.Doc("s", Reg.Mod("m", Reg.Rel("1.0.0", "[\"pcvr-public-0.5.0\"]"), Reg.Rel("1.1.0-beta.1", channel: "beta"), Reg.Rel("1.0.5", channel: "beta"))));
            var b = Compat.Detect(d.GameBuilds, Reg.AsmPub.ToUpperInvariant(), _ => false);
            Assert.Equal("pcvr-public-0.5.0", b.Id); Assert.True(b.Known);
            Assert.Equal(Compat.DevUnknown, Compat.Detect(d.GameBuilds, Reg.ShaB, t => t == "PlayerMovement").Id);
            Assert.Equal(Compat.PublicUnknown, Compat.Detect(d.GameBuilds, null, _ => false).Id);
            var m = d.Mods[0];
            Assert.Equal("1.0.0", Compat.Pick(m, "pcvr-public-0.5.0", false, true).Version, "stable only");
            Assert.Equal("1.1.0-beta.1", Compat.Pick(m, "pcvr-public-0.5.0", true, true).Version, "beta channel");
            Assert.Null(Compat.Pick(m, "pcvr-dev-0.5.0h", false, true), "incompatible stable");
            Assert.Equal("1.0.0", Compat.Pick(m, "pcvr-dev-0.5.0h", false, false).Version, "incompatible allowed");
        }

        [Test] static void InstalledVersionByHash()
        {
            // 1.1.0's DLL still declares 1.0.0: the hash says which release the file is
            var m = Reg.Parse(Reg.Doc("a", Reg.Mod("x.mod",
                Reg.Rel("1.0.0", art: Reg.Art("https://x.example/1.0.0/Mod.dll", Reg.ShaA)),
                Reg.Rel("1.1.0", art: Reg.Art("https://x.example/1.1.0/Mod.dll", Reg.ShaB))))).Mods[0];
            Assert.Equal("1.1.0", Compat.VersionByHash(Reg.ShaB, null, m), "listed file, manual install");
            Assert.Equal("1.0.0", Compat.VersionByHash(Reg.ShaA.ToUpperInvariant(), null, m), "hex case");
            string other = new string('3', 64);
            Assert.Null(Compat.VersionByHash(other, null, m), "unknown file: declared version is used");
            Assert.Null(Compat.VersionByHash(null, null, m));
            Assert.Null(Compat.VersionByHash(Reg.ShaA, null, null));
            // the install record wins (zip installs: the list only knows the zip's hash), but only while the file is unchanged
            var rec = new InstallRecord { Id = "x.mod", Version = "2.0.0" };
            rec.Files.Add(new FileRecord { Root = "mod:x.mod", Path = "Mod.dll", Sha256 = other });
            Assert.Equal("2.0.0", Compat.VersionByHash(other, rec, m), "install record");
            Assert.Equal("1.1.0", Compat.VersionByHash(Reg.ShaB, rec, m), "file replaced by hand with a listed one");
            Assert.Null(Compat.VersionByHash(new string('4', 64), rec, m), "file replaced by hand with an unknown one");
            // zip and non-plugin artifacts are never matched against the DLL
            var z = Reg.Parse(Reg.Doc("a", Reg.Mod("z.mod", Reg.Rel("1.0.0", art: Reg.Art("https://x.example/z.zip", Reg.ShaA).Replace("\"format\":\"file\"", "\"format\":\"zip\""))))).Mods[0];
            Assert.Null(Compat.VersionByHash(Reg.ShaA, null, z), "zip hash is not a file hash");
        }

        [Test] static void UrlPolicyRules()
        {
            UrlPolicy.AllowLoopbackHttp = false;
            Assert.Null(UrlPolicy.Check("https://aoqmods.treyo.dev/registry.json"));
            Assert.True(UrlPolicy.Check("http://aoqmods.treyo.dev/registry.json").Contains("https"));
            Assert.NotNull(UrlPolicy.Check("ftp://x.example/a"));
            Assert.NotNull(UrlPolicy.Check("https://user:pw@x.example/a"), "userinfo");
            Assert.NotNull(UrlPolicy.Check("https://1.2.3.4/a"), "ip literal");
            Assert.NotNull(UrlPolicy.Check("https://[::1]/a"), "ipv6 literal");
            Assert.NotNull(UrlPolicy.Check("http://127.0.0.1:18700/r.json"), "loopback http off");
            Assert.NotNull(UrlPolicy.Check("file:///etc/passwd"));
            Assert.NotNull(UrlPolicy.Check("https://x.example/a b"));
            Assert.NotNull(UrlPolicy.Check(""));
            UrlPolicy.AllowLoopbackHttp = true;
            try
            {
                Assert.Null(UrlPolicy.Check("http://127.0.0.1:18704/registry.json"));
                Assert.Null(UrlPolicy.Check("http://localhost:18704/x"));
                Assert.Null(UrlPolicy.Check("http://[::1]:18704/x"));
                Assert.NotNull(UrlPolicy.Check("http://10.0.0.1:18704/x"), "only loopback");
                Assert.NotNull(UrlPolicy.Check("http://example.com/x"));
            }
            finally { UrlPolicy.AllowLoopbackHttp = false; }
            Assert.NotNull(UrlPolicy.CheckRedirect("https://a.example/x", "http://a.example/y", out _), "https -> http redirect");
            Assert.Null(UrlPolicy.CheckRedirect("https://a.example/x", "/y", out string next));
            Assert.Equal("https://a.example/y", next);
        }

        private static string WithServices(string doc, string services) => doc.Replace("\"updated\":", "\"services\":" + services + ",\"updated\":");

        [Test] static void ServicesParsedSameHostOnly()
        {
            string doc = Reg.Doc("s", Reg.Mod("m", Reg.Rel("1.0.0")));
            var d = Reg.Parse(doc);
            Assert.Null(d.DownloadTemplate, "no services: no counter");
            Assert.Null(d.TelemetryUrl, "no services: no stats");

            d = Reg.Parse(WithServices(doc, "{\"download\":\"/dl/{id}/{version}/{platform}/{n}?r={reason}\",\"telemetry\":\"/telemetry\"}"), "https://aoqmods.treyo.dev/registry.json");
            Assert.Equal("https://aoqmods.treyo.dev/dl/{id}/{version}/{platform}/{n}?r={reason}", d.DownloadTemplate);
            Assert.Equal("https://aoqmods.treyo.dev/telemetry", d.TelemetryUrl);
            Assert.Equal(0, d.Warnings.Count);

            // a mirror of that list (other host) and absolute URLs elsewhere: ignored with a warning
            d = Reg.Parse(WithServices(doc, "{\"download\":\"https://aoqmods.treyo.dev/dl/{id}/{version}\",\"telemetry\":\"https://aoqmods.treyo.dev/telemetry\"}"), "https://homelab.example/registry.json");
            Assert.Null(d.DownloadTemplate, "other host");
            Assert.Null(d.TelemetryUrl, "other host");
            Assert.Equal(2, d.Warnings.Count);
            d = Reg.Parse(WithServices(doc, "{\"download\":\"https://aoqmods.treyo.dev/dl/{id}/{version}\"}"), "https://aoqmods.treyo.dev/registry.json");
            Assert.Equal("https://aoqmods.treyo.dev/dl/{id}/{version}", d.DownloadTemplate, "absolute, same host");

            foreach (var bad in new[] { "{\"telemetry\":\"http://aoqmods.treyo.dev/telemetry\"}", "{\"telemetry\":\"//evil.example/t\"}",
                                        "{\"download\":\"/dl/{id}\"}", "{\"download\":\"/dl/{id}/{version}/{steamid}\"}", "{\"telemetry\":\"/t/{id}\"}",
                                        "{\"telemetry\":\"https://aoqmods.treyo.dev:8443/t\"}" })
            {
                d = Reg.Parse(WithServices(doc, bad), "https://aoqmods.treyo.dev/registry.json");
                Assert.True(d.DownloadTemplate == null && d.TelemetryUrl == null, bad);
                Assert.Equal(1, d.Warnings.Count, bad);
            }
            Assert.True(Reg.Parse(WithServices(doc, "\"x\"")).Mods.Count == 1, "a non-object services block is ignored");
        }

        [Test] static void ServicesDownloadUrlAndArtifactIndex()
        {
            Assert.Equal("https://m.example/dl/treyo.fly/1.2.0-beta.1/pcvr/1?r=update",
                ServiceUrls.Download("https://m.example/dl/{id}/{version}/{platform}/{n}?r={reason}", "treyo.fly", "1.2.0-beta.1", "pcvr", 1, "update"));
            Assert.Equal("https://m.example/dl/a%2Fb/1.0.0", ServiceUrls.Download("https://m.example/dl/{id}/{version}", "a/b", "1.0.0", "pcvr", 0, "install"), "escaped");
            Assert.Null(ServiceUrls.Download(null, "a", "1", "pcvr", 0, "install"));
            var d = Reg.Parse(Reg.Doc("s", Reg.Mod("m", Reg.Rel("1.0.0", art: Reg.Art("https://x.example/a.dll") + "," + Reg.Art("https://x.example/b.png", kind: "asset")))));
            var arts = d.Mods[0].Releases[0].For("pcvr").Artifacts;
            Assert.Equal(0, arts[0].Index);
            Assert.Equal(1, arts[1].Index);
        }
    }
}
