  // ---------- app feel: logo and full screen ----------
  const logo = h('img', { class: 'logo', src: AT + 'icon/brand/logo.png', alt: 'DD2 Couch Co-op+', draggable: 'false' });
  logo.addEventListener('error', () => { logo.hidden = true; });
  // Phones and tablets only, and only where the browser allows it (iPhones do not). Once on, a tap brings it back after a
  // reload. The phone's Back button leaves full screen first: that counts as one step back in the game.
  const K_FULL = 'dd2ss.full', root = document.documentElement;
  const canFull = !!root.requestFullscreen && document.fullscreenEnabled === true && !!window.matchMedia && matchMedia('(pointer: coarse)').matches;
  function goFull() {
    if (!canFull || document.fullscreenElement) return;
    try { Promise.resolve(root.requestFullscreen({ navigationUI: 'hide' })).catch(() => {}); } catch (e) {}
  }
  if (canFull) {
    document.addEventListener('click', e => {
      const b = e.target.closest ? e.target.closest('button') : null;
      if (b && (b.id === 'join' && !everLive || b.id === 'fullBtn')) store(K_FULL, '1');
      if (store(K_FULL) === '1') goFull();
    }, true);
    // Only the controller's own full screen leaving counts as Back: the Watch picture's full screen (on top of it, or
    // alone) does not.
    let fullWas = document.fullscreenElement;
    document.addEventListener('fullscreenchange', () => {
      const was = fullWas;
      fullWas = document.fullscreenElement;
      if (!fullWas && was === root && document.visibilityState === 'visible' && !goBack()) store(K_FULL, '');   // nothing to go back from: they want out
      foot();
    });
  }

  // ---------- screens ----------
  function msgScreen(title, text, opts) {
    opts = opts || {};
    return h('div', { class: 'msg', role: 'status' }, !live && !everLive || live && status !== 'seated' ? logo : null,
      opts.spin && h('div', { class: 'spin', 'aria-hidden': 'true' }),
      h('h1', null, title), text && h('p', opts.bad ? { class: 'why', id: opts.bad === true ? 'lnaBlocked' : opts.bad, role: 'alert' } : null, text),
      opts.btn && btn({ class: 'primary', id: 'again', click: opts.click }, opts.btn));
  }

  // Typed code: "Type the code from the host's screen" on a room page with no key.
  function codeScreen() {
    const busy = tc.busy && !tc.quiet;
    if (busy) return msgScreen('Checking the code…', 'This takes a moment. The game checks the code without it ever being sent.', { spin: true });
    const input = h('input', { id: 'code', 'data-k': 'code', type: 'text', maxlength: 11, autocomplete: 'off', autocapitalize: 'characters',
      autocorrect: 'off', spellcheck: 'false', enterkeyhint: 'go', 'aria-label': 'Code from the host\'s screen', placeholder: 'K7MP-3QXD',
      'aria-describedby': tc.err ? 'codeMsg' : null });
    input.value = tc.draft;
    const go = btn({ class: 'primary', id: 'codeGo', type: 'submit', disabled: !tc.draft.trim() }, 'Join');
    input.addEventListener('input', () => { tc.draft = input.value; go.disabled = !tc.draft.trim(); });
    const form = h('form', { novalidate: true }, input, go);
    form.addEventListener('submit', e => { e.preventDefault(); joinByCode(tc.draft); });
    return h('div', { class: 'msg' }, logo, h('h1', null, badLink ? 'This link is incomplete' : 'Join the game'),
      h('p', null, 'Type the code from the host\'s screen.'),
      tc.err ? h('p', { class: 'why', id: 'codeMsg', role: 'alert' }, tc.err) : null,
      form,
      h('p', { class: 'dim' }, 'Or open the full link from the host, or scan the code on their screen.'));
  }

  function nameScreen() {
    const input = h('input', { id: 'name', type: 'text', maxlength: 24, autocomplete: 'nickname', autocapitalize: 'words',
      enterkeyhint: 'go', 'aria-label': 'Your name', placeholder: 'Your name' });
    input.value = name;
    const form = h('form', { novalidate: true }, input,
      btn({ class: 'primary', id: 'join', type: 'submit' }, everLive ? 'Save name' : WATCH ? 'Watch' : 'Play'),
      everLive && btn({ class: 'quiet', id: 'cancel', click: () => { ui.naming = false; render(); } }, 'Cancel'));
    // An empty name does nothing in the game, so say what is missing. In place: this screen is not redrawn while typing.
    const need = h('p', { class: 'why', id: 'nameMsg', role: 'alert', hidden: true }, 'Type a name first');
    input.addEventListener('input', () => { need.hidden = true; });
    form.addEventListener('submit', e => { e.preventDefault(); if (clean(input.value)) saveName(input.value); else { need.hidden = false; try { input.focus(); } catch (x) {} } });
    return h('div', { class: 'msg' }, everLive ? h('h1', null, 'Change your name') : logo,
      everLive ? h('p', null, 'This name is shown on the Shared Screen.') : null, form, need,
      lnaMay() ? h('p', { class: lnaDenied ? 'why' : 'dim', id: 'lnaTip' }, lnaDenied ? LNA_BLOCKED : LNA_TIP) : null, everLive ? null : h('img', { class: 'by', src: AT + 'icon/brand/studio.png', alt: 'Ashmatonia Studios', draggable: 'false' }));
  }

  function bar(u) {
    const pct = u.hpMax > 0 ? Math.max(0, Math.min(100, Math.round(100 * u.hp / u.hpMax))) : 0;
    const i = h('i'); i.style.width = pct + '%';
    return h('span', { class: 'bar', 'aria-hidden': 'true' }, i);
  }

  function heroCard(u) {
    const pips = h('span', { class: 'pips', 'aria-hidden': 'true' });
    for (let i = 0; i < 10; i++) pips.appendChild(h('i', { class: i < u.stress ? 'on' : null }));
    return h('div', { class: 'card', 'data-hero': u.id },
      h('div', { class: 'ctop' }, icon('c' + u.id, u.icon, 'un', initial(u.name)),
        h('div', null, h('b', null, u.name), u.cls && h('span', { class: 'dim' }, u.cls))),
      u.alive || body(u) ? bar(u) : null,
      h('div', { class: 'line2' }, h('span', { class: 'num' }, u.alive ? 'HP ' + u.hp + '/' + u.hpMax : body(u) ? 'Dead, the corpse has HP ' + u.hp + '/' + u.hpMax : 'Dead'),
        h('span', { class: 'num' }, 'Stress ' + u.stress)),
      pips);
  }
  function myCards() {
    const mine = view.heroes.filter(u => u.owner === view.you.seat);
    return [h('h2', null, 'Your heroes'),
      mine.length ? h('div', { class: 'cards' }, mine.map(heroCard)) : h('p', { class: 'dim' }, 'You have no hero right now. Tap Party below to ask for one. A new hero can join at the next Inn.')];
  }

  // Turn order: small tiles. A tap highlights that character on the Shared Screen and opens their stats; a second tap closes them.
  function lookUnit(id) {
    ui.unit = ui.unit === id ? null : id;
    ui.off = null;
    send({ type: 'look', actor: ui.unit === null ? 0 : id });
    render();
  }
  function onUnit(m) {
    if (infos.size > 60) infos.clear();
    infos.set(idOrNull(m.id), { speed: str(m.speed, 12), resists: arr(m.resists).map(x => { x = obj(x); return { label: str(x.label, 30), value: str(x.value, 12) }; }).filter(x => x.label).slice(0, 12),
      lines: arr(m.lines).map(x => str(x, 200)).filter(Boolean).slice(0, 14), skills: arr(m.skills).map(x => str(x, 200)).filter(Boolean).slice(0, 8) });
    if (shown === 'turn' || shown === 'wait') render();
  }
  function orderRow() {
    const you = view.you.seat;
    if (!view.order.length) return null;
    return [h('ol', { class: 'order', id: 'order', 'aria-label': 'Turn order' }, view.order.map((id, i) => {
      const u = unitById(id);
      if (!u || !u.alive) return null;
      const mine = u.hero && u.owner === you, now = id === view.turn.actor;
      return h('li', { class: (u.hero ? '' : 'foe ') + (mine ? 'mine ' : '') + (now ? 'now' : '') },
        btn({ class: ui.unit === id ? 'seen' : '', 'data-order': id, 'data-k': 'or' + i + ':' + id, 'aria-pressed': ui.unit === id ? 'true' : 'false', click: () => lookUnit(id) },
          icon('or' + i + ':' + id, u.icon, 'un', initial(u.name)), h('span', { class: 'on' }, u.name), h('span', { class: 'sr' }, (mine ? ' (you)' : '') + (now ? ', acting now' : ''))));
    }))];
  }
  const noticeList = () => [];   // the log lives in the footer, on every tab
  function drawNotices(on) {
    const all = on && view ? view.notices.slice(-30).reverse() : [];
    $('logbar').hidden = !all.length;
    if (!all.length) $('noticePanel').hidden = true;
    $('lastNotice').textContent = all[0] || '';
    $('notices').replaceChildren(...all.map(t => h('li', null, t)));
  }

  function lobby() {
    const me = view.you;
    return [
      h('div', { class: 'big' }, h('h1', null, 'Look at the Shared Screen'),
        h('p', null, 'You are seat ' + me.seat + (me.name ? ' · ' + me.name : '') + (me.isHost ? ' (host)' : '') + '. Your controls appear here when a fight starts.')),
      myCards(),
      h('h2', null, 'Players'),
      h('ul', { class: 'list', id: 'seats' }, view.seats.map(s => h('li', null,
        'Seat ' + s.seat + ' · ' + (s.name || 'open') + (s.seat === me.seat ? ' (you)' : '') + ': ' +
        (s.state === 'connected' ? 'connected' : 'away') + (s.takeover ? ', host is acting for them' : ''))))
    ];
  }

  function waitScreen() {
    const t = view.turn, me = view.you;
    let big = 'Watch the Shared Screen…', sub = '';
    const mineNow = seatInfo(me.seat);
    if (t.phase === 'acting' && ui.doneHero !== null && ui.doneHero === t.actor) big = 'Done. Watch the Shared Screen';
    else if (t.phase === 'choose') {
      if (t.owner === me.seat && mineNow && mineNow.takeover) big = 'The host is playing ' + (t.actorName || 'your hero') + ' for you';   // "Play for Them" is on for my seat
      else if (t.owner === me.seat) { big = 'Waiting for the game…'; sub = t.actorName; }
      else if (t.ownerName && t.actorName) big = t.ownerName + ' is choosing for ' + t.actorName;
      else if (t.actorName) big = t.actorName + ' is choosing';
    } else if (t.phase === 'enemy') { big = 'Enemy turn'; sub = t.actorName || 'Watch the Shared Screen.'; }
    else if (t.phase === 'acting' && t.actorName) { big = t.actorName + ' is acting'; sub = 'Watch the Shared Screen.'; }
    return fightScreen(h('div', { class: 'head', id: 'calm', role: 'status' }, h('h1', null, big), sub && h('p', null, sub)), null, null, null, true);
  }

  // Four slots per side. Ranks 1-4 map to fixed slots; if the ranks make no sense, fall back to a plain sorted list.
  // The living take their slots first; the dead (corpses, fallen heroes) fill free slots. A dead unit that is a legal
  // target must never be hidden, so if it cannot be placed we also fall back to the list.
  function layout(units, legal) {
    // A large enemy stands on more than one rank: its first slot is drawn wider, the others are 'taken' and not drawn.
    const slots = [null, null, null, null], inRange = u => u.rank >= 1 && u.rank <= 4;
    let tidy = true;
    units.filter(u => u.alive).forEach(u => { if (inRange(u) && !slots[u.rank - 1]) slots[u.rank - 1] = u; else tidy = false; });
    units.filter(u => u.alive && inRange(u)).forEach(u => { for (let r = u.rank; r < Math.min(4, u.rank - 1 + u.size); r++) { if (slots[r]) break; slots[r] = 'taken'; } });
    units.filter(u => !u.alive).forEach(u => {
      if (inRange(u) && !slots[u.rank - 1]) slots[u.rank - 1] = u;
      else if (legal && legal.has(u.id)) tidy = false;
    });
    if (tidy) return slots;
    const list = units.filter(u => u.alive || (legal && legal.has(u.id))).sort((a, b) => a.rank - b.rank);
    while (list.length < 4) list.push(null);
    return list;
  }

  // Two letters until the game's own picture is in. These would all read "Bl".
  const SHORT = { block: 'Bk', blind: 'Bn', bleed: 'Bd', blight: 'Bt' };
  const short = n => SHORT[n.toLowerCase()] || n.slice(0, 2);
  const statusText = q => q.name + (q.tone === 'dot' || q.turns ? ' ' + q.n + (q.turns ? ' for ' + q.turns + (q.turns === 1 ? ' turn' : ' turns') : '') : q.n > 1 ? ' x' + q.n : '');
  const body = u => !u.alive && u.hp > 0;   // a corpse: dead, but it has health and stays in the way until that is gone
  function slot(u, i, hero, legal, lock) {
    const side = hero ? 'hero' : 'foe';
    if (u === 'taken') return null;
    if (!u) return h('div', { class: 'slot empty ' + side }, h('span', { class: 'sr' }, 'Rank ' + (i + 1) + ' empty'));
    const t = view.turn, mine = hero && u.owner === view.you.seat, acting = u.id === t.actor;
    const ok = !!legal && legal.has(u.id);   // the server decides: a corpse can be a legal target
    const key = hero ? 'QWER'.charAt(u.rank - 1) : String(u.rank);
    const near = !legal && reach(u.id), lk = ok ? lookNow() : near ? fol.look : null, seen = lk && lk.targets.find(x => x.id === u.id), hit = seen ? seen.text.split(' · ')[0].replace(' damage', '').replace('heals ', '+') : '';
    const kids = [
      icon('t' + u.id, u.icon, 'un', initial(u.name)),
      h('span', { class: 'nm' }, u.name),
      h('span', { class: 'sr' }, ' Rank ' + u.rank + (mine ? ', yours' : '') + '. '),
      h('span', { class: 'num' }, u.alive || body(u) ? u.hp + '/' + u.hpMax : 'Dead'),
      u.alive || body(u) ? bar(u) : null,
      hero && u.alive ? h('span', { class: 'pips', title: 'Stress ' + u.stress }, h('span', { class: 'sr' }, 'Stress ' + u.stress), Array.from({ length: 10 }, (x, n) => h('i', { class: n < u.stress ? 'on' : '' }))) : null,
      hit ? h('span', { class: 'hit' }, hit) : null,
      u.alive ? h('span', { class: 'marks' }, u.status.map(q => h('span', { class: 'mk ' + (q.tone === 'good' || q.tone === 'bad' || q.tone === 'dot' ? q.tone : '') + (q.icon ? ' pic' : ''), title: statusText(q) },
        h('span', { class: 'sr' }, statusText(q) + '. '), q.icon ? icon('m' + u.id + q.name, q.icon, 'mkp', short(q.name)) : h('span', { 'aria-hidden': 'true' }, short(q.name)),
        q.n > 1 ? h('sup', { 'aria-hidden': 'true' }, q.n) : null))) : null,
      ok && u.rank >= 1 && u.rank <= 4 ? h('span', { class: 'kh', 'aria-hidden': 'true' }, key) : null
    ];
    const cls = 'slot ' + side + (u.alive ? '' : body(u) ? ' dead body' : ' dead') + (u.alive && u.size > 1 ? ' big' + u.size : '') + (u.door ? ' door' : '') + (mine ? ' mine' : '') + (acting ? ' acting' : '') + (ok ? ' legal' : '');
    if (!legal) return btn({ class: cls + (ui.unit === u.id ? ' seen' : '') + (near ? ' reach' : '') + (near && fol.target === u.id ? ' aim' : ''), 'data-unit': u.id, 'data-k': 'u' + u.id, disabled: lock && myTurn(), 'aria-label': u.name + ': tap to see ' + (hero ? 'skills and stats' : 'stats'), click: () => lookUnit(u.id) }, kids);
    return tapHold(btn({ class: cls + (ok && ui.aim === u.id ? ' aim' : ''), 'data-target': u.id, 'data-k': 't' + u.id, disabled: !ok || lock,
      'aria-label': (ok ? 'Target ' : '') + u.name + ', ' + (hero ? 'ally' : 'enemy') + ' rank ' + u.rank + ', ' + u.hp + ' of ' + u.hpMax + ' health' +
        (hero ? ', stress ' + u.stress : '') + (ok ? '' : ', not a legal target') }, kids), () => lookTarget(u.id), () => act('skill', ui.skill, u.id), () => ui.aim === u.id);
  }

  function field(legal, lock) {
    const heroes = layout(view.heroes, legal).map((u, i) => slot(u, i, true, legal, lock)).reverse();   // rank 4 … 1
    const foes = layout(view.enemies, legal).map((u, i) => slot(u, i, false, legal, lock));             // rank 1 … 4
    return h('div', { class: 'field', id: 'field' },
      h('div', { class: 'side us' }, h('h2', null, 'Heroes', h('span', { class: 'sr' }, ' · back to front')), h('div', { class: 'row', id: 'allies' }, heroes)),
      h('div', { class: 'side them' }, h('h2', null, 'Enemies', h('span', { class: 'sr' }, ' · front to back')), h('div', { class: 'row', id: 'foes' }, foes)));
  }

  function turnScreen() {
    const t = view.turn, me = view.you, busy = !!ui.pend, done = ui.doneV !== null && ui.doneV === t.v, lock = busy || done;
    const hero = unitById(t.actor);
    const sk = ui.skill != null ? t.skills.find(s => s.id === ui.skill) : null;
    if (!sk) ui.skill = null;
    const takeover = me.isHost && t.owner !== null && t.owner !== me.seat;
    const fresh = ui.shownV !== t.v;   // animate the header only when the turn first appears, not on every redraw
    ui.shownV = t.v;
    const head = h('div', { class: 'head mine' + (fresh ? ' in' : ''), id: 'head' },
      lock ? h('div', { class: 'eyebrow state', id: 'state', role: 'status' }, busy ? 'Sending\u2026' : 'Done. Watch the Shared Screen') : h('div', { class: 'eyebrow' }, 'YOUR TURN', takeover && ' \u00b7 ', takeover && h('span', { id: 'takeover' }, 'Acting for ' + (t.ownerName || 'seat ' + t.owner))),
      h('h1', null, t.actorName || (hero && hero.name) || 'Your hero', hero && hero.cls ? h('span', { class: 'cls' }, ' (' + hero.cls + ')') : null));
    const self = !!sk && sk.targets.length === 1 && sk.targets[0] === t.actor;
    let move = null;
    if (sk) {
      const lk = lookNow(), own = heroMoves(hero).find(x => x.id === sk.id);
      move = [h('div', { class: 'picked' },
        h('div', null, h('b', { id: 'pickedName' }, sk.name), h('span', { class: 'dim', id: 'pickedHow' }, self ? (ui.keepHold === sk.id + ':' + t.v ? 'Keep holding\u2026' : 'Hold to use') : ui.aim !== null && sk.targets.indexOf(ui.aim) >= 0 ? 'Hold ' + (unitById(ui.aim) || { name: 'the target' }).name + ' to use' : 'Tap a target to look, hold to use')),
        self ? tapHold(btn({ class: 'primary', id: 'self', 'data-k': 'self', disabled: lock }, 'Hold to use ', h('span', { class: 'kh', 'aria-hidden': 'true' }, 'Enter')), () => { ui.keepHold = sk.id + ':' + t.v; render(); }, () => act('skill', sk.id, t.actor), () => true) : null,
        btn({ id: 'change', 'data-k': 'change', disabled: lock, click: changeSkill }, 'Cancel ', h('span', { class: 'kh', 'aria-hidden': 'true' }, 'Esc'))),
        lk || own && own.desc ? h('div', { class: 'about', id: 'about' }, moveLines(lk, own && own.desc)) : null];
    }
    return fightScreen(head, sk && !self ? new Set(sk.targets) : null, sk, move, lock);
  }
