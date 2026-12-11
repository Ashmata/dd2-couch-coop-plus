using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Dd2CouchCoopPlus.Crypto.Tests
{
    /// <summary>Finds and reads the shared files in tools/crypto-vectors (same ones the JavaScript side uses).</summary>
    internal static class Vectors
    {
        public static readonly string Dir = FindDir();
        public static string GeneratedDir { get { return Path.Combine(Dir, "generated"); } }

        private static string FindDir()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string candidate = Path.Combine(d.FullName, "tools", "crypto-vectors");
                if (File.Exists(Path.Combine(candidate, "vectors.json"))) return candidate;
            }
            throw new DirectoryNotFoundException("tools/crypto-vectors/vectors.json not found above " + AppContext.BaseDirectory);
        }

        public static JsonElement Load(string relative)
        {
            using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, relative))))
                return doc.RootElement.Clone();
        }

        public static byte[] Hex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(2 * i, 2), 16);
            return b;
        }

        public static string Hex(byte[] bytes)
        {
            return string.Concat(bytes.Select(x => x.ToString("x2")));
        }

        public static byte[] H(this JsonElement e, string name) { return Hex(e.GetProperty(name).GetString()); }
        public static string S(this JsonElement e, string name) { return e.GetProperty(name).GetString(); }
        public static IEnumerable<JsonElement> Each(this JsonElement e, string name) { return e.GetProperty(name).EnumerateArray(); }
    }
}
