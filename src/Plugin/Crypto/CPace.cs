using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Crypto
{
    /// <summary>
    /// CPace, cipher suite CPACE-X25519-SHA512, exactly as in draft-irtf-cfrg-cpace-21 (sections 6 to 8, appendix A):
    /// two sides that know the same short code end up with the same strong key (ISK), and someone who watches or
    /// meddles learns at most whether one guess of the code was right. Initiator-responder setting only.
    /// Plain words and how the mod uses it: docs/typed-code.md. JavaScript twin: Dd2Code in Web/page-parts/typedcode.js.
    /// Tests: tests/Crypto/CPaceTests.cs, against the draft's own test vectors.
    /// </summary>
    public static class CPace
    {
        public static readonly byte[] Dsi = Encoding.ASCII.GetBytes("CPace255");
        private static readonly byte[] DsiIsk = Encoding.ASCII.GetBytes("CPace255_ISK");
        private const int HashBlock = 128; // SHA-512's input block size, H.s_in_bytes

        /// <summary>prepend_len: the length as LEB128, then the bytes.</summary>
        public static byte[] PrependLen(byte[] data)
        {
            var o = new MemoryStream();
            int n = data.Length;
            do
            {
                o.WriteByte((byte)(n < 128 ? n : (n & 0x7f) | 0x80));
                n >>= 7;
            } while (n != 0);
            o.Write(data, 0, data.Length);
            return o.ToArray();
        }

        /// <summary>lv_cat: each part with its length in front.</summary>
        public static byte[] LvCat(params byte[][] parts)
        {
            var o = new MemoryStream();
            foreach (byte[] p in parts)
            {
                byte[] b = PrependLen(p);
                o.Write(b, 0, b.Length);
            }
            return o.ToArray();
        }

        /// <summary>generator_string(DSI, PRS, CI, sid, 128).</summary>
        public static byte[] GeneratorString(byte[] prs, byte[] ci, byte[] sid)
        {
            int pad = Math.Max(0, HashBlock - 1 - PrependLen(prs).Length - PrependLen(Dsi).Length);
            return LvCat(Dsi, prs, new byte[pad], ci, sid);
        }

        /// <summary>calculate_generator: SHA-512 of the generator string, first 32 bytes, top bit cleared, Elligator 2.</summary>
        public static byte[] Generator(byte[] prs, byte[] ci, byte[] sid)
        {
            byte[] h = Sha512(GeneratorString(prs, ci, sid));
            var u = new byte[32];
            Buffer.BlockCopy(h, 0, u, 0, 32);
            u[31] &= 0x7f;
            return Curve25519.Elligator2(u);
        }

        /// <summary>sample_scalar: 32 random bytes.</summary>
        public static byte[] NewScalar()
        {
            var y = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(y);
            return y;
        }

        /// <summary>scalar_mult: the share to send (Ya or Yb).</summary>
        public static byte[] Share(byte[] scalar, byte[] generator) { return Curve25519.Multiply(scalar, generator); }

        /// <summary>scalar_mult_vfy: K from the other side's share, or null when K is the neutral element (all zero): abort then.</summary>
        public static byte[] SecretPoint(byte[] scalar, byte[] peerShare)
        {
            if (peerShare == null || peerShare.Length != 32) return null;
            byte[] k = Curve25519.Multiply(scalar, peerShare);
            int any = 0;
            foreach (byte b in k) any |= b;
            return any == 0 ? null : k;
        }

        /// <summary>ISK = SHA-512(lv_cat(DSI || "_ISK", sid, K) || transcript_ir(Ya, ADa, Yb, ADb)). 64 bytes.</summary>
        public static byte[] Isk(byte[] sid, byte[] k, byte[] ya, byte[] ada, byte[] yb, byte[] adb)
        {
            byte[] a = LvCat(DsiIsk, sid, k), b = LvCat(ya, ada), c = LvCat(yb, adb);
            var all = new byte[a.Length + b.Length + c.Length];
            Buffer.BlockCopy(a, 0, all, 0, a.Length);
            Buffer.BlockCopy(b, 0, all, a.Length, b.Length);
            Buffer.BlockCopy(c, 0, all, a.Length + b.Length, c.Length);
            byte[] isk = Sha512(all);
            Array.Clear(all, 0, all.Length);
            return isk;
        }

        public static byte[] Sha512(byte[] data)
        {
            using (var h = SHA512.Create()) return h.ComputeHash(data);
        }
    }
}
