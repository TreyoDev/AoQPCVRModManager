// WP6: PathPolicy (normalisation, extensions, zip-slip, roots) and ZipReader (stored, deflate, CRC, limits).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AoQModManager.Shared;

namespace MMUnit
{
    /// Minimal zip writer for tests (stored or deflate entries).
    internal static class ZipMaker
    {
        /// entries: name, text, "d" (deflate) or "s" (stored), repeated
        internal static byte[] Make(params string[] e)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            var central = new MemoryStream();
            var cw = new BinaryWriter(central);
            int count = e.Length / 3;
            for (int k = 0; k < count; k++)
            {
                string name = e[k * 3], text = e[k * 3 + 1]; bool deflate = e[k * 3 + 2] == "d";
                byte[] data = Encoding.UTF8.GetBytes(text ?? "");
                byte[] comp = data;
                if (deflate)
                {
                    var c = new MemoryStream();
                    using (var d = new DeflateStream(c, CompressionMode.Compress, true)) d.Write(data, 0, data.Length);
                    comp = c.ToArray();
                }
                uint crc = ZipReader.Crc.Of(data);
                byte[] nb = Encoding.UTF8.GetBytes(name);
                long off = ms.Position;
                w.Write(0x04034b50u); w.Write((ushort)20); w.Write((ushort)0); w.Write((ushort)(deflate ? 8 : 0)); w.Write(0u);
                w.Write(crc); w.Write((uint)comp.Length); w.Write((uint)data.Length); w.Write((ushort)nb.Length); w.Write((ushort)0);
                w.Write(nb); w.Write(comp);
                cw.Write(0x02014b50u); cw.Write((ushort)20); cw.Write((ushort)20); cw.Write((ushort)0); cw.Write((ushort)(deflate ? 8 : 0)); cw.Write(0u);
                cw.Write(crc); cw.Write((uint)comp.Length); cw.Write((uint)data.Length); cw.Write((ushort)nb.Length); cw.Write((ushort)0); cw.Write((ushort)0);
                cw.Write((ushort)0); cw.Write((ushort)0); cw.Write(0u); cw.Write((uint)off); cw.Write(nb);
            }
            long cdOff = ms.Position;
            var cd = central.ToArray();
            w.Write(cd);
            w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)count); w.Write((ushort)count);
            w.Write((uint)cd.Length); w.Write((uint)cdOff); w.Write((ushort)0);
            return ms.ToArray();
        }
    }

    internal static class PolicyTests
    {
        [Test] static void NormalizeRelative()
        {
            Assert.Equal("a/b/c.dll", PathPolicy.NormalizeRelative("a\\b/./c.dll", out _));
            foreach (var bad in new[] { "", "/abs.dll", "\\abs.dll", "C:/x.dll", "c:x.dll", "a/../b.dll", "..", "a//b.dll", "con.dll", "a/b?.dll", "trail./x.dll", "x.dll:ads" })
                Assert.Null(PathPolicy.NormalizeRelative(bad, out _), "rejects '" + bad + "'");
            Assert.Equal("dir", PathPolicy.NormalizeRelative("dir/", out _, out bool isDir));
            Assert.True(isDir);
            Assert.True(PathPolicy.IsSafeDirName("SomeMenu", out _));
            Assert.False(PathPolicy.IsSafeDirName("a/b", out _));
            Assert.False(PathPolicy.IsSafeDirName("..", out _));
        }

        [Test] static void ExtensionsPerRoot()
        {
            Assert.NotNull(PathPolicy.CheckTarget("plugins", "X/Mod.dll", out _));
            Assert.NotNull(PathPolicy.CheckTarget("plugins", "X/icon.PNG", out _));
            Assert.Null(PathPolicy.CheckTarget("plugins", "X/run.exe", out _));
            Assert.Null(PathPolicy.CheckTarget("plugins", "X/a.cfg", out _), ".cfg only to config");
            Assert.NotNull(PathPolicy.CheckTarget("config", "x.cfg", out _));
            Assert.Null(PathPolicy.CheckTarget("config", "x.dll", out _));
            Assert.Null(PathPolicy.CheckTarget("plugins", "noext", out _));
        }

        [Test] static void SafeCombineAndZipMapping()
        {
            string root = Tmp.NewDir();
            Assert.NotNull(PathPolicy.SafeCombine(root, "a/b.dll", out _));
            Assert.Null(PathPolicy.SafeCombine(root, "../b.dll", out _));
            Assert.True(PathPolicy.IsInside(root, Path.Combine(root, "x")));
            Assert.False(PathPolicy.IsInside(root, root + "x/y"), "sibling with the same prefix");
            Assert.Equal("Mod.dll", PathPolicy.MapZipEntry("BepInEx/plugins/Mod/Mod.dll", "BepInEx/plugins/Mod/", "plugins", out string e1));
            Assert.Null(e1);
            Assert.Null(PathPolicy.MapZipEntry("README.md", "BepInEx/plugins/Mod/", "plugins", out string e2), "outside strip: skipped");
            Assert.Null(e2);
            Assert.Null(PathPolicy.MapZipEntry("BepInEx/plugins/Mod/../../../evil.dll", "BepInEx/plugins/Mod", "plugins", out string e3));
            Assert.NotNull(e3, "zip-slip is an error, not a skip");
            Assert.Null(PathPolicy.MapZipEntry("Mod/x.exe", null, "plugins", out string e4));
            Assert.NotNull(e4);
            Assert.Null(PathPolicy.MapZipEntry("Mod/", null, "plugins", out _), "directory entry");
        }

        [Test] static void ZipStoredAndDeflate()
        {
            string big = new string('z', 5000) + "end";
            var z = ZipMaker.Make("a.txt", "hello", "s", "dir/b.txt", big, "d", "dir/", "", "s");
            using (var r = new ZipReader(new MemoryStream(z)))
            {
                Assert.Equal(3, r.Entries.Count);
                Assert.Equal("hello", Encoding.UTF8.GetString(r.Extract(r.Entries[0])));
                Assert.Equal(big, Encoding.UTF8.GetString(r.Extract(r.Entries[1])));
                Assert.True(r.Entries[2].IsDirectory);
                Assert.Throws<InvalidDataException>(() => r.Extract(r.Entries[1], 100), "maxBytes");
                string dir = Tmp.NewDir();
                r.ExtractToFile(r.Entries[1], Path.Combine(dir, "x/y.txt"));
                Assert.Equal(big, File.ReadAllText(Path.Combine(dir, "x/y.txt")));
            }
        }

        [Test] static void ZipCorruptionDetected()
        {
            var z = ZipMaker.Make("a.txt", "hello world", "s");
            z[30 + 5 + 2] ^= 0x55;   // flip a data byte (local header 30 + name 5)
            using (var r = new ZipReader(new MemoryStream(z)))
                Assert.Throws<InvalidDataException>(() => r.Extract(r.Entries[0]), "crc");
            Assert.Throws<InvalidDataException>(() => new ZipReader(new MemoryStream(Encoding.ASCII.GetBytes("not a zip at all, definitely not"))));
            var t = ZipMaker.Make("a.txt", "hello", "s");
            Array.Resize(ref t, t.Length - 10);
            Assert.Throws<InvalidDataException>(() => new ZipReader(new MemoryStream(t)), "truncated");
        }
    }
}
