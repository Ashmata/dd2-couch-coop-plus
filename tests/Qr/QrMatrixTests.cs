using System;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Qr;
using Xunit;

namespace Dd2CouchCoopPlus.Qr.Tests
{
    public class QrMatrixTests
    {
        private static bool[,] Encode(string text)
        {
            Assert.True(QrMatrix.TryEncode(text, out bool[,] m));
            Assert.NotNull(m);
            Assert.Equal(m.GetLength(0), m.GetLength(1));
            return m;
        }

        [Theory]
        [InlineData(1, 1)]     // version 1 holds 14 bytes at level M
        [InlineData(14, 1)]
        [InlineData(15, 2)]
        [InlineData(26, 2)]
        [InlineData(27, 3)]
        [InlineData(42, 3)]
        [InlineData(62, 4)]
        [InlineData(64, 5)]
        [InlineData(84, 5)]
        [InlineData(106, 6)]
        [InlineData(122, 7)]
        [InlineData(150, 8)]
        [InlineData(152, 8)]
        [InlineData(153, 9)]
        [InlineData(180, 9)]
        [InlineData(181, 10)]
        [InlineData(213, 10)]
        public void PicksSmallestVersion(int bytes, int version)
        {
            bool[,] m = Encode(Samples.Repeat("aZ9/", bytes));
            Assert.Equal(17 + 4 * version, m.GetLength(0));
        }

        [Fact]
        public void ExampleUrlIsVersion5()
        {
            Assert.Equal(64, Encoding.UTF8.GetByteCount(Samples.Url));
            Assert.Equal(37, Encode(Samples.Url).GetLength(0));
        }

        [Fact]
        public void RejectsNullEmptyAndTooLong()
        {
            Assert.False(QrMatrix.TryEncode(null, out bool[,] m));
            Assert.Null(m);
            Assert.False(QrMatrix.TryEncode("", out m));
            Assert.Null(m);
            Assert.False(QrMatrix.TryEncode(new string('x', QrMatrix.MaxBytes + 1), out m));
            Assert.Null(m);
            Assert.False(QrMatrix.TryEncode(new string('x', 100000), out m));
            Assert.Null(m);
            // 72 characters but 216 UTF-8 bytes: the limit is bytes, not characters.
            Assert.False(QrMatrix.TryEncode(new string('\u5192', 72), out m));
            Assert.Null(m);
            Assert.True(QrMatrix.TryEncode(new string('\u5192', 71), out m));
        }

        [Fact]
        public void RejectsUnpairedSurrogateWithoutThrowing()
        {
            Assert.False(QrMatrix.TryEncode("abc\uD83C", out bool[,] m));
            Assert.Null(m);
        }

        public static TheoryData<string> AllSamples()
        {
            var data = new TheoryData<string>();
            foreach (string s in Samples.All) data.Add(s);
            return data;
        }

        [Theory]
        [MemberData(nameof(AllSamples))]
        public void HasFinderPatternsInThreeCorners(string text)
        {
            bool[,] m = Encode(text);
            int n = m.GetLength(0);
            AssertFinder(m, 0, 0);
            AssertFinder(m, 0, n - 7);
            AssertFinder(m, n - 7, 0);

            // Separators: the light ring just outside each finder.
            for (int i = 0; i < 8; i++)
            {
                Assert.False(m[7, i]);
                Assert.False(m[i, 7]);
                Assert.False(m[7, n - 1 - i]);
                Assert.False(m[i, n - 8]);
                Assert.False(m[n - 8, i]);
                Assert.False(m[n - 1 - i, 7]);
            }
        }

        private static void AssertFinder(bool[,] m, int top, int left)
        {
            for (int r = 0; r < 7; r++)
            {
                for (int c = 0; c < 7; c++)
                {
                    bool ring = r == 0 || r == 6 || c == 0 || c == 6;
                    bool core = r >= 2 && r <= 4 && c >= 2 && c <= 4;
                    Assert.Equal(ring || core, m[top + r, left + c]);
                }
            }
        }

        [Theory]
        [MemberData(nameof(AllSamples))]
        public void TimingPatternAlternatesAndDarkModuleIsSet(string text)
        {
            bool[,] m = Encode(text);
            int n = m.GetLength(0);
            for (int i = 8; i < n - 8; i++)
            {
                Assert.Equal(i % 2 == 0, m[6, i]);
                Assert.Equal(i % 2 == 0, m[i, 6]);
            }
            Assert.True(m[n - 8, 8]);
        }

        [Theory]
        [MemberData(nameof(AllSamples))]
        public void BothFormatCopiesAgreeAndSayLevelM(string text)
        {
            Assert.True(QrMatrix.TryEncode(text, out bool[,] m, out int mask));
            int n = m.GetLength(0);
            Assert.InRange(mask, 0, 7);

            int first = 0, second = 0;
            for (int i = 0; i < 15; i++)
            {
                bool a = i <= 5 ? m[i, 8] : i == 6 ? m[7, 8] : i == 7 ? m[8, 8] : i == 8 ? m[8, 7] : m[8, 14 - i];
                bool b = i < 8 ? m[8, n - 1 - i] : m[n - 15 + i, 8];
                if (a) first |= 1 << i;
                if (b) second |= 1 << i;
            }
            Assert.Equal(first, second);

            // Published format strings for level M, masks 0-7 (ISO/IEC 18004 Annex C table).
            int[] levelM = { 0x5412, 0x5125, 0x5E7C, 0x5B4B, 0x45F9, 0x40CE, 0x4F97, 0x4AA0 };
            Assert.Equal(levelM[mask], first);
        }

        [Fact]
        public void IsDeterministicAndReturnsFreshArrays()
        {
            bool[,] a = Encode(Samples.Url);
            bool[,] b = Encode(Samples.Url);
            Assert.NotSame(a, b);
            Assert.Equal(Samples.ToRows(a), Samples.ToRows(b));
            Assert.NotEqual(Samples.ToRows(a), Samples.ToRows(Encode(Samples.Url + "0")));
        }

        // Golden matrices. Both were decoded back to the input with zxing-cpp and OpenCV and are
        // bit-identical to python-qrcode's output for the same text, level and mask (tests/Qr/verify_qr.py).
        // Each row is packed most significant bit first into hex, zero padded on the right; rows joined by '/'.
        private const string GoldenTwenty =
            "fe923f8/8298208/bab7ae8/ba74ae8/bab62e8/827ca08/feaabf8/0044800/9fd14b8/55931a0/b7830d8/8162878/6b96" +
            "358/f4eb990/cb036c8/898e0e0/aaf9fb8/00b0880/feeeab8/82b58c8/baf5f98/baccb78/ba745d8/823d778/fefcec8";

        private const string GoldenUrl =
            "fedf5f63f8/82fb37aa08/ba99175ae8/ba63e772e8/ba8e9e82e8/823b838a08/feaaaaabf8/004d7bd800/9fcc1624b8/5" +
            "804a4bcb0/cb1dbd3428/110ef9aa78/ba91232e48/44650fd5c0/930fb89a78/e89887ace0/0ea276cf38/65a2431860/8f" +
            "3ab4f6e8/e4d79b79c8/16747b12c0/a95fd9b8a0/7a458df348/40b329b7a8/2b6d5f9618/a44032b5c0/f21f02bd38/b1c" +
            "ab130e8/9a37b17ff8/00c9deb890/feabf14ac8/82af84e898/bae3acbfc0/bac80f3a68/ba284370e8/82414113b8/fea6" +
            "333a08";

        [Fact]
        public void MatchesVerifiedGoldenForTwentyByteText()
        {
            Assert.Equal(GoldenTwenty, Samples.ToHexRows(Encode(Samples.Twenty)));
        }

        [Fact]
        public void MatchesVerifiedGoldenForExampleUrl()
        {
            Assert.Equal(GoldenUrl, Samples.ToHexRows(Encode(Samples.Url)));
        }
    }
}
