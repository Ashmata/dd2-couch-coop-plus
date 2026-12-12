using System;
using System.Linq;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// The d20 and its throw (DiceTrack). The Shared Screen and the controller page must show the same die the same way,
    /// so the lines in <see cref="Same"/> are also in tools/controller-mock/page_checks_decisions.py, where the page's own
    /// sums (dice.js) must give exactly the same text.
    /// </summary>
    public class DiceTrackTests
    {
        /// <summary>key, value, moment (0 = thrown, 1 = at rest; -1 = lying unthrown, key = decision|seat) -> x y h and the nine numbers of the turn.</summary>
        public static readonly string[][] Same =
        {
            new[] { "d1|0|1|9", "9", "0", "-0.050 0.605 0.900 0.768 0.277 -0.577 0.283 -0.956 -0.083 -0.574 -0.099 -0.813" },
            new[] { "d1|0|1|9", "9", "0.37", "-0.014 0.169 0.393 0.196 0.967 0.164 0.799 -0.255 0.544 0.568 0.025 -0.823" },
            new[] { "d1|0|1|9", "9", "0.9", "0.000 0.000 0.000 0.001 1.000 -0.001 -0.940 0.000 -0.340 -0.340 0.001 0.940" },
            new[] { "d1|0|1|9", "9", "1", "0.000 0.000 0.000 0.000 1.000 0.000 -0.934 0.000 -0.357 -0.357 0.000 0.934" },
            new[] { "d1|0|2|17", "17", "0.5", "-0.041 0.111 0.206 0.072 -0.152 0.986 0.959 -0.260 -0.110 0.273 0.954 0.127" },
            new[] { "d1|0|2|17", "17", "1", "0.000 0.000 0.000 0.000 0.000 1.000 -0.357 -0.934 0.000 0.934 -0.357 0.000" },
            new[] { "d12|3|8|20", "20", "0.123", "-0.137 0.377 0.563 -0.665 0.133 0.735 0.359 -0.806 0.471 0.655 0.577 0.488" },
            new[] { "d12|3|8|1", "1", "0.123", "0.199 0.350 0.562 -0.006 0.958 -0.286 0.945 0.099 0.312 0.327 -0.268 -0.906" },
            new[] { "inn|0|4|6", "6", "0.66", "0.008 0.020 0.042 -0.873 0.467 -0.140 -0.364 -0.815 -0.451 -0.325 -0.343 0.882" },
            new[] { "d1|2", "0", "-1", "0.000 0.000 0.000 -0.308 0.810 0.499 0.426 0.586 -0.689 -0.851 0.000 -0.526" },
            new[] { "inn|7", "0", "-1", "0.000 0.000 0.000 -0.551 0.710 -0.439 0.835 0.468 -0.289 0.000 -0.526 -0.851" },
        };

        private static double Num(string s) { return double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }

        [Fact]
        public void The_same_die_gives_the_same_pose_as_on_the_page()
        {
            var wrong = new System.Collections.Generic.List<string>();
            foreach (string[] row in Same)
            {
                double u = Num(row[2]);
                string line = DiceTrack.Line(u < 0 ? DiceTrack.Lying(row[0]) : DiceTrack.At(DiceTrack.Make(row[0], int.Parse(row[1])), u));
                if (row[3] != line) wrong.Add("new[] { \"" + row[0] + "\", \"" + row[1] + "\", \"" + row[2] + "\", \"" + line + "\" },");
            }
            Assert.True(wrong.Count == 0, "\n" + string.Join("\n", wrong));
        }

        [Fact]
        public void Every_face_has_its_number_and_opposite_faces_add_up_to_21()
        {
            Assert.Equal(20, DiceTrack.Faces.Length);
            for (int n = 1; n <= 20; n++)
            {
                DiceTrack.Face f = DiceTrack.Faces[n - 1], other = DiceTrack.Faces[20 - n];
                for (int i = 0; i < 3; i++) Assert.Equal(-f.Normal[i], other.Normal[i], 9);
                // right, up and normal are square to each other and right-handed: the picture is never mirrored
                double[] c = { f.Right[1] * f.Up[2] - f.Right[2] * f.Up[1], f.Right[2] * f.Up[0] - f.Right[0] * f.Up[2], f.Right[0] * f.Up[1] - f.Right[1] * f.Up[0] };
                for (int i = 0; i < 3; i++) Assert.Equal(f.Normal[i], c[i], 9);
            }
            // 20 is surrounded by 2, 8 and 14, as on a common d20 (neighbours share an edge: their normals are 41.8 degrees apart)
            Func<int, int, double> dot = (a, b) => Enumerable.Range(0, 3).Sum(i => DiceTrack.Faces[a - 1].Normal[i] * DiceTrack.Faces[b - 1].Normal[i]);
            Assert.Equal(new[] { 2, 8, 14 }, Enumerable.Range(1, 19).Where(n => dot(20, n) > 0.7).ToArray());
        }

        [Fact]
        public void A_die_comes_to_rest_with_its_value_on_top_upright_and_in_its_place()
        {
            for (int value = 1; value <= 20; value++)
            {
                DiceTrack.Pose p = DiceTrack.At(DiceTrack.Make(DiceTrack.Key("d7", 1, 3, value), value), 1);
                DiceTrack.Face f = DiceTrack.Faces[value - 1];
                Func<int, double[], double> row = (r, v) => p.M[r * 3] * v[0] + p.M[r * 3 + 1] * v[1] + p.M[r * 3 + 2] * v[2];
                Assert.Equal(1, row(2, f.Normal), 9);   // the face looks straight at us
                Assert.Equal(1, row(1, f.Up), 9);       // its numeral's top points up the screen
                Assert.Equal(0, p.X, 9); Assert.Equal(0, p.Y, 9); Assert.Equal(0, p.H, 9); Assert.Equal(1, p.S, 9);
                // and no other face faces us as squarely: the value is the one on top
                for (int n = 1; n <= 20; n++) if (n != value) Assert.True(row(2, DiceTrack.Faces[n - 1].Normal) < 0.8);
            }
        }

        [Fact]
        public void The_throw_depends_on_the_key_only_and_differs_between_dice()
        {
            DiceTrack.Throw a = DiceTrack.Make("d3|0|1|14", 14), again = DiceTrack.Make("d3|0|1|14", 14), b = DiceTrack.Make("d3|0|2|14", 14);
            Assert.Equal(DiceTrack.Line(DiceTrack.At(a, 0.3)), DiceTrack.Line(DiceTrack.At(again, 0.3)));
            Assert.NotEqual(DiceTrack.Line(DiceTrack.At(a, 0.3)), DiceTrack.Line(DiceTrack.At(b, 0.3)));
            Assert.Equal(DiceTrack.Line(DiceTrack.At(a, 1)), DiceTrack.Line(DiceTrack.At(b, 1)));   // the same value rests the same way
            // the whole tumble stays near its slot, and the die is always a proper turn (never squashed or mirrored)
            for (int i = 0; i <= 100; i++)
            {
                DiceTrack.Pose p = DiceTrack.At(a, i / 100.0);
                Assert.True(Math.Abs(p.X) <= 0.46 && p.Y >= 0 && p.Y <= 0.9 && p.H >= 0 && p.H <= 0.9 && p.S >= 1 && p.S <= 1.18, "moment " + i);
                double det = p.M[0] * (p.M[4] * p.M[8] - p.M[5] * p.M[7]) - p.M[1] * (p.M[3] * p.M[8] - p.M[5] * p.M[6]) + p.M[2] * (p.M[3] * p.M[7] - p.M[4] * p.M[6]);
                Assert.Equal(1, det, 9);
            }
        }
    }
}
