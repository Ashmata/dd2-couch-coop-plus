using System;
using System.Linq;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Xunit;

namespace Dd2CouchCoopPlus.Crypto.Tests
{
    public class KeyAgreementTests
    {
        private static byte[] Hex(string s) { return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(2 * i, 2), 16)).ToArray(); }

        [Fact]
        public void Matches_OpenSSL() // values made with Node; the second key and its public half are also in RFC 7748, section 6.1
        {
            byte[] a = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ac177fba51db92c2a");
            byte[] b = Hex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
            Assert.Equal(Hex("2953e97dca1229f97c600bec2c17feeaab35ce4bedf66b1d42f16a449dc5c05f"), Curve25519.Public(a));
            Assert.Equal(Hex("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f"), Curve25519.Public(b));
            byte[] shared = Hex("03572f4a2e28d9c7131f82cad5f33e4dfe82e0f68eea6e5efc16c1ac75218d3b");
            Assert.Equal(shared, Curve25519.Multiply(a, Curve25519.Public(b)));
            Assert.Equal(shared, Curve25519.Multiply(b, Curve25519.Public(a)));
        }

        [Fact]
        public void After_the_agreement_someone_with_the_link_key_cannot_read_along()
        {
            byte[] link = SealedChannel.NewKey();
            SealedChannel host = SealedChannel.ForServer(link), phone = SealedChannel.ForClient(link), spy = SealedChannel.ForServer(link);
            string text, error, hostHalf = host.Offer(), phoneHalf = phone.Offer();
            string first = phone.Seal(phoneHalf);
            Assert.True(spy.TryOpen(first, out text, out error)); // the halves themselves may be seen
            Assert.True(host.TryOpen(first, out text, out error));
            Assert.True(phone.Agree(hostHalf));
            Assert.True(host.Agree(text));
            string secret = phone.Seal("my seat token");
            Assert.False(spy.TryOpen(secret, out text, out error));
            Assert.Equal("auth", error);
            Assert.True(host.TryOpen(secret, out text, out error));
            Assert.Equal("my seat token", text);
            Assert.True(phone.TryOpen(host.Seal("welcome"), out text, out error));
            Assert.Equal("welcome", text);
        }

        [Fact]
        public void Refuses_bad_halves_and_a_second_agreement()
        {
            SealedChannel host = SealedChannel.ForServer(SealedChannel.NewKey());
            string good = SealedChannel.ForClient(SealedChannel.NewKey()).Offer();
            Assert.False(host.Agree(good)); // nothing offered yet
            host.Offer();
            Assert.False(host.Agree(null));
            Assert.False(host.Agree("short"));
            Assert.False(host.Agree(Base64Url.Encode(new byte[32]))); // would give a shared secret of zeros
            Assert.True(host.Agree(good));
            Assert.False(host.Agree(good));
        }
    }
}
