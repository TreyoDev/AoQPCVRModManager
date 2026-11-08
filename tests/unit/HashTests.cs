// WP1: Shared/Hash.cs
using System.IO;
using System.Text;
using AoQModManager.Shared;

namespace MMUnit
{
    internal static class HashTests
    {
        [Test] static void KnownVectors()
        {
            Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", Hash.Sha256Hex(new byte[0]));
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Hash.Sha256Hex("abc"));
            Assert.Equal("248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1",
                Hash.Sha256Hex("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq"));
        }

        [Test] static void StreamingMatchesOneShot()
        {
            var data = new byte[300000];
            for (int k = 0; k < data.Length; k++) data[k] = (byte)(k * 31 + 7);
            string one = Hash.Sha256Hex(data);
            using (var h = new Sha256Stream())
            {
                int pos = 0, chunk = 1;
                while (pos < data.Length) { int n = System.Math.Min(chunk, data.Length - pos); h.Append(data, pos, n); pos += n; chunk = chunk * 3 + 1; }
                Assert.Equal((long)data.Length, h.Length);
                Assert.Equal(one, h.FinishHex());
                Assert.Throws<System.InvalidOperationException>(() => h.FinishHex(), "finish twice");
            }
            Assert.Equal(one, Hash.Sha256Hex(new MemoryStream(data)));
            string f = Path.Combine(Tmp.NewDir("hash"), "x.bin");
            File.WriteAllBytes(f, data);
            Assert.Equal(one, Hash.Sha256File(f));
            Assert.Equal(one, Hash.TrySha256File(f));
            Assert.Null(Hash.TrySha256File(f + ".missing"));
        }

        [Test] static void HexHelpers()
        {
            string h = Hash.Sha256Hex("abc");
            Assert.True(Hash.IsSha256Hex(h));
            Assert.True(Hash.IsSha256Hex(h.ToUpperInvariant()));
            Assert.False(Hash.IsSha256Hex(h.Substring(1)));
            Assert.False(Hash.IsSha256Hex(h.Substring(1) + "g"));
            Assert.False(Hash.IsSha256Hex(null));
            Assert.True(Hash.HexEquals(h, h.ToUpperInvariant()));
            Assert.False(Hash.HexEquals(h, Hash.Sha256Hex("abd")));
            Assert.False(Hash.HexEquals(null, null));
            Assert.Equal("00ff10", Hash.ToHex(new byte[] { 0, 255, 16 }));
        }
    }
}
