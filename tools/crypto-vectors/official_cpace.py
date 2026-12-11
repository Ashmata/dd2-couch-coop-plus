#!/usr/bin/env python3
"""Writes cpace-vectors.json: the official test vectors for the typed-code key exchange (docs/typed-code.md).

Copied by program, not by hand, from the published texts, so nothing is mistyped:

    python3 official_cpace.py <draft-irtf-cfrg-cpace-21.txt> <rfc9380.txt>

Get them from https://www.ietf.org/archive/id/draft-irtf-cfrg-cpace-21.txt and
https://www.rfc-editor.org/rfc/rfc9380.txt. Standard library only. SHA-512 examples are from FIPS 180-4 / NIST
(the "abc" ones) and Python's hashlib (the rest).
"""
import hashlib, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
P = 2 ** 255 - 19


def clean(text):
    """Drops page headers and footers so values that run over a page break join up."""
    return "\n".join(l for l in text.splitlines() if not re.match(r"^(Abdalla, et al\.|Internet-Draft|Faz-Hernandez, et al\.|RFC 9380)", l))


def hex_after(text, label, start=0):
    """The hex value printed after a label line, joined over its continuation lines."""
    i = text.index(label, start)
    lines = text[i:].splitlines()[1:]
    out = ""
    for l in lines:
        s = l.strip()
        if not re.fullmatch(r"[0-9a-f]+", s):
            if out:
                break
            continue
        out += s
    return out


def cpace(text):
    b = text.index("\nB.1.  Test vector for CPace using group X25519")
    e = text.index("\nB.2.  Test vector for CPace using group X448")
    t = text[b:e]
    v = {
        "prs": b"Password".hex(), "ci": re.search(r"CI = ([0-9a-f]{20,})", t).group(1),
        "sid": re.search(r"sid = ([0-9a-f]+)", t).group(1),
        "generatorString": hex_after(t, "generator_string(G.DSI,PRS,CI,sid,H.s_in_bytes):"),
        "hash": hex_after(t, "hash generator string:"),
        "u": hex_after(t, "decoded field element of 255 bits:"),
        "g": hex_after(t, "generator g:"),
        "ada": b"ADa".hex(), "ya": hex_after(t, "ya (little endian):"), "Ya": hex_after(t, "Ya: (length"),
        "adb": b"ADb".hex(), "yb": hex_after(t, "yb (little endian):"), "Yb": hex_after(t, "Yb: (length"),
        "K": hex_after(t, "scalar_mult_vfy(ya,Yb):"),
        "transcriptIr": hex_after(t, "transcript_ir(Ya,ADa,Yb,ADb): (length"),
        "iskInput": hex_after(t, "lv_cat(DSI,sid,K)||transcript_ir(Ya,ADa,Yb,ADb):"),
        "iskIr": hex_after(t, "ISK result:"),
    }
    lo = text.index("\nB.1.10.  Test vectors for G_X25519.scalar_mult_vfy")
    lt = text[lo:e]
    s = re.search(r"s = ([0-9a-f]{64})", lt).group(1)
    low = []
    for n in "0123456789ab":
        u = re.search(r"u%s: ([0-9a-f]{64})" % n, lt).group(1)
        q = re.search(r"q%s: ([0-9a-f]{64})" % n, lt).group(1)
        low.append({"u": u, "q": q, "abort": n in "0123457"})
    lv = {"empty": "00", "1234": "0431323334"}
    a1 = text.index("\nA.1.2.  prepend_len test vectors")
    lv["range127"] = hex_after(text, "prepend_len(bytes(range(127))):", a1)
    lv["range128"] = hex_after(text, "prepend_len(bytes(range(128))):", a1)
    lv["lvcat"] = hex_after(text, 'lv_cat(b"1234",b"5",b"",b"678"):', a1)
    ir = text.index("\nA.3.5.  Test vectors transcript_ir function")
    lv["transcript1"] = hex_after(text, 'transcript_ir(b"123", b"PartyA", b"234",b"PartyB"):', ir)
    lv["transcript2"] = hex_after(text, 'transcript_ir(b"3456",b"PartyA",b"2345",b"PartyB"):', ir)
    return v, {"s": s, "points": low}, lv


def le(n):
    return n.to_bytes(32, "little").hex()


def elligator(text):
    """RFC 9380 J.4.1 and J.4.2: u[i] maps to Qi.x (big-endian integers there; little-endian bytes here)."""
    out = []
    b = text.index("\nJ.4.1.  curve25519_XMD:SHA-512_ELL2_RO_\n")
    e = text.index("\nJ.5.  edwards25519\n")
    t = text[b:e]
    # Walk the blocks in order: each "u[i]" is followed later by "Qi.x" (RO) or "Q.x" (NU) in the same message.
    blocks = re.split(r"\n\s+msg\s+=", t)[1:]
    for blk in blocks:
        def val(name):
            m = re.search(r"\n\s+" + re.escape(name) + r"\s+=\s+([0-9a-f]+)\n\s+([0-9a-f]+)\n", blk)
            return None if not m else int(m.group(1) + m.group(2), 16)
        pairs = [("u[0]", "Q0.x"), ("u[1]", "Q1.x")] if val("Q0.x") is not None else [("u[0]", "Q.x")]
        for u, q in pairs:
            out.append({"u": le(val(u)), "x": le(val(q))})
    return out


def main():
    draft, rfc = (clean(open(p, encoding="utf-8").read()) for p in sys.argv[1:3])
    v, low, lv = cpace(draft)
    ell = elligator(rfc)
    sha = [{"msg": m.hex(), "hash": hashlib.sha512(m).hexdigest()} for m in (
        b"", b"abc", b"abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq",
        b"abcdefghbcdefghicdefghijdefghijkefghijklfghijklmghijklmnhijklmnoijklmnopjklmnopqklmnopqrlmnopqrsmnopqrstnopqrstu",
        bytes(range(111)), bytes(range(112)), bytes(range(127)), bytes(range(128)), bytes(range(129)), bytes(range(256)) * 5)]
    assert sha[1]["hash"].startswith("ddaf35a193617aba"), "FIPS 180-2 SHA-512 'abc'"
    assert len(ell) == 15 and len(low["points"]) == 12
    # Sanity: every mapped x is a curve point's u (x^3 + A x^2 + x is a square or zero) and below p.
    for e in ell:
        x = int.from_bytes(bytes.fromhex(e["x"]), "little")
        rhs = (x ** 3 + 486662 * x * x + x) % P
        assert x < P and (rhs == 0 or pow(rhs, (P - 1) // 2, P) == 1)
    doc = {"source": "draft-irtf-cfrg-cpace-21 (B.1, B.1.10, A.1, A.3) and RFC 9380 (J.4.1, J.4.2), copied by official_cpace.py",
           "cpace": v, "lowOrder": low, "strings": lv, "elligator2": ell, "sha512": sha}
    with open(os.path.join(HERE, "cpace-vectors.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(doc, f, indent=1)
        f.write("\n")
    print("wrote cpace-vectors.json: %d elligator, %d low-order, %d sha512" % (len(ell), len(low["points"]), len(sha)))


if __name__ == "__main__":
    main()
