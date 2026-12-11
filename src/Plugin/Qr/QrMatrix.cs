using System;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Qr
{
    /// <summary>
    /// QR code generation with no Unity or game references. Clean-room implementation of
    /// ISO/IEC 18004 model 2: byte mode, error correction level M, versions 1-10 (up to 213 bytes).
    /// </summary>
    public static class QrMatrix
    {
        /// <summary>Longest input, in UTF-8 bytes, that fits (version 10, level M).</summary>
        public const int MaxBytes = 213;

        private const int MaxVersion = 10;

        // Level M block layout per version (index = version): error correction codewords per block,
        // number of short blocks, data codewords in a short block, number of long blocks (one more data codeword).
        private static readonly int[] EcPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
        private static readonly int[] ShortBlocks = { 0, 1, 1, 1, 2, 2, 4, 4, 2, 3, 4 };
        private static readonly int[] ShortBlockData = { 0, 16, 28, 44, 32, 43, 27, 31, 38, 36, 43 };
        private static readonly int[] LongBlocks = { 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 1 };

        // Alignment pattern centre coordinates per version.
        private static readonly int[][] AlignmentCentres =
        {
            null, new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 },
            new[] { 6, 34 }, new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 },
        };

        private static readonly byte[] Exp = new byte[510];
        private static readonly byte[] Log = new byte[256];

        static QrMatrix()
        {
            // GF(256) with the QR polynomial x^8 + x^4 + x^3 + x^2 + 1.
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                Exp[i] = (byte)x;
                Exp[i + 255] = (byte)x;
                Log[x] = (byte)i;
                x <<= 1;
                if (x >= 256) x ^= 0x11D;
            }
        }

        /// <summary>
        /// Encodes <paramref name="text"/> (byte mode, error correction M). On success <paramref name="modules"/>
        /// is a square array [row, column], true = dark, WITHOUT the quiet zone.
        /// </summary>
        public static bool TryEncode(string text, out bool[,] modules)
        {
            int mask;
            return TryEncode(text, out modules, out mask);
        }

        /// <summary>Same as <see cref="TryEncode(string, out bool[,])"/>, also reporting the mask pattern chosen (0-7).</summary>
        internal static bool TryEncode(string text, out bool[,] modules, out int mask)
        {
            modules = null;
            mask = -1;
            if (string.IsNullOrEmpty(text)) return false;

            byte[] data;
            try
            {
                data = new UTF8Encoding(false, true).GetBytes(text);
            }
            catch (ArgumentException)
            {
                return false; // unpaired surrogate: not representable as UTF-8
            }

            int version = 0;
            for (int v = 1; v <= MaxVersion; v++)
            {
                if (data.Length <= ByteCapacity(v))
                {
                    version = v;
                    break;
                }
            }
            if (version == 0) return false;

            byte[] codewords = AddErrorCorrection(BuildDataCodewords(data, version), version);

            int size = 17 + 4 * version;
            var dark = new bool[size, size];
            var function = new bool[size, size];
            DrawFunctionPatterns(dark, function, version);
            PlaceCodewords(dark, function, codewords);

            int best = 0;
            int bestPenalty = int.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(dark, function, m);
                DrawFormat(dark, function, m);
                int penalty = Penalty(dark);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    best = m;
                }
                ApplyMask(dark, function, m); // XOR again to undo
            }
            ApplyMask(dark, function, best);
            DrawFormat(dark, function, best);

            modules = dark;
            mask = best;
            return true;
        }

        private static int DataCodewords(int version)
        {
            return ShortBlocks[version] * ShortBlockData[version] + LongBlocks[version] * (ShortBlockData[version] + 1);
        }

        private static int ByteCapacity(int version)
        {
            // 4 mode bits + character count (8 bits up to version 9, 16 bits from version 10).
            int headerBits = 4 + (version <= 9 ? 8 : 16);
            return (DataCodewords(version) * 8 - headerBits) / 8;
        }

        private static byte[] BuildDataCodewords(byte[] data, int version)
        {
            var result = new byte[DataCodewords(version)];
            int bit = 0;
            AppendBits(result, ref bit, 0x4, 4); // byte mode
            AppendBits(result, ref bit, data.Length, version <= 9 ? 8 : 16);
            for (int i = 0; i < data.Length; i++) AppendBits(result, ref bit, data[i], 8);

            // Terminator (up to four zero bits) and padding to a byte boundary are already zero.
            bit = Math.Min(bit + 4, result.Length * 8);
            int next = (bit + 7) / 8;
            for (int pad = 0xEC; next < result.Length; next++, pad ^= 0xEC ^ 0x11) result[next] = (byte)pad;
            return result;
        }

        private static void AppendBits(byte[] target, ref int bit, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--, bit++)
            {
                if (((value >> i) & 1) != 0) target[bit >> 3] |= (byte)(0x80 >> (bit & 7));
            }
        }

        private static byte[] AddErrorCorrection(byte[] data, int version)
        {
            int ecLength = EcPerBlock[version];
            int shortCount = ShortBlocks[version];
            int blockCount = shortCount + LongBlocks[version];
            int shortLength = ShortBlockData[version];
            byte[] generator = GeneratorPolynomial(ecLength);

            var blocks = new byte[blockCount][];
            var ecBlocks = new byte[blockCount][];
            int offset = 0;
            for (int b = 0; b < blockCount; b++)
            {
                int length = shortLength + (b < shortCount ? 0 : 1);
                blocks[b] = new byte[length];
                Array.Copy(data, offset, blocks[b], 0, length);
                offset += length;
                ecBlocks[b] = Remainder(blocks[b], generator);
            }

            // Interleave: data codewords column by column, then error correction codewords.
            var result = new byte[data.Length + blockCount * ecLength];
            int k = 0;
            for (int i = 0; i <= shortLength; i++)
            {
                for (int b = 0; b < blockCount; b++)
                {
                    if (i < blocks[b].Length) result[k++] = blocks[b][i];
                }
            }
            for (int i = 0; i < ecLength; i++)
            {
                for (int b = 0; b < blockCount; b++) result[k++] = ecBlocks[b][i];
            }
            return result;
        }

        private static byte Multiply(byte a, byte b)
        {
            return a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];
        }

        /// <summary>Coefficients of (x - 2^0)(x - 2^1)...(x - 2^(degree-1)), highest power first, leading 1 omitted.</summary>
        private static byte[] GeneratorPolynomial(int degree)
        {
            var poly = new byte[degree];
            poly[degree - 1] = 1;
            for (int i = 0; i < degree; i++)
            {
                byte root = Exp[i];
                for (int j = 0; j < degree; j++)
                {
                    poly[j] = Multiply(poly[j], root);
                    if (j + 1 < degree) poly[j] ^= poly[j + 1];
                }
            }
            return poly;
        }

        private static byte[] Remainder(byte[] data, byte[] generator)
        {
            int degree = generator.Length;
            var rem = new byte[degree];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, degree - 1);
                rem[degree - 1] = 0;
                for (int j = 0; j < degree; j++) rem[j] ^= Multiply(generator[j], factor);
            }
            return rem;
        }

        private static void SetFunction(bool[,] dark, bool[,] function, int row, int col, bool value)
        {
            dark[row, col] = value;
            function[row, col] = true;
        }

        private static void DrawFunctionPatterns(bool[,] dark, bool[,] function, int version)
        {
            int size = dark.GetLength(0);

            // Timing patterns.
            for (int i = 0; i < size; i++)
            {
                SetFunction(dark, function, 6, i, i % 2 == 0);
                SetFunction(dark, function, i, 6, i % 2 == 0);
            }

            // Finder patterns with their light separators.
            DrawFinder(dark, function, 3, 3);
            DrawFinder(dark, function, 3, size - 4);
            DrawFinder(dark, function, size - 4, 3);

            // Alignment patterns, except where they would overlap a finder.
            int[] centres = AlignmentCentres[version];
            int last = centres.Length - 1;
            for (int i = 0; i <= last; i++)
            {
                for (int j = 0; j <= last; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == last) || (i == last && j == 0)) continue;
                    for (int dr = -2; dr <= 2; dr++)
                    {
                        for (int dc = -2; dc <= 2; dc++)
                        {
                            bool on = Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1;
                            SetFunction(dark, function, centres[i] + dr, centres[j] + dc, on);
                        }
                    }
                }
            }

            // Reserve the format areas (real bits are drawn per mask) and draw the version information.
            DrawFormat(dark, function, 0);
            DrawVersion(dark, function, version);
        }

        private static void DrawFinder(bool[,] dark, bool[,] function, int centreRow, int centreCol)
        {
            int size = dark.GetLength(0);
            for (int dr = -4; dr <= 4; dr++)
            {
                for (int dc = -4; dc <= 4; dc++)
                {
                    int r = centreRow + dr, c = centreCol + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size) continue;
                    int distance = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunction(dark, function, r, c, distance != 2 && distance != 4);
                }
            }
        }

        private static void DrawFormat(bool[,] dark, bool[,] function, int mask)
        {
            int size = dark.GetLength(0);

            // Level M is 00, followed by the three mask bits; BCH(15,5) remainder; fixed XOR mask.
            int data = mask; // (0b00 << 3) | mask
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;

            // First copy, around the top-left finder.
            for (int i = 0; i <= 5; i++) SetFunction(dark, function, i, 8, Bit(bits, i));
            SetFunction(dark, function, 7, 8, Bit(bits, 6));
            SetFunction(dark, function, 8, 8, Bit(bits, 7));
            SetFunction(dark, function, 8, 7, Bit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunction(dark, function, 8, 14 - i, Bit(bits, i));

            // Second copy, split between the top-right and bottom-left finders.
            for (int i = 0; i < 8; i++) SetFunction(dark, function, 8, size - 1 - i, Bit(bits, i));
            for (int i = 8; i < 15; i++) SetFunction(dark, function, size - 15 + i, 8, Bit(bits, i));

            // The module that is always dark.
            SetFunction(dark, function, size - 8, 8, true);
        }

        private static void DrawVersion(bool[,] dark, bool[,] function, int version)
        {
            if (version < 7) return;
            int size = dark.GetLength(0);

            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (version << 12) | rem;

            for (int i = 0; i < 18; i++)
            {
                int a = size - 11 + i % 3;
                int b = i / 3;
                SetFunction(dark, function, a, b, Bit(bits, i));
                SetFunction(dark, function, b, a, Bit(bits, i));
            }
        }

        private static bool Bit(int value, int index)
        {
            return ((value >> index) & 1) != 0;
        }

        private static void PlaceCodewords(bool[,] dark, bool[,] function, byte[] codewords)
        {
            int size = dark.GetLength(0);
            int total = codewords.Length * 8;
            int bit = 0;

            // Two-module-wide columns from the right, zigzagging up then down, skipping the vertical timing column.
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                bool upward = ((right + 1) & 2) == 0;
                for (int step = 0; step < size; step++)
                {
                    int row = upward ? size - 1 - step : step;
                    for (int j = 0; j < 2; j++)
                    {
                        int col = right - j;
                        if (function[row, col]) continue;
                        // Leftover modules (remainder bits) stay light.
                        if (bit < total)
                        {
                            dark[row, col] = ((codewords[bit >> 3] >> (7 - (bit & 7))) & 1) != 0;
                            bit++;
                        }
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] dark, bool[,] function, int mask)
        {
            int size = dark.GetLength(0);
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (function[r, c]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (r + c) % 2 == 0; break;
                        case 1: invert = r % 2 == 0; break;
                        case 2: invert = c % 3 == 0; break;
                        case 3: invert = (r + c) % 3 == 0; break;
                        case 4: invert = (r / 2 + c / 3) % 2 == 0; break;
                        case 5: invert = r * c % 2 + r * c % 3 == 0; break;
                        case 6: invert = (r * c % 2 + r * c % 3) % 2 == 0; break;
                        default: invert = ((r + c) % 2 + r * c % 3) % 2 == 0; break;
                    }
                    if (invert) dark[r, c] = !dark[r, c];
                }
            }
        }

        /// <summary>Mask evaluation score from the standard (lower is better).</summary>
        private static int Penalty(bool[,] dark)
        {
            int size = dark.GetLength(0);
            int penalty = 0;
            int darkCount = 0;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int a = 0; a < size; a++)
                {
                    int run = 0;
                    bool runColour = false;
                    int history = 0; // last 11 modules as bits, dark = 1
                    for (int b = 0; b < size; b++)
                    {
                        bool value = pass == 0 ? dark[a, b] : dark[b, a];

                        // Rule 1: runs of five or more same-coloured modules.
                        if (b > 0 && value == runColour)
                        {
                            run++;
                            if (run == 5) penalty += 3;
                            else if (run > 5) penalty++;
                        }
                        else
                        {
                            runColour = value;
                            run = 1;
                        }

                        // Rule 3: finder-like 1:1:3:1:1 pattern with four light modules on either side.
                        history = ((history << 1) | (value ? 1 : 0)) & 0x7FF;
                        if (b >= 10 && (history == 0x5D0 || history == 0x05D)) penalty += 40;
                    }
                }
            }

            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    bool value = dark[r, c];
                    if (value) darkCount++;

                    // Rule 2: 2x2 blocks of one colour.
                    if (r + 1 < size && c + 1 < size
                        && value == dark[r, c + 1] && value == dark[r + 1, c] && value == dark[r + 1, c + 1])
                    {
                        penalty += 3;
                    }
                }
            }

            // Rule 4: 10 points per full 5% the dark proportion is away from 50%.
            int total = size * size;
            penalty += Math.Abs(darkCount * 20 - total * 10) / total * 10;
            return penalty;
        }
    }
}
