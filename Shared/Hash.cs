// AoQ Mod Manager v2: streaming SHA-256 (WP1). No UnityEngine/BepInEx references.
// Hex is always lowercase. SHA256Managed is used directly (no CryptoConfig lookup), which works in Unity's Mono,
// in the BepInEx preloader and in plain mono.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AoQModManager.Shared
{
    internal static class Hash
    {
        internal const int HexLength = 64;

        internal static string Sha256Hex(byte[] data) => Sha256Hex(data, 0, data.Length);

        internal static string Sha256Hex(byte[] data, int offset, int count)
        {
            using (var h = new SHA256Managed()) return ToHex(h.ComputeHash(data, offset, count));
        }

        internal static string Sha256Hex(string utf8Text) => Sha256Hex(Encoding.UTF8.GetBytes(utf8Text));

        /// Reads the stream to its end from the current position (does not dispose it).
        internal static string Sha256Hex(Stream s)
        {
            using (var h = new Sha256Stream()) { h.Append(s); return h.FinishHex(); }
        }

        internal static string Sha256File(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920))
                return Sha256Hex(fs);
        }

        /// Sha256File, but null instead of an exception (missing/locked file).
        internal static string TrySha256File(string path)
        {
            try { return File.Exists(path) ? Sha256File(path) : null; } catch { return null; }
        }

        internal static string ToHex(byte[] b)
        {
            var c = new char[b.Length * 2];
            for (int k = 0; k < b.Length; k++)
            {
                int hi = b[k] >> 4, lo = b[k] & 15;
                c[2 * k] = (char)(hi < 10 ? '0' + hi : 'a' + hi - 10);
                c[2 * k + 1] = (char)(lo < 10 ? '0' + lo : 'a' + lo - 10);
            }
            return new string(c);
        }

        /// 64 hex chars (either case).
        internal static bool IsSha256Hex(string s)
        {
            if (s == null || s.Length != HexLength) return false;
            foreach (char ch in s)
                if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F'))) return false;
            return true;
        }

        /// Case-insensitive hex compare, constant time for equal lengths. null never matches.
        internal static bool HexEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int k = 0; k < a.Length; k++) diff |= char.ToLowerInvariant(a[k]) ^ char.ToLowerInvariant(b[k]);
            return diff == 0;
        }
    }

    /// Incremental SHA-256 for downloads: Append chunks as they arrive, then FinishHex once.
    internal sealed class Sha256Stream : IDisposable
    {
        private readonly SHA256Managed h = new SHA256Managed();
        private bool done;
        internal long Length { get; private set; }

        internal void Append(byte[] buf, int offset, int count)
        {
            if (done) throw new InvalidOperationException("hash already finished");
            if (count <= 0) return;
            h.TransformBlock(buf, offset, count, null, 0);
            Length += count;
        }

        internal void Append(byte[] buf) => Append(buf, 0, buf.Length);

        internal void Append(Stream s)
        {
            var buf = new byte[81920];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) Append(buf, 0, n);
        }

        internal string FinishHex()
        {
            if (done) throw new InvalidOperationException("hash already finished");
            done = true;
            h.TransformFinalBlock(new byte[0], 0, 0);
            return Hash.ToHex(h.Hash);
        }

        public void Dispose() => ((IDisposable)h).Dispose();
    }
}
