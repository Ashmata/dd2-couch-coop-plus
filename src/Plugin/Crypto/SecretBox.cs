using System;

namespace Dd2CouchCoopPlus.Plugin.Crypto
{
    /// <summary>
    /// NaCl "secretbox" (crypto_secretbox_xsalsa20poly1305): authenticated encryption with a 32-byte key and a
    /// 24-byte nonce that must never repeat under one key. Output layout is NaCl's: 16-byte tag, then ciphertext.
    /// Managed code only, no Unity or game references; compiles for .NET Framework 4.7.2.
    /// Byte-for-byte compatible with Dd2Sealed.secretbox in Web/page-parts/sealed.js (see tests/Crypto).
    /// </summary>
    public static class SecretBox
    {
        public const int KeyBytes = 32;
        public const int NonceBytes = 24;
        public const int TagBytes = 16;

        /// <summary>Encrypts and authenticates. Returns tag(16) || ciphertext, 16 bytes longer than the message.</summary>
        public static byte[] Seal(byte[] message, byte[] nonce24, byte[] key32)
        {
            if (message == null) throw new ArgumentNullException("message");
            return Seal(message, 0, message.Length, nonce24, key32);
        }

        public static byte[] Seal(byte[] message, int offset, int count, byte[] nonce24, byte[] key32)
        {
            if (message == null) throw new ArgumentNullException("message");
            if (offset < 0 || count < 0 || offset > message.Length - count) throw new ArgumentOutOfRangeException("count");
            if (nonce24 == null || nonce24.Length != NonceBytes) throw new ArgumentException("nonce must be 24 bytes", "nonce24");
            if (key32 == null || key32.Length != KeyBytes) throw new ArgumentException("key must be 32 bytes", "key32");

            var box = new byte[TagBytes + count];
            var stream = new XSalsa20Stream(key32, nonce24);
            var macKey = stream.TakeMacKey();
            stream.Xor(message, offset, box, TagBytes, count);
            Poly1305.Mac(macKey, box, TagBytes, count, box, 0);
            Array.Clear(macKey, 0, macKey.Length);
            return box;
        }

        /// <summary>
        /// Checks the tag (in constant time) and decrypts. Returns false with a null message for a wrong key, any
        /// altered byte, a short box or bad arguments. Never throws.
        /// </summary>
        public static bool TryOpen(byte[] box, byte[] nonce24, byte[] key32, out byte[] message)
        {
            return TryOpen(box, 0, box == null ? 0 : box.Length, nonce24, key32, out message);
        }

        public static bool TryOpen(byte[] box, int offset, int count, byte[] nonce24, byte[] key32, out byte[] message)
        {
            message = null;
            if (box == null || nonce24 == null || key32 == null) return false;
            if (nonce24.Length != NonceBytes || key32.Length != KeyBytes) return false;
            if (offset < 0 || count < TagBytes || offset > box.Length - count) return false;

            var stream = new XSalsa20Stream(key32, nonce24);
            var macKey = stream.TakeMacKey();
            var tag = new byte[TagBytes];
            Poly1305.Mac(macKey, box, offset + TagBytes, count - TagBytes, tag, 0);
            Array.Clear(macKey, 0, macKey.Length);

            int diff = 0;
            for (int i = 0; i < TagBytes; i++) diff |= tag[i] ^ box[offset + i];
            if (diff != 0) return false;

            var plain = new byte[count - TagBytes];
            stream.Xor(box, offset + TagBytes, plain, 0, plain.Length);
            message = plain;
            return true;
        }

        /// <summary>
        /// XSalsa20 keystream as secretbox uses it: the first 32 keystream bytes are the one-time Poly1305 key,
        /// the message is XORed with the bytes that follow.
        /// </summary>
        private sealed class XSalsa20Stream
        {
            private readonly uint[] _state = new uint[16];
            private readonly uint[] _work = new uint[16];
            private readonly byte[] _block = new byte[64];
            private int _used;

            internal XSalsa20Stream(byte[] key32, byte[] nonce24)
            {
                var subkey = Salsa20.HSalsa20(key32, nonce24, 0);
                Salsa20.LoadState(_state, subkey, nonce24, 16);
                Array.Clear(subkey, 0, subkey.Length);
                NextBlock();
            }

            private void NextBlock()
            {
                Salsa20.Block(_state, _work, _block);
                unchecked
                {
                    if (++_state[8] == 0) _state[9]++;
                }
                _used = 0;
            }

            internal byte[] TakeMacKey()
            {
                var k = new byte[32];
                Buffer.BlockCopy(_block, 0, k, 0, 32);
                _used = 32;
                return k;
            }

            internal void Xor(byte[] src, int srcOff, byte[] dst, int dstOff, int count)
            {
                while (count > 0)
                {
                    if (_used == 64) NextBlock();
                    int n = Math.Min(64 - _used, count);
                    for (int i = 0; i < n; i++) dst[dstOff + i] = (byte)(src[srcOff + i] ^ _block[_used + i]);
                    _used += n; srcOff += n; dstOff += n; count -= n;
                }
            }
        }
    }

    /// <summary>Salsa20/20 core, the Salsa20 block function and HSalsa20 (D. J. Bernstein). Internal building blocks.</summary>
    internal static class Salsa20
    {
        // "expand 32-byte k"
        private const uint C0 = 0x61707865, C1 = 0x3320646e, C2 = 0x79622d32, C3 = 0x6b206574;

        internal static uint Le32(byte[] b, int o)
        {
            return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        }

        /// <summary>Fills the 16-word state: constants, 32-byte key, 8-byte nonce (at nonceOff), 64-bit block counter = 0.</summary>
        internal static void LoadState(uint[] s, byte[] key32, byte[] nonce, int nonceOff)
        {
            s[0] = C0; s[5] = C1; s[10] = C2; s[15] = C3;
            s[1] = Le32(key32, 0); s[2] = Le32(key32, 4); s[3] = Le32(key32, 8); s[4] = Le32(key32, 12);
            s[11] = Le32(key32, 16); s[12] = Le32(key32, 20); s[13] = Le32(key32, 24); s[14] = Le32(key32, 28);
            s[6] = Le32(nonce, nonceOff); s[7] = Le32(nonce, nonceOff + 4);
            s[8] = 0; s[9] = 0;
        }

        /// <summary>One 64-byte keystream block: 20 rounds over the state, plus the state, little-endian.</summary>
        internal static void Block(uint[] state, uint[] work, byte[] out64)
        {
            Rounds(state, work);
            unchecked
            {
                for (int i = 0; i < 16; i++)
                {
                    uint v = work[i] + state[i];
                    out64[4 * i] = (byte)v;
                    out64[4 * i + 1] = (byte)(v >> 8);
                    out64[4 * i + 2] = (byte)(v >> 16);
                    out64[4 * i + 3] = (byte)(v >> 24);
                }
            }
        }

        /// <summary>HSalsa20: 32-byte key and 16 input bytes to a 32-byte subkey (no final addition; words 0,5,10,15,6,7,8,9).</summary>
        internal static byte[] HSalsa20(byte[] key32, byte[] in16, int inOff)
        {
            var s = new uint[16];
            var w = new uint[16];
            LoadState(s, key32, in16, inOff);
            s[8] = Le32(in16, inOff + 8); s[9] = Le32(in16, inOff + 12);
            Rounds(s, w);
            var o = new byte[32];
            Put(o, 0, w[0]); Put(o, 4, w[5]); Put(o, 8, w[10]); Put(o, 12, w[15]);
            Put(o, 16, w[6]); Put(o, 20, w[7]); Put(o, 24, w[8]); Put(o, 28, w[9]);
            Array.Clear(s, 0, 16); Array.Clear(w, 0, 16);
            return o;
        }

        private static void Put(byte[] b, int o, uint v)
        {
            b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24);
        }

        private static uint R(uint v, int c)
        {
            return (v << c) | (v >> (32 - c));
        }

        private static void Rounds(uint[] input, uint[] output)
        {
            unchecked
            {
                uint x0 = input[0], x1 = input[1], x2 = input[2], x3 = input[3], x4 = input[4], x5 = input[5], x6 = input[6], x7 = input[7],
                     x8 = input[8], x9 = input[9], x10 = input[10], x11 = input[11], x12 = input[12], x13 = input[13], x14 = input[14], x15 = input[15];
                for (int i = 0; i < 10; i++)
                {
                    // columns
                    x4 ^= R(x0 + x12, 7); x8 ^= R(x4 + x0, 9); x12 ^= R(x8 + x4, 13); x0 ^= R(x12 + x8, 18);
                    x9 ^= R(x5 + x1, 7); x13 ^= R(x9 + x5, 9); x1 ^= R(x13 + x9, 13); x5 ^= R(x1 + x13, 18);
                    x14 ^= R(x10 + x6, 7); x2 ^= R(x14 + x10, 9); x6 ^= R(x2 + x14, 13); x10 ^= R(x6 + x2, 18);
                    x3 ^= R(x15 + x11, 7); x7 ^= R(x3 + x15, 9); x11 ^= R(x7 + x3, 13); x15 ^= R(x11 + x7, 18);
                    // rows
                    x1 ^= R(x0 + x3, 7); x2 ^= R(x1 + x0, 9); x3 ^= R(x2 + x1, 13); x0 ^= R(x3 + x2, 18);
                    x6 ^= R(x5 + x4, 7); x7 ^= R(x6 + x5, 9); x4 ^= R(x7 + x6, 13); x5 ^= R(x4 + x7, 18);
                    x11 ^= R(x10 + x9, 7); x8 ^= R(x11 + x10, 9); x9 ^= R(x8 + x11, 13); x10 ^= R(x9 + x8, 18);
                    x12 ^= R(x15 + x14, 7); x13 ^= R(x12 + x15, 9); x14 ^= R(x13 + x12, 13); x15 ^= R(x14 + x13, 18);
                }
                output[0] = x0; output[1] = x1; output[2] = x2; output[3] = x3; output[4] = x4; output[5] = x5; output[6] = x6; output[7] = x7;
                output[8] = x8; output[9] = x9; output[10] = x10; output[11] = x11; output[12] = x12; output[13] = x13; output[14] = x14; output[15] = x15;
            }
        }
    }

    /// <summary>
    /// Poly1305 one-time authenticator (RFC 8439 section 2.5), five 26-bit limbs with 64-bit products
    /// (the "poly1305-donna-32" arrangement). The 32-byte key must be used for one message only.
    /// </summary>
    internal static class Poly1305
    {
        private const uint M26 = 0x3ffffff;

        internal static void Mac(byte[] key32, byte[] msg, int off, int len, byte[] tag, int tagOff)
        {
            unchecked
            {
                uint r0 = Salsa20.Le32(key32, 0) & 0x3ffffff;
                uint r1 = (Salsa20.Le32(key32, 3) >> 2) & 0x3ffff03;
                uint r2 = (Salsa20.Le32(key32, 6) >> 4) & 0x3ffc0ff;
                uint r3 = (Salsa20.Le32(key32, 9) >> 6) & 0x3f03fff;
                uint r4 = (Salsa20.Le32(key32, 12) >> 8) & 0x00fffff;
                uint s1 = r1 * 5, s2 = r2 * 5, s3 = r3 * 5, s4 = r4 * 5;
                uint h0 = 0, h1 = 0, h2 = 0, h3 = 0, h4 = 0;

                byte[] last = null;
                while (len > 0)
                {
                    byte[] m = msg; int o = off; uint hibit = 1u << 24;
                    if (len < 16)
                    {
                        // final short block: append 0x01, pad with zeros, no implicit 2^128 bit
                        last = new byte[16];
                        Buffer.BlockCopy(msg, off, last, 0, len);
                        last[len] = 1;
                        m = last; o = 0; hibit = 0; len = 16;
                    }
                    h0 += Salsa20.Le32(m, o) & M26;
                    h1 += (Salsa20.Le32(m, o + 3) >> 2) & M26;
                    h2 += (Salsa20.Le32(m, o + 6) >> 4) & M26;
                    h3 += (Salsa20.Le32(m, o + 9) >> 6) & M26;
                    h4 += (Salsa20.Le32(m, o + 12) >> 8) | hibit;

                    ulong d0 = (ulong)h0 * r0 + (ulong)h1 * s4 + (ulong)h2 * s3 + (ulong)h3 * s2 + (ulong)h4 * s1;
                    ulong d1 = (ulong)h0 * r1 + (ulong)h1 * r0 + (ulong)h2 * s4 + (ulong)h3 * s3 + (ulong)h4 * s2;
                    ulong d2 = (ulong)h0 * r2 + (ulong)h1 * r1 + (ulong)h2 * r0 + (ulong)h3 * s4 + (ulong)h4 * s3;
                    ulong d3 = (ulong)h0 * r3 + (ulong)h1 * r2 + (ulong)h2 * r1 + (ulong)h3 * r0 + (ulong)h4 * s4;
                    ulong d4 = (ulong)h0 * r4 + (ulong)h1 * r3 + (ulong)h2 * r2 + (ulong)h3 * r1 + (ulong)h4 * r0;

                    ulong c = d0 >> 26; h0 = (uint)d0 & M26;
                    d1 += c; c = d1 >> 26; h1 = (uint)d1 & M26;
                    d2 += c; c = d2 >> 26; h2 = (uint)d2 & M26;
                    d3 += c; c = d3 >> 26; h3 = (uint)d3 & M26;
                    d4 += c; c = d4 >> 26; h4 = (uint)d4 & M26;
                    h0 += (uint)c * 5; h1 += h0 >> 26; h0 &= M26;

                    off += 16; len -= 16;
                }
                if (last != null) Array.Clear(last, 0, 16);

                // full carry
                uint k = h1 >> 26; h1 &= M26;
                h2 += k; k = h2 >> 26; h2 &= M26;
                h3 += k; k = h3 >> 26; h3 &= M26;
                h4 += k; k = h4 >> 26; h4 &= M26;
                h0 += k * 5; k = h0 >> 26; h0 &= M26;
                h1 += k;

                // g = h + 5 - 2^130; pick g when h >= 2^130 - 5, without branching
                uint g0 = h0 + 5; k = g0 >> 26; g0 &= M26;
                uint g1 = h1 + k; k = g1 >> 26; g1 &= M26;
                uint g2 = h2 + k; k = g2 >> 26; g2 &= M26;
                uint g3 = h3 + k; k = g3 >> 26; g3 &= M26;
                uint g4 = h4 + k - (1u << 26);
                uint mask = (g4 >> 31) - 1;   // all ones when g4 did not go negative
                uint keep = ~mask;
                h0 = (h0 & keep) | (g0 & mask);
                h1 = (h1 & keep) | (g1 & mask);
                h2 = (h2 & keep) | (g2 & mask);
                h3 = (h3 & keep) | (g3 & mask);
                h4 = (h4 & keep) | (g4 & mask);

                // back to four 32-bit words, add the second key half
                h0 = h0 | (h1 << 26);
                h1 = (h1 >> 6) | (h2 << 20);
                h2 = (h2 >> 12) | (h3 << 14);
                h3 = (h3 >> 18) | (h4 << 8);
                ulong f = (ulong)h0 + Salsa20.Le32(key32, 16); Put(tag, tagOff, (uint)f);
                f = (ulong)h1 + Salsa20.Le32(key32, 20) + (f >> 32); Put(tag, tagOff + 4, (uint)f);
                f = (ulong)h2 + Salsa20.Le32(key32, 24) + (f >> 32); Put(tag, tagOff + 8, (uint)f);
                f = (ulong)h3 + Salsa20.Le32(key32, 28) + (f >> 32); Put(tag, tagOff + 12, (uint)f);
            }
        }

        private static void Put(byte[] b, int o, uint v)
        {
            b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24);
        }
    }
}
