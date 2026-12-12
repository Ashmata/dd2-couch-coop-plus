using System;

namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>
    /// The d20 and its throw, as sums only (no Unity types): which number is on which face, and where a thrown die is
    /// and how it is turned at every moment. The controller page has the same sums line for line
    /// (Web/page-parts/script/dice.js), and both work a throw out from the same key (decision, round, seat, value), so
    /// every phone and the Shared Screen show the same tumble and the same resting die. Nothing here may depend on the
    /// device: no clock, no System.Random. The face table comes from art/dice/d20_layout.py.
    /// </summary>
    public static class DiceTrack
    {
        /// <summary>Three corners per face, number 1 first; anticlockwise seen from outside, the numeral's top corner first.</summary>
        private static readonly int[] FaceCorners = { 9,11,10,6,0,2,7,11,3,2,8,4,6,4,10,1,3,8,5,10,11,7,1,0,8,3,9,0,5,7,8,9,4,0,6,5,4,9,10,8,2,1,6,10,5,1,7,3,7,5,11,2,4,6,3,11,9,0,1,2 };

        /// <summary>How a face picture lies on its triangle, in die radii (art/dice/bake_dice.py): its width, how far its middle is above the triangle's, and how far it reaches past the edges.</summary>
        public const double Span = 1.26, Lift = 0.1518, Rim = 0.014;

        /// <summary>Where the die stops rolling (0..1 of the tumble); the rest is one small rock.</summary>
        public const double RollEnd = 0.84;

        /// <summary>Toward the candle: upper left, in front of the screen.</summary>
        public static readonly double[] Light = { -0.42, 0.48, 0.77 };

        public sealed class Face { public double[] Mid, Right, Up, Normal; }

        public static readonly double[][] Corners;
        /// <summary>Faces[n - 1] is the face with number n. Right and Up lie in the face; Up points to the numeral's top.</summary>
        public static readonly Face[] Faces;

        static DiceTrack()
        {
            double phi = (1 + Math.Sqrt(5)) / 2, k = Math.Sqrt(1 + phi * phi);
            Corners = new double[12][];
            int at = 0;
            foreach (int a in new[] { -1, 1 })
                foreach (double b in new[] { -phi, phi })
                {
                    Corners[at++] = new[] { 0, a / k, b / k };
                    Corners[at++] = new[] { a / k, b / k, 0 };
                    Corners[at++] = new[] { b / k, 0, a / k };
                }
            Faces = new Face[20];
            for (int n = 0; n < 20; n++)
            {
                double[] p = Corners[FaceCorners[n * 3]], q = Corners[FaceCorners[n * 3 + 1]], r = Corners[FaceCorners[n * 3 + 2]];
                var mid = new[] { (p[0] + q[0] + r[0]) / 3, (p[1] + q[1] + r[1]) / 3, (p[2] + q[2] + r[2]) / 3 };
                double ml = Math.Sqrt(mid[0] * mid[0] + mid[1] * mid[1] + mid[2] * mid[2]);
                var nor = new[] { mid[0] / ml, mid[1] / ml, mid[2] / ml };
                double ux = p[0] - mid[0], uy = p[1] - mid[1], uz = p[2] - mid[2], ul = Math.Sqrt(ux * ux + uy * uy + uz * uz);
                var up = new[] { ux / ul, uy / ul, uz / ul };
                var right = new[] { up[1] * nor[2] - up[2] * nor[1], up[2] * nor[0] - up[0] * nor[2], up[0] * nor[1] - up[1] * nor[0] };
                Faces[n] = new Face { Mid = mid, Right = right, Up = up, Normal = nor };
            }
        }

        /// <summary>The length of an edge of the die (radius 1).</summary>
        public static double Edge
        {
            get { double[] a = Corners[0], b = Corners[2]; return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2])); }
        }

        public static string Key(string decision, int round, int seat, int value)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return decision + "|" + round.ToString(c) + "|" + seat.ToString(c) + "|" + value.ToString(c);
        }

        public static uint Seed(string key)
        {
            uint x = 2166136261;
            unchecked { foreach (char ch in key) { x ^= (uint)(ch & 255); x *= 16777619; } }
            return x;
        }

        /// <summary>The same stream of numbers 0..1 as diceRandom on the page.</summary>
        public sealed class Stream
        {
            private uint _a;
            public Stream(uint seed) { _a = seed; }
            public double Next()
            {
                unchecked
                {
                    _a += 0x6D2B79F5;
                    uint t = (_a ^ (_a >> 15)) * (1 | _a);
                    t = (t + (t ^ (t >> 7)) * (61 | t)) ^ t;
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            }
        }

        /// <summary>One die's throw: everything about it comes from the key.</summary>
        public sealed class Throw
        {
            public double[] Rest;
            public double From, Off, Spin, Yaw, Sway, T1;
        }

        /// <summary>Where the die is: M turns the die's own directions into the screen's (x right, y up, z out), nine numbers row by row. X, Y in die radii from its resting place (Y up), H its height, S how much bigger it looks for being nearer.</summary>
        public struct Pose
        {
            public double[] M;
            public double X, Y, H, S;
        }

        private static readonly double[][] Hops = { new[] { 0.22, 0.5 }, new[] { 0.16, 0.22 }, new[] { 0.11, 0.07 } };

        public static Throw Make(string key, int value)
        {
            var r = new Stream(Seed(key));
            Face f = Faces[Math.Max(1, Math.Min(20, value)) - 1];
            var t = new Throw();
            t.From = (60 + 60 * r.Next()) * Math.PI / 180;
            t.Off = 0.55 + 0.35 * r.Next();
            t.Spin = Math.PI * (3 + 2 * r.Next());
            double side = r.Next() < 0.5 ? -1 : 1;
            t.Yaw = side * (0.8 + 1.2 * r.Next());
            t.Sway = (r.Next() - 0.5) * 1.6;
            t.T1 = 0.17 + 0.05 * r.Next();
            t.Rest = new[] { f.Right[0], f.Right[1], f.Right[2], f.Up[0], f.Up[1], f.Up[2], f.Normal[0], f.Normal[1], f.Normal[2] };
            return t;
        }

        public static double[] TurnAbout(double x, double y, double z, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle), t = 1 - c;
            return new[] { t * x * x + c, t * x * y - s * z, t * x * z + s * y, t * x * y + s * z, t * y * y + c, t * y * z - s * x, t * x * z - s * y, t * y * z + s * x, t * z * z + c };
        }

        public static double[] Times(double[] a, double[] b)
        {
            var m = new double[9];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) m[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
            return m;
        }

        /// <summary>u = 0 (just thrown) to 1 (at rest).</summary>
        public static Pose At(Throw th, double u)
        {
            u = Math.Max(0, Math.Min(1, u));
            double x = Math.Min(1, u / RollEnd), rem = Math.Pow(1 - x, 2.2);
            double[] m;
            if (x < 1)
            {
                double a = th.From - Math.PI / 2 + th.Sway * (1 - x);
                m = Times(TurnAbout(0, 0, 1, th.Yaw * (1 - x) * (1 - x)), Times(TurnAbout(Math.Cos(a), Math.Sin(a), 0, -th.Spin * rem), th.Rest));
            }
            else
            {
                // it has stopped rolling: one small rock, then still
                double k = Math.Min(1, (u - RollEnd) / 0.12), a = th.From - Math.PI / 2;
                m = Times(TurnAbout(Math.Cos(a), Math.Sin(a), 0, 0.07 * Math.Sin(3 * Math.PI * k) * (1 - k) * (1 - k)), th.Rest);
            }
            double h = 0, from = th.T1;
            if (u < from) h = 0.9 * (1 - (u / from) * (u / from));
            else
                foreach (double[] hop in Hops)
                {
                    double to = from + hop[0];
                    if (u < to) { h = 4 * hop[1] * (u - from) * (to - u) / ((to - from) * (to - from)); break; }
                    from = to;
                }
            return new Pose { M = m, X = th.Off * rem * Math.Cos(th.From), Y = th.Off * rem * Math.Sin(th.From), H = h, S = 1 + 0.2 * h };
        }

        /// <summary>A die that is not thrown yet lies on a corner's five faces, so no number is "the one on top". key = decision|seat.</summary>
        public static Pose Lying(string key)
        {
            var r = new Stream(Seed(key));
            double[] c = Corners[Math.Min(11, (int)Math.Floor(r.Next() * 12))];
            double yaw = r.Next() * 2 * Math.PI, l = Math.Sqrt(c[0] * c[0] + c[1] * c[1]);
            return new Pose { M = Times(TurnAbout(0, 0, 1, yaw), TurnAbout(c[1] / l, -c[0] / l, 0, Math.Acos(Math.Max(-1, Math.Min(1, c[2]))))), S = 1 };
        }

        /// <summary>How bright a face is, from how far it faces the candle (the dot product of its normal and <see cref="Light"/>).</summary>
        public static double Lit(double facing) { return Math.Min(1, 0.34 + 0.86 * Math.Max(0, facing)); }

        /// <summary>The pose as one line of numbers, three decimals: the same text the page reports for the same die (page checks and tests compare them).</summary>
        public static string Line(Pose p)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            var parts = new string[12];
            double[] v = { p.X, p.Y, p.H };
            for (int i = 0; i < 12; i++)
            {
                double n = Math.Floor((i < 3 ? v[i] : p.M[i - 3]) * 1000 + 0.5) / 1000;
                parts[i] = (n == 0 ? 0 : n).ToString("0.000", c);
            }
            return string.Join(" ", parts);
        }
    }
}
