// AoQ Mod Manager v2: semantic versions and version ranges (WP1). No UnityEngine/BepInEx references.
//
// SemVer
//   Strict:  MAJOR.MINOR.PATCH[-PRERELEASE][+BUILD]  (semver.org 2.0.0 precedence; build metadata ignored)
//   Lenient (TryParseLoose, what plugin metadata needs): optional leading 'v'/'V', missing MINOR/PATCH = 0, and an
//   optional 4th numeric part (System.Version "1.2.3.4", common in BepInEx plugins) kept as Revision and compared
//   after PATCH. Revision 0 is never printed, so "1.2.3.0" == "1.2.3".
//
// SemVerRange (npm-style subset)
//   comparators  =1.2.3  1.2.3  >1.2.3  >=1.2.3  <1.2.3  <=1.2.3   (whitespace after the operator is allowed)
//   caret        ^1.2.3 := >=1.2.3 <2.0.0-0 ; ^0.2.3 := >=0.2.3 <0.3.0-0 ; ^0.0.3 := >=0.0.3 <0.0.4-0
//   tilde        ~1.2.3 := >=1.2.3 <1.3.0-0 ; ~1.2 := >=1.2.0 <1.3.0-0 ; ~1 := >=1.0.0 <2.0.0-0
//   x-ranges     *  x  ""  (any) ; 1.x / 1.* / 1 := >=1.0.0 <2.0.0-0 ; 1.2.x / 1.2 := >=1.2.0 <1.3.0-0
//                partials with operators: >1.2 := >=1.3.0 ; <=1.2 := <1.3.0-0 ; >=1.2 := >=1.2.0 ; <1.2 := <1.2.0
//   AND          space-separated comparators;  OR  "||"
//   Prereleases: like npm, a prerelease version only satisfies a comparator set if one of the set's comparators has
//   a prerelease on the same MAJOR.MINOR.PATCH (so ">=1.0.0" does not match "2.0.0-beta"), unless includePrerelease.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AoQModManager.Shared
{
    internal sealed class SemVer : IComparable<SemVer>, IEquatable<SemVer>
    {
        internal readonly int Major, Minor, Patch, Revision;
        internal readonly string[] Pre;      // empty = release
        internal readonly string Build;      // null = none (ignored for precedence)

        internal static readonly SemVer Zero = new SemVer(0, 0, 0);

        internal SemVer(int major, int minor, int patch, string prerelease = null, string build = null, int revision = 0)
        {
            if (major < 0 || minor < 0 || patch < 0 || revision < 0) throw new ArgumentOutOfRangeException();
            Major = major; Minor = minor; Patch = patch; Revision = revision;
            Pre = string.IsNullOrEmpty(prerelease) ? new string[0] : prerelease.Split('.');
            Build = string.IsNullOrEmpty(build) ? null : build;
        }

        internal bool IsPrerelease => Pre.Length > 0;
        internal string Prerelease => string.Join(".", Pre);
        /// Same version without prerelease/build: 1.2.3-beta -> 1.2.3.
        internal SemVer Release => new SemVer(Major, Minor, Patch, null, null, Revision);

        internal static SemVer Parse(string s)
        {
            if (!TryParse(s, out SemVer v, out string err)) throw new FormatException("invalid version '" + s + "': " + err);
            return v;
        }

        internal static SemVer ParseLoose(string s)
        {
            if (!TryParseLoose(s, out SemVer v)) throw new FormatException("invalid version '" + s + "'");
            return v;
        }

        internal static bool TryParse(string s, out SemVer v) => TryParse(s, out v, out _);

        internal static bool TryParse(string s, out SemVer v, out string error) => TryParseCore(s, false, out v, out error);

        internal static bool TryParseLoose(string s, out SemVer v) => TryParseCore(s, true, out v, out _);

        internal static SemVer FromSystemVersion(System.Version v)
            => v == null ? null : new SemVer(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build), null, null, Math.Max(0, v.Revision));

        private static bool TryParseCore(string s, bool loose, out SemVer v, out string error)
        {
            v = null; error = null;
            if (s == null) { error = "null"; return false; }
            s = s.Trim();
            if (loose && s.Length > 0 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);
            if (s.Length == 0) { error = "empty"; return false; }

            string build = null, pre = null;
            int plus = s.IndexOf('+');
            if (plus >= 0)
            {
                build = s.Substring(plus + 1);
                s = s.Substring(0, plus);
                if (!ValidIdents(build, false)) { error = "invalid build metadata"; return false; }
            }
            int dash = s.IndexOf('-');
            if (dash >= 0)
            {
                pre = s.Substring(dash + 1);
                s = s.Substring(0, dash);
                if (!ValidIdents(pre, true)) { error = "invalid prerelease"; return false; }
            }
            string[] parts = s.Split('.');
            if (parts.Length < (loose ? 1 : 3) || parts.Length > (loose ? 4 : 3)) { error = "expected MAJOR.MINOR.PATCH"; return false; }
            var n = new int[4];
            for (int k = 0; k < parts.Length; k++)
            {
                if (!ParseNumeric(parts[k], !loose, out n[k])) { error = "invalid numeric part '" + parts[k] + "'"; return false; }
            }
            v = new SemVer(n[0], n[1], n[2], pre, build, n[3]);
            return true;
        }

        private static bool ParseNumeric(string p, bool noLeadingZero, out int value)
        {
            value = 0;
            if (p.Length == 0 || p.Length > 9) return false;
            foreach (char c in p) if (c < '0' || c > '9') return false;
            if (noLeadingZero && p.Length > 1 && p[0] == '0') return false;
            value = int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture);
            return true;
        }

        private static bool ValidIdents(string s, bool prerelease)
        {
            if (s.Length == 0) return false;
            foreach (string id in s.Split('.'))
            {
                if (id.Length == 0) return false;
                bool numeric = true;
                foreach (char c in id)
                {
                    bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-';
                    if (!ok) return false;
                    if (c < '0' || c > '9') numeric = false;
                }
                if (prerelease && numeric && id.Length > 1 && id[0] == '0') return false;
            }
            return true;
        }

        public int CompareTo(SemVer o)
        {
            if (ReferenceEquals(o, null)) return 1;
            int c = Major.CompareTo(o.Major); if (c != 0) return c;
            c = Minor.CompareTo(o.Minor); if (c != 0) return c;
            c = Patch.CompareTo(o.Patch); if (c != 0) return c;
            c = Revision.CompareTo(o.Revision); if (c != 0) return c;
            return ComparePre(Pre, o.Pre);
        }

        private static int ComparePre(string[] a, string[] b)
        {
            if (a.Length == 0 && b.Length == 0) return 0;
            if (a.Length == 0) return 1;   // release > prerelease
            if (b.Length == 0) return -1;
            int n = Math.Min(a.Length, b.Length);
            for (int k = 0; k < n; k++)
            {
                bool an = IsNum(a[k]), bn = IsNum(b[k]);
                int c;
                if (an && bn)
                {
                    // compare numerically without overflow: longer digit string (no leading zeros) is bigger
                    c = a[k].Length.CompareTo(b[k].Length);
                    if (c == 0) c = string.CompareOrdinal(a[k], b[k]);
                }
                else if (an) c = -1;       // numeric < alphanumeric
                else if (bn) c = 1;
                else c = string.CompareOrdinal(a[k], b[k]);
                if (c != 0) return c < 0 ? -1 : 1;
            }
            return a.Length.CompareTo(b.Length);
        }

        private static bool IsNum(string s) { foreach (char c in s) if (c < '0' || c > '9') return false; return s.Length > 0; }

        public bool Equals(SemVer o) => !ReferenceEquals(o, null) && CompareTo(o) == 0;
        public override bool Equals(object obj) => Equals(obj as SemVer);
        public override int GetHashCode()
        {
            int h = Major * 397 ^ Minor * 31 ^ Patch * 7 ^ Revision;
            foreach (var p in Pre) h = h * 31 + p.GetHashCode();
            return h;
        }

        public static bool operator ==(SemVer a, SemVer b) => ReferenceEquals(a, null) ? ReferenceEquals(b, null) : a.Equals(b);
        public static bool operator !=(SemVer a, SemVer b) => !(a == b);
        public static bool operator <(SemVer a, SemVer b) => Cmp(a, b) < 0;
        public static bool operator >(SemVer a, SemVer b) => Cmp(a, b) > 0;
        public static bool operator <=(SemVer a, SemVer b) => Cmp(a, b) <= 0;
        public static bool operator >=(SemVer a, SemVer b) => Cmp(a, b) >= 0;
        private static int Cmp(SemVer a, SemVer b) => ReferenceEquals(a, null) ? (ReferenceEquals(b, null) ? 0 : -1) : a.CompareTo(b);

        internal static int Compare(SemVer a, SemVer b) => Cmp(a, b);

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append(Major).Append('.').Append(Minor).Append('.').Append(Patch);
            if (Revision != 0) sb.Append('.').Append(Revision);
            if (Pre.Length > 0) sb.Append('-').Append(Prerelease);
            if (Build != null) sb.Append('+').Append(Build);
            return sb.ToString();
        }
    }

    internal sealed class SemVerRange
    {
        private enum Op { Eq, Gt, Ge, Lt, Le }

        private struct Comparator
        {
            internal Op Op; internal SemVer V;
            internal bool Test(SemVer x)
            {
                int c = x.CompareTo(V);
                switch (Op)
                {
                    case Op.Eq: return c == 0;
                    case Op.Gt: return c > 0;
                    case Op.Ge: return c >= 0;
                    case Op.Lt: return c < 0;
                    default: return c <= 0;
                }
            }
            public override string ToString()
            {
                string o = Op == Op.Eq ? "=" : Op == Op.Gt ? ">" : Op == Op.Ge ? ">=" : Op == Op.Lt ? "<" : "<=";
                return o + V;
            }
        }

        private readonly List<List<Comparator>> sets;   // OR of ANDs; an empty set matches everything
        internal readonly string Source;

        internal static readonly SemVerRange Any = new SemVerRange("*", new List<List<Comparator>> { new List<Comparator>() });

        private SemVerRange(string source, List<List<Comparator>> sets) { Source = source; this.sets = sets; }

        internal static SemVerRange Parse(string s)
        {
            if (!TryParse(s, out SemVerRange r, out string err)) throw new FormatException("invalid version range '" + s + "': " + err);
            return r;
        }

        internal static bool TryParse(string s, out SemVerRange range) => TryParse(s, out range, out _);

        internal static bool TryParse(string s, out SemVerRange range, out string error)
        {
            range = null; error = null;
            if (s == null) { error = "null"; return false; }
            var sets = new List<List<Comparator>>();
            foreach (string alt in s.Split(new[] { "||" }, StringSplitOptions.None))
            {
                var set = new List<Comparator>();
                var tokens = Tokenize(alt, out error);
                if (tokens == null) return false;
                foreach (string t in tokens)
                    if (!AddToken(t, set, out error)) return false;
                sets.Add(set);
            }
            range = new SemVerRange(s.Trim(), sets);
            return true;
        }

        // splits on whitespace and glues a bare operator to the following version (">= 1.2.3")
        private static List<string> Tokenize(string s, out string error)
        {
            error = null;
            var raw = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var r = new List<string>();
            for (int k = 0; k < raw.Length; k++)
            {
                string t = raw[k];
                if (t == ">" || t == ">=" || t == "<" || t == "<=" || t == "=" || t == "^" || t == "~" || t == "~>")
                {
                    if (k + 1 >= raw.Length) { error = "operator '" + t + "' without a version"; return null; }
                    t += raw[++k];
                }
                if (t == "-") { error = "hyphen ranges are not supported (use >=a <=b)"; return null; }
                r.Add(t);
            }
            return r;
        }

        // partial version: null parts are wildcards (x, X, * or missing)
        private struct Partial
        {
            internal int? Major, Minor, Patch; internal string Pre;
            internal SemVer Floor => new SemVer(Major ?? 0, Minor ?? 0, Patch ?? 0, Pre);
        }

        private static bool ParsePartial(string s, out Partial p, out string error)
        {
            p = default; error = null;
            if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);
            int plus = s.IndexOf('+'); if (plus >= 0) s = s.Substring(0, plus);
            int dash = s.IndexOf('-');
            if (dash >= 0)
            {
                p.Pre = s.Substring(dash + 1);
                s = s.Substring(0, dash);
                if (p.Pre.Length == 0 || !SemVer.TryParse("0.0.0-" + p.Pre, out _)) { error = "invalid prerelease"; return false; }
            }
            string[] parts = s.Split('.');
            if (s.Length == 0 || parts.Length > 3) { error = "invalid version '" + s + "'"; return false; }
            var vals = new int?[3];
            bool wild = false;
            for (int k = 0; k < parts.Length; k++)
            {
                string q = parts[k];
                if (q == "x" || q == "X" || q == "*") { wild = true; continue; }
                if (wild) { error = "number after a wildcard"; return false; }
                if (q.Length == 0 || q.Length > 9 || !int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) { error = "invalid number '" + q + "'"; return false; }
                vals[k] = n;
            }
            if (p.Pre != null && (vals[0] == null || vals[1] == null || vals[2] == null)) { error = "prerelease on a partial version"; return false; }
            p.Major = vals[0]; p.Minor = vals[1]; p.Patch = vals[2];
            return true;
        }

        // the smallest version above every version matching the partial (as a "<X-0" bound)
        private static SemVer UpperExclusive(Partial p)
        {
            if (p.Major == null) return null;
            if (p.Minor == null) return new SemVer(p.Major.Value + 1, 0, 0, "0");
            return new SemVer(p.Major.Value, p.Minor.Value + 1, 0, "0");
        }

        private static bool AddToken(string t, List<Comparator> set, out string error)
        {
            error = null;
            if (t == "*" || t == "x" || t == "X") return true;
            string op;
            if (t.StartsWith(">=") || t.StartsWith("<=")) op = t.Substring(0, 2);
            else if (t.StartsWith("~>")) op = "~";
            else if (t[0] == '>' || t[0] == '<' || t[0] == '=' || t[0] == '^' || t[0] == '~') op = t.Substring(0, 1);
            else op = "";
            string vs = t.Substring(t.StartsWith("~>") ? 2 : op.Length);
            if (!ParsePartial(vs, out Partial p, out error)) return false;
            bool full = p.Major != null && p.Minor != null && p.Patch != null;

            switch (op)
            {
                case "":
                case "=":
                    if (full) { set.Add(new Comparator { Op = Op.Eq, V = p.Floor }); return true; }
                    if (p.Major == null) return true; // "*"
                    set.Add(new Comparator { Op = Op.Ge, V = p.Floor });
                    set.Add(new Comparator { Op = Op.Lt, V = UpperExclusive(p) });
                    return true;
                case ">=":
                    if (p.Major == null) return true;
                    set.Add(new Comparator { Op = Op.Ge, V = p.Floor });
                    return true;
                case ">":
                    if (p.Major == null) { set.Add(new Comparator { Op = Op.Lt, V = SemVer.Zero }); return true; } // ">*" matches nothing
                    if (full) { set.Add(new Comparator { Op = Op.Gt, V = p.Floor }); return true; }
                    set.Add(new Comparator { Op = Op.Ge, V = Release(UpperExclusive(p)) });
                    return true;
                case "<":
                    if (p.Major == null) { set.Add(new Comparator { Op = Op.Lt, V = SemVer.Zero }); return true; }
                    set.Add(new Comparator { Op = Op.Lt, V = full ? p.Floor : new SemVer(p.Major.Value, p.Minor ?? 0, 0, "0") });
                    return true;
                case "<=":
                    if (p.Major == null) return true;
                    if (full) { set.Add(new Comparator { Op = Op.Le, V = p.Floor }); return true; }
                    set.Add(new Comparator { Op = Op.Lt, V = UpperExclusive(p) });
                    return true;
                case "~":
                {
                    if (p.Major == null) return true;
                    set.Add(new Comparator { Op = Op.Ge, V = p.Floor });
                    SemVer hi = p.Minor == null ? new SemVer(p.Major.Value + 1, 0, 0, "0") : new SemVer(p.Major.Value, p.Minor.Value + 1, 0, "0");
                    set.Add(new Comparator { Op = Op.Lt, V = hi });
                    return true;
                }
                case "^":
                {
                    if (p.Major == null) return true;
                    set.Add(new Comparator { Op = Op.Ge, V = p.Floor });
                    int ma = p.Major.Value;
                    SemVer hi;
                    if (ma > 0 || p.Minor == null) hi = new SemVer(ma + 1, 0, 0, "0");
                    else if (p.Minor.Value > 0 || p.Patch == null) hi = new SemVer(0, p.Minor.Value + 1, 0, "0");
                    else hi = new SemVer(0, 0, p.Patch.Value + 1, "0");
                    set.Add(new Comparator { Op = Op.Lt, V = hi });
                    return true;
                }
            }
            error = "unknown operator in '" + t + "'";
            return false;
        }

        private static SemVer Release(SemVer v) => v.Release;

        internal bool IsSatisfiedBy(SemVer v, bool includePrerelease = false)
        {
            if (ReferenceEquals(v, null)) return false;
            foreach (var set in sets)
            {
                bool ok = true;
                foreach (var c in set) if (!c.Test(v)) { ok = false; break; }
                if (!ok) continue;
                if (!v.IsPrerelease || includePrerelease) return true;
                // npm rule: a prerelease only matches if a comparator in this set opts into that exact x.y.z tuple.
                // The internal "-0" upper bounds don't count as opting in.
                foreach (var c in set)
                {
                    if (!c.V.IsPrerelease || (c.Op == Op.Lt && c.V.Prerelease == "0")) continue;
                    if (c.V.Major == v.Major && c.V.Minor == v.Minor && c.V.Patch == v.Patch && c.V.Revision == v.Revision) return true;
                }
            }
            return false;
        }

        internal bool IsSatisfiedBy(string version, bool includePrerelease = false)
            => SemVer.TryParseLoose(version, out SemVer v) && IsSatisfiedBy(v, includePrerelease);

        /// Highest version of the list in range (null if none).
        internal SemVer MaxSatisfying(IEnumerable<SemVer> versions, bool includePrerelease = false)
        {
            SemVer best = null;
            foreach (var v in versions)
                if (IsSatisfiedBy(v, includePrerelease) && (best == null || v > best)) best = v;
            return best;
        }

        /// Normalized form, e.g. "^1.2.3" -> ">=1.2.3 <2.0.0-0".
        internal string Normalized()
        {
            var alts = new List<string>();
            foreach (var set in sets) alts.Add(set.Count == 0 ? "*" : string.Join(" ", set.ConvertAll(c => c.ToString()).ToArray()));
            return string.Join(" || ", alts.ToArray());
        }

        public override string ToString() => Source;
    }
}
