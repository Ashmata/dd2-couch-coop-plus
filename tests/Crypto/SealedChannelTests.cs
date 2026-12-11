using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Xunit;

namespace Dd2CouchCoopPlus.Crypto.Tests
{
    public class SealedChannelTests
    {
        private static readonly JsonElement V = Vectors.Load("vectors.json");

        private static byte[] Rand(int n)
        {
            var b = new byte[n];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return b;
        }

        private static string Err(SealedChannel ch, string frame)
        {
            bool ok = ch.TryOpen(frame, out string text, out string error);
            Assert.Equal(ok, error == null);
            Assert.Equal(ok, text != null);
            return ok ? "ok" : error;
        }

        /// <summary>Flips one bit of the decoded frame and re-encodes it.</summary>
        private static string Flip(string frame, int byteIndex)
        {
            Assert.True(Base64Url.TryDecode(frame, out byte[] w));
            w[byteIndex] ^= 0x04;
            return Base64Url.Encode(w);
        }

        /// <summary>A correctly sealed frame with a hand-picked nonce.</summary>
        private static string Hand(byte[] key, byte direction, byte reserved, ulong counter, byte[] plain)
        {
            var nonce = new byte[24];
            Buffer.BlockCopy(Rand(8), 0, nonce, 0, 8);
            for (int i = 15; i >= 8; i--) { nonce[i] = (byte)counter; counter >>= 8; }
            nonce[16] = direction; nonce[23] = reserved;
            return Base64Url.Encode(nonce.Concat(SecretBox.Seal(plain, nonce, key)).ToArray());
        }

        [Fact]
        public void Conversation_round_trips_both_ways()
        {
            byte[] key = SealedChannel.NewKey();
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer(key);
            Assert.Null(s.PeerId);
            string[] texts = { "", "a", "{\"t\":\"join\"}", "na\u00efve \u20ac \u6f22\u5b57 \ud83d\udd25", new string('x', 8192) };
            foreach (string t in texts)
            {
                Assert.True(s.TryOpen(c.Seal(t), out string got, out string error), error);
                Assert.Equal(t, got);
                Assert.True(c.TryOpen(s.Seal(t + "!"), out got, out error), error);
                Assert.Equal(t + "!", got);
            }
            Assert.Equal(c.LocalId, s.PeerId);
            Assert.Equal(s.LocalId, c.PeerId);
            Assert.Equal(11, c.LocalId.Length);
            Assert.NotEqual(c.LocalId, s.LocalId);
        }

        [Fact]
        public void Frame_layout_is_as_documented()
        {
            byte[] key = Rand(32);
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer(key);
            for (int i = 0; i < 3; i++)
            {
                foreach (var pair in new[] { Tuple.Create(c, (byte)1), Tuple.Create(s, (byte)2) })
                {
                    string frame = pair.Item1.Seal("hello " + i);
                    Assert.Matches("^[A-Za-z0-9_-]+$", frame);
                    Assert.True(Base64Url.TryDecode(frame, out byte[] w));
                    Assert.Equal(24 + 16 + 7, w.Length);
                    Assert.Equal(pair.Item1.LocalId, Base64Url.Encode(w, 0, 8));
                    Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, (byte)i }, w.Skip(8).Take(8).ToArray());
                    Assert.Equal(pair.Item2, w[16]);
                    Assert.Equal(new byte[7], w.Skip(17).Take(7).ToArray());
                    Assert.True(SecretBox.TryOpen(w, 24, w.Length - 24, w.Take(24).ToArray(), key, out byte[] plain));
                    Assert.Equal("hello " + i, Encoding.UTF8.GetString(plain));
                }
            }
        }

        [Fact]
        public void Opens_PyNaCl_conversations()
        {
            OpenConversations(V, 4);
        }

        private static void OpenConversations(JsonElement root, int atLeast)
        {
            int n = 0;
            foreach (var conv in root.Each("channels"))
            {
                // we are the receiving end
                var ch = new SealedChannel(conv.H("key"), conv.S("sender") != "client");
                string[] texts = conv.Each("texts").Select(t => t.GetString()).ToArray();
                string[] frames = conv.Each("frames").Select(t => t.GetString()).ToArray();
                Assert.Equal(texts.Length, frames.Length);
                for (int i = 0; i < frames.Length; i++)
                {
                    Assert.True(ch.TryOpen(frames[i], out string text, out string error), "conversation " + n + " frame " + i + ": " + error);
                    Assert.Equal(texts[i], text);
                }
                n++;
            }
            Assert.True(n >= atLeast);
        }

        [Fact]
        public void Wrong_key_is_rejected()
        {
            string f = SealedChannel.ForClient(Rand(32)).Seal("hi");
            Assert.Equal("auth", Err(SealedChannel.ForServer(Rand(32)), f));
        }

        [Fact]
        public void Tampering_is_rejected_and_leaves_the_channel_usable()
        {
            byte[] key = Rand(32);
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer(key);
            string f0 = c.Seal("zero");
            Assert.True(Base64Url.TryDecode(f0, out byte[] wire));

            Assert.Equal("auth", Err(s, Flip(f0, 24)));        // tag
            Assert.Equal("auth", Err(s, Flip(f0, 39)));        // tag, last byte
            Assert.Equal("auth", Err(s, Flip(f0, 41)));        // ciphertext
            Assert.Equal("auth", Err(s, Flip(f0, 3)));         // nonce: connection id
            Assert.Equal("counter", Err(s, Flip(f0, 15)));     // nonce: counter
            Assert.Equal("counter", Err(s, Flip(f0, 8)));      // nonce: counter, top byte
            Assert.Equal("direction", Err(s, Flip(f0, 16)));   // nonce: direction
            Assert.Equal("nonce", Err(s, Flip(f0, 20)));       // nonce: reserved zeros
            for (int i = 0; i < wire.Length; i++)
                Assert.NotEqual("ok", Err(s, Flip(f0, i)));

            // truncated
            Assert.Equal("auth", Err(s, Base64Url.Encode(wire, 0, wire.Length - 1)));
            Assert.Equal("short", Err(s, Base64Url.Encode(wire, 0, 39)));
            Assert.Equal("short", Err(s, Base64Url.Encode(wire, 0, 24)));
            Assert.Equal("short", Err(s, ""));
            for (int len = 0; len < f0.Length; len++)
                Assert.NotEqual("ok", Err(s, f0.Substring(0, len)));
            // extended
            Assert.Equal("auth", Err(s, Base64Url.Encode(wire.Concat(new byte[] { 0 }).ToArray())));

            Assert.Equal("ok", Err(s, f0));
        }

        [Fact]
        public void Not_base64url_is_rejected()
        {
            byte[] key = Rand(32);
            var s = SealedChannel.ForServer(key);
            string f = SealedChannel.ForClient(key).Seal("some text here");
            foreach (string bad in new[] { null, f + "=", f + "==", f.Substring(0, 20) + " " + f.Substring(21), f.Substring(0, 20) + "+" + f.Substring(21),
                         f.Substring(0, 20) + "/" + f.Substring(21), "{\"t\":\"join\",\"name\":\"Bob\"}", f + "\n", "\u00e9" + f.Substring(1), "A" })
                Assert.Equal("base64", Err(s, bad));
            Assert.Equal("ok", Err(s, f));
        }

        [Fact]
        public void Replay_reorder_and_gaps_are_rejected()
        {
            byte[] key = Rand(32);
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer(key);
            string f0 = c.Seal("0"), f1 = c.Seal("1"), f2 = c.Seal("2"), f3 = c.Seal("3");

            Assert.Equal("counter", Err(s, f1));   // first frame must be number 0
            Assert.Equal("ok", Err(s, f0));
            Assert.Equal("counter", Err(s, f0));   // replay
            Assert.Equal("counter", Err(s, f2));   // gap
            Assert.Equal("ok", Err(s, f1));
            Assert.Equal("counter", Err(s, f3));   // gap again
            Assert.Equal("counter", Err(s, f0));   // old
            Assert.Equal("counter", Err(s, f1));   // replay of the latest
            Assert.Equal("ok", Err(s, f2));
            Assert.Equal("ok", Err(s, f3));
            Assert.Equal("counter", Err(s, f3));
        }

        [Fact]
        public void Reflection_and_wrong_direction_are_rejected()
        {
            byte[] key = Rand(32);
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer(key);
            string fromClient = c.Seal("c"), fromServer = s.Seal("s");
            Assert.Equal("direction", Err(c, fromClient));
            Assert.Equal("direction", Err(s, fromServer));
            Assert.Equal("direction", Err(SealedChannel.ForClient(key), fromClient));   // another client
            byte[] hi = Encoding.UTF8.GetBytes("hi");
            // authentic boxes whose nonce says the wrong thing
            Assert.Equal("direction", Err(SealedChannel.ForServer(key), Hand(key, 2, 0, 0, hi)));
            Assert.Equal("direction", Err(SealedChannel.ForServer(key), Hand(key, 0, 0, 0, hi)));
            Assert.Equal("direction", Err(SealedChannel.ForServer(key), Hand(key, 3, 0, 0, hi)));
            Assert.Equal("direction", Err(SealedChannel.ForClient(key), Hand(key, 1, 0, 0, hi)));
            Assert.Equal("nonce", Err(SealedChannel.ForServer(key), Hand(key, 1, 7, 0, hi)));
            Assert.Equal("counter", Err(SealedChannel.ForServer(key), Hand(key, 1, 0, 1, hi)));
            Assert.Equal("counter", Err(SealedChannel.ForServer(key), Hand(key, 1, 0, 1UL << 63, hi)));
            Assert.Equal("ok", Err(SealedChannel.ForServer(key), Hand(key, 1, 0, 0, hi)));
            Assert.Equal("ok", Err(SealedChannel.ForClient(key), Hand(key, 2, 0, 0, hi)));
            Assert.Equal("ok", Err(s, fromClient));
            Assert.Equal("ok", Err(c, fromServer));
        }

        [Fact]
        public void Frames_from_another_connection_are_rejected()
        {
            byte[] key = Rand(32);
            var s = SealedChannel.ForServer(key);
            var a = SealedChannel.ForClient(key);
            var b = SealedChannel.ForClient(key);
            string a0 = a.Seal("a0"), a1 = a.Seal("a1");
            b.Seal("b0");
            string b1 = b.Seal("b1");
            Assert.Equal("ok", Err(s, a0));
            Assert.Equal("connection", Err(s, b1));   // right counter, different connection id
            Assert.Equal("ok", Err(s, a1));
        }

        [Fact]
        public void Size_limits()
        {
            byte[] key = Rand(32);
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer(key);
            Assert.Equal(8 * 1024, c.MaxSendBytes); Assert.Equal(256 * 1024, c.MaxReceiveBytes);
            Assert.Equal(256 * 1024, s.MaxSendBytes); Assert.Equal(8 * 1024, s.MaxReceiveBytes);

            Assert.Equal("ok", Err(s, c.Seal(new string('x', 8 * 1024))));
            Assert.Throws<ArgumentException>(() => c.Seal(new string('x', 8 * 1024 + 1)));
            Assert.Throws<ArgumentException>(() => c.Seal(new string('\u00e9', 4097)));         // 8194 bytes
            Assert.Equal("ok", Err(s, c.Seal(new string('\u00e9', 4096))));
            Assert.Equal("ok", Err(c, s.Seal(new string('y', 256 * 1024))));
            Assert.Throws<ArgumentException>(() => s.Seal(new string('y', 256 * 1024 + 1)));
            Assert.Throws<ArgumentNullException>(() => c.Seal(null));

            // a sender that ignores the limit is refused by the receiver
            var greedy = new SealedChannel(key, true, maxSendBytes: 1 << 20);
            Assert.Equal("oversize", Err(SealedChannel.ForServer(key), greedy.Seal(new string('x', 8 * 1024 + 1))));
            Assert.Equal("oversize", Err(SealedChannel.ForServer(key), new string('A', 5_000_000)));
            var greedyServer = new SealedChannel(key, false, maxSendBytes: 1 << 20);
            Assert.Equal("oversize", Err(SealedChannel.ForClient(key), greedyServer.Seal(new string('x', 256 * 1024 + 1))));

            // configurable
            var tiny = new SealedChannel(key, false, maxReceiveBytes: 4);
            Assert.Equal("oversize", Err(tiny, SealedChannel.ForClient(key).Seal("12345")));
            Assert.Equal("ok", Err(tiny, SealedChannel.ForClient(key).Seal("1234")));
        }

        [Fact]
        public void Authentic_but_invalid_utf8_is_reported_not_thrown()
        {
            byte[] key = Rand(32);
            Assert.Equal("utf8", Err(SealedChannel.ForServer(key), Hand(key, 1, 0, 0, new byte[] { 0xc3, 0x28 })));
            Assert.ThrowsAny<ArgumentException>(() => SealedChannel.ForClient(key).Seal("lone \ud800 surrogate"));
        }

        [Fact]
        public void Key_helpers_and_key_id_vectors()
        {
            foreach (var v in V.Each("keyId"))
            {
                Assert.Equal(v.S("keyId"), SealedChannel.KeyId(v.H("key")));
                Assert.Equal(v.S("k"), SealedChannel.KeyToText(v.H("key")));
                Assert.True(SealedChannel.TryParseKey(v.S("k"), out byte[] parsed));
                Assert.Equal(v.S("key"), Vectors.Hex(parsed));
            }
            byte[] key = SealedChannel.NewKey();
            Assert.Equal(32, key.Length);
            Assert.NotEqual(key, SealedChannel.NewKey());
            string text = SealedChannel.KeyToText(key);
            Assert.Equal(43, text.Length);
            Assert.Equal(11, SealedChannel.KeyId(key).Length);
            foreach (string bad in new[] { null, "", text.Substring(0, 42), text + "A", text + "=", text.Substring(0, 42) + "*", Base64Url.Encode(Rand(31)), Base64Url.Encode(Rand(33)) })
                Assert.False(SealedChannel.TryParseKey(bad, out _), bad ?? "null");
            Assert.Throws<ArgumentException>(() => SealedChannel.KeyId(Rand(31)));
            Assert.Throws<ArgumentException>(() => new SealedChannel(Rand(16), true));
            Assert.Throws<ArgumentException>(() => new SealedChannel(null, false));
        }

        [Fact]
        public void Channel_keeps_its_own_copy_of_the_key()
        {
            byte[] key = Rand(32);
            var c = SealedChannel.ForClient(key);
            var s = SealedChannel.ForServer((byte[])key.Clone());
            Array.Clear(key, 0, key.Length);
            Assert.Equal("ok", Err(s, c.Seal("still works")));
        }

        [Fact]
        public void Concurrent_seals_get_distinct_consecutive_counters()
        {
            byte[] key = Rand(32);
            var s = SealedChannel.ForServer(key);
            var frames = new System.Collections.Concurrent.ConcurrentBag<string>();
            System.Threading.Tasks.Parallel.For(0, 400, i => frames.Add(s.Seal("m" + i)));
            var counters = frames.Select(f => { Base64Url.TryDecode(f, out byte[] w); return (w[14] << 8) | w[15]; }).OrderBy(x => x).ToArray();
            Assert.Equal(Enumerable.Range(0, 400).ToArray(), counters);
        }

        // ---- cross-checks with the JavaScript implementation (tools/crypto-vectors/run_js.py) ----

        /// <summary>Writes boxes and conversations made by this C# code for the JavaScript side to open.</summary>
        [Fact]
        public void Writes_cs_generated_file_for_the_JavaScript_check()
        {
            var rng = new Random();
            var lens = new List<int> { 0, 1, 15, 16, 17, 31, 32, 33, 63, 64, 65, 1000, 8000 };
            while (lens.Count < 220) lens.Add(rng.Next(0, 2500));
            var boxes = lens.Select(n =>
            {
                byte[] key = Rand(32), nonce = Rand(24), msg = Rand(n);
                return new { key = Vectors.Hex(key), nonce = Vectors.Hex(nonce), msg = Vectors.Hex(msg), box = Vectors.Hex(SecretBox.Seal(msg, nonce, key)) };
            }).ToList();

            var texts = new List<string> { "", "a", "{\"t\":\"state\",\"hp\":[1,2,3]}", "na\u00efve \u20ac \u6f22\u5b57 \ud83d\udd25 \u0000 end", new string('k', 8000) };
            for (int i = 0; i < 30; i++) texts.Add(Vectors.Hex(Rand(rng.Next(0, 300))) + " \u00e9 " + i);
            var channels = new[] { "client", "server" }.Select(sender =>
            {
                byte[] key = Rand(32);
                var ch = new SealedChannel(key, sender == "client");
                var mine = sender == "server" ? texts.Concat(new[] { new string('s', 60000) }).ToList() : texts;
                return new { key = Vectors.Hex(key), sender, texts = mine, frames = mine.Select(ch.Seal).ToList() };
            }).ToList();

            Directory.CreateDirectory(Vectors.GeneratedDir);
            File.WriteAllText(Path.Combine(Vectors.GeneratedDir, "cs-generated.json"),
                JsonSerializer.Serialize(new { by = "cs", secretbox = boxes, channels }) + "\n");
            Assert.Equal(220, boxes.Count);
        }

        /// <summary>Opens what sealed.js produced in the browser. Run tools/crypto-vectors/run_js.py first.</summary>
        [Fact]
        public void Opens_boxes_and_conversations_made_by_the_JavaScript_side()
        {
            string path = Path.Combine(Vectors.GeneratedDir, "js-generated.json");
            Assert.True(File.Exists(path), "generated/js-generated.json is missing: run python3 tools/crypto-vectors/run_js.py, then these tests again");
            JsonElement js = Vectors.Load(Path.Combine("generated", "js-generated.json"));
            int n = 0;
            foreach (var v in js.Each("secretbox"))
            {
                Assert.True(SecretBox.TryOpen(v.H("box"), v.H("nonce"), v.H("key"), out byte[] opened), "JS box " + n);
                Assert.Equal(v.S("msg"), Vectors.Hex(opened));
                Assert.Equal(v.S("box"), Vectors.Hex(SecretBox.Seal(v.H("msg"), v.H("nonce"), v.H("key"))));
                n++;
            }
            Assert.True(n >= 200, "only " + n + " JS boxes");
            OpenConversations(js, 2);
        }
    }
}
