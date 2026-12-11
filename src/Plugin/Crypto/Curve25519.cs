namespace Dd2CouchCoopPlus.Plugin.Crypto
{
    /// <summary>
    /// X25519 key agreement (RFC 7748): two sides each make a secret, swap public halves, and end up with the same
    /// shared secret that nobody listening can work out. Port of TweetNaCl (public domain); the JavaScript twin is
    /// x25519 in Web/page-parts/sealed.js. Tests: tests/Crypto/KeyAgreementTests.cs.
    /// </summary>
    public static class Curve25519
    {
        private static readonly long[] A24 = { 0xDB41, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        /// <summary>The public half of a 32-byte secret.</summary>
        public static byte[] Public(byte[] secret32)
        {
            var nine = new byte[32];
            nine[0] = 9;
            return Multiply(secret32, nine);
        }

        public static byte[] Multiply(byte[] secret32, byte[] point32)
        {
            var z = (byte[])secret32.Clone();
            z[31] = (byte)((z[31] & 127) | 64);
            z[0] &= 248;
            long[] x = new long[16], a = new long[16], b = new long[16], c = new long[16], d = new long[16], e = new long[16], f = new long[16], t = new long[31];
            for (int i = 0; i < 16; i++) b[i] = x[i] = point32[2 * i] + ((long)point32[2 * i + 1] << 8);
            x[15] &= 0x7fff;
            b[15] = x[15];
            a[0] = d[0] = 1;
            for (int i = 254; i >= 0; i--)
            {
                int r = (z[i >> 3] >> (i & 7)) & 1;
                Swap(a, b, r); Swap(c, d, r);
                Add(e, a, c); Sub(a, a, c); Add(c, b, d); Sub(b, b, d);
                Mul(d, e, e, t); Mul(f, a, a, t); Mul(a, c, a, t); Mul(c, b, e, t);
                Add(e, a, c); Sub(a, a, c);
                Mul(b, a, a, t); Sub(c, d, f); Mul(a, c, A24, t); Add(a, a, d);
                Mul(c, c, a, t); Mul(a, d, f, t); Mul(d, b, x, t); Mul(b, e, e, t);
                Swap(a, b, r); Swap(c, d, r);
            }
            // a / c
            var inv = (long[])c.Clone();
            for (int i = 253; i >= 0; i--)
            {
                Mul(inv, inv, inv, t);
                if (i != 2 && i != 4) Mul(inv, inv, c, t);
            }
            Mul(a, a, inv, t);
            System.Array.Clear(z, 0, z.Length);
            return Pack(a);
        }

        /// <summary>
        /// Elligator 2 (RFC 9380 section 6.7.1, Z = 2; the same map as the CPace draft, appendix A.5): turns any field
        /// element (32 bytes, little-endian, top bit ignored) into the u-coordinate of a point on Curve25519. Used by
        /// CPace to make a generator from the typed code. Only u is returned; v is not needed. The same work is done
        /// for every input (fixed exponents, branch-free choice). JavaScript twin: elligator2 in typedcode.js.
        /// </summary>
        public static byte[] Elligator2(byte[] r32)
        {
            if (r32 == null || r32.Length != 32) throw new System.ArgumentException("need 32 bytes", "r32");
            long[] t = new long[31], r = Unpack(r32), one = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            long[] a = { 0x6D06, 0x7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }; // A = 486662
            long[] zero = new long[16], d = new long[16], v = new long[16], s = new long[16], g = new long[16], w = new long[16];
            // v = -A / (1 + 2 r^2). The divisor is never 0: -1/2 is not a square modulo p.
            Mul(d, r, r, t); Add(d, d, d); Add(d, d, one);
            Mul(v, a, Invert(d, t), t); Sub(v, zero, v); Mul(v, v, one, t);
            // g = v^3 + A v^2 + v = v (v^2 + A v + 1); its Legendre symbol says whether v is on the curve.
            Mul(s, v, v, t); Mul(w, a, v, t); Add(s, s, w); Add(s, s, one); Mul(g, s, v, t);
            byte[] e = Pack(Legendre(g, t)), minusOne = Pack(Minus(one, t));
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= e[i] ^ minusOne[i];
            int notSquare = ((diff - 1) >> 8) & 1; // 1 when the symbol is -1
            // Not on the curve: the other candidate, -v - A, is.
            Sub(w, zero, v); Sub(w, w, a); Mul(w, w, one, t);
            Swap(v, w, notSquare);
            return Pack(v);
        }

        private static long[] Unpack(byte[] n)
        {
            var o = new long[16];
            for (int i = 0; i < 16; i++) o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
            o[15] &= 0x7fff;
            return o;
        }

        private static long[] Minus(long[] x, long[] t)
        {
            long[] o = new long[16], one = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            Sub(o, o, x); Mul(o, o, one, t);
            return o;
        }

        /// <summary>x^(p-2), so 1/x (and 0 for 0).</summary>
        private static long[] Invert(long[] x, long[] t)
        {
            var c = (long[])x.Clone();
            for (int i = 253; i >= 0; i--)
            {
                Mul(c, c, c, t);
                if (i != 2 && i != 4) Mul(c, c, x, t);
            }
            return c;
        }

        /// <summary>x^((p-1)/2) = x^(2^254 - 10): 1 for a square, -1 for a non-square, 0 for 0.</summary>
        private static long[] Legendre(long[] x, long[] t)
        {
            var c = (long[])x.Clone();
            for (int i = 252; i >= 0; i--)
            {
                Mul(c, c, c, t);
                if (i != 0 && i != 3) Mul(c, c, x, t);
            }
            return c;
        }

        private static void Add(long[] o, long[] a, long[] b) { for (int i = 0; i < 16; i++) o[i] = a[i] + b[i]; }
        private static void Sub(long[] o, long[] a, long[] b) { for (int i = 0; i < 16; i++) o[i] = a[i] - b[i]; }

        private static void Mul(long[] o, long[] a, long[] b, long[] t)
        {
            System.Array.Clear(t, 0, 31);
            for (int i = 0; i < 16; i++)
            {
                long v = a[i];
                for (int j = 0; j < 16; j++) t[i + j] += v * b[j];
            }
            for (int i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
            System.Array.Copy(t, o, 16);
            Carry(o);
            Carry(o);
        }

        private static void Carry(long[] o)
        {
            for (int i = 0; i < 16; i++)
            {
                o[i] += 1L << 16;
                long c = o[i] >> 16;
                if (i < 15) o[i + 1] += c - 1;
                else o[0] += 38 * (c - 1);
                o[i] -= c << 16;
            }
        }

        /// <summary>Swaps p and q when b is 1, in the same time either way.</summary>
        private static void Swap(long[] p, long[] q, int b)
        {
            long c = -(long)b;
            for (int i = 0; i < 16; i++)
            {
                long t = c & (p[i] ^ q[i]);
                p[i] ^= t;
                q[i] ^= t;
            }
        }

        private static byte[] Pack(long[] n)
        {
            var t = (long[])n.Clone();
            var m = new long[16];
            Carry(t); Carry(t); Carry(t);
            for (int j = 0; j < 2; j++)
            {
                m[0] = t[0] - 0xffed;
                for (int i = 1; i < 15; i++)
                {
                    m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                    m[i - 1] &= 0xffff;
                }
                m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
                int b = (int)((m[15] >> 16) & 1);
                m[14] &= 0xffff;
                Swap(t, m, 1 - b);
            }
            var o = new byte[32];
            for (int i = 0; i < 16; i++) { o[2 * i] = (byte)t[i]; o[2 * i + 1] = (byte)(t[i] >> 8); }
            return o;
        }
    }
}
