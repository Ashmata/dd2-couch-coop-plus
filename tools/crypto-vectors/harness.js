// Test harness for src/Plugin/Web/page-parts/sealed.js. Runs inside a browser page (see run_js.py), or any
// JavaScript engine that has Dd2Sealed loaded. Not shipped. dd2RunVectors returns a plain report object.
function dd2RunVectors(vectors, csGenerated) {
  var S = Dd2Sealed, results = [], counts = {};
  var hex = function (b) { var s = ''; for (var i = 0; i < b.length; i++) s += (b[i] < 16 ? '0' : '') + b[i].toString(16); return s; };
  var unhex = function (h) { var b = new Uint8Array(h.length / 2); for (var i = 0; i < b.length; i++) b[i] = parseInt(h.substr(2 * i, 2), 16); return b; };
  var check = function (group, ok, detail) {
    counts[group] = counts[group] || { pass: 0, fail: 0 };
    counts[group][ok ? 'pass' : 'fail']++;
    if (!ok) results.push(group + ': ' + detail);
  };
  var flip = function (frame, byteIndex) {       // flip one bit of the decoded frame, re-encode
    var w = S.b64uDecode(frame); w[byteIndex] ^= 0x04; return S.b64uEncode(w);
  };
  var err = function (ch, frame) { var r = ch.open(frame); return r.ok ? 'ok' : r.error; };

  // ---- shared vectors ----
  vectors.hsalsa20.forEach(function (v, i) {
    check('hsalsa20', hex(S._hsalsa20(unhex(v.key), unhex(v.input), 0)) === v.out, '#' + i);
  });
  vectors.poly1305.forEach(function (v) {
    var m = unhex(v.msg);
    check('poly1305', hex(S._poly1305(unhex(v.key), m, 0, m.length)) === v.tag, v.name);
  });
  vectors.sha256.forEach(function (v, i) {
    check('sha256', hex(S.sha256(unhex(v.msg))) === v.hash, '#' + i);
  });
  vectors.keyId.forEach(function (v, i) {
    var key = unhex(v.key);
    check('keyId', S.keyId(key) === v.keyId, '#' + i);
    var parsed = S.keyFromFragment('#k=' + v.k);
    check('keyId', parsed !== null && hex(parsed) === v.key, 'fragment #' + i);
  });
  vectors.base64url.forEach(function (v, i) {
    var d = S.b64uDecode(v.text);
    check('base64url', S.b64uEncode(unhex(v.hex)) === v.text && d !== null && hex(d) === v.hex, '#' + i);
  });
  var boxCheck = function (group, list) {
    list.forEach(function (v, i) {
      var key = unhex(v.key), nonce = unhex(v.nonce), msg = unhex(v.msg), box = unhex(v.box);
      check(group, hex(S.secretbox(msg, nonce, key)) === v.box, 'seal ' + (v.name || i));
      var opened = S.secretboxOpen(box, nonce, key);
      check(group, opened !== null && hex(opened) === v.msg, 'open ' + (v.name || i));
    });
  };
  var channelCheck = function (group, list) {
    list.forEach(function (c, i) {
      var ch = S.channel(unhex(c.key), c.sender !== 'client');      // we are the receiving end
      var ok = true, why = '';
      c.frames.forEach(function (f, j) {
        var r = ch.open(f);
        if (!(r.ok && r.text === c.texts[j])) { ok = false; why = why || ('frame ' + j + ' ' + (r.error || 'text differs')); }
      });
      check(group, ok, 'conversation ' + i + ' ' + why);
    });
  };
  boxCheck('secretbox vectors', vectors.secretbox);
  channelCheck('channel vectors', vectors.channels);

  // ---- boxes and conversations made by the C# side ----
  if (csGenerated) {
    boxCheck('C# -> JS boxes', csGenerated.secretbox);
    channelCheck('C# -> JS channels', csGenerated.channels);
  } else {
    check('C# -> JS boxes', false, 'generated/cs-generated.json missing: run the C# tests first');
  }

  // ---- negative: secretbox ----
  (function () {
    var key = S.randomBytes(32), nonce = S.randomBytes(24), msg = S.randomBytes(100), box = S.secretbox(msg, nonce, key), i, t;
    check('negative secretbox', hex(S.secretboxOpen(box, nonce, key)) === hex(msg), 'round trip');
    t = new Uint8Array(key); t[5] ^= 1; check('negative secretbox', S.secretboxOpen(box, nonce, t) === null, 'wrong key');
    t = new Uint8Array(nonce); t[23] ^= 0x80; check('negative secretbox', S.secretboxOpen(box, t, key) === null, 'wrong nonce');
    var all = true;
    for (i = 0; i < box.length; i++) { t = new Uint8Array(box); t[i] ^= 1 << (i % 8); if (S.secretboxOpen(t, nonce, key) !== null) all = false; }
    check('negative secretbox', all, 'a flipped bit in every tag and ciphertext byte is rejected');
    check('negative secretbox', S.secretboxOpen(box.subarray(0, box.length - 1), nonce, key) === null, 'truncated');
    check('negative secretbox', S.secretboxOpen(box.subarray(0, 15), nonce, key) === null, 'shorter than a tag');
    check('negative secretbox', S.secretboxOpen(new Uint8Array(0), nonce, key) === null, 'empty');
    check('negative secretbox', S.secretboxOpen(box, nonce.subarray(0, 23), key) === null && S.secretboxOpen(box, nonce, key.subarray(0, 31)) === null, 'bad lengths');
  })();

  // ---- negative: channel ----
  (function () {
    var key = S.randomBytes(32), g = 'negative channel';
    var pair = function () { return { c: S.channel(key, true), s: S.channel(key, false) }; };
    var p = pair(), f0 = p.c.seal('zero'), f1 = p.c.seal('one'), f2 = p.c.seal('two'), r;

    check(g, err(S.channel(S.randomBytes(32), false), f0) === 'auth', 'wrong key');
    check(g, err(p.s, flip(f0, 24)) === 'auth', 'flipped bit in tag');
    check(g, err(p.s, flip(f0, 41)) === 'auth', 'flipped bit in ciphertext');
    check(g, err(p.s, flip(f0, 3)) === 'auth', 'flipped bit in nonce (connection id)');
    check(g, err(p.s, flip(f0, 15)) === 'counter', 'flipped bit in nonce (counter)');
    check(g, err(p.s, flip(f0, 16)) === 'direction', 'flipped bit in nonce (direction)');
    check(g, err(p.s, flip(f0, 20)) === 'nonce', 'flipped bit in nonce (reserved)');
    check(g, err(p.s, S.b64uEncode(S.b64uDecode(f0).subarray(0, 43))) === 'auth', 'truncated ciphertext');
    check(g, err(p.s, f0.substring(0, 40)) === 'short', 'truncated below nonce+tag');
    check(g, err(p.s, '') === 'short', 'empty frame');
    check(g, err(p.s, f0 + '=') === 'base64' && err(p.s, f0.replace(/.$/, '+')) === 'base64' && err(p.s, f0.substring(0, 20) + ' ' + f0.substring(21)) === 'base64'
      && err(p.s, '{"t":"join"}') === 'base64' && err(p.s, null) === 'base64' && err(p.s, f0 + 'AA') === 'base64', 'not base64url');
    check(g, err(p.s, f1) === 'counter', 'skipped counter (frame 1 before frame 0)');
    r = p.s.open(f0);
    check(g, r.ok && r.text === 'zero' && p.s.peerId() === p.c.localId(), 'still opens frame 0 after all those rejections');
    check(g, err(p.s, f0) === 'counter', 'replayed frame');
    check(g, err(p.s, f2) === 'counter', 'skipped counter (gap)');
    check(g, err(p.s, f1) === 'ok' && err(p.s, f2) === 'ok', 'frames 1 and 2 in order');
    check(g, err(p.s, f1) === 'counter', 'old frame after newer ones');
    check(g, err(p.c, f0) === 'direction', 'reflected back to its sender');
    check(g, err(p.s, p.s.seal('hi')) === 'direction', 'server frame offered to the server');

    var other = S.channel(key, true); other.seal('a'); other.seal('b'); other.seal('c');
    check(g, err(p.s, other.seal('d')) === 'connection', 'right counter from a different connection');

    // valid tag, wrong direction byte and non-zero reserved bytes (built by hand)
    var hand = function (dir, reserved) {
      var n = new Uint8Array(24); n.set(S.randomBytes(8)); n[16] = dir; n[23] = reserved;
      var w = new Uint8Array(24 + 16 + 2); w.set(n); w.set(S.secretbox(S.utf8Encode('hi'), n, key), 24);
      return S.b64uEncode(w);
    };
    check(g, err(S.channel(key, false), hand(2, 0)) === 'direction' && err(S.channel(key, false), hand(3, 0)) === 'direction'
      && err(S.channel(key, false), hand(0, 0)) === 'direction', 'authentic frame, wrong direction byte');
    check(g, err(S.channel(key, false), hand(1, 9)) === 'nonce', 'authentic frame, reserved bytes not zero');
    check(g, err(S.channel(key, false), hand(1, 0)) === 'ok', 'hand-built frame with correct nonce opens');

    // sizes
    var q = pair(), big = new Array(8 * 1024 + 1).join('x'), threw = false;
    check(g, err(q.s, q.c.seal(big)) === 'ok', 'client may send exactly 8 KB');
    try { q.c.seal(big + 'x'); } catch (e) { threw = e.message === 'oversize'; }
    check(g, threw, 'client refuses to seal 8 KB + 1');
    var loose = S.channel(key, true, { maxSend: 100000 });
    check(g, err(S.channel(key, false), loose.seal(big + 'x')) === 'oversize', 'server rejects 8 KB + 1');
    var s256 = new Array(256 * 1024 + 1).join('y');
    check(g, err(q.c, q.s.seal(s256)) === 'ok', 'server may send exactly 256 KB');
    threw = false; try { q.s.seal(s256 + 'y'); } catch (e2) { threw = true; }
    check(g, threw, 'server refuses to seal 256 KB + 1');
    var tiny = S.channel(key, false, { maxReceive: 4 });
    check(g, err(tiny, S.channel(key, true).seal('12345')) === 'oversize' && err(tiny, S.channel(key, true).seal('1234')) === 'ok', 'configurable limit');

    // authentic but not UTF-8
    var n2 = new Uint8Array(24); n2[16] = 1;
    var w2 = new Uint8Array(24 + 16 + 2); w2.set(n2); w2.set(S.secretbox(new Uint8Array([0xc3, 0x28]), n2, key), 24);
    check(g, err(S.channel(key, false), S.b64uEncode(w2)) === 'utf8', 'authentic frame that is not UTF-8');
  })();

  // ---- key parsing, UTF-8 fallback, environment ----
  (function () {
    var g = 'keys and text', k = S.randomBytes(32), t = S.b64uEncode(k);
    check(g, t.length === 43 && hex(S.keyFromFragment('#k=' + t)) === hex(k), 'fragment round trip');
    check(g, hex(S.keyFromFragment('#x=1&k=' + t)) === hex(k) && hex(S.keyFromFragment('k=' + t)) === hex(k), 'fragment with other parts / no hash sign');
    check(g, S.keyFromFragment('') === null && S.keyFromFragment('#') === null && S.keyFromFragment('#k=') === null && S.keyFromFragment(undefined) === null
      && S.keyFromFragment('#k=' + t.substring(0, 42)) === null && S.keyFromFragment('#k=' + t + 'A') === null && S.keyFromFragment('#k=' + t + '=') === null
      && S.keyFromFragment('#k=' + t.substring(0, 42) + '*') === null && S.keyFromFragment('#K=' + t) === null
      && S.keyFromFragment('#k=' + t + '&k=' + t) === null && S.keyFromFragment('#k=' + S.b64uEncode(S.randomBytes(31))) === null, 'bad fragments rejected');
    // 43 characters whose last character carries stray bits: not canonical
    check(g, S.keyFromFragment('#k=' + t.substring(0, 42) + 'B') === null || (S.b64uDecode(t.substring(0, 42) + 'B') !== null), 'non-canonical last character');
    check(g, S.keyId(k).length === 11, 'key id is 11 characters');
    var a = S.randomBytes(64), b = S.randomBytes(64), same = true, i;
    for (i = 0; i < 64; i++) if (a[i] !== b[i]) same = false;
    check(g, !same && S.randomBytes(70000).length === 70000, 'randomBytes');
    var samples = ['', 'plain', 'na\u00efve \u00df \u20ac', '\u6f22\u5b57', '\ud83d\udd25\ud83d\udc80', '\u0000\u007f\u0080\u07ff\u0800\uffff', 'lone \ud800 surrogate', '\ufeffbom'];
    samples.forEach(function (s, j) {
      var fast = S.utf8Encode(s), slow = S._utf8EncodeSlow(s);
      check(g, hex(fast) === hex(slow) && S._utf8DecodeSlow(fast) === S.utf8Decode(fast), 'utf-8 fallback matches built-in #' + j);
    });
    [[0xff], [0xc0, 0x80], [0xe0, 0x80, 0x80], [0xed, 0xa0, 0x80], [0xf4, 0x90, 0x80, 0x80], [0xe2, 0x82], [0x80], [0xf8, 0x88, 0x80, 0x80, 0x80]].forEach(function (bad, j) {
      var u = new Uint8Array(bad);
      check(g, S._utf8DecodeSlow(u) === null && S.utf8Decode(u) === null, 'malformed utf-8 rejected #' + j);
    });
  })();

  // ---- things for the C# side to open ----
  var generated = { by: 'js', secretbox: [], channels: [] };
  (function () {
    var lens = [0, 1, 15, 16, 17, 31, 32, 33, 63, 64, 65, 1000, 8000], i, key, nonce, msg;
    while (lens.length < 220) lens.push(S.randomBytes(2)[0] * 256 % 2048 + S.randomBytes(1)[0]);
    for (i = 0; i < lens.length; i++) {
      key = S.randomBytes(32); nonce = S.randomBytes(24); msg = S.randomBytes(lens[i]);
      generated.secretbox.push({ key: hex(key), nonce: hex(nonce), msg: hex(msg), box: hex(S.secretbox(msg, nonce, key)) });
    }
    var texts = ['', 'a', '{"type":"hello","token":"","name":"Quinn"}', 'na\u00efve \u20ac \u6f22\u5b57 \ud83d\udd25', new Array(8001).join('k')];
    for (i = 0; i < 30; i++) texts.push(hex(S.randomBytes(S.randomBytes(1)[0])) + ' \u00e9 ' + i);
    [['client', true, texts], ['server', false, texts.concat([new Array(60001).join('s')])]].forEach(function (d) {
      var k = S.randomBytes(32), ch = S.channel(k, d[1]);
      generated.channels.push({ key: hex(k), sender: d[0], texts: d[2], frames: d[2].map(function (t) { return ch.seal(t); }) });
    });
  })();

  var pass = 0, fail = 0;
  Object.keys(counts).forEach(function (k) { pass += counts[k].pass; fail += counts[k].fail; });
  return {
    pass: pass, fail: fail, groups: counts, failures: results, generated: generated,
    env: { isSecureContext: typeof isSecureContext === 'undefined' ? null : isSecureContext,
           hasSubtle: typeof crypto !== 'undefined' && !!crypto.subtle, userAgent: typeof navigator === 'undefined' ? '' : navigator.userAgent,
           url: typeof location === 'undefined' ? '' : String(location.href).substring(0, 40) }
  };
}

// Median milliseconds to seal and to open one JSON-ish text message of each size.
function dd2Timing(sizes, rounds) {
  var S = Dd2Sealed, key = S.randomBytes(32), out = [];
  var med = function (a) { a.sort(function (x, y) { return x - y; }); return Math.round(a[a.length >> 1] * 1000) / 1000; };
  sizes.forEach(function (n) {
    var text = '', i, c = S.channel(key, true, { maxSend: 1 << 20 }), s = S.channel(key, false, { maxReceive: 1 << 20 }), seal = [], open = [], t0, t1, f, r;
    while (text.length < n) text += '{"id":' + text.length + ',"name":"Hero","hp":[12,34],"ok":true},';
    text = text.substring(0, n);
    for (i = 0; i < rounds + 20; i++) {
      t0 = performance.now(); f = c.seal(text); t1 = performance.now(); r = s.open(f);
      if (!r.ok || r.text !== text) throw new Error('timing round trip failed');
      if (i >= 20) { seal.push(t1 - t0); open.push(performance.now() - t1); }   // first 20 are warm-up
    }
    out.push({ bytes: n, sealMs: med(seal), openMs: med(open), sealMaxMs: Math.round(Math.max.apply(null, seal) * 100) / 100, openMaxMs: Math.round(Math.max.apply(null, open) * 100) / 100 });
  });
  return out;
}
