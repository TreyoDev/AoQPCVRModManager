// WP6: dependency resolver (spec 6.7): deps, updates of too-old deps, disabled deps, missing, conflicts, cycles,
// manager requirement, incompatible builds, downgrade confirm.
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Registry;
using AoQModManager.Shared;

namespace MMUnit
{
    internal static class ResolverTests
    {
        private static ResolveContext Ctx(Catalog c, Dictionary<string, InstalledInfo> inst = null, string build = "pcvr-public-0.5.0", string mgr = "2.0.0")
            => new ResolveContext
            {
                Catalog = c, BuildId = build, ManagerVersion = SemVer.Parse(mgr),
                Installed = id => inst != null && inst.TryGetValue(id, out var i) ? i : null,
            };

        private static InstalledInfo I(string id, string v, bool disabled = false) => new InstalledInfo { Id = id, Version = SemVer.Parse(v), Disabled = disabled };

        private static Catalog Basic(string bDeps = "[{\"id\":\"a\",\"version\":\">=1.1\"}]")
            => Reg.Cat(Reg.Parse(Reg.Doc("s",
                Reg.Mod("a", Reg.Rel("1.1.0"), Reg.Rel("1.0.0")),
                Reg.Mod("b", Reg.Rel("1.0.0", deps: bDeps)))));

        [Test] static void InstallPullsTooOldDependencyUpdateFirst()
        {
            var plan = Resolver.Resolve(Ctx(Basic(), new Dictionary<string, InstalledInfo> { ["a"] = I("a", "1.0.0") }), "b", null, true);
            Assert.True(plan.Ok, string.Join(";", plan.Errors.ToArray()));
            Assert.Equal(new[] { "Update a 1.1.0 (installed 1.0.0)", "Install b 1.0.0" }, plan.Steps.Select(s => s.ToString()).ToArray());
            Assert.Equal("b", plan.Root.Id);
            Assert.Equal(20L, plan.TotalSize);
        }

        [Test] static void SatisfiedDependencySkippedDisabledEnabled()
        {
            var ok = Resolver.Resolve(Ctx(Basic(), new Dictionary<string, InstalledInfo> { ["a"] = I("a", "1.1.0") }), "b", null, true);
            Assert.Equal(1, ok.Steps.Count);
            var dis = Resolver.Resolve(Ctx(Basic(), new Dictionary<string, InstalledInfo> { ["a"] = I("a", "1.1.0", true) }), "b", null, true);
            Assert.True(dis.Ok);
            Assert.Equal(StepAction.Enable, dis.Steps[0].Action);
            Assert.True(dis.Confirms.Any(c => c.Contains("disabled")), "confirm says so");
            var disOld = Resolver.Resolve(Ctx(Basic(), new Dictionary<string, InstalledInfo> { ["a"] = I("a", "1.0.0", true) }), "b", null, true);
            Assert.True(disOld.Steps[0].AlsoEnable, "too old + disabled: update and enable");
        }

        [Test] static void MissingDependencyBlocksAndNamesIt()
        {
            var plan = Resolver.Resolve(Ctx(Basic("[{\"id\":\"nowhere.mod\",\"version\":\"*\"}]")), "b", null, true);
            Assert.False(plan.Ok);
            Assert.True(plan.Errors[0].Contains("nowhere.mod"), plan.Errors[0]);
            var opt = Resolver.Resolve(Ctx(Basic("[{\"id\":\"nowhere.mod\",\"optional\":true}]")), "b", null, true);
            Assert.True(opt.Ok, "optional missing is fine");
            Assert.False(Resolver.Resolve(Ctx(Basic()), "zzz", null, true).Ok);
        }

        [Test] static void CyclesAndConflictsBlock()
        {
            var cyc = Reg.Cat(Reg.Parse(Reg.Doc("s",
                Reg.Mod("x", Reg.Rel("1.0.0", deps: "[{\"id\":\"y\"}]")),
                Reg.Mod("y", Reg.Rel("1.0.0", deps: "[{\"id\":\"x\"}]")))));
            var p = Resolver.Resolve(Ctx(cyc), "x", null, true);
            Assert.False(p.Ok); Assert.True(p.Errors[0].Contains("cycle"), p.Errors[0]);
            var con = Reg.Cat(Reg.Parse(Reg.Doc("s", Reg.Mod("x", Reg.Rel("1.0.0", conflicts: "[{\"id\":\"old.thing\",\"version\":\"<2\"}]")))));
            Assert.False(Resolver.Resolve(Ctx(con, new Dictionary<string, InstalledInfo> { ["old.thing"] = I("old.thing", "1.5.0") }), "x", null, true).Ok);
            Assert.True(Resolver.Resolve(Ctx(con, new Dictionary<string, InstalledInfo> { ["old.thing"] = I("old.thing", "2.0.0") }), "x", null, true).Ok, "outside range");
            Assert.True(Resolver.Resolve(Ctx(con, new Dictionary<string, InstalledInfo> { ["old.thing"] = I("old.thing", "1.0.0", true) }), "x", null, true).Ok, "disabled");
        }

        [Test] static void ManagerRequirement()
        {
            var c = Reg.Cat(Reg.Parse(Reg.Doc("s", Reg.Mod("x", Reg.Rel("1.0.0", requires: "{\"manager\":\">=2.1.0\"}")))));
            var p = Resolver.Resolve(Ctx(c), "x", null, true);
            Assert.False(p.Ok); Assert.True(p.NeedsManagerUpdate);
            Assert.True(p.Errors[0].StartsWith("Update AoQ Mod Manager first"), p.Errors[0]);
            Assert.True(Resolver.Resolve(Ctx(c, mgr: "2.1.0"), "x", null, true).Ok);
        }

        [Test] static void IncompatibleAndDowngrade()
        {
            var c = Reg.Cat(Reg.Parse(Reg.Doc("s", Reg.Mod("x", Reg.Rel("1.3.0", "[\"pcvr-public-0.5.0\"]"), Reg.Rel("1.2.0", "[\"pcvr-*\"]")))));
            var dev = Resolver.Resolve(Ctx(c, build: "pcvr-dev-0.5.0h"), "x", null, false);
            Assert.True(dev.Ok); Assert.Equal("1.2.0", dev.Root.Release.Version, "newest compatible");
            var only = Reg.Cat(Reg.Parse(Reg.Doc("s", Reg.Mod("x", Reg.Rel("1.3.0", "[\"pcvr-public-0.5.0\"]")))));
            Assert.False(Resolver.Resolve(Ctx(only, build: "pcvr-dev-0.5.0h"), "x", null, false).Ok, "update skips incompatible");
            var conf = Resolver.Resolve(Ctx(only, build: "pcvr-dev-0.5.0h"), "x", null, true);
            Assert.True(conf.Ok); Assert.True(conf.Root.Incompatible);
            Assert.True(conf.Confirms[0].Contains("not marked"), conf.Confirms[0]);
            var down = Resolver.Resolve(Ctx(c, new Dictionary<string, InstalledInfo> { ["x"] = I("x", "1.3.0") }), "x", "1.2.0", true);
            Assert.True(down.Ok); Assert.Equal(StepAction.Downgrade, down.Root.Action);
            Assert.True(down.Confirms.Any(s => s == "Install x name 1.2.0 over 1.3.0?"), string.Join("|", down.Confirms.ToArray()));
            var same = Resolver.Resolve(Ctx(c, new Dictionary<string, InstalledInfo> { ["x"] = I("x", "1.3.0") }), "x", null, true);
            Assert.Equal(StepAction.Reinstall, same.Root.Action);
        }

        [Test] static void PinnedSourceUsedForDependencies()
        {
            var a = Reg.Parse(Reg.Doc("one", Reg.Mod("a", Reg.Rel("1.0.0")), Reg.Mod("b", Reg.Rel("1.0.0", deps: "[{\"id\":\"a\",\"version\":\">=1.1\"}]"))), "https://one.example/r.json");
            var b = Reg.Parse(Reg.Doc("two", Reg.Mod("a", Reg.Rel("1.1.0"))), "https://two.example/r.json");
            var ctx = Ctx(Reg.Cat(a, b));
            Assert.False(Resolver.Resolve(ctx, "b", null, true).Ok, "source one only has a 1.0.0");
            ctx.Pin = id => id == "a" ? "https://two.example/r.json" : null;
            var p = Resolver.Resolve(ctx, "b", null, true);
            Assert.True(p.Ok, string.Join(";", p.Errors.ToArray()));
            Assert.Equal("two", p.Steps[0].Offer.Source.Name);
        }
    }
}
