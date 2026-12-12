  // ---------- orders ----------
  function clearPend() { if (ui.pend) { clearTimeout(ui.pend.timer); ui.pend = null; } }
  function armPend(p) {
    clearTimeout(p.timer);
    p.timer = setTimeout(() => {
      if (ui.pend !== p || !live) return;       // offline: the view after reconnecting decides
      if (!p.resent && send(p.m)) { p.resent = true; dbg('no result in 3 s: same order sent again'); armPend(p); return; }
      clearPend();
      ui.banner = 'No answer from the host. Check the Shared Screen, then choose again.';
      render();
    }, ACT_WAIT);
  }

  function act(kind, skill, target) {
    if (!myTurn() || locked()) return;
    const t = view.turn, m = { type: 'act', id: newId(), v: t.v, kind, hero: t.actor };
    if (kind === 'skill') { m.skill = skill; m.target = target; }
    ui.banner = ''; ui.passAt = 0;
    if (!send(m)) { ui.banner = 'Not connected. Try again in a moment.'; render(); return; }
    const p = ui.pend = { m, v: t.v, sock: ws, resent: false, timer: 0 };
    acted();
    armPend(p);
    render();
  }

  function pickSkill(id) {
    if (!myTurn() || locked()) return;
    ui.off = null; ui.skill = id; ui.skillV = view.turn.v; ui.passAt = 0; ui.banner = ''; ui.aim = null; ui.unit = null;
    send({ type: 'look', skill: id });   // the host answers with what it does, and marks its targets on the Shared Screen
    render();
    const n = el.screen.querySelector('#self, button.legal');
    if (n) n.focus();
  }
  function onLook(m) {
    const l = { hero: idOrNull(m.hero), skill: str(m.skill, 80), why: str(m.why, 120), v: view ? view.turn.v : null, damage: str(m.damage, 80),
      effects: arr(m.effects).map(x => str(x, 160)).filter(Boolean).slice(0, 8), facts: arr(m.facts).map(x => str(x, 40)).filter(Boolean),
      targets: arr(m.targets).map(x => { x = obj(x); return { id: idOrNull(x.id), text: str(x.text, 80), notes: arr(x.notes).map(n => str(n, 60)).filter(Boolean).slice(0, 6), also: arr(x.also).filter(n => idOrNull(n) !== null) }; }) };
    const theirs = !myTurn() && l.hero === fol.hero && l.skill === fol.skill;
    if (theirs) fol.look = l;
    if (!theirs || ui.off && ui.off.hero === l.hero && ui.off.skill === l.skill) ui.look = l;   // what I am reading myself stays
    render();
  }
  // What a hero brings to the fight: the equipped skills, then the combat item. The game uses the item's own id for its move.
  function heroMoves(u) {
    const sh = u && u.sheet, it = sh && sh.combatItem;
    return !sh ? [] : sh.skills.filter(s => s.equipped).concat(it && it.id ? [{ id: it.id, name: it.name, desc: it.desc, icon: it.icon, kind: 'item' }] : []);
  }
  // A skill that cannot be used now (greyed out, or not that hero's turn): only read about it.
  function lookOff(hero, id) {
    const same = ui.off && ui.off.hero === hero && ui.off.skill === id;
    ui.off = same ? null : { hero, skill: id };
    if (view.turn.actor === hero) { ui.skill = null; ui.aim = null; }
    if (myTurn()) ui.unit = null;
    if (!same) send({ type: 'look', skill: id, hero });
    render();
  }
  function offCard() {
    const o = ui.off, u = o ? unitById(o.hero) : null, s = u && (heroMoves(u).find(x => x.id === o.skill) || fol.hero === o.hero && fol.skills.find(x => x.id === o.skill)) || null;
    return s ? h('div', { class: 'about', id: 'offabout', role: 'status' }, h('div', { class: 'uhead' }, h('b', null, s.name), h('span', null, u.name)), moveLines(ui.look && ui.look.hero === o.hero && ui.look.skill === s.id ? ui.look : null, s.desc), offExtras(u, s)) : null;
  }
  // What a move does, always in the same order: why not, numbers, effects, each target.
  function moveLines(lk, desc) {
    const named = id => { const u = unitById(id); return u ? u.name : '?'; };
    return [lk && lk.why ? h('p', { class: 'whynot', id: 'whynot' }, lk.why) : null,
      lk && (lk.damage || lk.facts.length) ? h('p', { class: 'dmg' }, [lk.damage].concat(lk.facts).filter(Boolean).join(' \u00b7 ')) : null,
      lk && lk.effects.length ? lk.effects.map(x => h('p', null, x)) : desc ? h('p', null, desc) : null,
      lk && lk.targets.some(x => x.text || x.notes.length) ? h('ul', { 'aria-label': 'Targets' }, lk.targets.filter(x => x.text || x.notes.length).map(x => h('li', null, h('b', null, named(x.id) + ': '),
        [x.text].concat(x.notes, x.also.length ? ['also reaches ' + [...new Set(x.also)].map(named).join(', ')] : []).filter(Boolean).join(' \u00b7 ')))) : null];
  }
  // ---------- Auto-Focus: in a fight the screen follows the hero whose turn it is, and what their player points at ----------
  const K_FOCUS = 'dd2ss.focus', fol = { hero: null, v: null, skills: [], skill: '', target: null, look: null, at: null };
  let autoFocus = store(K_FOCUS) !== '0', picked = '';   // picked: the skill selected on the Shared Screen
  // Works out what to follow. True = something changed. Once the order is given, what was picked stays until the next turn.
  function followTurn() {
    if (!view) return false;
    const t = view.turn, hero = autoFocus && view.inCombat ? view.heroes.find(u => u.id === t.actor) : null, was = [fol.hero, fol.v, fol.skill, fol.target].join('|');
    if (fol.at !== t.actor) {   // the next one's turn: back to them, unless something else is being read right now
      fol.at = t.actor;
      if (myTurn() || autoFocus && Date.now() - touchedAt > 3000) ui.unit = ui.off = null;
    }
    if (!hero || fol.hero !== hero.id || t.phase === 'choose' && fol.v !== t.v) {
      Object.assign(fol, { hero: hero ? hero.id : null, v: t.v, skills: [], skill: '', target: null, look: null });
    }
    if (hero && t.phase === 'choose') {
      fol.skills = t.skills;
      const own = seatInfo(t.owner), by = own && own.takeover ? 1 : t.owner, m = marks.find(x => x.seat === by), at = m ? m.name : '';
      const has = id => !!id && (t.skills.some(s => s.id === id) || heroMoves(hero).some(s => s.id === id));
      const pointing = at.indexOf('skill:') === 0 && has(at.slice(6)) ? at.slice(6) : '', skill = pointing || (has(picked) ? picked : '');
      if (skill !== fol.skill) {
        fol.skill = skill; fol.target = fol.look = null;
        if (!myTurn()) { if (ui.off && ui.off.hero === hero.id) ui.off = null; if (skill) send({ type: 'look', skill, hero: hero.id }); }
      }
      const s = t.skills.find(x => x.id === skill), aim = at.indexOf('unit:') === 0 ? +at.slice(5) : null;
      if (s && aim !== null && s.targets.indexOf(aim) >= 0) fol.target = aim;
      else if (pointing || !s || by === 1 && !at) fol.target = null;   // the host's mouse moved off it
    }
    return was !== [fol.hero, fol.v, fol.skill, fol.target].join('|');
  }
  const reach = id => { const s = !myTurn() && view.turn.phase === 'choose' && fol.hero === view.turn.actor && fol.skill ? fol.skills.find(x => x.id === fol.skill) : null; return !!s && s.targets.indexOf(id) >= 0; };
  // Whose moves and numbers show: whoever was tapped, else whose turn it is (Auto-Focus), else my own hero.
  let lastSubject = null;
  function subject() {
    const tapped = ui.unit != null ? unitById(ui.unit) : null, now = autoFocus || myTurn() ? unitById(view.turn.actor) : null;
    if (now) lastSubject = now.id;
    return tapped || now || autoFocus && unitById(lastSubject) || view.heroes.find(u => mine(u) && u.alive) || view.heroes[0] || null;
  }
  function followCard() {
    const u = fol.hero === null || !fol.skill || ui.unit != null ? null : unitById(fol.hero);
    const own = u && heroMoves(u).find(x => x.id === fol.skill), s = u && (own || fol.skills.find(x => x.id === fol.skill)), to = fol.target === null ? null : unitById(fol.target);
    return s ? h('div', { class: 'about', id: 'focusabout' }, h('div', { class: 'uhead' }, h('b', null, s.name + (to ? ' on ' + to.name : '')),
      h('span', null, view.turn.phase === 'choose' ? ((seatInfo(u.owner) || {}).takeover ? 'The host is' : seatName(u.owner) + (u.owner === view.you.seat ? ' are' : ' is')) + ' looking' : u.name + ' uses this')), moveLines(fol.look, own && own.desc)) : null;
  }
  // The moves frame: always seven places, always in the same order.
  function movesFrame(sk, lock) {
    const t = view.turn, me = myTurn(), u = me ? unitById(t.actor) : subject(), acting = !!u && u.id === t.actor, can = me ? t.skills : acting && fol.hero === u.id ? fol.skills : [];
    const known = heroMoves(u), all = known.map(s => can.find(x => x.id === s.id) || s).concat(can.filter(s => !known.some(x => x.id === s.id)));
    let tiles;
    if (u && !u.hero) tiles = (infos.has(u.id) ? infos.get(u.id).skills : []).slice(0, 7).map((x, i) => { const n = x.split(': ')[0], hid = n === 'Not seen yet'; return h('div', { class: 'skill read' + (hid ? ' off' : ''), title: x }, icon('e' + i, '', 'sk', ''), h('span', { class: 'nm' }, hid ? 'Not seen' : n)); });
    else tiles = all.map(s => {
      const i = can.indexOf(s), grey = can.length > 0 && i < 0 || me && !s.targets.length, read = ui.off && ui.off.hero === u.id && ui.off.skill === s.id;
      // One skill is picked out: mine (or the one I read). A partner's pick I follow stays marked, but lighter, while I read another.
      const mineRead = !!ui.off && ui.off.hero === u.id, followed = !me && acting && fol.skill === s.id;
      const on = me ? sk === s || read : read || followed && !mineRead, pic = icon('s' + s.id, s.icon, 'sk', '');
      const kids = [pic, h('span', { class: 'nm' }, s.name), s.kind && s.kind !== 'skill' ? h('span', { class: 'tag' }, s.kind) : null];
      if (!me || i < 0) return btn({ disabled: me && lock, class: 'skill' + (grey ? ' off' : '') + (on ? ' sel' : followed ? ' follow' : ''), 'data-off': s.id, 'data-k': 'x' + s.id, 'aria-label': s.name + (grey ? ': cannot be used now. Tap to see why' : ': tap to read'), click: () => lookOff(u.id, s.id) }, kids);
      const b = btn({ class: 'skill' + (on ? ' sel' : '') + (grey ? ' off' : ''), 'data-skill': s.id, 'data-k': 's' + s.id, 'aria-pressed': sk === s ? 'true' : 'false', disabled: lock }, kids, i < 9 && !sk && h('span', { class: 'kh', 'aria-hidden': 'true' }, i + 1));
      if (!s.targets.length) { b.addEventListener('click', () => lookOff(t.actor, s.id)); return b; }
      const onSelf = s.targets.length === 1 && s.targets[0] === t.actor;   // nothing to aim at: holding the skill itself uses it
      return tapHold(b, () => { if (ui.skill === s.id) changeSkill(); else pickSkill(s.id); }, () => { if (onSelf) act('skill', s.id, t.actor); else pickSkill(s.id); }, () => false);
    });
    while (tiles.length < 7) tiles.push(h('div', { class: 'skill read off', 'aria-hidden': 'true' }));
    return h('div', { class: 'skills', id: 'skills', 'data-who': u ? u.id : 0, style: '--n:' + tiles.length }, tiles);
  }
  // The same rows for everyone; only the values change.
  const infos = new Map(), RESIST = ['Bleed', 'Blight', 'Burn', 'Stun', 'Move', 'Debuff', 'Disease', 'Death'];
  let askedInfo = '';
  function unitCard(u) {
    if (!u) return h('p', { class: 'dim' }, 'Watch the Shared Screen\u2026');
    const key = JSON.stringify([u.id, u.hp, u.stress, u.status, view.turn.v, view.turn.actor]);
    if (key !== askedInfo && send({ type: 'look', actor: u.id, quiet: 1 })) askedInfo = key;
    const q = infos.get(u.id), fact = (k, v, res) => h('span', glossAttrs(res ? k + ' resist' : k), k, h('b', null, v === '' || v == null ? '\u2013' : v)), short = v => (/[-+]?\d+%/.exec(v) || [v])[0];
    const res = q ? q.resists : [], of = k => res.find(x => x.label.toLowerCase().indexOf(k.toLowerCase()) === 0), rest = res.filter(x => !RESIST.some(k => of(k) === x));
    const moves = u.hero ? (myTurn() && u.id !== view.turn.actor ? heroMoves(u).map(s => s.name + (s.desc ? ': ' + s.desc : '')) : []) : q ? q.skills.filter(x => x !== 'Not seen yet') : [];
    return h('div', { class: 'unit', id: 'unit', 'data-for': u.id, role: 'status' },
      h('div', { class: 'uhead' }, h('b', null, u.name + (u.cls ? ' (' + u.cls + ')' : '')), h('span', null, u.hero ? (u.owner === view.you.seat ? 'Your hero' : ownerName(u)) : 'Enemy')),
      h('div', { class: 'ustats' }, fact('Health', u.hp + '/' + u.hpMax), fact('Stress', u.hero ? u.stress + '/10' : ''), fact('Speed', q && q.speed), fact('Rank', u.rank || ''),
        RESIST.map(k => fact(k === 'Death' ? 'Deathblow' : k, of(k) && short(of(k).value), true)), rest.map(x => fact(x.label, short(x.value)))),
      h('h3', null, 'Effects'), effectList(q && q.lines.length ? q.lines : u.status.map(statusText)) || h('p', null, 'None'),
      moves.length ? [h('h3', null, 'Skills'), h('ul', null, moves.map(x => h('li', null, x)))] : null, unitExtras(u));
  }
  const infoBox = h('div', { id: 'info' });
  let infoKey = '', infoTop = 0;
  infoBox.addEventListener('scroll', () => { if (infoBox.isConnected) infoTop = infoBox.scrollTop; });
  function infoFrame(move) {
    const u = subject(), body = (ui.off ? offCard() : null) || ui.unit == null && (move || (myTurn() ? null : followCard())) || unitCard(u), n = Array.isArray(body) ? body : [body];
    const key = ui.off ? 'o' + ui.off.hero + ui.off.skill : ui.unit == null && move ? 'm' + ui.skill : n[0].id + (n[0].id === 'focusabout' ? fol.skill : u ? u.id : '');
    if (key !== infoKey) { infoKey = key; infoTop = 0; }
    infoBox.replaceChildren(...[ui.banner && myTurn() ? h('div', { class: 'banner', id: 'banner', role: 'alert' }, h('p', null, ui.banner), btn({ id: 'dismiss', 'data-k': 'dismiss', click: () => { ui.banner = ''; render(); } }, 'OK')) : null,
      ui.dbanner ? dBanner() : null, view.heroes.some(x => x.owner === view.you.seat) ? null : h('p', { class: 'dim' }, 'No heroes are assigned to you yet.'), n].flat(4).filter(Boolean));
    return infoBox;
  }
  function fightScreen(head, legal, sk, move, lock) {
    const armed = ui.passAt && Date.now() - ui.passAt <= PASS_WINDOW, may = myTurn() && view.turn.canPass;
    return [orderRow(), h('div', { class: 'fstat' }, head,
      btn({ class: 'quiet', id: 'pass', 'data-k': 'pass', disabled: lock || !may, click: () => passTap(false) }, armed && may ? 'Tap again to pass' : 'Pass turn', ' ', h('span', { class: 'kh', 'aria-hidden': 'true' }, armed && may ? 'P' : 'P P')), retreatBtn(myTurn() && lock)),
      field(legal, lock), movesFrame(sk, lock), infoFrame(move)];
  }
  // What the host said about the skill picked now; null until it answers (or if it never does).
  const lookNow = () => ui.look && view && ui.look.skill === ui.skill && ui.look.hero === view.turn.actor && ui.look.v === view.turn.v ? ui.look : null;
  function changeSkill() {
    const was = ui.skill;
    ui.skill = null;
    render();
    const n = [...el.screen.querySelectorAll('button[data-skill]')].find(b => b.getAttribute('data-skill') === was);
    if (n) n.focus();
  }
  function passTap(fromKey) {
    if (!myTurn() || locked() || !view.turn.canPass) return;
    const now = Date.now();
    if (ui.passAt && now - ui.passAt <= PASS_WINDOW) {
      if (!fromKey && now - ui.passAt < 250) return;   // a bounced double tap is not a confirmation
      act('pass');
      return;
    }
    ui.passAt = now;
    clearTimeout(passTimer);
    passTimer = setTimeout(() => { if (ui.passAt === now) { ui.passAt = 0; render(); } }, PASS_WINDOW);
    render();
  }

  // Keep the screen awake while it is your turn and for a minute after your last action. Only possible on a secure
  // page (https or localhost); everything is guarded so a refusal can never break the controller.
  function acted() { lastAction = Date.now(); clearTimeout(wakeTimer2); wakeTimer2 = setTimeout(syncWake, WAKE_HOLD + 500); }
  function syncWake() {
    try {
      if (window.isSecureContext !== true || !navigator.wakeLock || typeof navigator.wakeLock.request !== 'function') return;
      const want = document.visibilityState === 'visible' && !!view && live;   // a phone that sleeps drops out of the game
      if (want && !wakeLock && !wakeBusy) {
        wakeBusy = true;
        navigator.wakeLock.request('screen').then(lock => {
          wakeBusy = false; wakeLock = lock;
          try { lock.addEventListener('release', () => { if (wakeLock === lock) wakeLock = null; }); } catch (e) {}
          syncWake();
        }, () => { wakeBusy = false; });
      } else if (!want && wakeLock) {
        const lock = wakeLock;
        wakeLock = null;
        Promise.resolve(lock.release()).catch(() => {});
      }
    } catch (e) { wakeBusy = false; }
  }

  function submitPin(digits) {
    if (pinValue || !/^\d{6}$/.test(digits)) return;
    pinValue = digits; ui.pinDraft = ''; ui.pinMsg = ''; ui.pinTries = null;
    if (ws && ws.readyState === 1 && conn && (conn.hi || !conn.chan)) sendHello();   // same connection when there is one
    else { attempt = 0; connect(); }
    render();
  }
  function pinScreen() {
    const busy = !!pinValue;
    const input = h('input', { id: 'pin', 'data-k': 'pin', type: 'text', inputmode: 'numeric', pattern: '[0-9]*', autocomplete: 'one-time-code',
      maxlength: 16, 'aria-label': '6-digit PIN', placeholder: '••••••', disabled: busy });
    input.value = busy ? pinValue : ui.pinDraft;
    const go = btn({ class: 'primary', id: 'pinGo', type: 'submit', disabled: busy || ui.pinDraft.length !== 6 }, busy ? 'Checking…' : 'Join');
    // Typing, pasting ("123 456") and the phone's one-time-code suggestion all end up here.
    input.addEventListener('input', () => {
      const d = input.value.replace(/\D/g, '').slice(0, 6);
      if (input.value !== d) input.value = d;
      ui.pinDraft = d;
      go.disabled = d.length !== 6;
      if (d.length === 6) submitPin(d);
    });
    const form = h('form', { novalidate: true }, input, go);
    form.addEventListener('submit', e => { e.preventDefault(); submitPin(ui.pinDraft); });
    // The host's sentence usually says how many tries are left; add the number only when it does not.
    const says = /tr(y|ies) left/i.test(ui.pinMsg);
    const note = [ui.pinMsg, ui.pinTries !== null && !says ? ui.pinTries + (ui.pinTries === 1 ? ' try left.' : ' tries left.') : ''].filter(Boolean).join(' ');
    return h('div', { class: 'msg' }, everLive ? null : logo, h('h1', null, 'Enter the PIN'),
      h('p', null, 'The host can see the PIN on their screen.'),
      note ? h('p', { class: 'why', id: 'pinMsg', role: 'alert' }, note) : null,
      form,
      lnaMay() && !(busy && !live && attempt > 1) ? h('p', { class: lnaDenied ? 'why' : 'dim', id: 'lnaTip' }, lnaDenied ? LNA_BLOCKED : LNA_TIP) : null,
      busy && !live && attempt > 1 ? h('p', { class: netNote() === LNA_BLOCKED || netNote() === LAN_LOST ? 'why' : 'dim' }, netNote()) : null);
  }

  function saveName(value) {
    const v = clean(value);
    if (!v) return;
    name = v; store(K_NAME, v);
    ui.naming = false;
    if (live) send({ type: 'rename', name });
    else connect();
    render();
  }
