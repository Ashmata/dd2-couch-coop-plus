// Test harness for src/Plugin/Web/page-parts/typedcode.js (Dd2Code). Runs inside the browser page of run_js.py, after
// sealed.js and typedcode.js. Not shipped. dd2RunCPace returns a plain report like dd2RunVectors.
function dd2RunCPace(vectors, csGenerated) {
  var C = Dd2Code, S = Dd2Sealed, results = [], counts = {};
  var hex = function (b) { var s = ''; for (var i = 0; i < b.length; i++) s += (b[i] < 16 ? '0' : '') + b[i].toString(16); return s; };
  var unhex = function (h) { var b = new Uint8Array(h.length / 2); for (var i = 0; i < b.length; i++) b[i] = parseInt(h.substr(2 * i, 2), 16); return b; };
  var ascii = function (s) { var b = new Uint8Array(s.length); for (var i = 0; i < s.length; i++) b[i] = s.charCodeAt(i); return b; };
  var check = function (group, ok, detail) {
    counts[group] = counts[group] || { pass: 0, fail: 0 };
    counts[group][ok ? 'pass' : 'fail']++;
    if (!ok) results.push(group + ': ' + detail);
  };
  var cat = function (a, b) { var o = new Uint8Array(a.length + b.length); o.set(a); o.set(b, a.length); return o; };

  // ---- official vectors ----
  vectors.sha512.forEach(function (v, i) { check('sha512', hex(C.sha512(unhex(v.msg))) === v.hash, '#' + i); });
  vectors.elligator2.forEach(function (v, i) { check('elligator2 (RFC 9380)', hex(C.elligator2(unhex(v.u))) === v.x, '#' + i); });
  (function () {
    var s = vectors.strings, r127 = new Uint8Array(127), r128 = new Uint8Array(128), i;
    for (i = 0; i < 128; i++) { if (i < 127) r127[i] = i; r128[i] = i; }
    check('cpace strings', hex(C.prependLen(new Uint8Array(0))) === s.empty && hex(C.prependLen(ascii('1234'))) === s['1234'], 'prepend_len short');
    check('cpace strings', hex(C.prependLen(r127)) === s.range127 && hex(C.prependLen(r128)) === s.range128, 'prepend_len 127/128');
    check('cpace strings', hex(C.lvCat(ascii('1234'), ascii('5'), new Uint8Array(0), ascii('678'))) === s.lvcat, 'lv_cat');
    check('cpace strings', hex(cat(C.lvCat(ascii('123'), ascii('PartyA')), C.lvCat(ascii('234'), ascii('PartyB')))) === s.transcript1, 'transcript_ir 1');
    check('cpace strings', hex(cat(C.lvCat(ascii('3456'), ascii('PartyA')), C.lvCat(ascii('2345'), ascii('PartyB')))) === s.transcript2, 'transcript_ir 2');
  })();
  (function () {
    var c = vectors.cpace, prs = unhex(c.prs), ci = unhex(c.ci), sid = unhex(c.sid), g = 'cpace B.1';
    check(g, hex(C.generatorString(prs, ci, sid)) === c.generatorString, 'generator string');
    check(g, hex(C.sha512(C.generatorString(prs, ci, sid)).subarray(0, 32)) === c.hash, 'hash');
    var gen = C.generator(prs, ci, sid);
    check(g, hex(gen) === c.g, 'generator');
    check(g, hex(S._x25519(unhex(c.ya), gen)) === c.Ya && hex(S._x25519(unhex(c.yb), gen)) === c.Yb, 'Ya and Yb');
    check(g, hex(C.secretPoint(unhex(c.ya), unhex(c.Yb))) === c.K && hex(C.secretPoint(unhex(c.yb), unhex(c.Ya))) === c.K, 'K');
    check(g, hex(C.isk(sid, unhex(c.K), unhex(c.Ya), unhex(c.ada), unhex(c.Yb), unhex(c.adb))) === c.iskIr, 'ISK');
  })();
  (function () {
    var s = unhex(vectors.lowOrder.s);
    vectors.lowOrder.points.forEach(function (p, i) {
      check('cpace low-order points', hex(S._x25519(s, unhex(p.u))) === p.q && (C.secretPoint(s, unhex(p.u)) === null) === p.abort, 'u' + i);
    });
  })();

  // ---- the typed code ----
  (function () {
    var g = 'typed code';
    check(g, C.normalise('k7mp-3qxd') === 'K7MP3QXD' && C.normalise(' K7MP 3QXD ') === 'K7MP3QXD', 'forgiving');
    check(g, C.normalise('K7MP3QX') === null && C.normalise('K7MP3QXDD') === null && C.normalise('K7MP3QX0') === null && C.normalise('K7MP3QXO') === null
      && C.normalise('K7MP3QX1') === null && C.normalise('K7MP3QXI') === null && C.normalise(null) === null && C.normalise('K7MP3QXé') === null, 'strict');
    check(g, C.display('K7MP3QXD') === 'K7MP-3QXD', 'display');
    check(g, C.fromFragment('#c=K7MP3QXD') === 'K7MP3QXD' && C.fromFragment('#x=1&c=k7mp-3qxd') === 'K7MP3QXD' && C.fromFragment('#k=abc') === null
      && C.fromFragment('#c=K7MP') === null && C.fromFragment('#c=K7MP3QXD&c=K7MP3QXD') === null && C.fromFragment(undefined) === null, 'fragment');
    var link = S.b64uEncode(S.randomBytes(32)), room = 'abcdefghijklmnop';
    var host = C.hostRun('K7MP3QXD', room), guest = C.guestRun('k7mp-3qxd', room);
    var answer = host.answer(guest.start(host.hello()), link), r = guest.finish(answer);
    check(g, r !== null && r.keyText === link && answer.indexOf(link) < 0 && host.confirm(r.confirm), 'right code hands over the link key');
    [['K7MP3QXE', room], ['K7MP3QXD', 'abcdefghijklmnoq']].forEach(function (w) {
      var h = C.hostRun('K7MP3QXD', room), x = C.guestRun(w[0], w[1]);
      check(g, x.finish(h.answer(x.start(h.hello()), link)) === null, 'wrong ' + (w[0] === 'K7MP3QXD' ? 'room' : 'code') + ' gets nothing');
    });
    var h2 = C.hostRun('K7MP3QXD', room);
    check(g, h2.answer(JSON.stringify({ type: 'ya', ya: S.b64uEncode(new Uint8Array(32)) }), link) === null, 'zero point refused');
  })();

  // ---- what the C# side made ----
  if (csGenerated) {
    csGenerated.elligator2.forEach(function (v, i) { check('C# -> JS elligator2', hex(C.elligator2(unhex(v.u))) === v.x, '#' + i); });
    csGenerated.runs.forEach(function (r, i) {
      var guest = C.guestRun(r.code, r.room, unhex(r.ya)), first = guest.start(r.hello), done = guest.finish(r.answer);
      var host = C.hostRun(r.code, r.room, unhex(r.yb), unhex(r.sid)), mine = host.answer(r.first, r.link);
      check('C# -> JS runs', first === r.first && done !== null && done.keyText === r.link && hex(C.generator(ascii(r.code), C.channelId(r.room), unhex(r.sid))) === r.g
        && host.hello() === r.hello && mine !== null && mine.substring(0, 70) === r.answer.substring(0, 70), '#' + i);
    });
  } else {
    check('C# -> JS runs', false, 'generated/cs-cpace.json missing: run the C# tests first');
  }

  // ---- for the C# side ----
  var generated = { by: 'js', elligator2: [], runs: [] }, i;
  for (i = 0; i < 40; i++) {
    var u = S.randomBytes(32);
    generated.elligator2.push({ u: hex(u), x: hex(C.elligator2(u)) });
  }
  for (i = 0; i < 12; i++) {
    var code = '', b = S.randomBytes(8), j, room = 'abcdefghijklmnop';
    for (j = 0; j < 8; j++) code += C.alphabet.charAt(b[j] & 31);
    var ya = S.randomBytes(32), yb = S.randomBytes(32), sid = S.randomBytes(16), link = S.b64uEncode(S.randomBytes(32));
    var host = C.hostRun(code, room, yb, sid), guest = C.guestRun(code, room, ya), hello = host.hello(), first = guest.start(hello), answer = host.answer(first, link);
    generated.runs.push({ code: code, room: room, ya: hex(ya), yb: hex(yb), sid: hex(sid), hello: hello, first: first, answer: answer, link: link });
  }

  // ---- speed: one whole run on each side ----
  var t0 = Date.now(), n = 0;
  while (Date.now() - t0 < 300 || n < 3) {
    var hh = C.hostRun('K7MP3QXD', 'abcdefghijklmnop'), gg = C.guestRun('K7MP3QXD', 'abcdefghijklmnop');
    gg.finish(hh.answer(gg.start(hh.hello()), S.b64uEncode(S.randomBytes(32)))); n++;
  }
  var pass = 0, fail = 0;
  Object.keys(counts).forEach(function (k) { pass += counts[k].pass; fail += counts[k].fail; });
  return { pass: pass, fail: fail, groups: counts, failures: results, generated: generated, runMs: (Date.now() - t0) / n };
}
