// WP1: Shared/Json.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using AoQModManager.Shared;

namespace MMUnit
{
    internal static class JsonTests
    {
        private static object RT(object v) => Json.Parse(Json.Write(v));

        [Test] static void ParsesScalars()
        {
            Assert.Equal(true, (bool)Json.Parse("true"));
            Assert.Equal(false, (bool)Json.Parse(" false "));
            Assert.Null(Json.Parse("null"));
            Assert.Equal("x", (string)Json.Parse("\"x\""));
            Assert.Equal(42L, (long)Json.Parse("42"));
            Assert.Equal(-7L, (long)Json.Parse("-7"));
            Assert.Equal(0L, (long)Json.Parse("0"));
            Assert.Near(1.5, (double)Json.Parse("1.5"));
            Assert.Near(-0.25e-3, (double)Json.Parse("-0.25e-3"));
            Assert.Near(1e10, (double)Json.Parse("1E+10"));
            Assert.True(Json.Parse("1.0") is double, "1.0 stays double");
            Assert.True(Json.Parse("1e2") is double, "exponent -> double");
        }

        [Test] static void NumbersBeyondLongBecomeDouble()
        {
            Assert.Equal(long.MaxValue, (long)Json.Parse("9223372036854775807"));
            Assert.Equal(long.MinValue, (long)Json.Parse("-9223372036854775808"));
            object big = Json.Parse("9223372036854775808");
            Assert.True(big is double, "overflow -> double");
            Assert.Near(9.2233720368547758e18, (double)big, 1e4);
        }

        [Test] static void NumberRoundTrips()
        {
            foreach (double d in new[] { 0.1, 1.0 / 3, -2.5e-300, 1.7976931348623157e308, 123456789.125, 5e-324, 100.0 })
            {
                object back = RT(d);
                Assert.True(back is double, "double stays double: " + d.ToString("R", CultureInfo.InvariantCulture));
                Assert.Equal(d, (double)back);
            }
            foreach (long l in new[] { 0L, -1L, long.MaxValue, long.MinValue, 1234567890123L }) Assert.Equal(l, (long)RT(l));
            Assert.Equal(3.4f, (float)(double)RT(3.4f), "float shortest form");
            Assert.Equal(7L, (long)RT(7));
            Assert.Equal(255L, (long)RT((byte)255));
            Assert.Equal(ulong.MaxValue.ToString(), Json.Write(ulong.MaxValue));
            Assert.Equal("12.50", Json.Write(12.50m));
            Assert.Equal("null", Json.Write(double.NaN));
            Assert.Equal("null", Json.Write(double.PositiveInfinity));
            Assert.Equal("1.0", Json.Write(1.0));
        }

        [Test] static void NumbersIgnoreCurrentCulture()
        {
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("1.5", Json.Write(1.5));
                Assert.Near(2.25, (double)Json.Parse("2.25"));
            }
            finally { Thread.CurrentThread.CurrentCulture = old; }
        }

        [Test] static void StringEscapes()
        {
            Assert.Equal("a\"b\\c/d\b\f\n\r\t", (string)Json.Parse("\"a\\\"b\\\\c\\/d\\b\\f\\n\\r\\t\""));
            Assert.Equal("\"q\\\\ \\n\\t\\u0001\"", Json.Write("q\\ \n\t\u0001"));
            Assert.Equal("\u00e9\u4e2d", (string)Json.Parse("\"\\u00e9\\u4E2D\""));
            Assert.Equal("\"\\u2028\\u2029\"", Json.Write("\u2028\u2029"));
            Assert.Equal("</script>", (string)RT("</script>"));
            string all = "";
            for (int c = 0; c < 0x80; c++) all += (char)c;
            Assert.Equal(all, (string)RT(all), "every ASCII char round-trips");
        }

        [Test] static void UnicodeRoundTrips()
        {
            string s = "Titan \u00fcber \u4e2d\u6587 emoji \ud83d\ude00 end";
            Assert.Equal(s, (string)RT(s));
            Assert.True(Json.Write(s).Contains("\ud83d\ude00"), "raw pair kept by default");
            string ascii = Json.Write(s, null, true);
            Assert.True(ascii.Contains("\\ud83d\\ude00") && ascii.Contains("\\u00fc"), "asciiOnly escapes");
            foreach (char ch in ascii) Assert.True(ch < 0x80, "asciiOnly output is ASCII");
            Assert.Equal(s, (string)Json.Parse(ascii));
            Assert.Equal("\ud83d\ude00", (string)Json.Parse("\"\\uD83D\\uDE00\""), "escaped surrogate pair");
            string lone = "a\ud800b\udc00";
            string w = Json.Write(lone);
            Assert.True(w.Contains("\\ud800") && w.Contains("\\udc00"), "lone surrogates escaped");
            Assert.Equal(lone, (string)Json.Parse(w));
        }

        [Test] static void ObjectsAndArrays()
        {
            var d = new Dictionary<string, object>
            {
                ["schema"] = 1L, ["name"] = "Some Fly", ["private"] = true, ["none"] = null,
                ["tags"] = new List<object> { "fly", "movement" }, ["nested"] = new Dictionary<string, object> { ["x"] = 1.5 },
                ["empty"] = new List<object>(), ["emptyObj"] = new Dictionary<string, object>(),
            };
            string compact = Json.Write(d);
            Assert.Equal("{\"schema\":1,\"name\":\"Some Fly\",\"private\":true,\"none\":null,\"tags\":[\"fly\",\"movement\"],\"nested\":{\"x\":1.5},\"empty\":[],\"emptyObj\":{}}", compact);
            var back = Json.ParseObject(Json.Write(d, "  "));
            Assert.Equal(compact, Json.Write(back), "pretty -> parse -> compact is identical (order kept)");
            Assert.Equal(new List<string> { "schema", "name", "private", "none", "tags", "nested", "empty", "emptyObj" }, new List<string>(back.Keys));
            Assert.Equal("[1,2,3]", Json.Write(new[] { 1, 2, 3 }));
            Assert.Equal("{\n  \"a\": [\n    1\n  ]\n}", Json.Write(new Dictionary<string, object> { ["a"] = new[] { 1 } }, "  "));
        }

        [Test] static void DuplicateKeysLastWins()
        {
            Assert.Equal(2L, Json.GetLong(Json.ParseObject("{\"a\":1,\"a\":2}"), "a"));
        }

        [Test] static void TypedAccessors()
        {
            var o = Json.ParseObject("{\"s\":\"x\",\"i\":5,\"d\":2.0,\"f\":2.5,\"b\":true,\"a\":[\"p\",1,\"q\"],\"o\":{}}");
            Assert.Equal("x", Json.GetString(o, "s"));
            Assert.Equal("def", Json.GetString(o, "i", "def"), "wrong type -> default");
            Assert.Equal(5, Json.GetInt(o, "i"));
            Assert.Equal(2L, Json.GetLong(o, "d"), "integral double accepted as long");
            Assert.Equal(-1L, Json.GetLong(o, "f", -1), "fractional double rejected");
            Assert.Near(5.0, Json.GetDouble(o, "i"));
            Assert.True(Json.GetBool(o, "b"));
            Assert.Equal(new List<string> { "p", "q" }, Json.GetStrings(o, "a"));
            Assert.NotNull(Json.GetObject(o, "o"));
            Assert.Null(Json.Get(o, "missing"));
            Assert.Null(Json.Get(null, "x"));
            Assert.Equal(0, Json.GetStrings(o, "missing").Count);
        }

        [Test] static void BomAndWhitespace()
        {
            Assert.Equal(1L, Json.GetLong(Json.ParseObject("\uFEFF \r\n\t{ \"a\" : 1 }\n"), "a"));
        }

        [Test] static void RejectsInvalid()
        {
            foreach (string bad in new[] {
                "", " ", "{", "}", "[1,]", "{\"a\":1,}", "{'a':1}", "{a:1}", "01", "-", "1.", ".5", "1e", "+1", "NaN",
                "Infinity", "tru", "nul", "\"abc", "\"a\\x\"", "\"\\u12\"", "\"\\u12G4\"", "\"tab\there\"", "[1 2]",
                "{\"a\" 1}", "1 2", "// c\n1", "/* c */1", "[", "\"\\", "{\"a\":1}x" })
            {
                Assert.False(Json.TryParse(bad, out _, out string err), "should reject: " + bad);
                Assert.NotNull(err);
            }
            var e = Assert.Throws<JsonException>(() => Json.Parse("{\n  \"a\": tru\n}"));
            Assert.Equal(2, e.Line, "line number");
            Assert.Throws<JsonException>(() => Json.ParseObject("[1]"));
        }

        [Test] static void DepthLimit()
        {
            string deep = new string('[', 200) + new string(']', 200);
            Assert.Throws<JsonException>(() => Json.Parse(deep));
            Assert.NotNull(Json.Parse(deep, 256));
            Assert.NotNull(Json.Parse(new string('[', 100) + new string(']', 100)));
        }

        [Test] static void LargeDocument()
        {
            var list = new List<object>();
            for (int k = 0; k < 5000; k++)
                list.Add(new Dictionary<string, object> { ["id"] = "mod" + k, ["v"] = k, ["sha256"] = new string('a', 64) });
            string s = Json.Write(new Dictionary<string, object> { ["mods"] = list });
            var back = Json.GetArray(Json.ParseObject(s), "mods");
            Assert.Equal(5000, back.Count);
            Assert.Equal("mod4999", Json.GetString((Dictionary<string, object>)back[4999], "id"));
        }
    }
}
