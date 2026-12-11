using System;

namespace Dd2CouchCoopPlus.Plugin.Crypto
{
    /// <summary>
    /// base64url (RFC 4648 section 5) without padding. Decoding is strict: only the 64 alphabet characters,
    /// no '=', no whitespace, and no stray bits in the last character, so every byte string has exactly one spelling.
    /// No Unity or game references.
    /// </summary>
    public static class Base64Url
    {
        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        private static readonly sbyte[] Reverse = BuildReverse();

        private static sbyte[] BuildReverse()
        {
            var r = new sbyte[128];
            for (int i = 0; i < r.Length; i++) r[i] = -1;
            for (int i = 0; i < Alphabet.Length; i++) r[Alphabet[i]] = (sbyte)i;
            return r;
        }

        public static string Encode(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            return Encode(data, 0, data.Length);
        }

        public static string Encode(byte[] data, int offset, int count)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (offset < 0 || count < 0 || offset > data.Length - count) throw new ArgumentOutOfRangeException("count");
            var chars = new char[(count * 4 + 2) / 3];
            int o = 0, i = offset, end = offset + count;
            for (; i + 2 < end; i += 3)
            {
                int v = (data[i] << 16) | (data[i + 1] << 8) | data[i + 2];
                chars[o++] = Alphabet[v >> 18];
                chars[o++] = Alphabet[(v >> 12) & 63];
                chars[o++] = Alphabet[(v >> 6) & 63];
                chars[o++] = Alphabet[v & 63];
            }
            if (end - i == 1)
            {
                chars[o++] = Alphabet[data[i] >> 2];
                chars[o++] = Alphabet[(data[i] & 3) << 4];
            }
            else if (end - i == 2)
            {
                int v = (data[i] << 8) | data[i + 1];
                chars[o++] = Alphabet[v >> 10];
                chars[o++] = Alphabet[(v >> 4) & 63];
                chars[o++] = Alphabet[(v & 15) << 2];
            }
            return new string(chars);
        }

        /// <summary>Strict decode. Returns false (and null) for anything that is not canonical unpadded base64url. Never throws.</summary>
        public static bool TryDecode(string text, out byte[] data)
        {
            data = null;
            if (text == null) return false;
            int n = text.Length, rem = n & 3;
            if (rem == 1) return false;
            var result = new byte[(n >> 2) * 3 + (rem == 0 ? 0 : rem - 1)];
            int o = 0, i = 0, full = n - rem;
            for (; i < full; i += 4)
            {
                int a = Val(text[i]), b = Val(text[i + 1]), c = Val(text[i + 2]), d = Val(text[i + 3]);
                if ((a | b | c | d) < 0) return false;
                result[o++] = (byte)((a << 2) | (b >> 4));
                result[o++] = (byte)((b << 4) | (c >> 2));
                result[o++] = (byte)((c << 6) | d);
            }
            if (rem == 2)
            {
                int a = Val(text[i]), b = Val(text[i + 1]);
                if ((a | b) < 0 || (b & 15) != 0) return false;
                result[o] = (byte)((a << 2) | (b >> 4));
            }
            else if (rem == 3)
            {
                int a = Val(text[i]), b = Val(text[i + 1]), c = Val(text[i + 2]);
                if ((a | b | c) < 0 || (c & 3) != 0) return false;
                result[o++] = (byte)((a << 2) | (b >> 4));
                result[o] = (byte)((b << 4) | (c >> 2));
            }
            data = result;
            return true;
        }

        private static int Val(char ch)
        {
            return ch < 128 ? Reverse[ch] : -1;
        }
    }
}
