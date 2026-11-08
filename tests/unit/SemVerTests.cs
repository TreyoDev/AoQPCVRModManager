// WP1: Shared/SemVer.cs (versions, precedence, ranges)
using System.Collections.Generic;
using System.Linq;
using AoQModManager.Shared;

namespace MMUnit
{
    internal static class SemVerTests
    {
        private static SemVer V(string s) => SemVer.Parse(s);

        [Test] static void ParsesStrict()
        {
            var v = V("1.2.3-beta.11+build.5");
            Assert.Equal(1, v.Major); Assert.Equal(2, v.Minor); Assert.Equal(3, v.Patch);
            Assert.Equal("beta.11", v.Prerelease); Assert.Equal("build.5", v.Build);
            Assert.True(v.IsPrerelease);
            Assert.Equal("1.2.3-beta.11+build.5", v.ToString());
            Assert.Equal("0.0.0", V("0.0.0").ToString());
            Assert.Equal("1.0.0-x-y.z--a", V("1.0.0-x-y.z--a").ToString());
            foreach (string bad in new[] { "", "1", "1.2", "1.2.3.4", "01.2.3", "1.02.3", "1.2.03", "v1.2.3", "1.2.3-", "1.2.3+",
                                           "1.2.3-01", "1.2.3-a..b", "1.2.3-a_b", "-1.2.3", "1.2.x", "a.b.c", " ", null, "1.2.3-é" })
                Assert.False(SemVer.TryParse(bad, out _), "strict rejects '" + bad + "'");
            Assert.True(SemVer.TryParse("1.2.3-0a", out _), "alphanumeric with leading zero ok");
            Assert.True(SemVer.TryParse("  1.2.3 ", out _), "trimmed");
        }

        [Test] static void ParsesLoose()
        {
            Assert.Equal("1.0.0", SemVer.ParseLoose("1").ToString());
            Assert.Equal("1.2.0", SemVer.ParseLoose("v1.2").ToString());
            Assert.Equal("1.2.3", SemVer.ParseLoose("1.2.3.0").ToString(), "revision 0 hidden");
            Assert.Equal("1.2.3.4", SemVer.ParseLoose("1.2.3.4").ToString());
            Assert.Equal("1.2.3", SemVer.ParseLoose("01.02.03").ToString(), "leading zeros tolerated");
            Assert.True(SemVer.ParseLoose("1.2.3.4") > SemVer.ParseLoose("1.2.3"), "revision ordered after patch");
            Assert.True(SemVer.ParseLoose("1.2.3.4") < V("1.2.4"));
            Assert.Equal(SemVer.ParseLoose("1.2.3.0"), V("1.2.3"));
            Assert.Equal("1.2.3.4", SemVer.FromSystemVersion(new System.Version(1, 2, 3, 4)).ToString());
            Assert.Equal("1.2.0", SemVer.FromSystemVersion(new System.Version(1, 2)).ToString(), "System.Version -1 parts -> 0");
            Assert.False(SemVer.TryParseLoose("1.2.3.4.5", out _));
            Assert.False(SemVer.TryParseLoose("x", out _));
        }

        [Test] static void PrecedenceSpecExample()
        {
            // semver.org 11.4: 1.0.0-alpha < 1.0.0-alpha.1 < 1.0.0-alpha.beta < 1.0.0-beta < 1.0.0-beta.2 < 1.0.0-beta.11 < 1.0.0-rc.1 < 1.0.0
            string[] order = { "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0" };
            for (int i = 0; i < order.Length; i++)
                for (int j = 0; j < order.Length; j++)
                    Assert.Equal(i.CompareTo(j), V(order[i]).CompareTo(V(order[j])), order[i] + " vs " + order[j]);
            var shuffled = new List<SemVer> { V("1.0.0"), V("1.0.0-beta.11"), V("1.0.0-alpha"), V("1.0.0-rc.1"), V("1.0.0-beta.2"), V("1.0.0-alpha.beta"), V("1.0.0-beta"), V("1.0.0-alpha.1") };
            shuffled.Sort();
            Assert.Equal(string.Join(" ", order), string.Join(" ", shuffled.Select(x => x.ToString()).ToArray()));
        }

        [Test] static void PrecedenceNumbers()
        {
            Assert.True(V("1.0.0") < V("2.0.0") && V("2.0.0") < V("2.1.0") && V("2.1.0") < V("2.1.1"));
            Assert.True(V("1.10.0") > V("1.9.0"), "numeric, not lexical");
            Assert.True(V("1.0.0-alpha.10") > V("1.0.0-alpha.9"), "numeric prerelease ids");
            Assert.True(V("1.0.0-alpha.99999999999999999999") > V("1.0.0-alpha.9"), "huge numeric id, no overflow");
            Assert.True(V("1.0.0-1") < V("1.0.0-a"), "numeric < alphanumeric");
            Assert.True(V("1.0.0-B") < V("1.0.0-a"), "ASCII order");
            Assert.True(V("2.0.0-rc.1") > V("1.9.9"), "prerelease of a higher version is higher");
            Assert.Equal(V("1.2.3+a"), V("1.2.3+b"), "build metadata ignored");
            Assert.Equal(0, V("1.2.3+a").CompareTo(V("1.2.3")));
            Assert.True(V("1.2.3") == V("1.2.3") && V("1.2.3") != V("1.2.4"));
            Assert.True((SemVer)null < V("0.0.0") && !(V("0.0.0") < null));
            Assert.Equal(V("1.2.3").GetHashCode(), V("1.2.3+x").GetHashCode());
            Assert.Equal("1.2.3", V("1.2.3-rc.1+b").Release.ToString());
        }

        private static void In(string range, params string[] versions)
        {
            var r = SemVerRange.Parse(range);
            foreach (var v in versions) Assert.True(r.IsSatisfiedBy(SemVer.ParseLoose(v)), "'" + v + "' in '" + range + "' (" + r.Normalized() + ")");
        }

        private static void Out(string range, params string[] versions)
        {
            var r = SemVerRange.Parse(range);
            foreach (var v in versions) Assert.False(r.IsSatisfiedBy(SemVer.ParseLoose(v)), "'" + v + "' not in '" + range + "' (" + r.Normalized() + ")");
        }

        [Test] static void RangeComparators()
        {
            In(">=1.2.3", "1.2.3", "1.2.4", "2.0.0", "10.0.0"); Out(">=1.2.3", "1.2.2", "0.9.9", "1.2.3-rc.1");
            In(">1.2.3", "1.2.4"); Out(">1.2.3", "1.2.3");
            In("<1.2.3", "1.2.2", "0.0.1"); Out("<1.2.3", "1.2.3", "1.2.3-beta");
            In("<=1.2.3", "1.2.3"); Out("<=1.2.3", "1.2.4");
            In("=1.2.3", "1.2.3", "1.2.3.0"); Out("=1.2.3", "1.2.4", "1.2.3.1");
            In("1.2.3", "1.2.3"); Out("1.2.3", "1.2.2");
            In(">= 1.2.3", "1.2.3"); In(">=  1.2.3   <  2", "1.9.9"); Out(">= 1.2.3 < 2", "2.0.0");
        }

        [Test] static void RangeAndOr()
        {
            In(">=1.0.0 <2.0.0", "1.0.0", "1.99.99"); Out(">=1.0.0 <2.0.0", "2.0.0", "0.9.0");
            In("<1.0.0 || >=3.0.0", "0.5.0", "3.0.0", "4.1.0"); Out("<1.0.0 || >=3.0.0", "1.0.0", "2.9.9");
            In("1.2.3 || 1.2.5", "1.2.3", "1.2.5"); Out("1.2.3 || 1.2.5", "1.2.4");
            In(">=1.0.0 <1.5.0 || >=2.0.0 <2.1.0", "1.4.0", "2.0.5"); Out(">=1.0.0 <1.5.0 || >=2.0.0 <2.1.0", "1.5.0", "2.1.0");
        }

        [Test] static void RangeCaret()
        {
            In("^1.2.3", "1.2.3", "1.9.0", "1.99.99"); Out("^1.2.3", "1.2.2", "2.0.0", "2.0.0-alpha");
            In("^0.2.3", "0.2.3", "0.2.9"); Out("^0.2.3", "0.3.0", "0.2.2");
            In("^0.0.3", "0.0.3"); Out("^0.0.3", "0.0.4", "0.0.2");
            In("^1.2", "1.2.0", "1.9.9"); Out("^1.2", "2.0.0", "1.1.9");
            In("^0.0", "0.0.0", "0.0.9"); Out("^0.0", "0.1.0");
            In("^1", "1.0.0", "1.9.9"); Out("^1", "2.0.0");
            In("^1.x", "1.5.0"); Out("^1.x", "2.0.0");
        }

        [Test] static void RangeTilde()
        {
            In("~1.2.3", "1.2.3", "1.2.9"); Out("~1.2.3", "1.3.0", "1.2.2");
            In("~1.2", "1.2.0", "1.2.9"); Out("~1.2", "1.3.0");
            In("~1", "1.0.0", "1.9.0"); Out("~1", "2.0.0");
            In("~0.2.3", "0.2.5"); Out("~0.2.3", "0.3.0");
            In("~>1.2.3", "1.2.4");
        }

        [Test] static void RangeXAndPartials()
        {
            In("*", "0.0.0", "1.2.3", "99.0.0"); In("", "1.0.0"); In("x", "3.0.0"); In(" ", "3.0.0");
            Out("*", "1.0.0-beta");
            In("1.x", "1.0.0", "1.9.9"); Out("1.x", "2.0.0", "0.9.9");
            In("1.*", "1.4.0"); In("1.2.x", "1.2.0", "1.2.7"); Out("1.2.x", "1.3.0");
            In("1", "1.5.5"); Out("1", "2.0.0");
            In("1.2", "1.2.5"); Out("1.2", "1.3.0");
            In(">1.2", "1.3.0"); Out(">1.2", "1.2.9");
            In(">1", "2.0.0"); Out(">1", "1.9.9");
            In(">=1.2", "1.2.0"); Out(">=1.2", "1.1.9");
            In("<1.2", "1.1.9"); Out("<1.2", "1.2.0");
            In("<=1.2", "1.2.9"); Out("<=1.2", "1.3.0");
            In("<=1", "1.9.9"); Out("<=1", "2.0.0");
            Out(">*", "1.0.0"); Out("<*", "1.0.0");
            In("v1.2.3", "1.2.3");
        }

        [Test] static void RangePrereleases()
        {
            Out(">=1.0.0", "2.0.0-beta.1");
            In(">=2.0.0-beta.1", "2.0.0-beta.1", "2.0.0-beta.2", "2.0.0-rc.1", "2.0.0", "2.1.0");
            Out(">=2.0.0-beta.1", "2.0.0-alpha", "2.1.0-beta", "3.0.0-beta");
            In("^1.2.3-beta.2", "1.2.3-beta.2", "1.2.3-beta.4", "1.2.3", "1.5.0"); Out("^1.2.3-beta.2", "1.2.4-beta.2", "1.2.3-beta.1", "2.0.0-rc");
            In("1.2.3-rc.1", "1.2.3-rc.1"); Out("1.2.3-rc.1", "1.2.3-rc.2");
            var r = SemVerRange.Parse("^1.2.3");
            Assert.True(r.IsSatisfiedBy(V("1.5.0-beta"), includePrerelease: true), "includePrerelease");
            Assert.False(r.IsSatisfiedBy(V("2.0.0-beta"), includePrerelease: true), "upper bound excludes the next major's prereleases");
            Assert.True(SemVerRange.Parse(">=1.0.0").IsSatisfiedBy(V("2.0.0-beta.1"), true));
        }

        [Test] static void RangeErrors()
        {
            foreach (string bad in new[] { ">=", "^", "1.2.3.4", "1.x.3", ">=a", "1.2.3 - 2.0.0", "!1.0.0", "1..2", "^1.2-beta", "1.2.3-", "=>1.0.0" })
                Assert.False(SemVerRange.TryParse(bad, out _, out _), "range rejects '" + bad + "'");
            Assert.Throws<System.FormatException>(() => SemVerRange.Parse(">="));
            Assert.False(SemVerRange.TryParse(null, out _));
        }

        [Test] static void RangeHelpers()
        {
            Assert.Equal(">=1.2.3 <2.0.0-0", SemVerRange.Parse("^1.2.3").Normalized());
            Assert.Equal(">=1.2.0 <1.3.0-0 || *", SemVerRange.Parse("~1.2 || *").Normalized());
            Assert.Equal("^1.2.3", SemVerRange.Parse(" ^1.2.3 ").ToString());
            var vs = new[] { V("1.0.0"), V("1.4.0"), V("1.5.0-beta"), V("2.0.0") };
            Assert.Equal(V("1.4.0"), SemVerRange.Parse("^1.0.0").MaxSatisfying(vs));
            Assert.Equal(V("1.5.0-beta"), SemVerRange.Parse("^1.0.0").MaxSatisfying(vs, true));
            Assert.Null(SemVerRange.Parse("^3").MaxSatisfying(vs));
            Assert.True(SemVerRange.Parse(">=1.0").IsSatisfiedBy("v1.0.0.5"), "string overload, loose");
            Assert.False(SemVerRange.Parse(">=1.0").IsSatisfiedBy("garbage"));
            Assert.True(SemVerRange.Any.IsSatisfiedBy(V("0.0.1")));
        }
    }
}
