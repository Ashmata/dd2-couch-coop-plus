/* Dd2Sealed: sealed-channel crypto for the controller page.
 *
 * XSalsa20-Poly1305 "secretbox" (NaCl crypto_secretbox_xsalsa20poly1305) + SHA-256 + the frame format in
 * docs/sealed-channel.md. Byte-for-byte twin of src/Plugin/Crypto/*.cs; both are checked against the same
 * vectors (tools/crypto-vectors).
 *
 * Self-contained ES5: defines exactly one global, Dd2Sealed. No imports, no eval, no crypto.subtle, so it
 * works on a page loaded over plain http. Needs only typed arrays and crypto.getRandomValues.
 *
 * Salsa20 and Poly1305 follow TweetNaCl.js (nacl-fast.js, public domain / Unlicense), whose Poly1305 is
 * Andrew Moon's poly1305-donna 16-bit version (13-bit limbs, safe in JS doubles). See THIRD-PARTY-NOTICES.md.
 */
var Dd2Sealed = (function () {
  'use strict';

  var KEY = 32, NONCE = 24, TAG = 16, OVERHEAD = NONCE + TAG;
  var MAX_C2S = 8 * 1024, MAX_S2C = 256 * 1024;

  // ---------- Salsa20 ----------

  function le32(b, o) {
    return (b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)) | 0;
  }

  // 16-word state: "expand 32-byte k" constants, key, 16 bytes of input (nonce+counter, or the HSalsa20 input).
  function loadState(s, key, inp, off, len) {
    s[0] = 0x61707865; s[5] = 0x3320646e; s[10] = 0x79622d32; s[15] = 0x6b206574;
    s[1] = le32(key, 0); s[2] = le32(key, 4); s[3] = le32(key, 8); s[4] = le32(key, 12);
    s[11] = le32(key, 16); s[12] = le32(key, 20); s[13] = le32(key, 24); s[14] = le32(key, 28);
    s[6] = le32(inp, off); s[7] = le32(inp, off + 4);
    s[8] = len === 16 ? le32(inp, off + 8) : 0; s[9] = len === 16 ? le32(inp, off + 12) : 0;
  }

  // 20 rounds over s into w (both Int32Array(16)).
  function rounds(s, w) {
    var x0 = s[0], x1 = s[1], x2 = s[2], x3 = s[3], x4 = s[4], x5 = s[5], x6 = s[6], x7 = s[7],
        x8 = s[8], x9 = s[9], x10 = s[10], x11 = s[11], x12 = s[12], x13 = s[13], x14 = s[14], x15 = s[15], u, i;
    for (i = 0; i < 10; i++) {
      u = x0 + x12 | 0; x4 ^= u << 7 | u >>> 25;
      u = x4 + x0 | 0; x8 ^= u << 9 | u >>> 23;
      u = x8 + x4 | 0; x12 ^= u << 13 | u >>> 19;
      u = x12 + x8 | 0; x0 ^= u << 18 | u >>> 14;

      u = x5 + x1 | 0; x9 ^= u << 7 | u >>> 25;
      u = x9 + x5 | 0; x13 ^= u << 9 | u >>> 23;
      u = x13 + x9 | 0; x1 ^= u << 13 | u >>> 19;
      u = x1 + x13 | 0; x5 ^= u << 18 | u >>> 14;

      u = x10 + x6 | 0; x14 ^= u << 7 | u >>> 25;
      u = x14 + x10 | 0; x2 ^= u << 9 | u >>> 23;
      u = x2 + x14 | 0; x6 ^= u << 13 | u >>> 19;
      u = x6 + x2 | 0; x10 ^= u << 18 | u >>> 14;

      u = x15 + x11 | 0; x3 ^= u << 7 | u >>> 25;
      u = x3 + x15 | 0; x7 ^= u << 9 | u >>> 23;
      u = x7 + x3 | 0; x11 ^= u << 13 | u >>> 19;
      u = x11 + x7 | 0; x15 ^= u << 18 | u >>> 14;

      u = x0 + x3 | 0; x1 ^= u << 7 | u >>> 25;
      u = x1 + x0 | 0; x2 ^= u << 9 | u >>> 23;
      u = x2 + x1 | 0; x3 ^= u << 13 | u >>> 19;
      u = x3 + x2 | 0; x0 ^= u << 18 | u >>> 14;

      u = x5 + x4 | 0; x6 ^= u << 7 | u >>> 25;
      u = x6 + x5 | 0; x7 ^= u << 9 | u >>> 23;
      u = x7 + x6 | 0; x4 ^= u << 13 | u >>> 19;
      u = x4 + x7 | 0; x5 ^= u << 18 | u >>> 14;

      u = x10 + x9 | 0; x11 ^= u << 7 | u >>> 25;
      u = x11 + x10 | 0; x8 ^= u << 9 | u >>> 23;
      u = x8 + x11 | 0; x9 ^= u << 13 | u >>> 19;
      u = x9 + x8 | 0; x10 ^= u << 18 | u >>> 14;

      u = x15 + x14 | 0; x12 ^= u << 7 | u >>> 25;
      u = x12 + x15 | 0; x13 ^= u << 9 | u >>> 23;
      u = x13 + x12 | 0; x14 ^= u << 13 | u >>> 19;
      u = x14 + x13 | 0; x15 ^= u << 18 | u >>> 14;
    }
    w[0] = x0; w[1] = x1; w[2] = x2; w[3] = x3; w[4] = x4; w[5] = x5; w[6] = x6; w[7] = x7;
    w[8] = x8; w[9] = x9; w[10] = x10; w[11] = x11; w[12] = x12; w[13] = x13; w[14] = x14; w[15] = x15;
  }

  function put32(b, o, v) {
    b[o] = v & 255; b[o + 1] = (v >>> 8) & 255; b[o + 2] = (v >>> 16) & 255; b[o + 3] = (v >>> 24) & 255;
  }

  // HSalsa20: key(32) + input(16 bytes at off) -> subkey(32).
  function hsalsa20(key, inp, off) {
    var s = new Int32Array(16), w = new Int32Array(16), o = new Uint8Array(32);
    loadState(s, key, inp, off || 0, 16);
    rounds(s, w);
    put32(o, 0, w[0]); put32(o, 4, w[5]); put32(o, 8, w[10]); put32(o, 12, w[15]);
    put32(o, 16, w[6]); put32(o, 20, w[7]); put32(o, 24, w[8]); put32(o, 28, w[9]);
    return o;
  }

  // XSalsa20 keystream the way secretbox uses it: the first 32 bytes are the Poly1305 key (returned),
  // the following bytes are XORed over src[srcOff .. srcOff+len) into dst[dstOff ..).
  function xsalsa20Xor(key, nonce, src, srcOff, dst, dstOff, len) {
    var s = new Int32Array(16), w = new Int32Array(16), block = new Uint8Array(64), macKey = new Uint8Array(32);
    var used, i, n;
    loadState(s, hsalsa20(key, nonce, 0), nonce, 16, 8);
    function next() {
      var j;
      rounds(s, w);
      for (j = 0; j < 16; j++) put32(block, 4 * j, w[j] + s[j] | 0);
      s[8] = s[8] + 1 | 0;
      if (s[8] === 0) s[9] = s[9] + 1 | 0;
      used = 0;
    }
    next();
    for (i = 0; i < 32; i++) macKey[i] = block[i];
    used = 32;
    while (len > 0) {
      if (used === 64) next();
      n = 64 - used; if (n > len) n = len;
      for (i = 0; i < n; i++) dst[dstOff + i] = src[srcOff + i] ^ block[used + i];
      used += n; srcOff += n; dstOff += n; len -= n;
    }
    return macKey;
  }

  // ---------- Poly1305 (13-bit limbs, after tweetnacl-js / poly1305-donna-16) ----------

  function poly1305(key, m, off, len) {
    var r = new Uint16Array(10), r5 = new Uint32Array(10), h = new Uint32Array(10), d = new Uint32Array(10),
        g = new Uint16Array(10), pad = new Uint16Array(8), last = null, mac = new Uint8Array(16);
    var t0, t1, t2, t3, t4, t5, t6, t7, hibit, c, dd, i, j, f, mask, b, o;

    t0 = key[0] | key[1] << 8; r[0] = t0 & 0x1fff;
    t1 = key[2] | key[3] << 8; r[1] = ((t0 >>> 13) | (t1 << 3)) & 0x1fff;
    t2 = key[4] | key[5] << 8; r[2] = ((t1 >>> 10) | (t2 << 6)) & 0x1f03;
    t3 = key[6] | key[7] << 8; r[3] = ((t2 >>> 7) | (t3 << 9)) & 0x1fff;
    t4 = key[8] | key[9] << 8; r[4] = ((t3 >>> 4) | (t4 << 12)) & 0x00ff;
    r[5] = (t4 >>> 1) & 0x1ffe;
    t5 = key[10] | key[11] << 8; r[6] = ((t4 >>> 14) | (t5 << 2)) & 0x1fff;
    t6 = key[12] | key[13] << 8; r[7] = ((t5 >>> 11) | (t6 << 5)) & 0x1f81;
    t7 = key[14] | key[15] << 8; r[8] = ((t6 >>> 8) | (t7 << 8)) & 0x1fff;
    r[9] = (t7 >>> 5) & 0x007f;
    for (i = 0; i < 10; i++) r5[i] = 5 * r[i];
    for (i = 0; i < 8; i++) pad[i] = key[16 + 2 * i] | key[17 + 2 * i] << 8;

    while (len > 0) {
      b = m; o = off; hibit = 1 << 11;
      if (len < 16) {                       // final short block: append 1, zero pad, no 2^128 bit
        last = new Uint8Array(16);
        for (i = 0; i < len; i++) last[i] = m[off + i];
        last[len] = 1;
        b = last; o = 0; hibit = 0; len = 16;
      }
      t0 = b[o] | b[o + 1] << 8; h[0] += t0 & 0x1fff;
      t1 = b[o + 2] | b[o + 3] << 8; h[1] += ((t0 >>> 13) | (t1 << 3)) & 0x1fff;
      t2 = b[o + 4] | b[o + 5] << 8; h[2] += ((t1 >>> 10) | (t2 << 6)) & 0x1fff;
      t3 = b[o + 6] | b[o + 7] << 8; h[3] += ((t2 >>> 7) | (t3 << 9)) & 0x1fff;
      t4 = b[o + 8] | b[o + 9] << 8; h[4] += ((t3 >>> 4) | (t4 << 12)) & 0x1fff;
      h[5] += (t4 >>> 1) & 0x1fff;
      t5 = b[o + 10] | b[o + 11] << 8; h[6] += ((t4 >>> 14) | (t5 << 2)) & 0x1fff;
      t6 = b[o + 12] | b[o + 13] << 8; h[7] += ((t5 >>> 11) | (t6 << 5)) & 0x1fff;
      t7 = b[o + 14] | b[o + 15] << 8; h[8] += ((t6 >>> 8) | (t7 << 8)) & 0x1fff;
      h[9] += (t7 >>> 5) | hibit;

      // h = h * r mod 2^130-5. Each limb sum is taken in two halves so it stays below 2^32.
      c = 0;
      for (i = 0; i < 10; i++) {
        dd = c;
        for (j = 0; j < 5; j++) dd += h[j] * (j <= i ? r[i - j] : r5[i + 10 - j]);
        c = dd >>> 13; dd &= 0x1fff;
        for (j = 5; j < 10; j++) dd += h[j] * (j <= i ? r[i - j] : r5[i + 10 - j]);
        c += dd >>> 13; dd &= 0x1fff;
        d[i] = dd;
      }
      c = ((c << 2) + c) | 0;
      c = (c + d[0]) | 0;
      d[0] = c & 0x1fff;
      c = c >>> 13;
      d[1] += c;
      for (i = 0; i < 10; i++) h[i] = d[i];

      off += 16; len -= 16;
    }

    // full carry
    c = h[1] >>> 13; h[1] &= 0x1fff;
    for (i = 2; i < 10; i++) { h[i] += c; c = h[i] >>> 13; h[i] &= 0x1fff; }
    h[0] += c * 5; c = h[0] >>> 13; h[0] &= 0x1fff;
    h[1] += c; c = h[1] >>> 13; h[1] &= 0x1fff;
    h[2] += c;

    // g = h + 5 - 2^130; take g when that did not go negative (c == 1), without branching
    g[0] = h[0] + 5; c = g[0] >>> 13; g[0] &= 0x1fff;
    for (i = 1; i < 10; i++) { g[i] = h[i] + c; c = g[i] >>> 13; g[i] &= 0x1fff; }
    mask = (c ^ 1) - 1;
    for (i = 0; i < 10; i++) g[i] &= mask;
    mask = ~mask;
    for (i = 0; i < 10; i++) h[i] = (h[i] & mask) | g[i];

    // back to eight 16-bit words, add the second key half
    h[0] = (h[0] | (h[1] << 13)) & 0xffff;
    h[1] = ((h[1] >>> 3) | (h[2] << 10)) & 0xffff;
    h[2] = ((h[2] >>> 6) | (h[3] << 7)) & 0xffff;
    h[3] = ((h[3] >>> 9) | (h[4] << 4)) & 0xffff;
    h[4] = ((h[4] >>> 12) | (h[5] << 1) | (h[6] << 14)) & 0xffff;
    h[5] = ((h[6] >>> 2) | (h[7] << 11)) & 0xffff;
    h[6] = ((h[7] >>> 5) | (h[8] << 8)) & 0xffff;
    h[7] = ((h[8] >>> 8) | (h[9] << 5)) & 0xffff;
    f = h[0] + pad[0]; h[0] = f & 0xffff;
    for (i = 1; i < 8; i++) { f = (((h[i] + pad[i]) | 0) + (f >>> 16)) | 0; h[i] = f & 0xffff; }
    for (i = 0; i < 8; i++) { mac[2 * i] = h[i] & 255; mac[2 * i + 1] = (h[i] >>> 8) & 255; }
    return mac;
  }

  // ---------- secretbox ----------

  function isBytes(a, n) {
    return a instanceof Uint8Array && (n === undefined || a.length === n);
  }

  // -> Uint8Array: tag(16) || ciphertext
  function secretbox(msg, nonce, key) {
    if (!isBytes(msg) || !isBytes(nonce, NONCE) || !isBytes(key, KEY)) throw new Error('secretbox: bad arguments');
    var box = new Uint8Array(TAG + msg.length);
    var macKey = xsalsa20Xor(key, nonce, msg, 0, box, TAG, msg.length);
    box.set(poly1305(macKey, box, TAG, msg.length), 0);
    return box;
  }

  // -> Uint8Array message, or null when the tag does not verify (wrong key, altered bytes, short box). Never throws.
  function secretboxOpen(box, nonce, key, off) {
    var o = off || 0, macKey, tag, diff = 0, i, n, msg;
    if (!isBytes(box) || !isBytes(nonce, NONCE) || !isBytes(key, KEY) || box.length - o < TAG) return null;
    n = box.length - o - TAG;
    macKey = xsalsa20Xor(key, nonce, box, 0, box, 0, 0);
    tag = poly1305(macKey, box, o + TAG, n);
    for (i = 0; i < TAG; i++) diff |= tag[i] ^ box[o + i];   // constant time
    if (diff !== 0) return null;
    msg = new Uint8Array(n);
    xsalsa20Xor(key, nonce, box, o + TAG, msg, 0, n);
    return msg;
  }

  // ---------- SHA-256 (FIPS 180-4) ----------

  var K256 = [
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2];

  function sha256(data) {
    var len = data.length, total = ((len + 9 + 63) >> 6) << 6, p = new Uint8Array(total), w = new Int32Array(64),
        H = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19],
        out = new Uint8Array(32), i, t, o, a, b, c, d, e, f, g, h, s0, s1, t1, t2, x;
    p.set(data);
    p[len] = 0x80;
    x = Math.floor(len / 0x20000000);                     // bit length, high word
    p[total - 8] = x >>> 24; p[total - 7] = (x >>> 16) & 255; p[total - 6] = (x >>> 8) & 255; p[total - 5] = x & 255;
    x = (len << 3) >>> 0;                                 // bit length, low word
    p[total - 4] = x >>> 24; p[total - 3] = (x >>> 16) & 255; p[total - 2] = (x >>> 8) & 255; p[total - 1] = x & 255;
    for (o = 0; o < total; o += 64) {
      for (t = 0; t < 16; t++) w[t] = p[o + 4 * t] << 24 | p[o + 4 * t + 1] << 16 | p[o + 4 * t + 2] << 8 | p[o + 4 * t + 3];
      for (t = 16; t < 64; t++) {
        x = w[t - 15]; s0 = (x >>> 7 | x << 25) ^ (x >>> 18 | x << 14) ^ (x >>> 3);
        x = w[t - 2]; s1 = (x >>> 17 | x << 15) ^ (x >>> 19 | x << 13) ^ (x >>> 10);
        w[t] = (w[t - 16] + s0 + w[t - 7] + s1) | 0;
      }
      a = H[0]; b = H[1]; c = H[2]; d = H[3]; e = H[4]; f = H[5]; g = H[6]; h = H[7];
      for (t = 0; t < 64; t++) {
        s1 = (e >>> 6 | e << 26) ^ (e >>> 11 | e << 21) ^ (e >>> 25 | e << 7);
        t1 = (h + s1 + ((e & f) ^ (~e & g)) + K256[t] + w[t]) | 0;
        s0 = (a >>> 2 | a << 30) ^ (a >>> 13 | a << 19) ^ (a >>> 22 | a << 10);
        t2 = (s0 + ((a & b) ^ (a & c) ^ (b & c))) | 0;
        h = g; g = f; f = e; e = (d + t1) | 0; d = c; c = b; b = a; a = (t1 + t2) | 0;
      }
      H[0] = (H[0] + a) | 0; H[1] = (H[1] + b) | 0; H[2] = (H[2] + c) | 0; H[3] = (H[3] + d) | 0;
      H[4] = (H[4] + e) | 0; H[5] = (H[5] + f) | 0; H[6] = (H[6] + g) | 0; H[7] = (H[7] + h) | 0;
    }
    for (i = 0; i < 8; i++) {
      out[4 * i] = H[i] >>> 24; out[4 * i + 1] = (H[i] >>> 16) & 255; out[4 * i + 2] = (H[i] >>> 8) & 255; out[4 * i + 3] = H[i] & 255;
    }
    return out;
  }

  // ---------- base64url (no padding, strict) ----------

  var B64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';
  var B64CODE = new Uint8Array(64), B64REV = new Int8Array(128);
  (function () {
    var i;
    for (i = 0; i < 128; i++) B64REV[i] = -1;
    for (i = 0; i < 64; i++) { B64CODE[i] = B64.charCodeAt(i); B64REV[B64CODE[i]] = i; }
  })();

  // Char codes (all below 128 here, or UTF-16 units) to a string, in chunks to stay under argument limits.
  function codesToString(codes) {
    var s = '', i;
    for (i = 0; i < codes.length; i += 8192) s += String.fromCharCode.apply(null, codes.subarray(i, i + 8192));
    return s;
  }

  function b64uEncode(bytes) {
    var n = bytes.length, out = new Uint8Array(Math.floor((n * 4 + 2) / 3)), o = 0, i = 0, v;
    for (; i + 2 < n; i += 3) {
      v = bytes[i] << 16 | bytes[i + 1] << 8 | bytes[i + 2];
      out[o++] = B64CODE[v >>> 18]; out[o++] = B64CODE[(v >>> 12) & 63]; out[o++] = B64CODE[(v >>> 6) & 63]; out[o++] = B64CODE[v & 63];
    }
    if (n - i === 1) {
      out[o++] = B64CODE[bytes[i] >>> 2]; out[o++] = B64CODE[(bytes[i] & 3) << 4];
    } else if (n - i === 2) {
      v = bytes[i] << 8 | bytes[i + 1];
      out[o++] = B64CODE[v >>> 10]; out[o++] = B64CODE[(v >>> 4) & 63]; out[o++] = B64CODE[(v & 15) << 2];
    }
    return codesToString(out);
  }

  // -> Uint8Array, or null unless the text is canonical unpadded base64url.
  function b64uDecode(text) {
    if (typeof text !== 'string') return null;
    var n = text.length, rem = n & 3, full = n - rem, out, o = 0, i = 0, a, b, c, d;
    if (rem === 1) return null;
    out = new Uint8Array((n >> 2) * 3 + (rem === 0 ? 0 : rem - 1));
    function val(k) { var ch = text.charCodeAt(k); return ch < 128 ? B64REV[ch] : -1; }
    for (; i < full; i += 4) {
      a = val(i); b = val(i + 1); c = val(i + 2); d = val(i + 3);
      if ((a | b | c | d) < 0) return null;
      out[o++] = a << 2 | b >> 4; out[o++] = (b << 4 | c >> 2) & 255; out[o++] = (c << 6 | d) & 255;
    }
    if (rem === 2) {
      a = val(i); b = val(i + 1);
      if ((a | b) < 0 || (b & 15) !== 0) return null;
      out[o] = a << 2 | b >> 4;
    } else if (rem === 3) {
      a = val(i); b = val(i + 1); c = val(i + 2);
      if ((a | b | c) < 0 || (c & 3) !== 0) return null;
      out[o++] = a << 2 | b >> 4; out[o] = (b << 4 | c >> 2) & 255;
    }
    return out;
  }

  // ---------- UTF-8 ----------

  var HAS_TEXT = typeof TextEncoder === 'function' && typeof TextDecoder === 'function';

  function utf8EncodeSlow(str) {
    var out = new Uint8Array(str.length * 3), o = 0, i, c, c2;
    for (i = 0; i < str.length; i++) {
      c = str.charCodeAt(i);
      if (c >= 0xd800 && c <= 0xdbff && i + 1 < str.length && (c2 = str.charCodeAt(i + 1)) >= 0xdc00 && c2 <= 0xdfff) {
        c = 0x10000 + ((c - 0xd800) << 10) + (c2 - 0xdc00); i++;
      } else if (c >= 0xd800 && c <= 0xdfff) {
        c = 0xfffd;                                   // lone surrogate, as TextEncoder does
      }
      if (c < 0x80) out[o++] = c;
      else if (c < 0x800) { out[o++] = 0xc0 | c >> 6; out[o++] = 0x80 | (c & 63); }
      else if (c < 0x10000) { out[o++] = 0xe0 | c >> 12; out[o++] = 0x80 | ((c >> 6) & 63); out[o++] = 0x80 | (c & 63); }
      else { out[o++] = 0xf0 | c >> 18; out[o++] = 0x80 | ((c >> 12) & 63); out[o++] = 0x80 | ((c >> 6) & 63); out[o++] = 0x80 | (c & 63); }
    }
    return out.subarray(0, o);
  }

  // Strict: returns null for anything that is not well-formed UTF-8.
  function utf8DecodeSlow(b) {
    var units = new Uint16Array(b.length), u = 0, i = 0, n = b.length, c, need, min, k, x;
    while (i < n) {
      c = b[i++];
      if (c < 0x80) { units[u++] = c; continue; }
      if (c >= 0xc2 && c <= 0xdf) { need = 1; c &= 0x1f; min = 0x80; }
      else if (c >= 0xe0 && c <= 0xef) { need = 2; c &= 0x0f; min = 0x800; }
      else if (c >= 0xf0 && c <= 0xf4) { need = 3; c &= 0x07; min = 0x10000; }
      else return null;
      if (i + need > n) return null;
      for (k = 0; k < need; k++) {
        x = b[i++];
        if ((x & 0xc0) !== 0x80) return null;
        c = c << 6 | (x & 63);
      }
      if (c < min || c > 0x10ffff || (c >= 0xd800 && c <= 0xdfff)) return null;
      if (c >= 0x10000) { c -= 0x10000; units[u++] = 0xd800 | c >> 10; units[u++] = 0xdc00 | (c & 0x3ff); }
      else units[u++] = c;
    }
    return codesToString(units.subarray(0, u));
  }

  function utf8Encode(str) {
    return HAS_TEXT ? new TextEncoder().encode(str) : utf8EncodeSlow(str);
  }

  function utf8Decode(bytes) {
    if (!HAS_TEXT) return utf8DecodeSlow(bytes);
    try {
      return new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(bytes);
    } catch (e) {
      return null;
    }
  }

  // ---------- keys ----------

  function randomBytes(n) {
    var c = typeof crypto !== 'undefined' ? crypto : (typeof msCrypto !== 'undefined' ? msCrypto : null), out = new Uint8Array(n), i;
    if (!c || typeof c.getRandomValues !== 'function') throw new Error('no secure random source in this browser');
    for (i = 0; i < n; i += 65536) c.getRandomValues(out.subarray(i, Math.min(n, i + 65536)));
    return out;
  }

  // '#k=<43 base64url chars>' (other '&'-separated parts are ignored) -> Uint8Array(32), else null.
  function keyFromFragment(hash) {
    if (typeof hash !== 'string') return null;
    var parts = (hash.charAt(0) === '#' ? hash.substring(1) : hash).split('&'), i, key = null, k;
    for (i = 0; i < parts.length; i++) {
      if (parts[i].substring(0, 2) !== 'k=') continue;
      if (key !== null) return null;                  // two keys: refuse to guess
      k = parts[i].substring(2);
      key = k.length === 43 ? b64uDecode(k) : null;
      if (key === null || key.length !== KEY) return null;
    }
    return key;
  }

  var KEYID_PREFIX = [100, 100, 50, 115, 115, 45, 107, 101, 121, 105, 100];   // "dd2ss-keyid"

  // Public name of a key (goes in the WebSocket address as ?kid=): base64url(SHA-256("dd2ss-keyid" || key)[0..8]).
  function keyId(key) {
    if (!isBytes(key, KEY)) throw new Error('keyId: key must be 32 bytes');
    var input = new Uint8Array(KEYID_PREFIX.length + KEY);
    input.set(KEYID_PREFIX, 0);
    input.set(key, KEYID_PREFIX.length);
    return b64uEncode(sha256(input).subarray(0, 8));
  }

  // ---------- X25519 (RFC 7748) ----------
  // Port of TweetNaCl.js (nacl.js, public domain); twin of Crypto/Curve25519.cs.

  function carry(o) {
    var i, c;
    for (i = 0; i < 16; i++) {
      o[i] += 65536;
      c = Math.floor(o[i] / 65536);
      if (i < 15) o[i + 1] += c - 1; else o[0] += 38 * (c - 1);
      o[i] -= c * 65536;
    }
  }
  function swap(p, q, b) {
    var i, t, c = -b;
    for (i = 0; i < 16; i++) { t = c & (p[i] ^ q[i]); p[i] ^= t; q[i] ^= t; }
  }
  function add(o, a, b) { for (var i = 0; i < 16; i++) o[i] = a[i] + b[i]; }
  function sub(o, a, b) { for (var i = 0; i < 16; i++) o[i] = a[i] - b[i]; }
  function mul(o, a, b) {
    var i, j, t = new Float64Array(31);
    for (i = 0; i < 16; i++) for (j = 0; j < 16; j++) t[i + j] += a[i] * b[j];
    for (i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
    for (i = 0; i < 16; i++) o[i] = t[i];
    carry(o); carry(o);
  }
  function x25519(secret, point) {
    var gf = function (v) { var r = new Float64Array(16); if (v) r.set(v); return r; };
    var z = new Uint8Array(secret), x = gf(), a = gf([1]), b, c = gf(), d = gf([1]), e = gf(), f = gf(), k = gf([0xdb41, 1]), inv, m = gf(), out = new Uint8Array(32), i, j, r;
    z[31] = (z[31] & 127) | 64; z[0] &= 248;
    for (i = 0; i < 16; i++) x[i] = point[2 * i] + (point[2 * i + 1] << 8);
    x[15] &= 0x7fff;
    b = gf(x);
    for (i = 254; i >= 0; i--) {
      r = (z[i >> 3] >> (i & 7)) & 1;
      swap(a, b, r); swap(c, d, r);
      add(e, a, c); sub(a, a, c); add(c, b, d); sub(b, b, d);
      mul(d, e, e); mul(f, a, a); mul(a, c, a); mul(c, b, e);
      add(e, a, c); sub(a, a, c);
      mul(b, a, a); sub(c, d, f); mul(a, c, k); add(a, a, d);
      mul(c, c, a); mul(a, d, f); mul(d, b, x); mul(b, e, e);
      swap(a, b, r); swap(c, d, r);
    }
    inv = gf(c);
    for (i = 253; i >= 0; i--) { mul(inv, inv, inv); if (i !== 2 && i !== 4) mul(inv, inv, c); }
    mul(a, a, inv);
    carry(a); carry(a); carry(a);
    for (j = 0; j < 2; j++) {
      m[0] = a[0] - 0xffed;
      for (i = 1; i < 15; i++) { m[i] = a[i] - 0xffff - ((m[i - 1] >> 16) & 1); m[i - 1] &= 0xffff; }
      m[15] = a[15] - 0x7fff - ((m[14] >> 16) & 1);
      r = (m[15] >> 16) & 1;
      m[14] &= 0xffff;
      swap(a, m, 1 - r);
    }
    for (i = 0; i < 16; i++) { out[2 * i] = a[i] & 255; out[2 * i + 1] = a[i] >> 8; }
    return out;
  }

  // ---------- channel ----------
  // frame = base64url(nonce24 || box); nonce = connection id(8) || counter(8, big-endian) || direction(1) || 0 x 7.

  function channel(key, isClient, opts) {
    if (!isBytes(key, KEY)) throw new Error('channel: key must be 32 bytes');
    var k = new Uint8Array(key);
    var client = isClient !== false;
    var sendDir = client ? 1 : 2, recvDir = client ? 2 : 1;
    var maxSend = (opts && opts.maxSend) || (client ? MAX_C2S : MAX_S2C);
    var maxReceive = (opts && opts.maxReceive) || (client ? MAX_S2C : MAX_C2S);
    var localId = randomBytes(8), peerId = null, sendCounter = 0, recvCounter = 0, half = null;

    function fail(error) { return { ok: false, error: error }; }

    return {
      // Throws Error('oversize') when the text is longer than maxSend UTF-8 bytes.
      seal: function (text) {
        var plain = utf8Encode(String(text)), wire, hi, lo;
        if (plain.length > maxSend) throw new Error('oversize');
        if (sendCounter >= 9007199254740991) throw new Error('counter exhausted');
        wire = new Uint8Array(OVERHEAD + plain.length);
        wire.set(localId, 0);
        hi = Math.floor(sendCounter / 4294967296); lo = sendCounter >>> 0;
        put32be(wire, 8, hi); put32be(wire, 12, lo);
        wire[16] = sendDir;
        sendCounter++;
        wire.set(secretbox(plain, wire.subarray(0, NONCE), k), NONCE);
        return b64uEncode(wire);
      },

      // -> {ok:true, text} or {ok:false, error}. Never throws. Close the connection on the first failure.
      open: function (frame) {
        var wire, i, diff = 0, hi, lo, plain, text;
        try {
          if (typeof frame !== 'string') return fail('base64');
          if (frame.length > Math.floor(((OVERHEAD + maxReceive) * 4 + 2) / 3)) return fail('oversize');
          wire = b64uDecode(frame);
          if (wire === null) return fail('base64');
          if (wire.length < OVERHEAD) return fail('short');
          if (wire.length - OVERHEAD > maxReceive) return fail('oversize');
          if (wire[16] !== recvDir) return fail('direction');
          for (i = 17; i < NONCE; i++) if (wire[i] !== 0) return fail('nonce');
          if (peerId !== null) {
            for (i = 0; i < 8; i++) diff |= wire[i] ^ peerId[i];
            if (diff !== 0) return fail('connection');
          }
          hi = (wire[8] << 24 | wire[9] << 16 | wire[10] << 8 | wire[11]) >>> 0;
          lo = (wire[12] << 24 | wire[13] << 16 | wire[14] << 8 | wire[15]) >>> 0;
          if (hi > 0x1fffff || hi * 4294967296 + lo !== recvCounter) return fail('counter');
          plain = secretboxOpen(wire, wire.subarray(0, NONCE), k, NONCE);
          if (plain === null) return fail('auth');
          // Authentic: only now does the frame change what we expect next.
          if (peerId === null) peerId = new Uint8Array(wire.subarray(0, 8));
          recvCounter++;
          text = utf8Decode(plain);
          if (text === null) return fail('utf8');
          return { ok: true, text: text };
        } catch (e) {
          return fail('auth');
        }
      },

      // A key only these two ends know (SealedChannel.Offer and Agree): send the offer, then agree with the other side's.
      offer: function () {
        var nine = new Uint8Array(32);
        nine[0] = 9; half = randomBytes(32);
        return b64uEncode(x25519(half, nine));
      },
      agree: function (text) {
        var peer = typeof text === 'string' && text.length === 43 ? b64uDecode(text) : null, shared, mix, i, any = 0, zero = new Uint8Array(16);
        if (half === null || peer === null || peer.length !== KEY) return false;
        shared = x25519(half, peer);
        for (i = 0; i < KEY; i++) any |= shared[i];
        if (any === 0) return false;
        mix = hsalsa20(shared, zero, 0);
        for (i = 0; i < KEY; i++) mix[i] ^= k[i];
        k = hsalsa20(mix, zero, 0); half = null;
        return true;
      },

      localId: function () { return b64uEncode(localId); },
      peerId: function () { return peerId === null ? null : b64uEncode(peerId); },
      maxSend: maxSend,
      maxReceive: maxReceive
    };
  }

  function put32be(b, o, v) {
    b[o] = (v >>> 24) & 255; b[o + 1] = (v >>> 16) & 255; b[o + 2] = (v >>> 8) & 255; b[o + 3] = v & 255;
  }

  return {
    channel: channel,
    keyFromFragment: keyFromFragment,
    keyId: keyId,
    randomBytes: randomBytes,
    // building blocks, exposed for the vector tests and for integrators who need them
    secretbox: secretbox,
    secretboxOpen: secretboxOpen,
    sha256: sha256,
    b64uEncode: b64uEncode,
    b64uDecode: b64uDecode,
    utf8Encode: utf8Encode,
    utf8Decode: utf8Decode,
    _poly1305: poly1305,
    _hsalsa20: hsalsa20,
    _x25519: x25519,
    _utf8EncodeSlow: utf8EncodeSlow,
    _utf8DecodeSlow: utf8DecodeSlow
  };
})();
