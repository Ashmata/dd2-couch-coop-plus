#!/usr/bin/env python3
"""The game's end of a typed-code join (docs/typed-code.md), for the mock server only.

CPace, CPACE-X25519-SHA512 (draft-irtf-cfrg-cpace-21), as in src/Plugin/Crypto/CPace.cs and page-parts/typedcode.js.
Plain Python, not constant time: test use only. `python3 typed_code.py` checks it against
tools/crypto-vectors/cpace-vectors.json (the published vectors) and exits 0 when all pass.
"""
import hashlib, json, os, sys

import sealed

P = 2 ** 255 - 19
A = 486662
HERE = os.path.dirname(os.path.abspath(__file__))
VECTORS = os.path.join(HERE, "..", "crypto-vectors", "cpace-vectors.json")
DSI, DSI_ISK = b"CPace255", b"CPace255_ISK"
GUEST, HOST = b"dd2 guest", b"dd2 host"


def x25519(k, u):
    """RFC 7748 section 5."""
    k = bytearray(k)
    k[0] &= 248
    k[31] &= 127
    k[31] |= 64
    k = int.from_bytes(k, "little")
    x1 = int.from_bytes(u, "little") & ((1 << 255) - 1)
    x2, z2, x3, z3, swap = 1, 0, x1, 1, 0
    for t in reversed(range(255)):
        kt = (k >> t) & 1
        swap ^= kt
        if swap:
            x2, x3, z2, z3 = x3, x2, z3, z2
        swap = kt
        a, b = (x2 + z2) % P, (x2 - z2) % P
        aa, bb = a * a % P, b * b % P
        e = (aa - bb) % P
        c, d = (x3 + z3) % P, (x3 - z3) % P
        da, cb = d * a % P, c * b % P
        x3 = (da + cb) ** 2 % P
        z3 = x1 * (da - cb) ** 2 % P
        x2 = aa * bb % P
        z2 = e * (aa + 121665 * e) % P
    if swap:
        x2, z2 = x3, z3
    return (x2 * pow(z2, P - 2, P) % P).to_bytes(32, "little")


def elligator2(r32):
    """RFC 9380 map_to_curve_elligator2 for curve25519 (Z = 2), u coordinate only."""
    r = int.from_bytes(r32, "little") % P
    x1 = (-A * pow((1 + 2 * r * r) % P, P - 2, P)) % P
    gx = (x1 * x1 * x1 + A * x1 * x1 + x1) % P
    square = gx == 0 or pow(gx, (P - 1) // 2, P) == 1
    return (x1 if square else (-x1 - A) % P).to_bytes(32, "little")


def prepend_len(data):
    n, out = len(data), bytearray()
    while True:
        out.append(n if n < 128 else (n & 0x7F) | 0x80)
        n //= 128
        if n == 0:
            return bytes(out) + data


def lv_cat(*parts):
    return b"".join(prepend_len(p) for p in parts)


def generator_string(prs, ci, sid):
    pad = max(0, 128 - 1 - len(prepend_len(prs)) - len(prepend_len(DSI)))
    return lv_cat(DSI, prs, b"\0" * pad, ci, sid)


def generator(prs, ci, sid):
    u = bytearray(hashlib.sha512(generator_string(prs, ci, sid)).digest()[:32])
    u[31] &= 0x7F
    return elligator2(bytes(u))


def secret_point(scalar, peer):
    k = x25519(scalar, peer)
    return None if not any(k) else k


def isk(sid, k, ya, ada, yb, adb):
    return hashlib.sha512(lv_cat(DSI_ISK, sid, k) + lv_cat(ya, ada) + lv_cat(yb, adb)).digest()


def channel_id(room):
    return lv_cat(b"dd2-typed-code-v1", room.encode("ascii"))


def channel_key(i):
    return hashlib.sha512(lv_cat(b"dd2-typed-code-key", i)).digest()[:32]


class HostRun:
    """hello() -> text; answer(ya message, link key text) -> text or None; confirm(frame) -> bool."""

    def __init__(self, code, room, scalar=None, sid=None):
        self.prs, self.ci = code.encode("ascii"), channel_id(room)
        self.y, self.sid, self.chan = scalar or os.urandom(32), sid or os.urandom(16), None

    def hello(self):
        return json.dumps({"type": "code", "v": 1, "sid": sealed.b64u_encode(self.sid)})

    def answer(self, first, link_text):
        try:
            m = json.loads(first)
            ya = sealed.b64u_decode(m["ya"]) if m.get("type") == "ya" else None
        except (ValueError, KeyError, TypeError, AttributeError):
            return None
        if ya is None or len(ya) != 32 or self.chan is not None:
            return None
        yb = x25519(self.y, generator(self.prs, self.ci, self.sid))
        k = secret_point(self.y, ya)
        if k is None:
            return None
        self.chan = sealed.Channel(channel_key(isk(self.sid, k, ya, GUEST, yb, HOST)), False)
        return json.dumps({"type": "yb", "yb": sealed.b64u_encode(yb), "box": self.chan.seal(json.dumps({"k": link_text}))})

    def confirm(self, frame):
        if self.chan is None:
            return False
        text, _ = self.chan.open(frame)
        return text == '{"type":"ok"}'


def self_check(path=VECTORS):
    with open(path) as f:
        v = json.load(f)
    c, fails = v["cpace"], []
    h = bytes.fromhex

    def expect(name, ok):
        if not ok:
            fails.append(name)

    for t in v["sha512"]:
        expect("sha512", hashlib.sha512(h(t["msg"])).hexdigest() == t["hash"])
    for t in v["elligator2"]:
        expect("elligator2 " + t["u"][:8], elligator2(h(t["u"])).hex() == t["x"])
    expect("generator string", generator_string(h(c["prs"]), h(c["ci"]), h(c["sid"])).hex() == c["generatorString"])
    g = generator(h(c["prs"]), h(c["ci"]), h(c["sid"]))
    expect("generator", g.hex() == c["g"])
    expect("Ya", x25519(h(c["ya"]), g).hex() == c["Ya"])
    expect("Yb", x25519(h(c["yb"]), g).hex() == c["Yb"])
    k = x25519(h(c["ya"]), h(c["Yb"]))
    expect("K", k.hex() == c["K"])
    expect("ISK", isk(h(c["sid"]), k, h(c["Ya"]), h(c["ada"]), h(c["Yb"]), h(c["adb"])).hex() == c["iskIr"])
    for p in v["lowOrder"]["points"]:
        expect("low order " + p["u"][:8], (secret_point(h(v["lowOrder"]["s"]), h(p["u"])) is None) == p["abort"])
    return len(v["sha512"]) + len(v["elligator2"]) + 6 + len(v["lowOrder"]["points"]), fails


if __name__ == "__main__":
    n, bad = self_check()
    print("%d checks, %d failed %s" % (n, len(bad), bad or ""))
    sys.exit(1 if bad else 0)
