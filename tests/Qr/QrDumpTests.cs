using System;
using System.IO;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Qr;
using Xunit;

namespace Dd2CouchCoopPlus.Qr.Tests
{
    /// <summary>
    /// Not a real test: when QR_DUMP_DIR is set, writes the sample matrices as text so
    /// tests/Qr/verify_qr.py can decode them with independent tools. Does nothing otherwise.
    /// </summary>
    public class QrDumpTests
    {
        [Fact]
        public void DumpSamplesWhenRequested()
        {
            string dir = Environment.GetEnvironmentVariable("QR_DUMP_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            for (int i = 0; i < Samples.All.Length; i++)
            {
                string text = Samples.All[i];
                Assert.True(QrMatrix.TryEncode(text, out bool[,] m));
                var sb = new StringBuilder();
                sb.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(text))).Append('\n');
                sb.Append(Samples.ToRows(m).Replace('/', '\n')).Append('\n');
                File.WriteAllText(Path.Combine(dir, "sample" + i + ".txt"), sb.ToString());
            }
        }
    }

    internal static class Samples
    {
        public const string Url = "http://192.168.210.210:26953/?t=0123456789abcdef0123456789abcdef";
        public const string Twenty = "20 bytes of text ok!";
        public static readonly string Hundred = Repeat("The quick brown fox jumps over the lazy dog. ", 100);
        public static readonly string HundredFifty = Repeat("http://example.test/path?q=AbC123&x=", 150);
        public const string NonAscii = "Grüße, 冒険者! ¿Listo? 🎲 http://10.0.0.5:26953/?t=é";
        public static readonly string Max = Repeat("0123456789", 213);

        public static readonly string[] All = { Url, Twenty, Hundred, HundredFifty, NonAscii, Max, "A" };

        public static string Repeat(string unit, int length)
        {
            var sb = new StringBuilder();
            while (sb.Length < length) sb.Append(unit);
            return sb.ToString(0, length);
        }

        /// <summary>Each row packed most significant bit first into hex (zero padded on the right), rows separated by '/'.</summary>
        public static string ToHexRows(bool[,] m)
        {
            int n = m.GetLength(0);
            var sb = new StringBuilder();
            for (int r = 0; r < n; r++)
            {
                if (r > 0) sb.Append('/');
                for (int c = 0; c < n; c += 4)
                {
                    int nibble = 0;
                    for (int k = 0; k < 4; k++) nibble = (nibble << 1) | (c + k < n && m[r, c + k] ? 1 : 0);
                    sb.Append("0123456789abcdef"[nibble]);
                }
            }
            return sb.ToString();
        }

        /// <summary>Rows of '1' (dark) and '0' (light), separated by '/'.</summary>
        public static string ToRows(bool[,] m)
        {
            int n = m.GetLength(0);
            var sb = new StringBuilder();
            for (int r = 0; r < n; r++)
            {
                if (r > 0) sb.Append('/');
                for (int c = 0; c < n; c++) sb.Append(m[r, c] ? '1' : '0');
            }
            return sb.ToString();
        }
    }
}
