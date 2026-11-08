// AoQ Mod Manager v2: small JSON reader/writer (WP1).
// Linked into the plugin, the Updater core and the unit runner: no UnityEngine/BepInEx references, net46 BCL only.
// (JsonUtility can't do dictionaries and doesn't exist in the preloader.)
//
// Value model (what Parse returns and what Write accepts):
//   null, bool, string, long (integral literal without fraction/exponent that fits), double (every other number),
//   List<object> (array), Dictionary<string, object> (object, StringComparer.Ordinal, insertion order kept by Keys).
// Write also accepts any IDictionary with string keys, any IEnumerable, every integral/float CLR type and decimal.
// NaN/Infinity are written as null (JSON has no such literals).
//
// Strict RFC 8259 by default (no comments, no trailing commas, no single quotes, no leading zeros, no control chars
// in strings); a UTF-8 BOM / U+FEFF at the start is skipped. Duplicate keys: last wins. Nesting depth is capped
// (default 128) so hostile registry files can't overflow the stack. Errors throw JsonException with line/column.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AoQModManager.Shared
{
    internal sealed class JsonException : Exception
    {
        internal readonly int Position, Line, Column;
        internal JsonException(string message, int position, int line, int column)
            : base(message + " at line " + line + ", column " + column) { Position = position; Line = line; Column = column; }
    }

    internal static class Json
    {
        internal const int DefaultMaxDepth = 128;

        // ---------------------------------------------------------------- parse

        internal static object Parse(string text, int maxDepth = DefaultMaxDepth)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var p = new Reader(text, maxDepth);
            p.SkipBom();
            p.SkipWs();
            object v = p.ReadValue(0);
            p.SkipWs();
            if (!p.End) p.Fail("unexpected trailing data");
            return v;
        }

        internal static bool TryParse(string text, out object value, out string error, int maxDepth = DefaultMaxDepth)
        {
            try { value = Parse(text, maxDepth); error = null; return true; }
            catch (JsonException e) { value = null; error = e.Message; return false; }
            catch (ArgumentNullException) { value = null; error = "no text"; return false; }
        }

        /// Parse and require a top-level object.
        internal static Dictionary<string, object> ParseObject(string text, int maxDepth = DefaultMaxDepth)
        {
            var v = Parse(text, maxDepth) as Dictionary<string, object>;
            if (v == null) throw new JsonException("top-level value is not an object", 0, 1, 1);
            return v;
        }

        private sealed class Reader
        {
            private readonly string s;
            private readonly int maxDepth;
            private int i;
            internal Reader(string text, int maxDepth) { s = text; this.maxDepth = maxDepth; }
            internal bool End => i >= s.Length;

            internal void SkipBom() { if (i < s.Length && s[i] == '﻿') i++; }

            internal void SkipWs()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++; else break;
                }
            }

            internal void Fail(string msg)
            {
                int line = 1, col = 1;
                for (int k = 0; k < i && k < s.Length; k++) { if (s[k] == '\n') { line++; col = 1; } else col++; }
                throw new JsonException(msg, i, line, col);
            }

            internal object ReadValue(int depth)
            {
                if (depth > maxDepth) Fail("nesting deeper than " + maxDepth);
                if (End) Fail("unexpected end of input");
                char c = s[i];
                switch (c)
                {
                    case '{': return ReadObject(depth + 1);
                    case '[': return ReadArray(depth + 1);
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        Fail("unexpected character '" + Printable(c) + "'");
                        return null;
                }
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) Fail("invalid literal");
                i += word.Length;
            }

            private Dictionary<string, object> ReadObject(int depth)
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                i++; // {
                SkipWs();
                if (!End && s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs();
                    if (End || s[i] != '"') Fail("expected a string key");
                    string key = ReadString();
                    SkipWs();
                    if (End || s[i] != ':') Fail("expected ':'");
                    i++;
                    SkipWs();
                    d[key] = ReadValue(depth);
                    SkipWs();
                    if (End) Fail("unterminated object");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    Fail("expected ',' or '}'");
                }
            }

            private List<object> ReadArray(int depth)
            {
                var l = new List<object>();
                i++; // [
                SkipWs();
                if (!End && s[i] == ']') { i++; return l; }
                while (true)
                {
                    SkipWs();
                    l.Add(ReadValue(depth));
                    SkipWs();
                    if (End) Fail("unterminated array");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    Fail("expected ',' or ']'");
                }
            }

            private string ReadString()
            {
                i++; // opening quote
                StringBuilder sb = null;
                int runStart = i;
                while (true)
                {
                    if (End) Fail("unterminated string");
                    char c = s[i];
                    if (c == '"')
                    {
                        string tail = s.Substring(runStart, i - runStart);
                        i++;
                        if (sb == null) return tail;
                        sb.Append(tail);
                        return sb.ToString();
                    }
                    if (c < 0x20) Fail("control character in string");
                    if (c != '\\') { i++; continue; }
                    if (sb == null) sb = new StringBuilder();
                    sb.Append(s, runStart, i - runStart);
                    i++;
                    if (End) Fail("unterminated escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u': sb.Append(ReadHex4()); break;
                        default: i--; Fail("invalid escape '\\" + Printable(e) + "'"); break;
                    }
                    runStart = i;
                }
            }

            private char ReadHex4()
            {
                if (i + 4 > s.Length) Fail("truncated \\u escape");
                int v = 0;
                for (int k = 0; k < 4; k++)
                {
                    char h = s[i + k];
                    int d = h >= '0' && h <= '9' ? h - '0' : h >= 'a' && h <= 'f' ? h - 'a' + 10 : h >= 'A' && h <= 'F' ? h - 'A' + 10 : -1;
                    if (d < 0) Fail("invalid hex digit in \\u escape");
                    v = v * 16 + d;
                }
                i += 4;
                return (char)v; // lone surrogates are kept as-is (round-trip safe); pairs simply follow each other
            }

            private object ReadNumber()
            {
                int start = i;
                bool isInt = true;
                if (s[i] == '-') i++;
                if (End) Fail("truncated number");
                if (s[i] == '0') { i++; if (!End && s[i] >= '0' && s[i] <= '9') Fail("leading zero in number"); }
                else if (s[i] >= '1' && s[i] <= '9') { while (!End && s[i] >= '0' && s[i] <= '9') i++; }
                else Fail("invalid number");
                if (!End && s[i] == '.')
                {
                    isInt = false; i++;
                    if (End || s[i] < '0' || s[i] > '9') Fail("digit expected after '.'");
                    while (!End && s[i] >= '0' && s[i] <= '9') i++;
                }
                if (!End && (s[i] == 'e' || s[i] == 'E'))
                {
                    isInt = false; i++;
                    if (!End && (s[i] == '+' || s[i] == '-')) i++;
                    if (End || s[i] < '0' || s[i] > '9') Fail("digit expected in exponent");
                    while (!End && s[i] >= '0' && s[i] <= '9') i++;
                }
                string lit = s.Substring(start, i - start);
                if (isInt && long.TryParse(lit, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return l;
                if (!double.TryParse(lit, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) Fail("invalid number");
                return d; // out-of-range literals become +/-Infinity per double.Parse; callers validate ranges
            }

            private static string Printable(char c) => c < 0x20 ? "\\u" + ((int)c).ToString("x4") : c.ToString();
        }

        // ---------------------------------------------------------------- write

        /// indent: null/"" = compact; e.g. "  " = pretty. asciiOnly escapes every non-ASCII char as \uXXXX.
        internal static string Write(object value, string indent = null, bool asciiOnly = false)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value, string.IsNullOrEmpty(indent) ? null : indent, 0, asciiOnly, 0);
            return sb.ToString();
        }

        internal static void Write(TextWriter w, object value, string indent = null, bool asciiOnly = false)
            => w.Write(Write(value, indent, asciiOnly));

        private static void WriteValue(StringBuilder sb, object v, string indent, int level, bool ascii, int depth)
        {
            if (depth > 256) throw new InvalidOperationException("Json.Write: nesting too deep (cycle?)");
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string str: WriteString(sb, str, ascii); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case char ch: WriteString(sb, ch.ToString(), ascii); return;
                case double d: WriteDouble(sb, d); return;
                case float f: WriteFloat(sb, f); return;
                case decimal m: sb.Append(m.ToString(CultureInfo.InvariantCulture)); return;
                case long _: case int _: case short _: case sbyte _:
                case ulong _: case uint _: case ushort _: case byte _:
                    sb.Append(((IFormattable)v).ToString(null, CultureInfo.InvariantCulture)); return;
                case Enum e: WriteString(sb, e.ToString(), ascii); return;
                case IDictionary dict: WriteObject(sb, dict, indent, level, ascii, depth); return;
                case IEnumerable seq: WriteArray(sb, seq, indent, level, ascii, depth); return;
                default: WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture), ascii); return;
            }
        }

        private static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            string r = d.ToString("R", CultureInfo.InvariantCulture);
            sb.Append(r);
            // keep the value a "double" on re-read: 1.0 -> "1.0", not "1" (which would come back as long)
            if (r.IndexOf('.') < 0 && r.IndexOf('E') < 0 && r.IndexOf('e') < 0) sb.Append(".0");
        }

        private static void WriteFloat(StringBuilder sb, float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) { sb.Append("null"); return; }
            // shortest text that round-trips the float, read back as the same float value
            string r = f.ToString("R", CultureInfo.InvariantCulture);
            sb.Append(r);
            if (r.IndexOf('.') < 0 && r.IndexOf('E') < 0 && r.IndexOf('e') < 0) sb.Append(".0");
        }

        private static void NewLine(StringBuilder sb, string indent, int level)
        {
            if (indent == null) return;
            sb.Append('\n');
            for (int k = 0; k < level; k++) sb.Append(indent);
        }

        private static void WriteObject(StringBuilder sb, IDictionary dict, string indent, int level, bool ascii, int depth)
        {
            if (dict.Count == 0) { sb.Append("{}"); return; }
            sb.Append('{');
            bool first = true;
            // Dictionary<string, object> enumerates in insertion order when nothing was removed; keep that order
            foreach (DictionaryEntry kv in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                NewLine(sb, indent, level + 1);
                WriteString(sb, kv.Key as string ?? Convert.ToString(kv.Key, CultureInfo.InvariantCulture), ascii);
                sb.Append(indent == null ? ":" : ": ");
                WriteValue(sb, kv.Value, indent, level + 1, ascii, depth + 1);
            }
            NewLine(sb, indent, level);
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable seq, string indent, int level, bool ascii, int depth)
        {
            sb.Append('[');
            bool first = true;
            foreach (object item in seq)
            {
                if (!first) sb.Append(',');
                first = false;
                NewLine(sb, indent, level + 1);
                WriteValue(sb, item, indent, level + 1, ascii, depth + 1);
            }
            if (!first) NewLine(sb, indent, level);
            sb.Append(']');
        }

        internal static void WriteString(StringBuilder sb, string str, bool ascii = false)
        {
            sb.Append('"');
            for (int k = 0; k < str.Length; k++)
            {
                char c = str[k];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (char.IsHighSurrogate(c) && k + 1 < str.Length && char.IsLowSurrogate(str[k + 1]))
                        {
                            // a valid pair: raw (UTF-8 encodes it as one 4-byte char) or two escapes
                            if (ascii) AppendU(sb, c);
                            else sb.Append(c);
                            char lo = str[++k];
                            if (ascii) AppendU(sb, lo); else sb.Append(lo);
                        }
                        // < 0x20 must be escaped; U+2028/2029 too (they break JS embedding); a LONE surrogate is
                        // always escaped so the output stays valid UTF-8 and round-trips exactly
                        else if (c < 0x20 || c == '\u2028' || c == '\u2029' || char.IsSurrogate(c) || (ascii && c > 0x7E))
                            AppendU(sb, c);
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private static StringBuilder AppendU(StringBuilder sb, char c) => sb.Append("\\u").Append(((int)c).ToString("x4"));

        internal static string Quote(string s) { var sb = new StringBuilder(s.Length + 2); WriteString(sb, s); return sb.ToString(); }

        // ---------------------------------------------------------------- typed access helpers (never throw)

        internal static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
        internal static List<object> Arr(object o) => o as List<object>;

        internal static object Get(IDictionary<string, object> d, string key)
            => d != null && key != null && d.TryGetValue(key, out object v) ? v : null;

        internal static bool Has(IDictionary<string, object> d, string key) => d != null && key != null && d.ContainsKey(key);

        internal static string GetString(IDictionary<string, object> d, string key, string def = null)
            => Get(d, key) is string s ? s : def;

        internal static bool GetBool(IDictionary<string, object> d, string key, bool def = false)
            => Get(d, key) is bool b ? b : def;

        internal static long GetLong(IDictionary<string, object> d, string key, long def = 0)
        {
            object v = Get(d, key);
            if (v is long l) return l;
            if (v is double x && !double.IsNaN(x) && x >= long.MinValue && x <= long.MaxValue && Math.Floor(x) == x) return (long)x;
            return def;
        }

        internal static int GetInt(IDictionary<string, object> d, string key, int def = 0)
        {
            long l = GetLong(d, key, long.MinValue);
            return l == long.MinValue || l < int.MinValue || l > int.MaxValue ? def : (int)l;
        }

        internal static double GetDouble(IDictionary<string, object> d, string key, double def = 0)
        {
            object v = Get(d, key);
            if (v is double x) return x;
            if (v is long l) return l;
            return def;
        }

        internal static Dictionary<string, object> GetObject(IDictionary<string, object> d, string key) => Get(d, key) as Dictionary<string, object>;
        internal static List<object> GetArray(IDictionary<string, object> d, string key) => Get(d, key) as List<object>;

        /// Array of strings; non-string items are skipped. Missing key -> empty list.
        internal static List<string> GetStrings(IDictionary<string, object> d, string key)
        {
            var r = new List<string>();
            var a = GetArray(d, key);
            if (a != null) foreach (var x in a) if (x is string s) r.Add(s);
            return r;
        }
    }
}
