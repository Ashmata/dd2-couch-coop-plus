using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Xunit;

namespace Dd2CouchCoopPlus.Crypto.Tests
{
    /// <summary>
    /// The typed-code key exchange (docs/typed-code.md). Expected values come from the published texts
    /// (tools/crypto-vectors/cpace-vectors.json, copied by official_cpace.py), then C# and the page's JavaScript check
    /// each other's random runs (generated/cs-cpace.json, generated/js-cpace.json).
    /// </summary>
    public class CPaceTests
    {
        private static readonly JsonElement V = Vectors.Load("cpace-vectors.json");
        private static byte[] H(JsonElement e, string name) { return Vectors.Hex(e.GetProperty(name).GetString()); }

        [Fact]
        public void Sha512_matches_the_examples()
        {
            foreach (JsonElement s in V.GetProperty("sha512").EnumerateArray())
                Assert.Equal(H(s, "hash"), CPace.Sha512(H(s, "msg")));
        }

        [Fact]
        public void Elligator2_matches_RFC_9380()
        {
            int n = 0;
            foreach (JsonElement e in V.GetProperty("elligator2").EnumerateArray())
            {
                Assert.Equal(H(e, "x"), Curve25519.Elligator2(H(e, "u")));
                n++;
            }
            Assert.Equal(15, n);
        }

        [Fact]
        public void String_helpers_match_the_draft()
        {
            JsonElement s = V.GetProperty("strings");
            Assert.Equal(H(s, "empty"), CPace.PrependLen(new byte[0]));
            Assert.Equal(H(s, "1234"), CPace.PrependLen(Encoding.ASCII.GetBytes("1234")));
            Assert.Equal(H(s, "range127"), CPace.PrependLen(Enumerable.Range(0, 127).Select(i => (byte)i).ToArray()));
            Assert.Equal(H(s, "range128"), CPace.PrependLen(Enumerable.Range(0, 128).Select(i => (byte)i).ToArray()));
            Assert.Equal(H(s, "lvcat"), CPace.LvCat(Encoding.ASCII.GetBytes("1234"), Encoding.ASCII.GetBytes("5"), new byte[0], Encoding.ASCII.GetBytes("678")));
            Func<string, byte[]> a = Encoding.ASCII.GetBytes;
            Assert.Equal(H(s, "transcript1"), CPace.LvCat(a("123"), a("PartyA")).Concat(CPace.LvCat(a("234"), a("PartyB"))).ToArray());
            Assert.Equal(H(s, "transcript2"), CPace.LvCat(a("3456"), a("PartyA")).Concat(CPace.LvCat(a("2345"), a("PartyB"))).ToArray());
        }

        [Fact]
        public void Whole_run_matches_draft_appendix_B1()
        {
            JsonElement c = V.GetProperty("cpace");
            byte[] prs = H(c, "prs"), ci = H(c, "ci"), sid = H(c, "sid");
            Assert.Equal(H(c, "generatorString"), CPace.GeneratorString(prs, ci, sid));
            Assert.Equal(H(c, "hash"), CPace.Sha512(CPace.GeneratorString(prs, ci, sid)).Take(32).ToArray());
            Assert.Equal(H(c, "g"), Curve25519.Elligator2(H(c, "u")));
            byte[] g = CPace.Generator(prs, ci, sid);
            Assert.Equal(H(c, "g"), g);
            Assert.Equal(H(c, "Ya"), CPace.Share(H(c, "ya"), g));
            Assert.Equal(H(c, "Yb"), CPace.Share(H(c, "yb"), g));
            Assert.Equal(H(c, "K"), CPace.SecretPoint(H(c, "ya"), H(c, "Yb")));
            Assert.Equal(H(c, "K"), CPace.SecretPoint(H(c, "yb"), H(c, "Ya")));
            Assert.Equal(H(c, "iskIr"), CPace.Isk(sid, H(c, "K"), H(c, "Ya"), H(c, "ada"), H(c, "Yb"), H(c, "adb")));
        }

        [Fact]
        public void Low_order_points_abort_as_the_draft_says()
        {
            JsonElement low = V.GetProperty("lowOrder");
            byte[] s = H(low, "s");
            foreach (JsonElement p in low.GetProperty("points").EnumerateArray())
            {
                byte[] q = H(p, "q");
                Assert.Equal(q, Curve25519.Multiply(s, H(p, "u")));
                Assert.Equal(p.GetProperty("abort").GetBoolean(), CPace.SecretPoint(s, H(p, "u")) == null);
            }
        }

        [Fact]
        public void Codes_are_read_forgivingly_but_strictly()
        {
            Assert.Equal("K7MP3QXD", TypedCode.Normalise("k7mp-3qxd"));
            Assert.Equal("K7MP3QXD", TypedCode.Normalise(" K7MP 3QXD "));
            Assert.Null(TypedCode.Normalise("K7MP3QX"));
            Assert.Null(TypedCode.Normalise("K7MP3QXDD"));
            Assert.Null(TypedCode.Normalise("K7MP3QX0")); // no zero
            Assert.Null(TypedCode.Normalise("K7MP3QXO")); // no O
            Assert.Null(TypedCode.Normalise("K7MP3QX1"));
            Assert.Null(TypedCode.Normalise("K7MP3QXI"));
            Assert.Null(TypedCode.Normalise(null));
            Assert.Equal("K7MP-3QXD", TypedCode.Display("K7MP3QXD"));
            Assert.Equal(32, TypedCode.Alphabet.Distinct().Count());
            var seen = new HashSet<char>();
            for (int i = 0; i < 400; i++)
            {
                string h = TypedCode.NewHalf();
                Assert.True(TypedCode.IsHalf(h));
                foreach (char ch in h) seen.Add(ch);
            }
            Assert.Equal(32, seen.Count);
        }

        [Fact]
        public void A_run_with_the_right_code_hands_over_the_link_key()
        {
            string link = SealedChannel.KeyToText(SealedChannel.NewKey()), got;
            var host = new CodeHostRun("K7MP3QXD", "abcdefghijklmnop");
            var guest = new CodeGuestRun("k7mp-3qxd", "abcdefghijklmnop");
            string ya = guest.Start(host.Hello());
            Assert.NotNull(ya);
            string answer = host.Answer(ya, link);
            Assert.NotNull(answer);
            Assert.DoesNotContain(link, answer);
            string confirm = guest.Finish(answer, out got);
            Assert.Equal(link, got);
            Assert.True(host.Confirm(confirm));
            Assert.False(host.Confirm(confirm)); // only once
        }

        [Fact]
        public void A_wrong_code_or_another_room_gets_nothing()
        {
            string link = SealedChannel.KeyToText(SealedChannel.NewKey()), got;
            foreach (var wrong in new[] { new { Code = "K7MP3QXE", Room = "abcdefghijklmnop" }, new { Code = "K7MP3QXD", Room = "abcdefghijklmnoq" } })
            {
                var host = new CodeHostRun("K7MP3QXD", "abcdefghijklmnop");
                var guest = new CodeGuestRun(wrong.Code, wrong.Room);
                string answer = host.Answer(guest.Start(host.Hello()), link);
                Assert.Null(guest.Finish(answer, out got));
                Assert.Null(got);
                // A made-up confirmation does not open either.
                Assert.False(host.Confirm(SealedChannel.ForClient(SealedChannel.NewKey()).Seal("{\"type\":\"ok\"}")));
            }
        }

        [Fact]
        public void The_host_refuses_bad_first_messages()
        {
            var host = new CodeHostRun("K7MP3QXD", "abcdefghijklmnop");
            string link = SealedChannel.KeyToText(SealedChannel.NewKey());
            Assert.Null(host.Answer(null, link));
            Assert.Null(host.Answer("{\"type\":\"ya\"}", link));
            Assert.Null(host.Answer("{\"type\":\"ya\",\"ya\":\"" + Base64Url.Encode(new byte[32]) + "\"}", link)); // zero point
            var one = new byte[32]; one[0] = 1;
            Assert.Null(host.Answer("{\"type\":\"ya\",\"ya\":\"" + Base64Url.Encode(one) + "\"}", link)); // low order
            Assert.NotNull(host.Answer(new CodeGuestRun("K7MP3QXD", "abcdefghijklmnop").Start(host.Hello()), link));
            Assert.Null(host.Answer(new CodeGuestRun("K7MP3QXD", "abcdefghijklmnop").Start(host.Hello()), link)); // one answer per run
        }

        [Fact]
        public void Every_run_has_its_own_session()
        {
            var a = new CodeHostRun("K7MP3QXD", "abcdefghijklmnop");
            var b = new CodeHostRun("K7MP3QXD", "abcdefghijklmnop");
            Assert.NotEqual(a.Hello(), b.Hello());
            // An answer recorded from one run does not fit another run's guest.
            var guest = new CodeGuestRun("K7MP3QXD", "abcdefghijklmnop");
            guest.Start(b.Hello());
            string got;
            Assert.Null(guest.Finish(a.Answer(new CodeGuestRun("K7MP3QXD", "abcdefghijklmnop").Start(a.Hello()), "x".PadRight(43, 'A')), out got));
        }

        // ---- C# and JavaScript check each other ----

        private static readonly string Room = "abcdefghijklmnop";

        [Fact]
        public void Writes_runs_for_the_JavaScript_side()
        {
            var rng = new Random(0x62);
            var runs = new List<object>();
            var ell = new List<object>();
            for (int i = 0; i < 40; i++)
            {
                var u = new byte[32];
                rng.NextBytes(u);
                if (i < 4) for (int j = 0; j < 32; j++) u[j] = (byte)(i == 0 ? 0 : i == 1 ? 0xff : i == 2 ? (j == 0 ? 1 : 0) : (j == 31 ? 0x7f : 0xff));
                ell.Add(new { u = Vectors.Hex(u), x = Vectors.Hex(Curve25519.Elligator2(u)) });
            }
            for (int i = 0; i < 12; i++)
            {
                string code = Code(rng);
                byte[] ya = Bytes(rng, 32), yb = Bytes(rng, 32), sid = Bytes(rng, 16), link = Bytes(rng, 32);
                var host = new CodeHostRun(code, Room, yb, sid);
                var guest = new CodeGuestRun(code, Room, ya);
                string hello = host.Hello(), first = guest.Start(hello), answer = host.Answer(first, SealedChannel.KeyToText(link)), got;
                string confirm = guest.Finish(answer, out got);
                Assert.True(host.Confirm(confirm));
                byte[] g = CPace.Generator(Encoding.ASCII.GetBytes(code), TypedCode.ChannelId(Room), sid);
                runs.Add(new { code, room = Room, ya = Vectors.Hex(ya), yb = Vectors.Hex(yb), sid = Vectors.Hex(sid), g = Vectors.Hex(g), hello, first, answer, link = SealedChannel.KeyToText(link) });
            }
            Directory.CreateDirectory(Vectors.GeneratedDir);
            File.WriteAllText(Path.Combine(Vectors.GeneratedDir, "cs-cpace.json"), JsonSerializer.Serialize(new { elligator2 = ell, runs }));
        }

        /// <summary>Runs the JavaScript made in the browser (tools/crypto-vectors/run_js.py). Its hosts answered C# guests and the other way round.</summary>
        [Fact]
        public void Opens_runs_made_by_the_JavaScript_side()
        {
            string path = Path.Combine(Vectors.GeneratedDir, "js-cpace.json");
            Assert.True(File.Exists(path), "generated/js-cpace.json is missing: run python3 tools/crypto-vectors/run_js.py, then these tests again");
            JsonElement js = Vectors.Load(Path.Combine("generated", "js-cpace.json"));
            int n = 0;
            foreach (JsonElement e in js.GetProperty("elligator2").EnumerateArray())
            {
                Assert.Equal(H(e, "x"), Curve25519.Elligator2(H(e, "u")));
                n++;
            }
            foreach (JsonElement r in js.GetProperty("runs").EnumerateArray())
            {
                // The JavaScript guest's numbers, replayed by a C# guest with the same scalar, give the same Ya.
                string code = r.GetProperty("code").GetString(), got;
                var guest = new CodeGuestRun(code, r.GetProperty("room").GetString(), H(r, "ya"));
                Assert.Equal(r.GetProperty("first").GetString(), guest.Start(r.GetProperty("hello").GetString()));
                // The JavaScript host's answer opens here, and our confirmation would satisfy it.
                Assert.NotNull(guest.Finish(r.GetProperty("answer").GetString(), out got));
                Assert.Equal(r.GetProperty("link").GetString(), got);
                // And a C# host with the same scalar and session gives the same Yb.
                var host = new CodeHostRun(code, r.GetProperty("room").GetString(), H(r, "yb"), H(r, "sid"));
                Assert.Equal(r.GetProperty("hello").GetString(), host.Hello());
                string mine = host.Answer(r.GetProperty("first").GetString(), got);
                Assert.Equal(r.GetProperty("answer").GetString().Substring(0, 70), mine.Substring(0, 70)); // same Yb; the sealed box has its own random id
                n++;
            }
            Assert.True(n >= 40, "too few JavaScript cases: " + n);
        }

        private static string Code(Random rng)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 8; i++) sb.Append(TypedCode.Alphabet[rng.Next(32)]);
            return sb.ToString();
        }

        private static byte[] Bytes(Random rng, int n) { var b = new byte[n]; rng.NextBytes(b); return b; }
    }
}
