using System;
using System.Security.Cryptography;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Crypto
{
    /// <summary>
    /// One end of one sealed WebSocket connection. Turns text into frames and back:
    ///
    ///   frame  = base64url( nonce24 || box )                      (a WebSocket text frame, no padding)
    ///   box    = SecretBox.Seal(utf8(text), nonce24, key32)       (16-byte tag, then ciphertext)
    ///   nonce  = connection id (8 random bytes, chosen by the sender for this connection)
    ///            || counter (8 bytes, big-endian, 0 for the first frame, +1 per frame)
    ///            || direction (1 byte: 0x01 client to server, 0x02 server to client)
    ///            || 7 zero bytes
    ///
    /// The receiver insists on the other side's direction byte, the same connection id as the first accepted
    /// frame, and counters 0, 1, 2, ... with no gaps, so frames cannot be reflected, replayed, reordered or
    /// dropped unnoticed within a connection. Create a new instance for every connection and close the
    /// connection on the first failed <see cref="TryOpen"/>. Full wire format and caveats: docs/sealed-channel.md.
    /// The JavaScript twin is Dd2Sealed.channel in Web/page-parts/sealed.js. No Unity or game references.
    /// </summary>
    public sealed class SealedChannel
    {
        public const int DefaultMaxClientToServer = 8 * 1024;
        public const int DefaultMaxServerToClient = 256 * 1024;
        public const byte ClientToServer = 0x01;
        public const byte ServerToClient = 0x02;

        private const int NonceBytes = SecretBox.NonceBytes;
        private const int Overhead = SecretBox.NonceBytes + SecretBox.TagBytes;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly byte[] KeyIdPrefix = Encoding.ASCII.GetBytes("dd2ss-keyid");

        private volatile byte[] _key;
        private byte[] _half; // our secret half, between Offer and Agree
        private readonly byte _sendDirection, _receiveDirection;
        private readonly int _maxSend, _maxReceive;
        private readonly byte[] _localId = new byte[8];
        private readonly object _sendLock = new object();
        private ulong _sendCounter;
        private byte[] _peerId;
        private ulong _receiveCounter;

        /// <param name="key32">The 32-byte session key from the link fragment.</param>
        /// <param name="isClient">False for the plugin (server) end, true for a controller (client) end.</param>
        /// <param name="maxSendBytes">Largest plaintext (UTF-8 bytes) this end may seal; 0 or less = the default for its role.</param>
        /// <param name="maxReceiveBytes">Largest plaintext this end accepts; 0 or less = the default for its role.</param>
        public SealedChannel(byte[] key32, bool isClient, int maxSendBytes = 0, int maxReceiveBytes = 0)
        {
            if (key32 == null || key32.Length != SecretBox.KeyBytes) throw new ArgumentException("key must be 32 bytes", "key32");
            _key = (byte[])key32.Clone();
            _sendDirection = isClient ? ClientToServer : ServerToClient;
            _receiveDirection = isClient ? ServerToClient : ClientToServer;
            _maxSend = maxSendBytes > 0 ? maxSendBytes : (isClient ? DefaultMaxClientToServer : DefaultMaxServerToClient);
            _maxReceive = maxReceiveBytes > 0 ? maxReceiveBytes : (isClient ? DefaultMaxServerToClient : DefaultMaxClientToServer);
            FillRandom(_localId);
        }

        public static SealedChannel ForServer(byte[] key32) { return new SealedChannel(key32, false); }
        public static SealedChannel ForClient(byte[] key32) { return new SealedChannel(key32, true); }

        /// <summary>This end's random connection id (base64url of 8 bytes). Not secret.</summary>
        public string LocalId { get { return Base64Url.Encode(_localId); } }

        /// <summary>The other end's connection id, or null until the first frame from it has been accepted.</summary>
        public string PeerId { get { var p = _peerId; return p == null ? null : Base64Url.Encode(p); } }

        public int MaxSendBytes { get { return _maxSend; } }
        public int MaxReceiveBytes { get { return _maxReceive; } }

        /// <summary>
        /// Seals one message. Frames must reach the other side in the order they were sealed, so seal and send
        /// under one lock if several threads write. Throws <see cref="ArgumentException"/> when the text is
        /// longer than <see cref="MaxSendBytes"/> UTF-8 bytes (or is not valid UTF-16).
        /// </summary>
        public string Seal(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            if (text.Length > _maxSend) throw new ArgumentException("oversize", "text");   // UTF-8 is never shorter than UTF-16 units
            byte[] plain = StrictUtf8.GetBytes(text);
            if (plain.Length > _maxSend) throw new ArgumentException("oversize", "text");

            var nonce = new byte[NonceBytes];
            lock (_sendLock)
            {
                Buffer.BlockCopy(_localId, 0, nonce, 0, 8);
                WriteCounter(nonce, _sendCounter);
                nonce[16] = _sendDirection;
                _sendCounter = checked(_sendCounter + 1);
            }
            byte[] box = SecretBox.Seal(plain, nonce, _key);
            var wire = new byte[NonceBytes + box.Length];
            Buffer.BlockCopy(nonce, 0, wire, 0, NonceBytes);
            Buffer.BlockCopy(box, 0, wire, NonceBytes, box.Length);
            return Base64Url.Encode(wire);
        }

        /// <summary>
        /// Opens the next frame from the other side. Never throws. On failure <paramref name="error"/> is one of:
        /// "oversize", "base64", "short", "direction", "nonce", "connection", "counter", "auth", "utf8". A failed
        /// frame changes nothing ("utf8" excepted: that frame was authentic, so its counter is used up).
        /// Call from one thread at a time (the connection's reader).
        /// </summary>
        public bool TryOpen(string frame, out string text, out string error)
        {
            text = null;
            try
            {
                error = Open(frame, out text);
            }
            catch (Exception)
            {
                text = null;
                error = "auth";
            }
            return error == null;
        }

        private string Open(string frame, out string text)
        {
            text = null;
            if (frame == null) return "base64";
            if (frame.Length > ((long)(Overhead + _maxReceive) * 4 + 2) / 3) return "oversize";
            byte[] wire;
            if (!Base64Url.TryDecode(frame, out wire)) return "base64";
            if (wire.Length < Overhead) return "short";
            if (wire.Length - Overhead > _maxReceive) return "oversize";

            if (wire[16] != _receiveDirection) return "direction";
            for (int i = 17; i < NonceBytes; i++) if (wire[i] != 0) return "nonce";
            if (_peerId != null)
            {
                int diff = 0;
                for (int i = 0; i < 8; i++) diff |= wire[i] ^ _peerId[i];
                if (diff != 0) return "connection";
            }
            ulong counter = 0;
            for (int i = 8; i < 16; i++) counter = (counter << 8) | wire[i];
            if (counter != _receiveCounter) return "counter";

            var nonce = new byte[NonceBytes];
            Buffer.BlockCopy(wire, 0, nonce, 0, NonceBytes);
            byte[] plain;
            if (!SecretBox.TryOpen(wire, NonceBytes, wire.Length - NonceBytes, nonce, _key, out plain)) return "auth";

            // Authentic: only now does the frame change what we expect next.
            if (_peerId == null)
            {
                var id = new byte[8];
                Buffer.BlockCopy(wire, 0, id, 0, 8);
                _peerId = id;
            }
            _receiveCounter++;

            try
            {
                text = StrictUtf8.GetString(plain);
            }
            catch (ArgumentException)   // DecoderFallbackException
            {
                return "utf8";
            }
            return null;
        }

        /// <summary>
        /// Makes this connection's own key pair and returns the public half to send over. After both sides called
        /// <see cref="Agree"/> with the other's half, every later frame uses a key only these two ends know: someone
        /// who has the link and records the traffic can no longer read it. (Someone with the link who can also
        /// change the traffic still can; the link stays a secret.)
        /// </summary>
        public string Offer()
        {
            _half = NewKey();
            return Base64Url.Encode(Curve25519.Public(_half));
        }

        /// <summary>Once, after <see cref="Offer"/>. False = not usable; nothing changed. Nothing may be sealed or opened meanwhile.</summary>
        public bool Agree(string peerHalf)
        {
            byte[] peer;
            if (_half == null || !TryParseKey(peerHalf, out peer)) return false;
            byte[] shared = Curve25519.Multiply(_half, peer);
            int any = 0;
            foreach (byte b in shared) any |= b;
            if (any == 0) return false;
            var zero = new byte[16];
            byte[] mix = Salsa20.HSalsa20(shared, zero, 0);
            for (int i = 0; i < mix.Length; i++) mix[i] ^= _key[i]; // the link key still counts too
            _key = Salsa20.HSalsa20(mix, zero, 0);
            Array.Clear(_half, 0, _half.Length);
            _half = null;
            return true;
        }

        private static void WriteCounter(byte[] nonce, ulong counter)
        {
            for (int i = 15; i >= 8; i--)
            {
                nonce[i] = (byte)counter;
                counter >>= 8;
            }
        }

        // ---- session key helpers ----

        /// <summary>32 fresh random bytes for a new session link.</summary>
        public static byte[] NewKey()
        {
            var key = new byte[SecretBox.KeyBytes];
            FillRandom(key);
            return key;
        }

        /// <summary>
        /// Public name of a key, safe to send in clear (the page puts it in the WebSocket address as ?kid=):
        /// base64url of the first 8 bytes of SHA-256("dd2ss-keyid" || key). Always 11 characters.
        /// </summary>
        public static string KeyId(byte[] key32)
        {
            if (key32 == null || key32.Length != SecretBox.KeyBytes) throw new ArgumentException("key must be 32 bytes", "key32");
            var input = new byte[KeyIdPrefix.Length + key32.Length];
            Buffer.BlockCopy(KeyIdPrefix, 0, input, 0, KeyIdPrefix.Length);
            Buffer.BlockCopy(key32, 0, input, KeyIdPrefix.Length, key32.Length);
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(input);
                Array.Clear(input, 0, input.Length);
                return Base64Url.Encode(hash, 0, 8);
            }
        }

        /// <summary>The text that goes after "#k=" in the link: base64url of the key (43 characters).</summary>
        public static string KeyToText(byte[] key32)
        {
            if (key32 == null || key32.Length != SecretBox.KeyBytes) throw new ArgumentException("key must be 32 bytes", "key32");
            return Base64Url.Encode(key32);
        }

        /// <summary>Strict inverse of <see cref="KeyToText"/>: canonical base64url of exactly 32 bytes, else false.</summary>
        public static bool TryParseKey(string text, out byte[] key32)
        {
            key32 = null;
            byte[] k;
            if (text == null || text.Length != 43 || !Base64Url.TryDecode(text, out k) || k.Length != SecretBox.KeyBytes) return false;
            key32 = k;
            return true;
        }

        private static void FillRandom(byte[] buffer)
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buffer);
            }
        }
    }
}
