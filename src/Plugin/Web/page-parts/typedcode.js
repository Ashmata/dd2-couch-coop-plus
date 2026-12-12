/*
 * DD2 Couch Co-op+ : joining with a typed code (docs/typed-code.md).
 *
 * A guest types the short code from the host's screen; the page and the game run CPace (draft-irtf-cfrg-cpace-21,
 * CPACE-X25519-SHA512) with it and the game hands over the normal link key, sealed under the key that came out.
 * Twin of Crypto/CPace.cs and Crypto/TypedCode.cs. Checked by tools/crypto-vectors/run_js.py.
 *
 * Self-contained ES5: defines exactly one global, Dd2Code. Needs Dd2Sealed (sealed.js) loaded first. No imports, no
 * eval, no crypto.subtle (plain-http pages have none).
 */
var Dd2Code = (function () {
  'use strict';

  var S = Dd2Sealed;
  var ALPHABET = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ', LENGTH = 8, HALF = 4;

  // ---------- SHA-512 (FIPS 180-4), 64-bit words as pairs of 32-bit halves ----------

  var K512 = [
    0x428a2f98, 0xd728ae22, 0x71374491, 0x23ef65cd, 0xb5c0fbcf, 0xec4d3b2f, 0xe9b5dba5, 0x8189dbbc,
    0x3956c25b, 0xf348b538, 0x59f111f1, 0xb605d019, 0x923f82a4, 0xaf194f9b, 0xab1c5ed5, 0xda6d8118,
    0xd807aa98, 0xa3030242, 0x12835b01, 0x45706fbe, 0x243185be, 0x4ee4b28c, 0x550c7dc3, 0xd5ffb4e2,
    0x72be5d74, 0xf27b896f, 0x80deb1fe, 0x3b1696b1, 0x9bdc06a7, 0x25c71235, 0xc19bf174, 0xcf692694,
    0xe49b69c1, 0x9ef14ad2, 0xefbe4786, 0x384f25e3, 0x0fc19dc6, 0x8b8cd5b5, 0x240ca1cc, 0x77ac9c65,
    0x2de92c6f, 0x592b0275, 0x4a7484aa, 0x6ea6e483, 0x5cb0a9dc, 0xbd41fbd4, 0x76f988da, 0x831153b5,
    0x983e5152, 0xee66dfab, 0xa831c66d, 0x2db43210, 0xb00327c8, 0x98fb213f, 0xbf597fc7, 0xbeef0ee4,
    0xc6e00bf3, 0x3da88fc2, 0xd5a79147, 0x930aa725, 0x06ca6351, 0xe003826f, 0x14292967, 0x0a0e6e70,
    0x27b70a85, 0x46d22ffc, 0x2e1b2138, 0x5c26c926, 0x4d2c6dfc, 0x5ac42aed, 0x53380d13, 0x9d95b3df,
    0x650a7354, 0x8baf63de, 0x766a0abb, 0x3c77b2a8, 0x81c2c92e, 0x47edaee6, 0x92722c85, 0x1482353b,
    0xa2bfe8a1, 0x4cf10364, 0xa81a664b, 0xbc423001, 0xc24b8b70, 0xd0f89791, 0xc76c51a3, 0x0654be30,
    0xd192e819, 0xd6ef5218, 0xd6990624, 0x5565a910, 0xf40e3585, 0x5771202a, 0x106aa070, 0x32bbd1b8,
    0x19a4c116, 0xb8d2d0c8, 0x1e376c08, 0x5141ab53, 0x2748774c, 0xdf8eeb99, 0x34b0bcb5, 0xe19b48a8,
    0x391c0cb3, 0xc5c95a63, 0x4ed8aa4a, 0xe3418acb, 0x5b9cca4f, 0x7763e373, 0x682e6ff3, 0xd6b2b8a3,
    0x748f82ee, 0x5defb2fc, 0x78a5636f, 0x43172f60, 0x84c87814, 0xa1f0ab72, 0x8cc70208, 0x1a6439ec,
    0x90befffa, 0x23631e28, 0xa4506ceb, 0xde82bde9, 0xbef9a3f7, 0xb2c67915, 0xc67178f2, 0xe372532b,
    0xca273ece, 0xea26619c, 0xd186b8c7, 0x21c0c207, 0xeada7dd6, 0xcde0eb1e, 0xf57d4f7f, 0xee6ed178,
    0x06f067aa, 0x72176fba, 0x0a637dc5, 0xa2c898a6, 0x113f9804, 0xbef90dae, 0x1b710b35, 0x131c471b,
    0x28db77f5, 0x23047d84, 0x32caab7b, 0x40c72493, 0x3c9ebe0a, 0x15c9bebc, 0x431d67c4, 0x9c100d4c,
    0x4cc5d4be, 0xcb3e42b6, 0x597f299c, 0xfc657e2a, 0x5fcb6fab, 0x3ad6faec, 0x6c44198c, 0x4a475817
  ];
  var H512 = [0x6a09e667, 0xf3bcc908, 0xbb67ae85, 0x84caa73b, 0x3c6ef372, 0xfe94f82b, 0xa54ff53a, 0x5f1d36f1,
    0x510e527f, 0xade682d1, 0x9b05688c, 0x2b3e6c1f, 0x1f83d9ab, 0xfb41bd6b, 0x5be0cd19, 0x137e2179];
  var rh, rl;   // result of the 64-bit helpers below
  function rotr(h, l, n) {
    if (n < 32) { rh = (h >>> n) | (l << (32 - n)); rl = (l >>> n) | (h << (32 - n)); }
    else { n -= 32; rh = (l >>> n) | (h << (32 - n)); rl = (h >>> n) | (l << (32 - n)); }
  }
  function shr(h, l, n) { rh = h >>> n; rl = (l >>> n) | (h << (32 - n)); }
  function be32(b, o) { return (b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]) | 0; }

  function sha512(data) {
    var len = data.length, total = Math.ceil((len + 17) / 128) * 128, m = new Uint8Array(total), st = new Int32Array(H512);
    var wh = new Int32Array(80), wl = new Int32Array(80), off, i, j, sh, sl, th, tl, lo, hi;
    var ah, al, bh, bl, ch, cl, dh, dl, eh, el, fh, fl, gh, gl, hh, hl, s1h, s1l, s0h, s0l, chh, chl, mjh, mjl, t1h, t1l;
    m.set(data);
    m[len] = 0x80;
    hi = Math.floor(len / 0x20000000); lo = (len * 8) >>> 0;
    m[total - 8] = hi >>> 24; m[total - 7] = hi >>> 16 & 255; m[total - 6] = hi >>> 8 & 255; m[total - 5] = hi & 255;
    m[total - 4] = lo >>> 24; m[total - 3] = lo >>> 16 & 255; m[total - 2] = lo >>> 8 & 255; m[total - 1] = lo & 255;
    for (off = 0; off < total; off += 128) {
      for (i = 0; i < 16; i++) { wh[i] = be32(m, off + 8 * i); wl[i] = be32(m, off + 8 * i + 4); }
      for (i = 16; i < 80; i++) {
        rotr(wh[i - 15], wl[i - 15], 1); sh = rh; sl = rl;
        rotr(wh[i - 15], wl[i - 15], 8); sh ^= rh; sl ^= rl;
        shr(wh[i - 15], wl[i - 15], 7); sh ^= rh; sl ^= rl;
        rotr(wh[i - 2], wl[i - 2], 19); th = rh; tl = rl;
        rotr(wh[i - 2], wl[i - 2], 61); th ^= rh; tl ^= rl;
        shr(wh[i - 2], wl[i - 2], 6); th ^= rh; tl ^= rl;
        lo = (wl[i - 16] >>> 0) + (sl >>> 0) + (wl[i - 7] >>> 0) + (tl >>> 0);
        wh[i] = (wh[i - 16] + sh + wh[i - 7] + th + Math.floor(lo / 4294967296)) | 0;
        wl[i] = lo | 0;
      }
      ah = st[0]; al = st[1]; bh = st[2]; bl = st[3]; ch = st[4]; cl = st[5]; dh = st[6]; dl = st[7];
      eh = st[8]; el = st[9]; fh = st[10]; fl = st[11]; gh = st[12]; gl = st[13]; hh = st[14]; hl = st[15];
      for (i = 0; i < 80; i++) {
        rotr(eh, el, 14); s1h = rh; s1l = rl;
        rotr(eh, el, 18); s1h ^= rh; s1l ^= rl;
        rotr(eh, el, 41); s1h ^= rh; s1l ^= rl;
        chh = (eh & fh) ^ (~eh & gh); chl = (el & fl) ^ (~el & gl);
        lo = (hl >>> 0) + (s1l >>> 0) + (chl >>> 0) + (K512[2 * i + 1] >>> 0) + (wl[i] >>> 0);
        t1h = (hh + s1h + chh + K512[2 * i] + wh[i] + Math.floor(lo / 4294967296)) | 0; t1l = lo | 0;
        rotr(ah, al, 28); s0h = rh; s0l = rl;
        rotr(ah, al, 34); s0h ^= rh; s0l ^= rl;
        rotr(ah, al, 39); s0h ^= rh; s0l ^= rl;
        mjh = (ah & bh) ^ (ah & ch) ^ (bh & ch); mjl = (al & bl) ^ (al & cl) ^ (bl & cl);
        hh = gh; hl = gl; gh = fh; gl = fl; fh = eh; fl = el;
        lo = (dl >>> 0) + (t1l >>> 0);
        eh = (dh + t1h + Math.floor(lo / 4294967296)) | 0; el = lo | 0;
        dh = ch; dl = cl; ch = bh; cl = bl; bh = ah; bl = al;
        lo = (t1l >>> 0) + (s0l >>> 0) + (mjl >>> 0);
        ah = (t1h + s0h + mjh + Math.floor(lo / 4294967296)) | 0; al = lo | 0;
      }
      j = [ah, al, bh, bl, ch, cl, dh, dl, eh, el, fh, fl, gh, gl, hh, hl];
      for (i = 0; i < 16; i += 2) {
        lo = (st[i + 1] >>> 0) + (j[i + 1] >>> 0);
        st[i] = (st[i] + j[i] + Math.floor(lo / 4294967296)) | 0; st[i + 1] = lo | 0;
      }
    }
    var out = new Uint8Array(64);
    for (i = 0; i < 16; i++) { out[4 * i] = st[i] >>> 24; out[4 * i + 1] = st[i] >>> 16 & 255; out[4 * i + 2] = st[i] >>> 8 & 255; out[4 * i + 3] = st[i] & 255; }
    return out;
  }

  // ---------- field arithmetic mod 2^255 - 19 (TweetNaCl style, as in sealed.js) and Elligator 2 ----------

  function gf(v) { var r = new Float64Array(16); if (v) r.set(v); return r; }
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
  function unpack(n) {
    var o = gf(), i;
    for (i = 0; i < 16; i++) o[i] = n[2 * i] + (n[2 * i + 1] << 8);
    o[15] &= 0x7fff;
    return o;
  }
  function pack(n) {
    var t = gf(n), m = gf(), out = new Uint8Array(32), i, j, b;
    carry(t); carry(t); carry(t);
    for (j = 0; j < 2; j++) {
      m[0] = t[0] - 0xffed;
      for (i = 1; i < 15; i++) { m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1); m[i - 1] &= 0xffff; }
      m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
      b = (m[15] >> 16) & 1;
      m[14] &= 0xffff;
      swap(t, m, 1 - b);
    }
    for (i = 0; i < 16; i++) { out[2 * i] = t[i] & 255; out[2 * i + 1] = t[i] >> 8; }
    return out;
  }
  // x^(2^255 - 21) = 1/x when skip is [2, 4] and the loop starts at 253; x^(2^254 - 10) (Legendre) for [0, 3] from 252.
  function pow(x, top, skipA, skipB) {
    var c = gf(x), i;
    for (i = top; i >= 0; i--) { mul(c, c, c); if (i !== skipA && i !== skipB) mul(c, c, x); }
    return c;
  }

  // RFC 9380 section 6.7.1 (Z = 2), the same map as the CPace draft's appendix A.5. Twin of Curve25519.Elligator2.
  function elligator2(r32) {
    var one = gf([1]), A = gf([0x6d06, 7]), zero = gf(), r = unpack(r32), d = gf(), v = gf(), s = gf(), g = gf(), w = gf(), e, minus, diff = 0, i, notSquare;
    mul(d, r, r); add(d, d, d); add(d, d, one);              // 1 + 2 r^2, never 0
    mul(v, A, pow(d, 253, 2, 4)); sub(v, zero, v); mul(v, v, one);
    mul(s, v, v); mul(w, A, v); add(s, s, w); add(s, s, one); mul(g, s, v);
    e = pack(pow(g, 252, 0, 3));
    w = gf(); sub(w, zero, one); mul(w, w, one); minus = pack(w);
    for (i = 0; i < 32; i++) diff |= e[i] ^ minus[i];
    notSquare = ((diff - 1) >> 8) & 1;
    w = gf(); sub(w, zero, v); sub(w, w, A); mul(w, w, one);
    swap(v, w, notSquare);
    return pack(v);
  }

  // ---------- CPace (draft-irtf-cfrg-cpace-21), initiator-responder ----------

  function ascii(s) { var b = new Uint8Array(s.length), i; for (i = 0; i < s.length; i++) b[i] = s.charCodeAt(i) & 255; return b; }
  function concat(list) {
    var n = 0, i, o, at = 0;
    for (i = 0; i < list.length; i++) n += list[i].length;
    o = new Uint8Array(n);
    for (i = 0; i < list.length; i++) { o.set(list[i], at); at += list[i].length; }
    return o;
  }
  function prependLen(data) {
    var len = [], n = data.length;
    do { len.push(n < 128 ? n : (n & 0x7f) | 0x80); n = Math.floor(n / 128); } while (n !== 0);
    return concat([new Uint8Array(len), data]);
  }
  function lvCat() {
    var parts = [], i;
    for (i = 0; i < arguments.length; i++) parts.push(prependLen(arguments[i]));
    return concat(parts);
  }
  var DSI = ascii('CPace255'), DSI_ISK = ascii('CPace255_ISK');
  function generatorString(prs, ci, sid) {
    var pad = Math.max(0, 128 - 1 - prependLen(prs).length - prependLen(DSI).length);
    return lvCat(DSI, prs, new Uint8Array(pad), ci, sid);
  }
  function generator(prs, ci, sid) {
    var u = sha512(generatorString(prs, ci, sid)).subarray(0, 32);
    u = new Uint8Array(u); u[31] &= 0x7f;
    return elligator2(u);
  }
  function secretPoint(scalar, peer) {
    var k, any = 0, i;
    if (!(peer instanceof Uint8Array) || peer.length !== 32) return null;
    k = S._x25519(scalar, peer);
    for (i = 0; i < 32; i++) any |= k[i];
    return any === 0 ? null : k;
  }
  function isk(sid, k, ya, ada, yb, adb) { return sha512(concat([lvCat(DSI_ISK, sid, k), lvCat(ya, ada), lvCat(yb, adb)])); }

  // ---------- the typed code ----------

  var GUEST = ascii('dd2 guest'), HOST = ascii('dd2 host');
  function normalise(text) {
    var out = '', i, c;
    if (typeof text !== 'string' || text.length > 40) return null;
    for (i = 0; i < text.length; i++) {
      c = text.charAt(i);
      if (c === ' ' || c === '-' || c === '\t') continue;
      c = c.toUpperCase();
      if (c.length !== 1 || ALPHABET.indexOf(c) < 0 || out.length === LENGTH) return null;
      out += c;
    }
    return out.length === LENGTH ? out : null;
  }
  function display(code) { return typeof code === 'string' && code.length === LENGTH ? code.substring(0, HALF) + '-' + code.substring(HALF) : code; }
  // '#c=K7MP3QXD' (other '&'-separated parts ignored) -> 'K7MP3QXD' or null.
  function fromFragment(hash) {
    var parts, i, found = null;
    if (typeof hash !== 'string') return null;
    parts = (hash.charAt(0) === '#' ? hash.substring(1) : hash).split('&');
    for (i = 0; i < parts.length; i++) {
      if (parts[i].substring(0, 2) !== 'c=') continue;
      if (found !== null) return null;
      found = normalise(decodeURIComponent(parts[i].substring(2)));
      if (found === null) return null;
    }
    return found;
  }
  function channelId(room) { return lvCat(ascii('dd2-typed-code-v1'), ascii(room)); }
  function channelKey(i) { return sha512(lvCat(ascii('dd2-typed-code-key'), i)).subarray(0, 32); }
  function b64(text, n) { var b = typeof text === 'string' ? S.b64uDecode(text) : null; return b !== null && b.length === n ? b : null; }
  function parse(text) { try { return JSON.parse(text); } catch (e) { return null; } }

  // The guest's end of one run: start(hello) -> Ya message; finish(answer) -> {confirm, key} or null (wrong code).
  function guestRun(code, room, scalar) {
    var prs = ascii(normalise(code) || ''), ci = channelId(room), y = scalar || S.randomBytes(32), sid = null, ya = null;
    return {
      start: function (hello) {
        var m = parse(hello);
        sid = m && m.type === 'code' && m.v === 1 ? b64(m.sid, 16) : null;
        if (sid === null) return null;
        ya = S._x25519(y, generator(prs, ci, sid));
        return JSON.stringify({ type: 'ya', ya: S.b64uEncode(ya) });
      },
      finish: function (answer) {
        var m = parse(answer), yb, k, ch, r, link;
        yb = m && m.type === 'yb' && ya !== null && typeof m.box === 'string' ? b64(m.yb, 32) : null;
        k = yb === null ? null : secretPoint(y, yb);
        if (k === null) return null;
        ch = S.channel(channelKey(isk(sid, k, ya, GUEST, yb, HOST)), true);
        r = ch.open(m.box);
        link = r.ok ? parse(r.text) : null;
        link = link && typeof link.k === 'string' && link.k.length === 43 ? b64(link.k, 32) : null;
        if (link === null) return null;
        return { confirm: ch.seal('{"type":"ok"}'), key: link, keyText: S.b64uEncode(link) };
      }
    };
  }

  // The game's end, for tests (the game itself is C#): hello(); answer(ya message, link key text); confirm(frame).
  function hostRun(code, room, scalar, sid) {
    var prs = ascii(code), ci = channelId(room), y = scalar || S.randomBytes(32), ch = null;
    sid = sid || S.randomBytes(16);
    return {
      hello: function () { return JSON.stringify({ type: 'code', v: 1, sid: S.b64uEncode(sid) }); },
      answer: function (first, linkText) {
        var m = parse(first), ya = m && m.type === 'ya' ? b64(m.ya, 32) : null, g, yb, k;
        if (ya === null || ch !== null) return null;
        g = generator(prs, ci, sid); yb = S._x25519(y, g); k = secretPoint(y, ya);
        if (k === null) return null;
        ch = S.channel(channelKey(isk(sid, k, ya, GUEST, yb, HOST)), false);
        return JSON.stringify({ type: 'yb', yb: S.b64uEncode(yb), box: ch.seal(JSON.stringify({ k: linkText })) });
      },
      confirm: function (frame) { var r = ch === null ? null : ch.open(frame); return !!(r && r.ok && r.text === '{"type":"ok"}'); }
    };
  }

  var messages = {
    format: 'A code has 8 letters and digits, like K7MP-3QXD.',
    nogame: 'No game has that code. Check it, or ask the host for a new one.',
    wrong: 'That code did not work. Check it and try again.',
    expired: 'That code has run out. Ask the host for a new one.',
    used: 'That code was tried too often. Ask the host for a new one.',
    slow: 'That took too long. Try again.',
    full: 'The game is full right now. Try again in a moment.',
    network: 'Could not reach the game. Check the internet connection and try again.'
  };
  var CLOSE = { 4401: 'wrong', 4404: 'expired', 4429: 'used', 4408: 'slow', 4503: 'full' };

  // Runs the code over the relay from a page at /g/<room>/ and calls done(error, key) once.
  // key: Uint8Array(32), the normal link key (store it as the page stores a key from '#k='). error: a key of messages.
  // opts (tests): {room, url} to talk to another address; {timeoutMs}; {open: function (url) -> WebSocket}.
  function join(code, done, opts) {
    var c = normalise(code), room, url, ws, run, key = null, over = false, timer, loc = typeof location !== 'undefined' ? location : null;
    opts = opts || {};
    function end(err, k) {
      if (over) return;
      over = true;
      clearTimeout(timer);
      try { if (ws && ws.readyState < 2) ws.close(1000); } catch (e) { }
      done(err, k);
    }
    if (c === null) { done('format', null); return; }
    room = opts.room || (loc && /^\/g\/([a-z2-7]{16})\//.exec(loc.pathname) || [])[1];
    if (!room) { done('network', null); return; }
    url = opts.url || ((loc.protocol === 'https:' ? 'wss://' : 'ws://') + loc.host + '/g/' + room + '/ws');
    run = guestRun(c, room);
    timer = setTimeout(function () { end('slow', null); }, opts.timeoutMs || 30000);
    try { ws = opts.open ? opts.open(url + '?code=' + c.substring(0, HALF)) : new WebSocket(url + '?code=' + c.substring(0, HALF)); } catch (e) { end('network', null); return; }
    var step = 0;
    ws.onmessage = function (ev) {
      var out;
      if (over || typeof ev.data !== 'string') return;
      if (ev.data.charAt(0) === '~') { ws.send(ev.data); return; }   // the relay's "keeping up?" check
      if (step === 0) {
        out = run.start(ev.data);
        if (out === null) { end('network', null); return; }
        step = 1;
        ws.send(out);
      } else if (step === 1) {
        out = run.finish(ev.data);
        if (out === null) { end('wrong', null); return; }
        step = 2;
        key = out.key;
        ws.send(out.confirm);
        timer = setTimeout(function () { end(null, key); }, 3000);   // normally the game closes first
      }
    };
    ws.onclose = function (ev) { end(key !== null ? null : (CLOSE[ev.code] || 'network'), key); };
    ws.onerror = function () { };
  }

  return {
    normalise: normalise,
    display: display,
    fromFragment: fromFragment,
    join: join,
    messages: messages,
    alphabet: ALPHABET,
    // building blocks, exposed for the vector tests
    guestRun: guestRun,
    hostRun: hostRun,
    sha512: sha512,
    elligator2: elligator2,
    generatorString: generatorString,
    generator: generator,
    secretPoint: secretPoint,
    isk: isk,
    prependLen: prependLen,
    lvCat: lvCat,
    channelId: channelId
  };
})();
