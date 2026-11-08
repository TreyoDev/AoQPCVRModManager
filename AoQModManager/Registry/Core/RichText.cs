// AoQ Mod Manager v2: rich-text sanitiser for registry text written by others (WP6, spec 3.5).
// Allowed: <b> <i> <u> <s> <color=#hex|name> <size=80%..120%> <br> and their closing tags. Every other tag
// (<sprite> <link> <material> <font> <quad> <noparse> ...) is removed. Length caps per field.
using System;
using System.Text;
using System.Text.RegularExpressions;

namespace AoQModManager.Registry
{
    internal static class RichText
    {
        internal const int SummaryMax = 160, DescriptionMax = 8000, ChangelogMax = 4000, NameMax = 80;

        private static readonly Regex Tag = new Regex(@"<(/?)([a-zA-Z]+)(=[^<>]*)?\s*>", RegexOptions.CultureInvariant);
        private static readonly Regex ColorVal = new Regex(@"^=(#[0-9a-fA-F]{3,8}|""?(red|green|blue|white|black|yellow|orange|purple|grey|gray|lightblue)""?)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex SizeVal = new Regex(@"^=""?(\d{2,3})%""?$", RegexOptions.CultureInvariant);

        internal static string Sanitize(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            int pos = 0;
            foreach (Match m in Tag.Matches(s))
            {
                sb.Append(StripBrackets(s.Substring(pos, m.Index - pos)));
                pos = m.Index + m.Length;
                string close = m.Groups[1].Value, name = m.Groups[2].Value.ToLowerInvariant(), val = m.Groups[3].Value;
                bool keep = false;
                switch (name)
                {
                    case "b": case "i": case "u": case "s": keep = val.Length == 0; break;
                    case "br": keep = close.Length == 0 && val.Length == 0; break;
                    case "color": keep = close.Length > 0 ? val.Length == 0 : ColorVal.IsMatch(val); break;
                    case "size":
                        if (close.Length > 0) keep = val.Length == 0;
                        else { var sm = SizeVal.Match(val); keep = sm.Success && int.TryParse(sm.Groups[1].Value, out int pct) && pct >= 80 && pct <= 120; }
                        break;
                }
                if (keep) sb.Append(m.Value);
            }
            sb.Append(StripBrackets(s.Substring(pos)));
            string r = sb.ToString();
            if (maxLen > 0 && r.Length > maxLen) r = r.Substring(0, Math.Max(0, maxLen - 3)) + "...";
            return r;
        }

        /// Stray '<' that is not part of an allowed tag would let a later fragment form a tag: drop the brackets.
        private static string StripBrackets(string t) => t.IndexOf('<') < 0 && t.IndexOf('>') < 0 ? t : t.Replace("<", "").Replace(">", "");

        internal static string Plain0(string s) => Plain(s, 0);

        /// Plain single-line text (names, tags, ids shown in labels): no tags at all, no control characters.
        internal static string Plain(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            foreach (char c in Regex.Replace(s, "<[^<>]*>", "")) if (c >= ' ' && c != '<' && c != '>') sb.Append(c);
            string r = sb.ToString().Trim();
            if (maxLen > 0 && r.Length > maxLen) r = r.Substring(0, Math.Max(0, maxLen - 3)) + "...";
            return r;
        }
    }
}
