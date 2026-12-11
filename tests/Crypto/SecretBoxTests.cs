using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Xunit;

namespace Dd2CouchCoopPlus.Crypto.Tests
{
    public class SecretBoxTests
    {
        private static readonly System.Text.Json.JsonElement V = Vectors.Load("vectors.json");

        private static byte[] Rand(int n)
        {
            var b = new byte[n];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return b;
        }

        [Fact]
        public void Official_NaCl_vector_seals_and_opens()
        {
            // "Cryptography in NaCl" worked example; also tweetnacl's secretbox test.
            byte[] key = Vectors.Hex("1b27556473e985d462cd51197a9a46c76009549eac6474f206c4ee0844f68389");
            byte[] nonce = Vectors.Hex("69696ee955b62b73cd62bda875fc73d68219e0036b7a0b37");
            byte[] msg = Vectors.Hex("be075fc53c81f2d5cf141316ebeb0c7b5228c52a4c62cbd44b66849b64244ffce5ecbaaf33bd751a1ac728d45e6c61296cdc3c01233561f41db66cce314adb31"
                + "0e3be8250c46f06dceea3a7fa1348057e2f6556ad6b1318a024a838f21af1fde048977eb48f59ffd4924ca1c60902e52f0a089bc76897040e082f937763848645e0705");
            const string box = "f3ffc7703f9400e52a7dfb4b3d3305d98e993b9f48681273c29650ba32fc76ce48332ea7164d96a4476fb8c531a1186ac0dfc17c98dce87b4da7f011ec48c972"
                + "71d2c20f9b928fe2270d6fb863d51738b48eeee314a7cc8ab932164548e526ae90224368517acfeabd6bb3732bc0e9da99832b61ca01b6de56244a9e88d5f9b37973f622a43d14a6599b1f654cb45a74e355a5";
            Assert.Equal(box, Vectors.Hex(SecretBox.Seal(msg, nonce, key)));
            Assert.True(SecretBox.TryOpen(Vectors.Hex(box), nonce, key, out byte[] opened));
            Assert.Equal(msg, opened);
        }

        [Fact]
        public void HSalsa20_vectors()
        {
            int n = 0;
            foreach (var v in V.Each("hsalsa20"))
            {
                Assert.Equal(v.S("out"), Vectors.Hex(Salsa20.HSalsa20(v.H("key"), v.H("input"), 0)));
                n++;
            }
            Assert.True(n >= 6);
        }

        [Fact]
        public void Poly1305_RFC8439_vectors()
        {
            int n = 0;
            foreach (var v in V.Each("poly1305"))
            {
                byte[] msg = v.H("msg");
                var tag = new byte[16];
                Poly1305.Mac(v.H("key"), msg, 0, msg.Length, tag, 0);
                Assert.True(v.S("tag") == Vectors.Hex(tag), v.S("name"));
                n++;
            }
            Assert.True(n >= 16);
        }

        [Fact]
        public void Poly1305_honours_offsets()
        {
            byte[] key = Rand(32), msg = Rand(70);
            byte[] a = new byte[16], b = new byte[40];
            Poly1305.Mac(key, msg.Skip(3).Take(50).ToArray(), 0, 50, a, 0);
            Poly1305.Mac(key, msg, 3, 50, b, 7);
            Assert.Equal(a, b.Skip(7).Take(16).ToArray());
        }

        [Fact]
        public void PyNaCl_secretbox_vectors_seal_and_open()
        {
            int n = 0;
            foreach (var v in V.Each("secretbox"))
            {
                Assert.True(v.S("box") == Vectors.Hex(SecretBox.Seal(v.H("msg"), v.H("nonce"), v.H("key"))), "seal " + v.S("name"));
                Assert.True(SecretBox.TryOpen(v.H("box"), v.H("nonce"), v.H("key"), out byte[] opened), "open " + v.S("name"));
                Assert.Equal(v.S("msg"), Vectors.Hex(opened));
                n++;
            }
            Assert.True(n >= 40);
        }

        [Fact]
        public void Round_trips_every_length_up_to_200_and_with_offsets()
        {
            byte[] key = Rand(32);
            for (int len = 0; len <= 200; len++)
            {
                byte[] nonce = Rand(24), msg = Rand(len);
                byte[] box = SecretBox.Seal(msg, nonce, key);
                Assert.Equal(len + 16, box.Length);
                Assert.True(SecretBox.TryOpen(box, nonce, key, out byte[] opened));
                Assert.Equal(msg, opened);

                var padded = new byte[len + 9];
                Buffer.BlockCopy(msg, 0, padded, 4, len);
                Assert.Equal(box, SecretBox.Seal(padded, 4, len, nonce, key));
                var wire = new byte[box.Length + 11];
                Buffer.BlockCopy(box, 0, wire, 6, box.Length);
                Assert.True(SecretBox.TryOpen(wire, 6, box.Length, nonce, key, out opened));
                Assert.Equal(msg, opened);
            }
        }

        [Fact]
        public void Wrong_key_or_nonce_is_rejected()
        {
            byte[] key = Rand(32), nonce = Rand(24), msg = Encoding.UTF8.GetBytes("attack at dawn");
            byte[] box = SecretBox.Seal(msg, nonce, key);
            for (int i = 0; i < 32; i++)
            {
                var k = (byte[])key.Clone(); k[i] ^= 0x10;
                Assert.False(SecretBox.TryOpen(box, nonce, k, out byte[] m));
                Assert.Null(m);
            }
            for (int i = 0; i < 24; i++)
            {
                var n = (byte[])nonce.Clone(); n[i] ^= 0x01;
                Assert.False(SecretBox.TryOpen(box, n, key, out _));
            }
        }

        [Fact]
        public void Any_flipped_bit_in_tag_or_ciphertext_is_rejected()
        {
            byte[] key = Rand(32), nonce = Rand(24), msg = Rand(70);
            byte[] box = SecretBox.Seal(msg, nonce, key);
            for (int i = 0; i < box.Length; i++)
                for (int bit = 0; bit < 8; bit++)
                {
                    var t = (byte[])box.Clone(); t[i] ^= (byte)(1 << bit);
                    Assert.False(SecretBox.TryOpen(t, nonce, key, out byte[] m), "byte " + i + " bit " + bit);
                    Assert.Null(m);
                }
        }

        [Fact]
        public void Truncated_short_and_bad_arguments_return_false_without_throwing()
        {
            byte[] key = Rand(32), nonce = Rand(24);
            byte[] box = SecretBox.Seal(Rand(40), nonce, key);
            for (int len = 0; len < box.Length; len++)
                Assert.False(SecretBox.TryOpen(box.Take(len).ToArray(), nonce, key, out _), "length " + len);
            Assert.False(SecretBox.TryOpen(box.Concat(new byte[] { 0 }).ToArray(), nonce, key, out _));
            Assert.False(SecretBox.TryOpen(null, nonce, key, out _));
            Assert.False(SecretBox.TryOpen(box, null, key, out _));
            Assert.False(SecretBox.TryOpen(box, nonce, null, out _));
            Assert.False(SecretBox.TryOpen(box, Rand(23), key, out _));
            Assert.False(SecretBox.TryOpen(box, nonce, Rand(31), out _));
            Assert.False(SecretBox.TryOpen(box, -1, 20, nonce, key, out _));
            Assert.False(SecretBox.TryOpen(box, 50, 20, nonce, key, out _));
            Assert.False(SecretBox.TryOpen(box, 0, int.MaxValue, nonce, key, out _));
            Assert.Throws<ArgumentException>(() => SecretBox.Seal(new byte[1], Rand(23), key));
            Assert.Throws<ArgumentException>(() => SecretBox.Seal(new byte[1], nonce, Rand(33)));
            Assert.Throws<ArgumentNullException>(() => SecretBox.Seal(null, nonce, key));
        }

        [Fact]
        public void Seal_does_not_change_its_inputs()
        {
            byte[] key = Rand(32), nonce = Rand(24), msg = Rand(100);
            byte[] k = (byte[])key.Clone(), n = (byte[])nonce.Clone(), m = (byte[])msg.Clone();
            byte[] box = SecretBox.Seal(msg, nonce, key);
            byte[] b = (byte[])box.Clone();
            SecretBox.TryOpen(box, nonce, key, out _);
            Assert.Equal(k, key); Assert.Equal(n, nonce); Assert.Equal(m, msg); Assert.Equal(b, box);
        }

        [Fact]
        public void Base64Url_vectors_and_strictness()
        {
            foreach (var v in V.Each("base64url"))
            {
                Assert.Equal(v.S("text"), Base64Url.Encode(v.H("hex")));
                Assert.True(Base64Url.TryDecode(v.S("text"), out byte[] d));
                Assert.Equal(v.S("hex"), Vectors.Hex(d));
            }
            for (int len = 0; len < 70; len++)
            {
                byte[] data = Rand(len);
                string text = Base64Url.Encode(data);
                Assert.DoesNotContain("=", text); Assert.DoesNotContain("+", text); Assert.DoesNotContain("/", text);
                Assert.True(Base64Url.TryDecode(text, out byte[] back));
                Assert.Equal(data, back);
                Assert.Equal(text, Base64Url.Encode(new byte[] { 9 }.Concat(data).Concat(new byte[] { 9 }).ToArray(), 1, len));
            }
            foreach (string bad in new[] { null, "A", "AAAAA", "AA==", "AA=", "A+AA", "A/AA", "AA A", "AAA\n", "AB", "AAB", "\u00e9AAA", "AAA\u0100", "AA\uff21A" })
            {
                Assert.False(Base64Url.TryDecode(bad, out byte[] d), bad ?? "null");
                Assert.Null(d);
            }
        }
    }
}
