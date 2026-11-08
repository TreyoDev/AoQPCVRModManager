// AoQ Mod Manager v2: unit test runner (WP1 skeleton). net46 console app, run with mono:
//   mono tests/unit/bin/Release/MMUnit.exe [filter]      (filter = substring of "Class.Method", case-insensitive)
// Exit code = number of failures (0 = all passed). Output: one line per failure + a summary line.
//
// Writing tests: any static void method marked [Test] in any class of this assembly. Put each work package's tests
// in its own file (JsonTests.cs, SemVerTests.cs, ... WP6: RegistryTests.cs, ResolverTests.cs, UpdaterCoreTests.cs).
// Use Assert.* below; a thrown exception fails the test. Temp dirs: Tmp.NewDir() (deleted after the run).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace MMUnit
{
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class TestAttribute : Attribute { }

    internal sealed class AssertFailed : Exception { internal AssertFailed(string m) : base(m) { } }

    internal static class Assert
    {
        internal static void True(bool c, string what = null) { if (!c) throw new AssertFailed("expected true" + Ctx(what)); }
        internal static void False(bool c, string what = null) { if (c) throw new AssertFailed("expected false" + Ctx(what)); }
        internal static void Null(object o, string what = null) { if (o != null) throw new AssertFailed("expected null, got " + Show(o) + Ctx(what)); }
        internal static void NotNull(object o, string what = null) { if (o == null) throw new AssertFailed("expected non-null" + Ctx(what)); }

        internal static void Equal<T>(T expected, T actual, string what = null)
        {
            bool same = expected is System.Collections.IEnumerable ea && !(expected is string) && actual is System.Collections.IEnumerable aa
                ? ea.Cast<object>().SequenceEqual(aa.Cast<object>())     // collections compare by content
                : EqualityComparer<T>.Default.Equals(expected, actual);
            if (!same)
                throw new AssertFailed("expected " + Show(expected) + ", got " + Show(actual) + Ctx(what));
        }

        internal static void NotEqual<T>(T a, T b, string what = null)
        {
            if (EqualityComparer<T>.Default.Equals(a, b)) throw new AssertFailed("expected different values, both " + Show(a) + Ctx(what));
        }

        internal static void Near(double expected, double actual, double eps = 1e-9, string what = null)
        {
            if (Math.Abs(expected - actual) > eps) throw new AssertFailed("expected " + expected + " +/- " + eps + ", got " + actual + Ctx(what));
        }

        internal static TEx Throws<TEx>(Action a, string what = null) where TEx : Exception
        {
            try { a(); }
            catch (TEx e) { return e; }
            catch (Exception e) { throw new AssertFailed("expected " + typeof(TEx).Name + ", got " + e.GetType().Name + ": " + e.Message + Ctx(what)); }
            throw new AssertFailed("expected " + typeof(TEx).Name + ", nothing thrown" + Ctx(what));
        }

        internal static void Fail(string msg) => throw new AssertFailed(msg);

        private static string Ctx(string what) => what == null ? "" : " (" + what + ")";

        internal static string Show(object o)
        {
            if (o == null) return "null";
            if (o is string s) return "\"" + s.Replace("\n", "\\n") + "\"";
            if (o is System.Collections.IEnumerable e && !(o is string))
                return "[" + string.Join(", ", e.Cast<object>().Select(Show).ToArray()) + "]";
            return o + " (" + o.GetType().Name + ")";
        }
    }

    internal static class Tmp
    {
        private static readonly List<string> dirs = new List<string>();
        internal static string NewDir(string tag = "t")
        {
            string d = Path.Combine(Path.GetTempPath(), "mmunit-" + tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            dirs.Add(d);
            return d;
        }
        internal static void Cleanup() { foreach (var d in dirs) try { Directory.Delete(d, true); } catch { } }
    }

    internal static class Runner
    {
        private static int Main(string[] args)
        {
            string filter = args.Length > 0 ? args[0] : null;
            var tests = typeof(Runner).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(m => m.GetCustomAttributes(typeof(TestAttribute), false).Length > 0)
                .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.MetadataToken)
                .ToList();
            int pass = 0, fail = 0;
            foreach (var m in tests)
            {
                string name = m.DeclaringType.Name + "." + m.Name;
                if (filter != null && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                try { m.Invoke(null, null); pass++; }
                catch (TargetInvocationException e)
                {
                    fail++;
                    var inner = e.InnerException ?? e;
                    Console.WriteLine("FAIL " + name + ": " + (inner is AssertFailed ? inner.Message : inner.ToString()));
                }
            }
            Tmp.Cleanup();
            Console.WriteLine((fail == 0 ? "PASS" : "FAIL") + " MMUnit " + BuildInfo.Version + ": " + pass + " passed, " + fail + " failed" +
                              (filter != null ? " (filter '" + filter + "')" : ""));
            return fail;
        }
    }
}
