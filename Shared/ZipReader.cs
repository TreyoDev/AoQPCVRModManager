// AoQ Mod Manager v2: minimal zip reader (WP6, spec 2.1 / 7.2). Central directory + stored/deflate entries over
// System.dll's DeflateStream (the game ships no System.IO.Compression.dll). No zip64, no encryption, CRC-32 checked.
// Limits are enforced by the caller through PathPolicy (entry count, unpacked size).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace AoQModManager.Shared
{
    internal sealed class ZipEntry
    {
        internal string Name;
        internal int Method;              // 0 stored, 8 deflate
        internal int Flags;
        internal long CompressedSize, UncompressedSize;
        internal uint Crc32;
        internal long LocalHeaderOffset;
        internal bool IsDirectory => Name.EndsWith("/") || Name.EndsWith("\\");
        public override string ToString() => Name + " (" + UncompressedSize + " bytes)";
    }

    internal sealed class ZipReader : IDisposable
    {
        private readonly Stream s;
        private readonly bool own;
        internal readonly List<ZipEntry> Entries = new List<ZipEntry>();

        internal static ZipReader Open(string path) => new ZipReader(File.OpenRead(path), true);

        internal ZipReader(Stream stream, bool ownStream = false)
        {
            s = stream; own = ownStream;
            ReadCentralDirectory();
        }

        public void Dispose() { if (own) s.Dispose(); }

        private void ReadCentralDirectory()
        {
            long len = s.Length;
            if (len < 22) throw new InvalidDataException("not a zip file (too short)");
            int tail = (int)Math.Min(len, 22 + 65535);
            var buf = new byte[tail];
            s.Position = len - tail;
            ReadFully(buf, 0, tail);
            int eocd = -1;
            for (int i = tail - 22; i >= 0; i--)
                if (buf[i] == 0x50 && buf[i + 1] == 0x4b && buf[i + 2] == 0x05 && buf[i + 3] == 0x06) { eocd = i; break; }
            if (eocd < 0) throw new InvalidDataException("not a zip file (no end of central directory)");
            int count = U16(buf, eocd + 10);
            uint cdSize = U32(buf, eocd + 12);
            uint cdOffset = U32(buf, eocd + 16);
            if (count == 0xFFFF || cdOffset == 0xFFFFFFFF || cdSize == 0xFFFFFFFF) throw new InvalidDataException("zip64 is not supported");
            if (cdOffset + (long)cdSize > len) throw new InvalidDataException("corrupt zip (central directory out of range)");
            if (count > 4096) throw new InvalidDataException("too many zip entries (" + count + ")");
            var cd = new byte[cdSize];
            s.Position = cdOffset;
            ReadFully(cd, 0, (int)cdSize);
            int p = 0;
            for (int n = 0; n < count; n++)
            {
                if (p + 46 > cd.Length || U32(cd, p) != 0x02014b50) throw new InvalidDataException("corrupt zip (central directory entry " + n + ")");
                int flags = U16(cd, p + 8), method = U16(cd, p + 10);
                uint crc = U32(cd, p + 16), csize = U32(cd, p + 20), usize = U32(cd, p + 24);
                int nameLen = U16(cd, p + 28), extraLen = U16(cd, p + 30), commentLen = U16(cd, p + 32);
                uint local = U32(cd, p + 42);
                if (p + 46 + nameLen > cd.Length) throw new InvalidDataException("corrupt zip (entry name)");
                if (csize == 0xFFFFFFFF || usize == 0xFFFFFFFF || local == 0xFFFFFFFF) throw new InvalidDataException("zip64 is not supported");
                string name = Encoding.UTF8.GetString(cd, p + 46, nameLen);
                Entries.Add(new ZipEntry { Name = name, Method = method, Flags = flags, CompressedSize = csize, UncompressedSize = usize, Crc32 = crc, LocalHeaderOffset = local });
                p += 46 + nameLen + extraLen + commentLen;
            }
        }

        /// Streams an entry's data into dest, enforcing maxBytes and the CRC. Throws InvalidDataException on errors.
        internal void CopyTo(ZipEntry e, Stream dest, long maxBytes)
        {
            if ((e.Flags & 1) != 0) throw new InvalidDataException("encrypted zip entry: " + e.Name);
            if (e.Method != 0 && e.Method != 8) throw new InvalidDataException("unsupported compression method " + e.Method + ": " + e.Name);
            if (e.UncompressedSize > maxBytes) throw new InvalidDataException("zip entry too large: " + e.Name);
            var lh = new byte[30];
            s.Position = e.LocalHeaderOffset;
            ReadFully(lh, 0, 30);
            if (U32(lh, 0) != 0x04034b50) throw new InvalidDataException("corrupt zip (local header): " + e.Name);
            long dataStart = e.LocalHeaderOffset + 30 + U16(lh, 26) + U16(lh, 28);
            if (dataStart + e.CompressedSize > s.Length) throw new InvalidDataException("corrupt zip (data out of range): " + e.Name);
            s.Position = dataStart;
            Stream src = new SubStream(s, e.CompressedSize);
            if (e.Method == 8) src = new DeflateStream(src, CompressionMode.Decompress, false);
            uint crc = 0xFFFFFFFF;
            long total = 0;
            var buf = new byte[81920];
            int r;
            while ((r = src.Read(buf, 0, buf.Length)) > 0)
            {
                total += r;
                if (total > e.UncompressedSize || total > maxBytes) throw new InvalidDataException("zip entry larger than declared: " + e.Name);
                crc = Crc.Update(crc, buf, 0, r);
                dest.Write(buf, 0, r);
            }
            if (total != e.UncompressedSize) throw new InvalidDataException("zip entry truncated: " + e.Name);
            if ((crc ^ 0xFFFFFFFF) != e.Crc32) throw new InvalidDataException("zip entry CRC mismatch: " + e.Name);
        }

        internal byte[] Extract(ZipEntry e, long maxBytes = PathPolicy.MaxUnpackedBytes)
        {
            using (var ms = new MemoryStream()) { CopyTo(e, ms, maxBytes); return ms.ToArray(); }
        }

        internal void ExtractToFile(ZipEntry e, string path, long maxBytes = PathPolicy.MaxUnpackedBytes)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) CopyTo(e, f, maxBytes);
        }

        private void ReadFully(byte[] b, int off, int count)
        {
            while (count > 0)
            {
                int r = s.Read(b, off, count);
                if (r <= 0) throw new InvalidDataException("unexpected end of zip");
                off += r; count -= r;
            }
        }

        private static int U16(byte[] b, int i) => b[i] | (b[i + 1] << 8);
        private static uint U32(byte[] b, int i) => (uint)(b[i] | (b[i + 1] << 8) | (b[i + 2] << 16) | (b[i + 3] << 24));

        internal static class Crc
        {
            private static readonly uint[] T = Build();
            private static uint[] Build()
            {
                var t = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    uint c = i;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    t[i] = c;
                }
                return t;
            }
            internal static uint Update(uint crc, byte[] b, int off, int n)
            {
                for (int i = 0; i < n; i++) crc = T[(crc ^ b[off + i]) & 0xFF] ^ (crc >> 8);
                return crc;
            }
            internal static uint Of(byte[] b) => Update(0xFFFFFFFF, b, 0, b.Length) ^ 0xFFFFFFFF;
        }

        /// Read-only window over the underlying stream (DeflateStream must not read past the entry).
        private sealed class SubStream : Stream
        {
            private readonly Stream b; private long left;
            internal SubStream(Stream baseStream, long length) { b = baseStream; left = length; }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (left <= 0) return 0;
                int r = b.Read(buffer, offset, (int)Math.Min(count, left));
                left -= r;
                return r;
            }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
