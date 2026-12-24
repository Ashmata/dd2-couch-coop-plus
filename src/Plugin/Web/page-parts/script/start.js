(() => {
  'use strict';
  const PING_EVERY = 5000, PONG_LIMIT = 10000, WAKE_LIMIT = 3000, CONNECT_LIMIT = 6000;
  const BACKOFF_MIN = 500, BACKOFF_MAX = 5000, ACT_WAIT = 3000, PASS_WINDOW = 3000, BOUNCE = 80, DONE_HOLD = 8000;
  // Where this game lives: '/' on the host's own PC, '/g/<room>/' on the relay (a new room every time the game starts).
  const AT = location.pathname.replace(/[^\/]*$/, '');
  // The watch link (#k=...&w=1, docs/screen-share.md): this page only watches the host's game, with no seat. Kept for this
  // tab, and with a device token of its own, so a controller in the same browser keeps its seat.
  const WATCH = (() => {
    const hash = location.hash || '', w = /(^#|&)w=1(&|$)/.test(hash);
    try {
      if (/(^#|&)[kc]=/.test(hash)) { sessionStorage.setItem('dd2ss.w', w ? '1' : ''); return w; }
      return sessionStorage.getItem('dd2ss.w') === '1';
    } catch (e) { return w; }
  })();
  const K_T = 'dd2ss.t', K_TOKEN = WATCH ? 'dd2ss.wtoken' : 'dd2ss.token', K_NAME = 'dd2ss.name', K_TAB = 'dd2ss.tab', K_K = 'dd2ss.k';
  const K_AT = K_TOKEN + '.at';                          // the address (AT) the stored device token was given at
  const WAKE_HOLD = 60000;
  const TABS = ['battle', 'map', 'heroes', 'bag', 'pc'], GAME_SCREENS = ['map', 'lobby', 'wait', 'turn', 'heroes', 'bag', 'decision', 'place', 'choose', 'altar', 'shop', 'pc', 'innroom', 'loot', 'screen'];
  const LINGER = 2500, DICE_LINGER = 3500, TUMBLE = 2600, TIE_PAUSE = 1500, HOLD_MS = 800;
  // One thrown die as the host sends it; ago = how many ms ago it was thrown (0 when the host does not say).
  const dieIn = x => ({ seat: int(obj(x).seat, 0), value: int(obj(x).value, 0), ago: Math.max(0, int(obj(x).ago, 0)) });
  const ICON_RE = /^\/icon\/(skill|hero|enemy|item|ui)\/[a-z0-9_]{1,64}\.png$/;   // the only image addresses we will ever load
  const FALLBACK = {
    stale: 'Too late: that choice is no longer open.', notYours: 'That hero is not yours to command.',
    nothingToDecide: 'Nothing to decide right now.', invalidOption: 'That option is not available.',
    busy: 'The game is busy. Try again in a moment.', badRequest: 'The host did not understand that.',
    failed: 'The game refused that order. Pick again.'
  };

  const $ = id => document.getElementById(id);
  const el = { bars: $('bars'), decbar: $('decbar'), live2: $('live2'), tabs: $('tabs'), turnbar: $('turnbar'), sheet: $('sheet'), foot: document.querySelector('footer'), screen: $('screen'), live: $('live'), dot: $('dot'), conn: $('conn'), who: $('who'), rename: $('rename'), log: $('log') };

  // Build DOM nodes. Server text only ever goes in as text nodes or attribute values, never as markup.
  // Game texts carry small pictures as "[token_block]". Show the game's own picture; until it has arrived, the word.
  const lateIcons = {};
  const PIC = /(\[[a-z][a-z0-9.+]*[_-][a-z0-9_.+-]{1,60}\])/i, PIC_WORDS = { stress_white: 'stress', health_v2: 'health', healthup: 'healing', immoblize: 'immobilize', immoblize_permanent: 'immobilize', extratarget: 'extra target',
    rangeup: 'longer range', healblock: 'heal block', heropoints: 'mastery points', candle_glyph: 'candle', trinket_glyph: 'trinket', treasure_glyph: 'treasure', disease_outline: 'disease', death_outline: 'death' };
  // "token_dodge+" -> "Dodge+": what a picture is called, in words.
  function picWord(name) {
    const bare = name.toLowerCase().replace(/^(icon|token|dot|stat)_/, ''), w = PIC_WORDS[bare] || bare.replace(/-line$/, '').replace(/[_.-]/g, ' ');
    return w.charAt(0).toUpperCase() + w.slice(1);
  }
  // named: the picture's word follows in the text, so the picture itself says nothing (screen readers, or when it has not arrived).
  function pictures(n, text, named) {
    text.split(PIC).forEach((part, i) => {
      if (!(i % 2)) { if (part) n.appendChild(document.createTextNode(part)); return; }
      const name = part.slice(1, -1).toLowerCase(), id = name.replace(/[^a-z0-9_]/g, '_'), word = named ? '' : picWord(name);
      const asWord = document.createTextNode(word);
      if (lateIcons[id] > Date.now()) { n.appendChild(asWord); return; }
      const img = document.createElement('img');
      img.className = 'fx'; img.alt = word; img.title = word; img.src = AT + 'icon/ui/' + id + '.png';
      img.onerror = () => { lateIcons[id] = Date.now() + 5000; img.replaceWith(asWord); };
      n.appendChild(img);
    });
  }
  // An item's or quirk's description, line by line as in the game. A picture alone on its line gets its name written behind
  // it; a line with several stays short. Tapping a line with pictures lists them with their names and what they do (picSheet).
  // 2026-12-23: the Speed Bag's lone crescent looked like missing text.
  const BLOCKED = '[!]';   // the host's mark on the game's "BLOCKED BY" line (TextClean.BlockedMark)
  function descLines(text, noTap) {
    return String(text || '').split('\n').filter(l => l.trim()).map(l => {
      const no = l.indexOf(BLOCKED) === 0, bits = (no ? l.slice(BLOCKED.length) : l).split(PIC), pics = bits.filter((x, i) => i % 2).map(x => x.slice(1, -1).toLowerCase());
      let line = bits.join(''), named = false;
      if (pics.length === 1) {
        const word = picWord(pics[0]), low = word.toLowerCase(), after = bits[2].trim();
        named = true;
        if (after.toLowerCase().indexOf(low) !== 0 && !bits[0].trim().toLowerCase().endsWith(low)) line = bits[0] + bits[1] + ' ' + word + (/^[.,;:)%]/.test(after) || !after ? '' : ' ') + after;
      }
      const tap = pics.length && !noTap, box = h('span', { class: 'ln' + (no ? ' blocked' : '') + (tap ? ' pics' : ''), 'data-pics': tap ? [...new Set(pics)].join(' ') : null, role: tap ? 'button' : null, tabindex: tap ? '0' : null });
      pictures(box, line, named);
      return box;
    });
  }
  // The same in one running line, for lists and small print.
  const descFlat = text => String(text || '').split('\n').map(l => l.indexOf(BLOCKED) === 0 ? l.slice(BLOCKED.length) : l).filter(l => l.trim()).join(' \u00b7 ');
  function h(tag, props, ...kids) {
    const n = document.createElement(tag);
    for (const k in (props || {})) {
      const v = props[k];
      if (v == null || v === false) continue;
      if (k === 'class') n.className = v;
      else if (k === 'click') n.addEventListener('click', v);
      else if (k === 'disabled') n.disabled = true;
      else n.setAttribute(k, v === true ? '' : String(v));
    }
    for (const kid of kids.flat(4)) {
      if (kid == null || kid === false || kid === '') continue;
      if (typeof kid === 'object') n.appendChild(kid);
      else if (String(kid).indexOf('[') < 0) n.appendChild(document.createTextNode(String(kid)));
      else pictures(n, String(kid));
    }
    return n;
  }
  const btn = (props, ...kids) => h('button', Object.assign({ type: 'button' }, props), ...kids);
  // ---- a hero at a glance, the same on every screen that shows one ----
  const readFacts = x => ({ stats: arr(x.stats).slice(0, 30).map(q => { q = obj(q); return { key: str(q.key, 40), label: str(q.label, 30), value: str(q.value, 30) }; }).filter(q => q.label),
    fit: arr(x.fit).slice(0, 4).map(n => int(n, 0)), reach: arr(x.reach).slice(0, 4).map(n => int(n, 0)), aid: str(x.aid, 4), roles: arr(x.roles).slice(0, 8).map(r => str(r, 60)).filter(Boolean), goal: str(x.goal, 200) });
  const readSkill = q => ({ dmg: str(q.dmg, 80), from: str(q.from, 4), to: str(q.to, 4), ally: q.ally === true, self: q.self === true, cd: int(q.cd, 0) });
  // Four circles. Own ranks run 4 to 1 and enemy ranks 1 to 4, as the two sides stand on the Shared Screen.
  function pipSet(name, fill, side, aid) {
    const row = [0, 1, 2, 3].map(i => {
      const dot = h('i'), n = Math.max(0, Math.min(100, fill[i] || 0));
      dot.style.setProperty('--n', n / 100);
      return h('span', { class: 'pip' + (n ? '' : ' zero') + (aid && aid.indexOf(i + 1) >= 0 ? ' aid' : '') }, dot, i + 1);
    });
    const on = [1, 2, 3, 4].filter(r => fill[r - 1] > 0).map(r => fill[r - 1] < 100 ? r + ' (' + fill[r - 1] + '%)' : r);
    return h('div', { class: 'pipset ' + side, role: 'img', 'aria-label': name + ': ' + (on.join(', ') || 'none') }, name, h('span', { 'aria-hidden': 'true' }, side === 'foe' ? row : row.reverse()));
  }
  function heroFacts(f, quote) {
    if (f.fit.length < 4 && !f.roles.length && !f.goal && !quote) return null;
    return h('div', { class: 'hfacts', id: 'herofacts' },
      f.fit.length === 4 ? h('div', { class: 'pipsets' }, pipSet('Rank', f.fit, 'own', f.aid), pipSet('Target', f.reach, 'foe')) : null,
      quote ? h('p', { class: 'quote' }, quote) : null,
      f.roles.length ? h('ul', { class: 'roles' }, f.roles.map(r => h('li', null, r))) : null,
      f.goal ? h('p', { class: 'goal' }, h('b', null, 'Goal: '), f.goal) : null);
  }
  const STATS = [['health', 'Health', 'icon_health_v2'], ['speed', 'Speed', 'icon_speed'], ['stun', 'Stun resist', 'icon_stun'], ['move', 'Move resist', 'icon_move'], ['bleed', 'Bleed resist', 'icon_bleed'], ['blight', 'Blight resist', 'icon_blight'],
    ['burn', 'Burn resist', 'icon_burn'], ['debuff', 'Debuff resist', 'icon_debuff'], ['disease', 'Disease resist', 'icon_disease'], ['death', 'Deathblow resist', 'icon_death_outline']];
  // The game's small picture; its space stays empty until it has arrived.
  function statIcon(id) {
    const box = h('span', { class: 'si', 'aria-hidden': 'true' });
    if (!id) return box;
    const img = document.createElement('img');
    let tries = 0;
    img.alt = '';
    img.onload = () => box.appendChild(img);
    img.onerror = () => { if (++tries < 6) setTimeout(() => { if (box.isConnected) img.src = AT + 'icon/ui/' + id + '.png'; }, 3000); };
    img.src = AT + 'icon/ui/' + id + '.png';
    return box;
  }
  function statList(hp, stats) {
    const all = [{ key: 'health', label: 'Health', value: hp }].concat(stats.filter(x => x.key !== 'health')), short = x => x.key.replace(/^resist\./, ''), known = x => STATS.findIndex(s => s[0] === short(x));
    const rank = x => known(x) < 0 ? 99 : known(x);
    return h('ul', { class: 'statlist', id: 'stats' }, all.sort((a, b) => rank(a) - rank(b)).map(x => { const s = STATS[known(x)]; return h('li', glossAttrs(s ? s[1] : x.label), statIcon(s && s[2]), h('span', null, s ? s[1] : x.label), h('b', null, x.value)); }));
  }
  // Damage, where it is used from, whom it reaches, then one effect per line.
  function skillFacts(k, none) {
    const at = t => [1, 2, 3, 4].map(r => t.indexOf(r) >= 0 ? 100 : 0), lines = String(k.desc || '').split('; ').filter(Boolean);
    return [k.dmg ? h('p', { class: 'dmg' }, k.dmg) : null,
      k.from || k.to || k.self || k.cd ? h('div', { class: 'sfacts' }, k.from ? pipSet('Use from', at(k.from), 'own') : null, k.self ? h('b', null, 'On self') : k.to ? pipSet(k.ally ? 'Helps' : 'Hits', at(k.to), k.ally ? 'mate' : 'foe') : null, k.cd ? h('b', null, 'Cooldown ' + k.cd) : null) : null,
      lines.length ? h('ul', { class: 'fxs' }, lines.map(x => h('li', null, x))) : k.dmg ? null : h('p', { class: 'dim' }, none || 'No description yet.')];
  }
  // "8" and the game's picture of the money; until the picture has arrived, its name.
  const coinSeen = new Set();
  function coin(n, id, word, at) {
    const url = at || AT + 'icon/item/' + String(id || '').replace(/[^A-Za-z0-9_]/g, '_') + '.png', box = h('span', { class: 'coin' }, n), name = h('span', { class: 'cw' }, ' ' + (word || ''));
    if (!id || lateIcons[url] > Date.now()) { box.appendChild(name); return box; }
    const img = document.createElement('img');
    img.alt = ' ' + word; img.title = word; img.src = url;
    if (coinSeen.has(url)) { box.appendChild(img); return box; }
    img.onload = () => { coinSeen.add(url); name.replaceWith(img); };
    img.onerror = () => { lateIcons[url] = Date.now() + 5000; };
    box.appendChild(name);
    return box;
  }
  const candle = n => coin(n, 'candles', n === 1 ? 'candle' : 'candles');
  const tip = (pic, title, ...kids) => h('div', { class: 'tipcard', id: 'tip', role: 'status' }, h('div', { class: 'top' }, pic, h('h2', null, title), btn({ class: 'tipx', id: 'tipclose', 'data-k': 'tipclose', 'aria-label': 'Close', click: () => { closeCards(); render(); } }, '\u00d7')), ...kids);
  const backTo = (label, title, id, click) => h('div', { class: 'back' }, btn({ id, 'data-k': id, click }, '\u2039 ' + label), h('h1', null, title));

  function store(key, value, sessionOnly) {
    // Storage can be blocked (private mode); the page must still work.
    try {
      const s = sessionOnly ? window.sessionStorage : window.localStorage;
      if (value === undefined) return s.getItem(key);
      s.setItem(key, value);
    } catch (e) {}
    return null;
  }

  function dbg(text) {
    const d = new Date(), p = n => (n < 10 ? '0' : '') + n;
    el.log.insertBefore(h('li', null, p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds()) + ' ' + text), el.log.firstChild);
    while (el.log.childNodes.length > 30) el.log.removeChild(el.log.lastChild);
  }
  window.addEventListener('error', e => dbg('error: ' + (e && e.message)));

  // ---------- state ----------
  // The link: version 3 carries a key in the fragment (#k=...), which no server ever sees; an older host uses ?t=...
  // mode: 'v3' (sealed channel), 'legacy' (plain, as before) or 'none' (no usable link).
  let mode = 'none', linkKey = null, linkText = '', linkKid = '', sessionT = '', badLink = false;
  // The HOST CONTROLLER QR (#k=...&h=<one-time code>, docs/host-panel-flow.md): kept in memory for this page load only,
  // sent once inside the sealed hello, never stored or logged. asHost: the PC asks the host to confirm this phone.
  let hostClaim = '', asHost = false, claimStale = false;
  // A key from the link (#k=) or from a typed code (docs/typed-code.md): stored and used the same way.
  function adoptKey(fresh) {
    const text = Dd2Sealed.b64uEncode(fresh);
    // The address says which game a device token is for, not the key: another key at the same address is the same game
    // with a new link (the host pressed New Link), so this phone is back in its seat without asking again. At another
    // address, or when none was noted, start without the token. A token the host does not know asks as a new device.
    const other = store(K_AT) !== AT;
    if (other) store(K_TOKEN, '');
    store(K_K, text, true); store(K_K, text); store(K_T, '', true); store(K_T, '');
    linkKey = fresh; mode = 'v3';
    linkKid = Dd2Sealed.keyId(linkKey); linkText = text;
    return other;
  }
  // ---- typed code: "#c=K7MP3QXD" from the relay's front page, or typed here on /g/<room>/ or / ----
  // A code is run through Dd2Code.join (CPace) and turns into the normal link key. Every run costs one of the code's
  // five tries, so it is never retried by itself: an error shows Dd2Code.messages[err] and the guest types again.
  // On the game's own address (home network, own port forward, tunnel) the run goes to the game's /ws in the fixed
  // room 'home' (docs/typed-code.md, "Home network"); on the relay's room page Dd2Code finds its own way.
  const ROOM_PAGE = /^\/g\/[a-z2-7]{16}\//.test(location.pathname), HOME_PAGE = AT === '/';
  const CODE_WAY = HOME_PAGE ? { room: 'home', url: (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws' } : undefined;
  const tc = { draft: '', busy: false, err: '' };
  let typedFirst = null;
  try {
    const hash = location.hash || '', hasK = /(^#|&)k=/.test(hash);
    const fresh = hasK ? Dd2Sealed.keyFromFragment(hash) : null;
    const tm = /[?&]t=([A-Za-z0-9_\-]{8,128})(?:&|$)/.exec(location.search);
    typedFirst = !hasK && typeof Dd2Code !== 'undefined' ? Dd2Code.fromFragment(hash) : null;
    if (typedFirst) {
      history.replaceState(null, '', location.pathname);   // the code never stays in the address bar
    } else if (fresh) {
      adoptKey(fresh);
      const hm = /(?:^#|&)h=([A-Za-z0-9_-]{22})(?=&|$)/.exec(hash);
      if (hm && !WATCH) hostClaim = hm[1];
    } else if (hasK) {
      badLink = true;                                  // a cut-off link: do not fall back to an older key silently
    } else if (tm) {
      sessionT = tm[1]; mode = 'legacy';
      store(K_T, sessionT, true); store(K_T, sessionT); store(K_K, '', true); store(K_K, '');
    } else {
      const k = store(K_K, undefined, true) || store(K_K) || '';
      linkKey = k ? Dd2Sealed.keyFromFragment('#k=' + k) : null;
      if (linkKey) mode = 'v3';
      else { sessionT = store(K_T, undefined, true) || store(K_T) || ''; if (sessionT) mode = 'legacy'; }
    }
    if (hasK || tm) history.replaceState(null, '', location.pathname);
    if (linkKey) { linkKid = Dd2Sealed.keyId(linkKey); linkText = Dd2Sealed.b64uEncode(linkKey); }
  } catch (e) { mode = 'none'; }
  // A new link opened in this same tab only changes the fragment; start over so it is read like a first visit.
  window.addEventListener('hashchange', () => { if (/(^#|&)[kc]=/.test(location.hash)) location.reload(); });
  // quiet: asking again by itself after "the game is full" (the relay turns a full room away before the game hears
  // of it, so asking again costs none of the code's tries). The code screen stays as it is meanwhile.
  function joinByCode(text, quiet) {
    if (tc.busy) return;
    clearTimeout(tc.again);
    const code = Dd2Code.normalise(text);
    if (code === null) { tc.err = Dd2Code.messages.format; render(); return; }
    tc.busy = true; tc.quiet = !!quiet; if (!quiet) { tc.err = ''; tc.fullTries = 0; } tc.draft = Dd2Code.display(code);
    dbg('checking a typed code');                       // never the code itself
    render();
    const done = (err, key) => {
      tc.busy = false;
      if (err || !key) {
        tc.err = Dd2Code.messages[err] || Dd2Code.messages.network;
        dbg('typed code: ' + (err || 'no key'));
        if (err === 'full' && ++tc.fullTries <= 60) tc.again = setTimeout(() => { if (mode === 'none' && !tc.busy && Dd2Code.normalise(tc.draft) === code) joinByCode(tc.draft, true); }, 5000);
        render(); return;
      }
      tc.draft = '';
      try { if (adoptKey(key)) deviceToken = ''; } catch (e) { tc.err = Dd2Code.messages.network; render(); return; }   // another game: not the token read when this page loaded
      dbg('typed code worked: private link (v3, sealed)');
      render(); connect();
    };
    if (CODE_WAY) Dd2Code.join(code, done, CODE_WAY); else Dd2Code.join(code, done);
  }

  let deviceToken = store(K_TOKEN) || '';
  let name = clean(store(K_NAME) || '');
  let ws = null, live = false, everLive = false, attempt = 0, connNote = '';
  // The same-Wi-Fi link (http on this PC's home address): Chrome may ask before a page may "find devices on your local
  // network", and nothing connects until it is allowed (2026-12-11, every guest phone). Say so before, and when it was
  // refused (the browser reports the permission, or the socket to the PC never opens twice in a row), say what to do.
  // The relay link (https) needs no such permission; the F8 panel shows it whenever remote play is on.
  const LAN_PAGE = location.protocol === 'http:' && /^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|169\.254\.)|\.local$/.test(location.hostname);
  // Only Chrome asks, and only a phone that has never been in can be held up by it: every other browser, and a phone
  // that was connected before, is told the plain thing (is the game running, same Wi-Fi?).
  const CHROME = (ua => /\b(Chrome|CriOS)\//.test(ua) && !/\b(Edg|EdgA|EdgiOS|OPR|SamsungBrowser)\//.test(ua))(navigator.userAgent || '');
  const LNA_TIP = 'Chrome may ask to find devices on your local network: tap Allow.';
  const LNA_BLOCKED = 'Chrome blocked the local network: tap the lock or settings icon next to the address and allow Local network access, or ask the host to turn on remote play.';
  const LAN_ASK = 'Is it running, and are you on the same Wi-Fi?', LAN_LOST = 'Can\'t reach the game. ' + LAN_ASK;
  let lnaDenied = false, lanFails = 0;
  const lnaMay = () => LAN_PAGE && CHROME && !everLive;
  function netNote() { return LAN_PAGE && (lnaDenied && lnaMay() || lanFails >= 2) ? (lnaMay() ? LNA_BLOCKED : LAN_LOST) : connNote; }
  if (LAN_PAGE && CHROME) {
    for (const n of ['local-network-access', 'local-network']) {
      try {
        navigator.permissions.query({ name: n }).then(p => {
          const seen = () => {
            const was = lnaDenied; lnaDenied = p.state === 'denied';
            if (was === lnaDenied) return;
            dbg('local network permission: ' + p.state);
            const tip = $('lnaTip');   // the name screen is not redrawn while it is being typed in: change its line in place
            if (tip) { tip.className = lnaDenied ? 'why' : 'dim'; tip.textContent = lnaDenied ? LNA_BLOCKED : LNA_TIP; }
            render();
          };
          seen(); p.onchange = seen;
        }, () => {});
      } catch (e) {}
    }
  }
  let retryTimer = 0, connectTimer = 0, wakeTimer = 0, passTimer = 0, doneTimer = 0;
  let pingN = 0, pingSent = {}, lastPong = 0, rtt = null;
  let status = '', seat = 0, serverName = '', welcomeNote = '';
  let stopped = null;          // { kind, title, text, btn } after bye / rejected: no automatic reconnect
  let conn = null;             // per socket: { chan (sealed channel, v3 only), hi, sid }. Never reused for another socket
  let refused = 0, verifyFails = 0, viewTiming = null, renders = 0;
  let wakeLock = null, wakeBusy = false, wakeTimer2 = 0, lastAction = 0;
  let view = null, shown = 'boot';
  const ui = {
    naming: !hostClaim && (!name || !deviceToken), // first visit: ask for the name (prefilled if we have one); the host's own phone keeps the host's
    skill: null, skillV: null, passAt: 0, pend: null, banner: '', doneV: null, doneHero: null, announced: null,
    // version 2: tabs, hero sheets, bag
    tab: 'battle', heroSel: null, swap: null, sheet: null, sheetFrom: null, mpend: null, msettle: false, mbanner: '',
    // group decisions: dec = { id, d (latest from the host), want, queue, readyWant, roll, endAt }
    dec: null, dpend: null, dbanner: '', proposing: null
  };
  { const t = store(K_TAB, undefined, true); if (TABS.indexOf(t) >= 0) ui.tab = t; }
  let settleTimer = 0;

  // Icon boxes are kept per key and re-used across redraws, so an unchanged picture is never re-created (no flicker).
  // A picture that failed to load is not tried again until the page is reloaded.
  const iconBox = new Map(), badIcon = new Set();
  function icon(key, url, kind, letter) {
    if (badIcon.has(url)) url = '';
    const sig = url + '|' + letter, hit = iconBox.get(key);
    if (hit && hit.sig === sig) return hit.node;
    const node = h('span', { class: 'ic ' + kind, 'aria-hidden': 'true' }, letter);
    if (url) {
      const img = h('img', { alt: '', decoding: 'async', loading: 'eager', draggable: 'false' });
      img.onload = () => node.classList.add('has');
      img.onerror = () => { badIcon.add(url); node.classList.remove('has'); img.remove(); dbg('picture missing: ' + url); };
      img.src = url;
      node.appendChild(img);
    }
    if (iconBox.size > 300) iconBox.clear();
    iconBox.set(key, { sig, node });
    return node;
  }
  const iconUrl = x => (typeof x === 'string' && ICON_RE.test(x)) ? AT + x.slice(1) : '';
  const initial = name => (name.match(/[A-Za-z0-9\u00C0-\uFFFF]/) || ['?'])[0];

  function cut(s, max) { return s.slice(0, max).replace(/[\uD800-\uDBFF]$/, ''); }   // never half an emoji at the end
  function clean(s) { return cut(String(s == null ? '' : s).replace(/\s+/g, ' ').trim(), 24); }
  const str = (x, max) => (typeof x === 'string' || typeof x === 'number') ? cut(String(x), max) : '';
  const int = (x, d) => (typeof x === 'number' && isFinite(x)) ? Math.round(x) : d;
  const obj = x => (x && typeof x === 'object' && !Array.isArray(x)) ? x : {};
  const arr = x => Array.isArray(x) ? x : [];
  const idOrNull = x => (typeof x === 'number' && isFinite(x)) ? x : null;

  // Copy only what we understand out of a view. Throws when the shape is hopeless; the caller keeps the last good one.
  function norm(m) {
    if (!m.you || typeof m.you !== 'object' || Array.isArray(m.you)) throw new Error('view without "you"');
    if (m.turn != null && (typeof m.turn !== 'object' || Array.isArray(m.turn))) throw new Error('view with a bad "turn"');
    const unit = hero => x => {
      x = obj(x);
      if (idOrNull(x.id) === null) return null;
      const hpMax = Math.max(0, int(x.hpMax, 0));
      return { id: x.id, hero, name: str(x.name, 40) || '?', cls: str(x.cls, 40), owner: int(x.owner, 0), next: int(x.next, 0), nextHost: x.nextHost === true, was: int(x.was, 0), rank: int(x.rank, 0), size: Math.max(1, Math.min(4, int(x.size, 1))), icon: iconUrl(x.icon),
        alive: x.alive !== false, hp: Math.max(0, int(x.hp, 0)), hpMax, stress: Math.max(0, int(x.stress, 0)), door: x.deathsDoor === true,
        status: arr(x.status).map(q => { q = obj(q); return { name: str(q.name, 40), n: int(q.n, 1), turns: int(q.turns, 0), tone: str(q.tone, 10), icon: iconUrl(q.icon) }; }).filter(q => q.name).slice(0, 12),
        sheet: hero ? sheet(x.sheet) : null };
    };
    const item = x => {
      x = obj(x);
      const id = str(x.id, 80), nm = str(x.name, 60);
      return (id || nm) ? { key: str(x.key, 120), id, name: nm || id, desc: str(x.desc, 300), icon: iconUrl(x.icon), locked: x.locked === true } : null;
    };
    const sheet = x => {
      if (!x || typeof x !== 'object' || Array.isArray(x)) return null;
      const given = arr(x.trinkets), n = Math.max(0, Math.min(8, int(x.trinketSlots, given.length))), trinkets = [];
      for (let i = 0; i < n; i++) trinkets.push(given[i] != null ? item(given[i]) : null);
      return {
        path: str(x.path, 40), facts: readFacts(x),
        quirks: arr(x.quirks).map(q => { q = obj(q); return { name: str(q.name, 40), good: q.good === true ? 1 : q.good === false ? -1 : 0, desc: str(q.desc, 300) }; }).filter(q => q.name),
        bonds: arr(x.bonds).slice(0, 5).map(q => { q = obj(q); return { hero: idOrNull(q.hero), label: str(q.label, 40), tone: Math.sign(int(q.tone, 0)), formed: q.formed === true, score: int(q.score, 0), max: Math.max(1, int(q.max, 1)), desc: str(q.desc, 600) }; }).filter(q => q.hero !== null && q.label),
        skillSlots: Math.max(0, int(x.skillSlots, 0)),
        skills: arr(x.skills).map(q => {
          q = obj(q);
          if (typeof q.id !== 'string' || !q.id) return null;
          return Object.assign(readSkill(q), { id: q.id, name: str(q.name, 40) || q.id, equipped: q.equipped === true, mastered: q.mastered === true, locked: q.locked === true,
            desc: str(q.desc, 300), icon: iconUrl(q.icon) });
        }).filter(Boolean),
        trinkets, combatItem: x.combatItem != null ? item(x.combatItem) : null
      };
    };
    const mg = m.manage, bg = m.bag, isObj = x => !!x && typeof x === 'object' && !Array.isArray(x);
    const seatList = x => arr(x).filter(q => idOrNull(q) !== null);
    const options = x => arr(x).map(o => {
      o = obj(o);
      const oid = str(o.id, 64);
      if (oid === '') return null;
      return { id: oid, label: str(o.label, 80) || oid, desc: str(o.desc, 200), icon: iconUrl(o.icon), proposedBy: idOrNull(o.proposedBy), yes: seatList(o.approve), no: seatList(o.disapprove),
        tags: arr(o.tags).map(t => { t = obj(t); return { text: str(t.text, 60), tone: str(t.tone, 10) }; }).filter(t => t.text).slice(0, 8) };
    }).filter(Boolean).slice(0, 12);
    const decision = d => {
      if (!isObj(d)) return null;
      const id = str(d.id, 64);
      if (!id) return null;
      const r = isObj(d.result) ? d.result : null;
      return {
        id, v: idOrNull(d.v), shape: str(d.shape, 20), moment: str(d.moment, 20), title: str(d.title, 80), subtitle: str(d.subtitle, 160),
        options: options(d.options),
        picks: arr(d.picks).map(q => { q = obj(q); return { seat: int(q.seat, 0), option: str(q.option, 64) }; }).filter(q => q.seat > 0),
        yourPick: d.yourPick == null ? null : str(d.yourPick, 64), waitingOn: seatList(d.waitingOn), state: str(d.state, 20) || 'open', why: str(d.why, 200),
        result: r ? { option: r.option == null ? null : str(r.option, 64), how: str(r.how, 20), winnerSeat: idOrNull(r.winnerSeat), text: str(r.text, 200), refused: r.refused === true,
          dice: arr(r.dice).map(q => arr(obj(q).rolls).map(dieIn).filter(x => x.seat > 0)).filter(q => q.length) } : null,
        rolled: arr(d.dice).map(q => arr(obj(q).rolls).map(dieIn).filter(x => x.seat > 0)).filter(q => q.length).slice(0, 24),
        tied: seatList(d.tied), held: seatList(d.held), part: d.part === true,
        ready: seatList(d.ready), canDecline: d.canDecline === true, hold: d.hold === true, button: str(d.button, 24), declinedBy: idOrNull(d.declinedBy)
      };
    };
    const y = m.you, t = obj(m.turn);
    return {
      you: { seat: int(y.seat, 0), name: str(y.name, 24), isHost: y.isHost === true },
      seats: arr(m.seats).map(s => { s = obj(s); return { seat: int(s.seat, 0), name: str(s.name, 24), state: str(s.state, 20), takeover: s.takeover === true, slow: s.slow === true }; }),
      asks: arr(m.asks).slice(0, 16).map(x => { x = obj(x); return { id: int(x.id, 0), hero: int(x.hero, 0), from: int(x.from, 0), answer: x.answer === true }; }).filter(x => x.id > 0),
      inCombat: m.inCombat === true,
      heroes: arr(m.heroes).map(unit(true)).filter(Boolean),
      enemies: arr(m.enemies).map(unit(false)).filter(Boolean),
      order: arr(m.order).filter(x => idOrNull(x) !== null),
      turn: {
        v: idOrNull(t.v), phase: str(t.phase, 20) || 'idle', actor: idOrNull(t.actor), actorName: str(t.actorName, 40),
        owner: idOrNull(t.owner), ownerName: str(t.ownerName, 24), youMayAct: t.youMayAct === true, canPass: t.canPass === true,
        skills: arr(t.skills).map(s => {
          s = obj(s);
          if (typeof s.id !== 'string' || !s.id) return null;
          return { id: s.id, name: str(s.name, 40) || s.id, kind: str(s.kind, 10) || 'skill', icon: iconUrl(s.icon), targets: arr(s.targets).filter(x => idOrNull(x) !== null) };
        }).filter(Boolean)
      },
      notices: arr(m.notices).map(n => str(obj(n).text, 240)).filter(Boolean),
      noticeLog: arr(m.notices).map(n => ({ v: int(obj(n).v, 0), text: str(obj(n).text, 240) })).filter(n => n.text),   // for hero moments: which lines are new
      // itemsOpen / itemsWhy are server additions: skills may be changeable while trinkets and combat items are not.
      decision: decision(m.decision),
      hostScreen: ['heroes', 'bag', 'map', 'drive'].indexOf(m.hostScreen) >= 0 ? m.hostScreen : '',
      bagOver: m.bagOver === undefined ? -1 : Math.max(0, int(m.bagOver, 0)),   // on the road: stacks too many (0 = fine again, its window still open); -1 = no such thing
      place: isObj(m.place) ? { kind: str(m.place.kind, 20), title: str(m.place.title, 80), lines: arr(m.place.lines).map(x => str(x, 160)).filter(Boolean).slice(0, 6),
        canPropose: arr(m.place.canPropose).map(x => str(x, 20)).filter(Boolean), resting: arr(m.place.resting).map(x => int(x, 0)), awake: arr(m.place.awake).map(x => int(x, 0)), where: options(m.place.where), wishes: arr(m.place.wishes).map(q => ({ seat: int(obj(q).seat, 0), option: str(obj(q).option, 64) })) } : null,
      joins: arr(m.joins).slice(0, 8).map(x => ({ id: int(obj(x).id, 0), name: str(obj(x).name, 24) })).filter(x => x.id > 0),
      manage: isObj(mg) ? { v: idOrNull(mg.v), open: mg.open === true, why: str(mg.why, 120),
        itemsOpen: mg.open === true && mg.itemsOpen !== false, itemsWhy: str(mg.itemsWhy, 120) } : null,
      bag: isObj(bg) ? {
        slots: Math.max(0, int(bg.slots, 0)), used: Math.max(0, int(bg.used, 0)),
        currencies: arr(bg.currencies).map(c => { c = obj(c); return { id: str(c.id, 80), name: str(c.name, 40) || str(c.id, 40), amount: int(c.amount, 0), icon: iconUrl(c.icon) }; }).filter(c => c.name),
        items: arr(bg.items).map(x => {
          const it = item(x);
          if (!it || !it.key) return null;
          it.kind = str(x.kind, 20) || 'other'; it.qty = Math.max(1, int(x.qty, 1)); it.usableBy = arr(x.usableBy).filter(q => idOrNull(q) !== null);
          return it;
        }).filter(Boolean)
      } : null
    };
  }

  const myTurn = () => !!view && view.inCombat && view.turn.phase === 'choose' && view.turn.youMayAct;
  const unitById = id => view.heroes.find(u => u.id === id) || view.enemies.find(u => u.id === id) || null;
  const locked = () => !!ui.pend || (ui.doneV !== null && ui.doneV === view.turn.v);
