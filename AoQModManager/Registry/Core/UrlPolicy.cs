// AoQ Mod Manager v2: URL rules for registry lists, artifacts, images and redirects (WP6, spec 6.1 and 11.2).
// HTTPS only; no userinfo; no IP-literal hosts. Test builds only: http(s) to loopback while the TestHarness is loaded
// (AllowLoopbackHttp is set by RegistrySubsystem under #if AOQMM_TESTBUILD; release builds never set it).
using System;

namespace AoQModManager.Registry
{
    internal static class UrlPolicy
    {
        internal static bool AllowLoopbackHttp;
        internal const int MaxLength = 2048;

        /// null = allowed, else the error text (names the URL).
        internal static string Check(string url)
        {
            if (string.IsNullOrEmpty(url)) return "empty URL";
            string shown = url.Length > 120 ? url.Substring(0, 120) + "..." : url;
            if (url.Length > MaxLength) return "URL too long: " + shown;
            foreach (char c in url) if (c <= ' ' || c == '\\') return "invalid character in URL: " + shown;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "not a valid URL: " + shown;
            if (!string.IsNullOrEmpty(u.UserInfo)) return "URLs with a user name or password are not allowed: " + shown;
            bool loopback = IsLoopbackHost(u);
            if (loopback && AllowLoopbackHttp && (u.Scheme == "http" || u.Scheme == "https")) return null;
            if (u.Scheme != "https") return "only https:// is allowed (" + u.Scheme + "://): " + shown;
            if (u.HostNameType == UriHostNameType.IPv4 || u.HostNameType == UriHostNameType.IPv6) return "IP addresses are not allowed, use a host name: " + shown;
            if (u.HostNameType != UriHostNameType.Dns || string.IsNullOrEmpty(u.Host)) return "not a valid host name: " + shown;
            return null;
        }

        internal static bool IsLoopbackHost(Uri u)
        {
            string h = u.Host.Trim('[', ']');
            return h == "127.0.0.1" || h == "::1" || string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase);
        }

        /// Resolves a redirect Location against the current URL and checks it (https -> http downgrades are rejected).
        internal static string CheckRedirect(string current, string location, out string next)
        {
            next = null;
            if (string.IsNullOrEmpty(location)) return "redirect without a Location";
            if (!Uri.TryCreate(current, UriKind.Absolute, out var cur)) return "bad URL " + current;
            if (!Uri.TryCreate(cur, location, out var n)) return "bad redirect target " + location;
            next = n.AbsoluteUri;
            string err = Check(next);
            return err == null ? null : "redirect rejected: " + err;
        }
    }
}
