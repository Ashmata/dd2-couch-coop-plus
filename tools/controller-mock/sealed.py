#!/usr/bin/env python3
"""Sealed channel, server and client roles, in pure Python (standard library only).

Third implementation of docs/sealed-channel.md, next to src/Plugin/Crypto/*.cs and src/Plugin/Web/page-parts/sealed.js:
XSalsa20-Poly1305 "secretbox", the key id, strict unpadded base64url and the frame format. It exists so the controller
mock can speak protocol version 3 for real. It is a test tool: slow, not constant-time, not for production use.

    python3 sealed.py            # self-check against tools/crypto-vectors/vectors.json
"""
import hashlib, hmac, json, os, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
VECTORS = os.path.normpath(os.path.join(HERE, "..", "crypto-vectors", "vectors.json"))
M32 = 0xFFFFFFFF
MAX_C2S, MAX_S2C = 8 * 1024, 256 * 1024
B64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"
B64REV = {c: i for i, c in enumerate(B64)}
SIGMA = struct.unpack("<4I", b"expand 32-byte k")
QUARTERS = ((0, 4, 8, 12), (5, 9, 13, 1), (10, 14, 2, 6), (15, 3, 7, 11),
            (0, 1, 2, 3), (5, 6, 7, 4), (10, 11, 8, 9), (15, 12, 13, 14))


# ---------- Salsa20 ----------
def _rounds(s):
    x = list(s)
    for _ in range(10):
        for a, b, c, d in QUARTERS:
            u = (x[a] + x[d]) & M32; x[b] ^= ((u << 7) & M32) | (u >> 25)
            u = (x[b] + x[a]) & M32; x[c] ^= ((u << 9) & M32) | (u >> 23)
            u = (x[c] + x[b]) & M32; x[d] ^= ((u << 13) & M32) | (u >> 19)
            u = (x[d] + x[c]) & M32; x[a] ^= ((u << 18) & M32) | (u >> 14)
    return x


def _state(key, inp16):
    k, n = struct.unpack("<8I", key), struct.unpack("<4I", inp16)
    return [SIGMA[0], k[0], k[1], k[2], k[3], SIGMA[1], n[0], n[1], n[2], n[3], SIGMA[2], k[4], k[5], k[6], k[7], SIGMA[3]]


def hsalsa20(key, inp16):
    x = _rounds(_state(key, inp16))
    return struct.pack("<8I", x[0], x[5], x[10], x[15], x[6], x[7], x[8], x[9])


def _xsalsa20_stream(key, nonce24, length):
    s = _state(hsalsa20(key, nonce24[:16]), nonce24[16:] + b"\0" * 8)
    out, counter = [], 0
    while length > 0:
        s[8], s[9] = counter & M32, counter >> 32
        x = _rounds(s)
        out.append(struct.pack("<16I", *[(a + b) & M32 for a, b in zip(x, s)]))
        counter += 1
        length -= 64
    return b"".join(out)


def _xor(a, b):
    return (int.from_bytes(a, "little") ^ int.from_bytes(b[:len(a)], "little")).to_bytes(len(a), "little")


# ---------- Poly1305 ----------
def poly1305(key32, msg):
    r = int.from_bytes(key32[:16], "little") & 0x0FFFFFFC0FFFFFFC0FFFFFFC0FFFFFFF
    s = int.from_bytes(key32[16:], "little")
    p, acc = (1 << 130) - 5, 0
    for i in range(0, len(msg), 16):
        acc = (acc + int.from_bytes(msg[i:i + 16] + b"\x01", "little")) * r % p
    return ((acc + s) & ((1 << 128) - 1)).to_bytes(16, "little")


# ---------- secretbox ----------
def secretbox(msg, nonce24, key32):
    """-> tag(16) || ciphertext"""
    stream = _xsalsa20_stream(key32, nonce24, 32 + len(msg))
    ct = _xor(msg, stream[32:])
    return poly1305(stream[:32], ct) + ct


def secretbox_open(box, nonce24, key32):
    """-> message bytes, or None when the tag does not verify."""
    if len(box) < 16:
        return None
    ct = box[16:]
    stream = _xsalsa20_stream(key32, nonce24, 32 + len(ct))
    if not hmac.compare_digest(poly1305(stream[:32], ct), box[:16]):
        return None
    return _xor(ct, stream[32:])


# ---------- base64url (no padding, strict) ----------
def b64u_encode(data):
    out, n = [], len(data)
    for i in range(0, n - n % 3, 3):
        v = data[i] << 16 | data[i + 1] << 8 | data[i + 2]
        out.append(B64[v >> 18] + B64[(v >> 12) & 63] + B64[(v >> 6) & 63] + B64[v & 63])
    if n % 3 == 1:
        out.append(B64[data[-1] >> 2] + B64[(data[-1] & 3) << 4])
    elif n % 3 == 2:
        v = data[-2] << 8 | data[-1]
        out.append(B64[v >> 10] + B64[(v >> 4) & 63] + B64[(v & 15) << 2])
    return "".join(out)


def b64u_decode(text):
    """-> bytes, or None unless the text is canonical unpadded base64url."""
    if not isinstance(text, str) or len(text) % 4 == 1:
        return None
    try:
        vals = [B64REV[c] for c in text]
    except KeyError:
        return None
    rem, out = len(vals) % 4, bytearray()
    for i in range(0, len(vals) - rem, 4):
        v = vals[i] << 18 | vals[i + 1] << 12 | vals[i + 2] << 6 | vals[i + 3]
        out += bytes((v >> 16, (v >> 8) & 255, v & 255))
    if rem == 2:
        a, b = vals[-2:]
        if b & 15:
            return None
        out.append(a << 2 | b >> 4)
    elif rem == 3:
        a, b, c = vals[-3:]
        if c & 3:
            return None
        out += bytes((a << 2 | b >> 4, (b << 4 | c >> 2) & 255))
    return bytes(out)


# ---------- keys ----------
def new_key():
    return os.urandom(32)


def key_text(key):
    return b64u_encode(key)


def key_from_text(text):
    key = b64u_decode(text) if isinstance(text, str) and len(text) == 43 else None
    return key if key is not None and len(key) == 32 else None


def key_id(key):
    return b64u_encode(hashlib.sha256(b"dd2ss-keyid" + key).digest()[:8])


# ---------- channel ----------
class Channel:
    """One per WebSocket connection. seal() -> frame text; open() -> (text, None) or (None, error word)."""

    def __init__(self, key, is_client, local_id=None):
        self.key, self.client = bytes(key), is_client
        self.send_dir, self.recv_dir = (1, 2) if is_client else (2, 1)
        self.max_send, self.max_receive = (MAX_C2S, MAX_S2C) if is_client else (MAX_S2C, MAX_C2S)
        self.local, self.peer = local_id or os.urandom(8), None
        self.sent = self.received = 0

    def seal(self, text):
        plain = text.encode("utf-8")
        if len(plain) > self.max_send:
            raise ValueError("oversize")
        nonce = self.local + struct.pack(">Q", self.sent) + bytes([self.send_dir]) + b"\0" * 7
        self.sent += 1
        return b64u_encode(nonce + secretbox(plain, nonce, self.key))

    def open(self, frame):
        if not isinstance(frame, str):
            return None, "base64"
        if len(frame) > ((40 + self.max_receive) * 4 + 2) // 3:
            return None, "oversize"
        wire = b64u_decode(frame)
        if wire is None:
            return None, "base64"
        if len(wire) < 40:
            return None, "short"
        if wire[16] != self.recv_dir:
            return None, "direction"
        if any(wire[17:24]):
            return None, "nonce"
        if self.peer is not None and not hmac.compare_digest(wire[:8], self.peer):
            return None, "connection"
        if struct.unpack(">Q", wire[8:16])[0] != self.received:
            return None, "counter"
        plain = secretbox_open(wire[24:], wire[:24], self.key)
        if plain is None:
            return None, "auth"
        if self.peer is None:
            self.peer = wire[:8]
        self.received += 1
        try:
            return plain.decode("utf-8"), None
        except UnicodeDecodeError:
            return None, "utf8"

    def local_id(self):
        return b64u_encode(self.local)

    def peer_id(self):
        return None if self.peer is None else b64u_encode(self.peer)


# ---------- self-check ----------
def self_check(path=VECTORS):
    """Checks this file against the shared vectors. Returns (number of checks, list of failures); (0, None) if the file is missing."""
    if not os.path.exists(path):
        return 0, None
    with open(path, encoding="utf-8") as f:
        v = json.load(f)
    h, bad, n = bytes.fromhex, [], 0

    def expect(name, ok):
        nonlocal n
        n += 1
        if not ok:
            bad.append(name)

    for i, x in enumerate(v.get("secretbox", [])):
        box = secretbox(h(x["msg"]), h(x["nonce"]), h(x["key"]))
        expect("secretbox %d (%s)" % (i, x.get("name")), box == h(x["box"]))
        expect("secretbox open %d" % i, secretbox_open(h(x["box"]), h(x["nonce"]), h(x["key"])) == h(x["msg"]))
        if x["box"]:
            flipped = bytearray(h(x["box"]))
            flipped[-1] ^= 1
            expect("secretbox tamper %d" % i, secretbox_open(bytes(flipped), h(x["nonce"]), h(x["key"])) is None)
    for i, x in enumerate(v.get("hsalsa20", [])):
        expect("hsalsa20 %d" % i, hsalsa20(h(x["key"]), h(x["input"])) == h(x["out"]))
    for i, x in enumerate(v.get("poly1305", [])):
        expect("poly1305 %d (%s)" % (i, x.get("name")), poly1305(h(x["key"]), h(x["msg"])) == h(x["tag"]))
    for i, x in enumerate(v.get("keyId", [])):
        expect("keyId %d" % i, key_id(h(x["key"])) == x["keyId"] and key_text(h(x["key"])) == x["k"] and key_from_text(x["k"]) == h(x["key"]))
    for i, x in enumerate(v.get("base64url", [])):
        expect("base64url %d" % i, b64u_encode(h(x["hex"])) == x["text"] and b64u_decode(x["text"]) == h(x["hex"]))
    for bad_text in ("A", "AB=", "A B", "AAAAA", "AB", "Zh"):       # 'AB' and 'Zh' leave unused bits set
        expect("base64url rejects %r" % bad_text, b64u_decode(bad_text) is None)
    for i, x in enumerate(v.get("channels", [])):
        key, client = h(x["key"]), x["sender"] == "client"
        receiver = Channel(key, not client)
        sender = Channel(key, client, local_id=b64u_decode(x["frames"][0])[:8])
        for j, (text, frame) in enumerate(zip(x["texts"], x["frames"])):
            expect("channel %d frame %d seal" % (i, j), sender.seal(text) == frame)
            expect("channel %d frame %d open" % (i, j), receiver.open(frame) == (text, None))
        expect("channel %d replay refused" % i, receiver.open(x["frames"][0])[1] == "counter")
    return n, bad


if __name__ == "__main__":
    count, failures = self_check()
    if failures is None:
        print("vectors file not found: " + VECTORS)
        sys.exit(2)
    for name in failures:
        print("FAIL  " + name)
    print("sealed.py self-check: %d checks, %d failed" % (count, len(failures)))
    sys.exit(1 if failures else 0)
