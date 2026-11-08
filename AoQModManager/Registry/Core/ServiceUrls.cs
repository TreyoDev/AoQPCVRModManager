// AoQ Mod Manager v2: the optional "services" block of a registry list (docs/REGISTRY.md, docs/TELEMETRY.md). Unity-free.
//   "services": { "download": "/dl/{id}/{version}/{platform}/{n}?r={reason}", "telemetry": "/telemetry" }
// A value is a path (resolved against the list's own URL) or an absolute URL on the SAME scheme + host + port as the
// list; anything else is ignored with a warning, so a copied list (homelab mirror) never sends anything to the
// original server, and a list can never point the manager's usage stats at a third party. URL rules: UrlPolicy.
using System;
using System.Text;

namespace AoQModManager.Registry
{
    internal static class ServiceUrls
    {
        private static readonly string[] Placeholders = { "{id}", "{version}", "{platform}", "{n}", "{reason}" };

        /// The usable template/URL, or null (why = the reason, null when the value was simply absent).
        internal static string Resolve(string value, string sourceUrl, bool isTemplate, out string why)
        {
            why = null;
            if (string.IsNullOrEmpty(value)) return null;
            if (!Uri.TryCreate(sourceUrl ?? "", UriKind.Absolute, out var src)) { why = "the list has no absolute URL"; return null; }
            if (value.Length > 512) { why = "too long"; return null; }
            string full;
            if (value.StartsWith("/", StringComparison.Ordinal))
            {
                if (value.StartsWith("//", StringComparison.Ordinal)) { why = "protocol-relative URL"; return null; }
                full = src.GetLeftPart(UriPartial.Authority) + value;
            }
            else full = value;
            string probe = Fill(full, "x", "x", "x", 0, "x", false);
            if (probe.IndexOf('{') >= 0 || probe.IndexOf('}') >= 0) { why = "unknown placeholder in " + value; return null; }
            if (isTemplate && (full.IndexOf("{id}", StringComparison.Ordinal) < 0 || full.IndexOf("{version}", StringComparison.Ordinal) < 0))
            { why = "needs {id} and {version}"; return null; }
            if (!isTemplate && probe != full) { why = "placeholders are only allowed in the download template"; return null; }
            string pe = UrlPolicy.Check(probe);
            if (pe != null) { why = pe; return null; }
            var u = new Uri(probe);
            if (!SameOrigin(u, src)) { why = "not on the list's own host (" + u.GetLeftPart(UriPartial.Authority) + ")"; return null; }
            return full;
        }

        internal static bool SameOrigin(Uri a, Uri b)
            => string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

        /// The download-counter URL for one mod download. reason: install | update | dependency.
        internal static string Download(string template, string id, string version, string platform, int artifactIndex, string reason)
            => template == null ? null : Fill(template, id, version, platform, artifactIndex, reason, true);

        private static string Fill(string t, string id, string version, string platform, int n, string reason, bool escape)
        {
            Func<string, string> e = s => escape ? Uri.EscapeDataString(s ?? "") : (s ?? "");
            var sb = new StringBuilder(t);
            sb.Replace(Placeholders[0], e(id)).Replace(Placeholders[1], e(version)).Replace(Placeholders[2], e(platform))
              .Replace(Placeholders[3], n.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace(Placeholders[4], e(reason));
            return sb.ToString();
        }
    }
}
