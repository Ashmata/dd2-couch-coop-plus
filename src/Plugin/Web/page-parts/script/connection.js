  // ---------- connection (same approach as the connection test page) ----------
  function newId() {
    // crypto.randomUUID needs https; getRandomValues works on plain http.
    const b = new Uint8Array(16);
    (window.crypto || window.msCrypto).getRandomValues(b);
    let s = '';
    for (let i = 0; i < b.length; i++) s += (b[i] < 16 ? '0' : '') + b[i].toString(16);
    return s;
  }

  function send(o) {
    if (!ws || ws.readyState !== 1) return false;
    try {
      const text = JSON.stringify(o);
      ws.send(conn && conn.chan ? conn.chan.seal(text) : text);   // sealed and sent in one step, so frames leave in order
    } catch (e) { dbg('could not send ' + o.type); return false; }
    if (o.type !== 'ping') dbg('> ' + o.type + (o.type === 'act' ? ' ' + o.kind + ' v' + o.v + ' id ' + o.id.slice(0, 6) : ''));
    return true;
  }
  function sendHello() {
    const m = { type: 'hello', token: deviceToken, name };
    const seen = WATCH ? 0 : sigSeen();
    if (seen) m.signalSeen = seen;                   // missed pings: the hub resends only newer ones (docs/protocol-addons.md)
    if (conn && conn.chan) {
      m.peer = conn.sid; if (pinValue) m.pin = pinValue; if (WATCH) m.role = 'watch';
      if (hostClaim && !WATCH) { m.claim = hostClaim; m.device = deviceGuess(); }   // sealed only: the relay never sees it
    }
    return send(m);
  }
  // "Pixel 7", "iPhone": only for the host's confirm line on the PC, a hint and not proof.
  function deviceGuess() {
    const ua = navigator.userAgent || '';
    if (/iPad/.test(ua)) return 'iPad';
    if (/iPhone/.test(ua)) return 'iPhone';
    const a = /Android[^;)]*;\s*([^;)]+?)(?:\s+Build\/[^;)]*)?[;)]/.exec(ua);
    if (a && a[1] && a[1] !== 'K' && a[1] !== 'wv') return a[1].slice(0, 24);
    return /Android/.test(ua) ? 'Android phone' : '';
  }

  function connect() {
    clearTimeout(retryTimer); retryTimer = 0;
    if (ws || stopped || mode === 'none' || (!name && !hostClaim && !asHost) || (ui.naming && !everLive) || (ui.pinAsk && !pinValue)) return;
    attempt++;
    if (attempt < 2) connNote = '';
    let sock;
    const c = { chan: null, hi: false, sid: '' };
    try {
      if (mode === 'v3') c.chan = Dd2Sealed.channel(linkKey, true);   // a new channel for every socket
      sock = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + AT + 'ws?' +
        (mode === 'v3' ? 'kid=' + linkKid : 't=' + encodeURIComponent(sessionT)));
    } catch (e) {
      dbg('could not start a connection');
      scheduleRetry(); render();
      return;
    }
    ws = sock; conn = c;
    let opened = false;
    clearTimeout(connectTimer);
    connectTimer = setTimeout(() => {
      if (ws === sock && !live && !ui.pinAsk) { dbg('no answer after ' + CONNECT_LIMIT / 1000 + ' s, trying again'); drop(); scheduleRetry(); render(); }
    }, CONNECT_LIMIT);
    sock.onopen = () => {
      if (ws !== sock) return;
      opened = true; lanFails = 0;
      if (!c.chan) sendHello();          // version 3: the host speaks first, we answer its "hi"
    };
    sock.onmessage = ev => {
      if (ws !== sock) return;
      const t0 = performance.now();
      let text = ev.data, msg;
      if (AT !== '/' && typeof text === 'string' && text[0] === '~') { sock.send(text); return; }   // the relay asks whether we keep up
      if (c.chan) {
        const r = typeof text === 'string' ? c.chan.open(text) : { ok: false, error: 'binary' };
        if (!r.ok) {                     // forged, damaged, replayed or out of order: this connection is finished
          dbg('a message did not open (' + r.error + '), reconnecting with a fresh channel');
          drop(); scheduleRetry(); render();
          return;
        }
        text = r.text;
      }
      const t1 = performance.now();
      try { msg = JSON.parse(text); } catch (e) { dbg('unreadable message ignored'); return; }
      if (!msg || typeof msg !== 'object' || Array.isArray(msg)) return;
      viewTiming = { t0, open: t1 - t0, parse: performance.now() - t1, size: text.length };
      try {
        if (c.chan && !c.hi) onHi(c, msg); else handle(msg);
      } catch (e) { dbg('error handling ' + str(msg.type, 20) + ': ' + e.message); }
    };
    sock.onclose = ev => {
      if (ws !== sock) return;
      ws = null; live = false;
      clearTimeout(connectTimer);
      dbg((opened ? 'connection closed' : 'could not connect') + ' (code ' + ev.code + ')');
      if (!opened && LAN_PAGE && ++lanFails === 2) dbg('the socket to the PC never opened twice: the local network may be blocked');
      if (ev.code === 4503) noteFull(true);   // the relay: the link is good, the room has no free place (or is busy) right now
      else if (c.chan ? !c.hi : !opened) {    // turned away before the host said anything (an old ?t= link: before it even opened)
        if (c.chan && ev.code === 1008) noteRefused(); else if (!opened) probeRefused();
      }
      if (ui.pinAsk && !pinValue) { render(); return; }   // waiting for the PIN: we connect again when it is entered
      scheduleRetry(); render();
    };
    sock.onerror = () => {}; // onclose always follows and does the work
    render();
  }

  // First sealed message from the host. It proves the host holds the key, and its id goes back in our hello.
  function onHi(c, msg) {
    if (msg.type !== 'hi' || typeof msg.sid !== 'string' || msg.sid !== c.chan.peerId()) { verifyFailed('the first message from the host was not what it should be'); return; }
    if (msg.protocol !== 3) {
      stop('version', 'Reload needed', 'The host uses a different version of this controller. Reload this page.', 'Try again');
      render();
      return;
    }
    c.hi = true; c.sid = msg.sid; refused = 0; fullSeen = 0; gameFull = false;
    if (store(K_K) !== linkText) { store(K_K, linkText, true); store(K_K, linkText); }   // the link is good (again): keep it
    rememberRoom();
    dbg('< hi' + (msg.pin === true ? ' (PIN in use)' : ''));
    if (msg.pin === true && !deviceToken && !pinValue && !hostClaim) {   // the host code stands in for the PIN
      // Ask for the PIN first and join afterwards. The host drops a connection that has not said hello within 5 s,
      // so this one is let go; a new one is made when the PIN has been typed.
      ui.pinAsk = true; ui.pinMsg = ''; ui.pinTries = null;
      drop(); render();
      return;
    }
    if (typeof msg.e === 'string') {     // a key only this phone and the host know, from here on
      send({ type: 'key', e: c.chan.offer() });
      if (!c.chan.agree(msg.e)) { verifyFailed('the host sent an unusable key'); return; }
    }
    sendHello();
  }
  function verifyFailed(why) {
    dbg(why);
    if (++verifyFails >= 3) stop('unverified', 'Connection could not be verified.', 'Ask the host for a new link if this keeps happening.', 'Try again');
    else { drop(); scheduleRetry(); }
    render();
  }
  // The host answers, but not to this link: after three in a row, stop and say so instead of retrying forever.
  function noteRefused() {
    gameFull = false;
    if (++refused < 3 || stopped) return;
    dbg('the host refused this link three times');
    store(K_K, '', true); store(K_K, ''); store(K_T, '', true); store(K_T, '');   // a refused link is useless after a reload; it stays in memory for "Try again"
    stop('badlink', 'This link is no longer valid.', 'Ask the host for a new one.', 'Try again');
    render();
  }
  // A refused upgrade (403) looks to a page exactly like "nobody there". Tell them apart by asking for the page itself.
  // On the relay a full room is turned away the same way (503 "full" or "busy", which a page cannot read either). There
  // the relay also says whether this link is still the game's (/here: 204 yes, 410 no): yes, and still no way in, twice
  // in a row = the game is full. Newer relays say it outright: the line opens and closes with code 4503.
  // Nothing is forgotten and nothing stops: the page says so and keeps asking by itself until there is room.
  let fullSeen = 0, gameFull = false;
  function probeRefused() {
    const still = () => !live && !(conn && conn.hi) && !stopped;
    try {
      fetch(location.pathname, { cache: 'no-store' }).then(r => {
        if (!r.ok || !still()) return;
        if (!ROOM_PAGE || mode !== 'v3') { noteRefused(); return; }
        fetch(AT + 'here?kid=' + linkKid, { cache: 'no-store' }).then(q => { if (!still()) return; if (q.status === 204) noteFull(); else noteRefused(); }, () => { if (still()) noteRefused(); });
      }, () => {});
    } catch (e) {}
  }
  function noteFull(told) {
    refused = 0;
    if (!told && ++fullSeen < 2 || gameFull) return;
    dbg('the link is good but nobody is let in: the game is full');
    gameFull = true;
    render();
  }

  // Forget the current socket right away; a half-dead phone connection can take ages to close itself.
  function drop() {
    const old = ws;
    ws = null; live = false;
    clearTimeout(connectTimer); clearTimeout(wakeTimer);
    if (old) {
      old.onopen = old.onmessage = old.onclose = old.onerror = null;
      try { old.close(); } catch (e) {}
    }
  }

  function scheduleRetry() {
    if (retryTimer || ws || stopped) return;
    const base = Math.min(BACKOFF_MAX, BACKOFF_MIN * Math.pow(2, Math.max(0, attempt - 1)));
    const wait = Math.round(base * (0.75 + Math.random() * 0.5));
    connNote = attempt >= 4 ? 'Still trying. If the game was restarted, scan the new code on the Shared Screen or ask the host for a new link.' : everLive ? 'Your seat is saved.' : 'Trying again…';
    retryTimer = setTimeout(() => { retryTimer = 0; connect(); }, wait);
  }

  function stop(kind, title, text, label) {
    stopped = { kind, title, text, btn: label };
    clearPend(); clearM(); clearD();
    drop();
    clearTimeout(retryTimer); retryTimer = 0;
  }
  function connectAgain() {
    if (stopped && stopped.kind === 'rejected') { deviceToken = ''; store(K_TOKEN, ''); }   // ask as a new device
    stopped = null; attempt = 0; refused = 0; fullSeen = 0; gameFull = false; verifyFails = 0; connect(); render();
  }

  function ping() {
    if (!live) return;
    const n = ++pingN;
    pingSent[n] = performance.now();
    send({ type: 'ping', n });
  }
  setInterval(() => {
    if (!live) return;
    if (Date.now() - lastPong > PONG_LIMIT) { dbg('no pong for 10 s, reconnecting'); drop(); connect(); return; }
    ping();
  }, PING_EVERY);

  // Screen unlocked, tab shown again, or network back: check the line now instead of waiting.
  function wake(why) {
    dbg(why);
    syncWake();
    if (stopped && stopped.kind === 'badlink' || gameFull && !live && !stopped) { connectAgain(); return; }   // the host may simply have been out of reach, or a place came free
    if (stopped) return;
    if (live) {
      ping();
      clearTimeout(wakeTimer);
      wakeTimer = setTimeout(() => { if (live) { dbg('line went quiet while away, reconnecting'); drop(); connect(); } }, WAKE_LIMIT);
    } else if (!ws) { attempt = Math.min(attempt, 1); connect(); }
  }
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') wake('page visible again'); });
  window.addEventListener('pageshow', e => { if (e.persisted) wake('page restored'); });
  document.addEventListener('resume', () => wake('app resumed'));   // an installed app the phone froze in the background
  window.addEventListener('online', () => wake('network is back'));

  // ---------- messages ----------
  function handle(msg) {
    switch (msg.type) {
      case 'welcome': {
        if (conn && conn.chan && msg.echo !== conn.chan.localId()) {     // the host must have seen OUR connection id
          dbg('welcome did not echo this connection');
          stop('unverified', 'Connection could not be verified.', 'Ask the host for a new link if this keeps happening.', 'Try again');
          render();
          break;
        }
        clearTimeout(connectTimer);
        verifyFails = 0; attempt = 0; refused = 0;
        status = str(msg.status, 20); seat = int(msg.seat, 0); serverName = str(msg.name, 24); welcomeNote = str(msg.message, 260);
        if (hostClaim) claimStale = msg.hostClaim !== true;   // the code is used up either way: never sent again
        hostClaim = '';
        asHost = msg.hostClaim === true || (asHost && status === 'seated');
        if (asHost && status === 'seated' && !name && serverName) { name = serverName; store(K_NAME, name); }
        if (status === 'pin') {            // a PIN is needed, or the one we sent was wrong; same connection, hello again
          dbg('< welcome pin');
          ui.pinAsk = true; ui.pinMsg = welcomeNote; ui.pinTries = typeof msg.triesLeft === 'number' ? Math.max(0, Math.round(msg.triesLeft)) : null;
          pinValue = ''; ui.pinDraft = ''; view = null;
          render();
          break;
        }
        ui.pinAsk = false;
        tvLost();                          // screen share: a new socket starts a new watch
        live = true; everLive = true; lastPong = Date.now();
        // Always keep the token from the latest welcome: the host forgets old ones every game launch.
        if (typeof msg.token === 'string') { deviceToken = msg.token.slice(0, 256); store(K_TOKEN, deviceToken); }
        dbg('< welcome ' + status + (seat ? ' seat ' + seat : ''));
        // "That device is no longer waiting.": the host's answer found no request any more (this phone had dropped off
        // meanwhile). Nobody said no: say so, and offer to ask again.
        if (status === 'rejected' && /no longer waiting/i.test(welcomeNote)) stop('rejected', 'You are not in yet', welcomeNote + ' Ask again and the host can let you in.', 'Ask again');
        else if (status === 'rejected') stop('rejected', 'Not this time', welcomeNote || 'The host did not accept this controller.', 'Try again');
        inn.told = '';
        view = null;   // never act on a picture from before the (re)connect; a fresh view follows
        if (ui.dec) endDecision(ui.dec.id, true);   // and never keep a vote or dice from before it: the next view brings what is still open
        ping();
        render();
        break;
      }
      case 'pong': {
        const t0 = pingSent[msg.n];
        lastPong = Date.now();
        clearTimeout(wakeTimer);
        if (t0) rtt = Math.max(0, Math.round(performance.now() - t0));
        pingSent = {};
        foot();
        break;
      }
      case 'view': onView(msg); break;
      case 'result': onResult(msg); break;
      case 'map': onMap(msg); break;
      case 'look': onLook(msg); break;
      case 'unit': onUnit(msg); break;
      case 'camp': onCamp(msg); break;
      case 'hostnote': hs.note = str(msg.text, 200); hs.bad = msg.ok !== true; hs.key = ''; foot(); break;
      case 'pcnote': pc.may = msg.may === true; pc.front = msg.front === true; pc.panel = msg.panel === true; if (!pc.may) pcLetGo(); render(); break;
      case 'inn': onInn(msg); break;
      case 'loot': onLoot(msg); break;
      case 'screens': onScreens(msg); break;
      case 'screennote': scr.note = str(msg.text, 200); scr.bad = msg.ok !== true; scr.busy = ''; render(); break;
      case 'lootnote': loot.note = str(msg.text, 160); render(); break;
      case 'at': marks = arr(msg.marks).map(x => ({ seat: int(obj(x).seat, 0), name: str(obj(x).name, 140) })).filter(x => x.seat > 0); { const was = JSON.stringify(rooms); rooms = arr(msg.rooms).map(x => ({ seat: int(obj(x).seat, 0), room: str(obj(x).room, 30) })); picked = str(msg.picked, 80); if (followTurn() && shown === 'wait' || was !== JSON.stringify(rooms) && shown === 'place') render(); else drawMarks(); } break;
      case 'innnote': inn.note = str(msg.text, 160); render(); break;
      case 'heroinfo': onHeroInfo(msg); break;
      case 'campnote': camp.note = str(msg.text, 200); camp.bad = msg.ok !== true; camp.busy = 0; render(); break;
      case 'pos': onPos(msg); break;
      case 'signal': onSignal(msg); break;      // table extras (docs/protocol-addons.md)
      case 'addonnote': onAddonNote(msg); break;
      case 'dibs': onDibs(msg); break;
      case 'wishlist': onWishlist(msg); break;
      case 'selling': onSelling(msg); break;   // selling from the shared bag (Hub/Selling.cs)
      case 'share': onShare(msg); break;       // screen share (docs/screen-share.md)
      case 'sharenote': onShareNote(msg); break;
      case 'rtc': onRtc(msg); break;
      case 'joinqr': onJoinQr(msg); break;
      case 'bye':
        dbg('< bye');
        stop('bye', msg.over === true ? 'The game has ended' : 'Closed by the host', str(msg.message, 200) || 'This controller was disconnected.', 'Connect again');
        render();
        break;
      default: dbg('< unknown message "' + str(msg.type, 20) + '" ignored');
    }
  }

  function onView(msg) {
    let nv;
    try { nv = norm(msg); } catch (e) { dbg('bad view ignored: ' + e.message); return; }
    const prev = view, t = nv.turn;
    view = nv;
    if (status !== 'seated') status = 'seated';
    const tm = viewTiming, drawn = renders;
    if (ui.skillV !== t.v) { ui.skill = null; ui.skillV = t.v; ui.passAt = 0; }
    const p = ui.pend;
    if (p) {
      if (p.v !== t.v || !myTurn()) clearPend();                 // the choice moved on without us hearing back
      else if (p.sock !== ws) {                                  // we reconnected while an order was unanswered
        if (!p.resent && send(p.m)) { p.resent = true; p.sock = ws; armPend(p); }
        else { clearPend(); ui.banner = 'No answer from the host. Check the Shared Screen, then choose again.'; }
      }
    }
    const q = ui.mpend;
    if (q) {
      q.viewed = true;
      if (q.sock !== ws) {                                       // reconnected while a change was unanswered
        if (!q.resent && send(q.m)) { q.resent = true; q.sock = ws; armM(q); }
        else { clearM(); ui.mbanner = 'No answer from the host. Check what changed, then try again.'; }
      }
    }
    if (ui.msettle) { ui.msettle = false; clearTimeout(settleTimer); }
    if (ui.dpend && ui.dpend.sock !== ws) { clearD(); dropWishes(); }   // reconnected: the views say where things stand
    // Another player's suggestion (the dashed gold edge) is for one turn: gone once that hero's order is in or the turn moves on.
    if (ext.hint && prev && prev.turn.actor === ext.hint.hero && (t.actor !== ext.hint.hero || t.v !== prev.turn.v || t.phase !== 'choose')) ext.hint = null;
    try { trackDecision(nv.decision); } catch (e) { dbg('error following the decision: ' + e.message); ui.dec = null; }
    if (ui.doneV !== null && ui.doneV !== t.v) ui.doneV = null;
    if (t.phase !== 'acting' || t.actor !== ui.doneHero) { if (t.phase !== 'choose' || ui.doneV === null) ui.doneHero = null; }
    if (myTurn()) {
      if (ui.announced !== t.v) {
        ui.announced = t.v;
        el.live.textContent = 'Your turn: ' + (t.actorName || 'your hero');
        buzz(60);
      }
    } else { ui.announced = null; el.live.textContent = ''; }
    followTurn();
    try { heroMoments(prev); } catch (e) { dbg('error in hero moments: ' + e.message); }
    if (!render() && prev) { view = prev; render(); }
    // One line per view: what it was, how big, and how long opening, parsing and drawing took.
    const r1 = n => Math.round(n * 10) / 10, end = performance.now();
    const line = '< view ' + (nv.inCombat ? t.phase + ' v' + t.v + (t.youMayAct ? ' (you may act)' : '') : 'not in combat') +
      (tm ? ' · ' + Math.round(tm.size / 1024) + ' KB · ' + r1(end - tm.t0) + ' ms (open ' + r1(tm.open) + ', parse ' + r1(tm.parse) +
        ', draw ' + r1(end - tm.t0 - tm.open - tm.parse) + ')' : '') + (renders - drawn !== 1 ? ' · drawn ' + (renders - drawn) + ' times' : '');
    // "draw" is building the screen; "on screen" also counts the browser's own layout and paint, up to the next frame.
    let logged = false;
    const log = extra => { if (!logged) { logged = true; dbg(line + extra); } };
    if (tm && window.requestAnimationFrame) requestAnimationFrame(() => setTimeout(() => log(', on screen after ' + r1(performance.now() - tm.t0) + ' ms'), 0));
    setTimeout(() => log(''), 300);   // a hidden tab gets no frames
  }

  function onResult(msg) {
    const p = ui.pend, code = str(msg.code, 30);
    dbg('< result ' + code + (msg.duplicate === true ? ' (duplicate)' : ''));
    if (ui.mpend && msg.id === ui.mpend.m.id) { onManageResult(msg, code); return; }
    if (ui.dpend && msg.id === ui.dpend.m.id) { onDecResult(msg, code); return; }
    if (!p || msg.id !== p.m.id) return;
    clearPend();
    if (code === 'ok') {
      ui.doneV = p.v; ui.doneHero = p.m.hero; ui.skill = null; ui.banner = '';
      if (ext.hint && ext.hint.hero === p.m.hero) ext.hint = null;
      clearTimeout(doneTimer);
      // Safety net: if the same choice is still open long after "ok", let the player try again.
      doneTimer = setTimeout(() => { if (ui.doneV === p.v) { ui.doneV = null; render(); } }, DONE_HOLD);
    } else {
      ui.banner = str(msg.message, 200) || FALLBACK[code] || 'The host could not do that.';
    }
    render();
  }
