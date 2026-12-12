  // ---------- group decisions (docs/group-decisions.md): votes, the dice, ready checks, place cards ----------
  const seatCls = n => 's' + ((((n - 1) % 8) + 8) % 8 + 1);
  const seatInfo = n => view.seats.find(x => x.seat === n) || null;
  const seatName = n => { if (n === view.you.seat) return 'You'; const x = seatInfo(n); return (x && x.name) || 'Seat ' + n; };
  const seatHere = n => { const x = seatInfo(n); return n === view.you.seat || !x || x.state === 'connected'; };
  // Who is being waited for, always by name. The host waits for a phone that has gone quiet (in a pocket, behind
  // another app), so it is named too, with a hint at why nothing is coming from it.
  const ASLEEP = '(phone asleep?)';
  // A vote waits for an away player until they are back or the host acts. Said under the names, so nobody wonders.
  const AWAY_HOLDS = () => view.you.isHost ? 'The vote waits until they are back, or until you press Play for Them or Remove.'
    : 'The vote waits until they are back, or until the host presses Play for Them or Remove in the F8 panel.';
  const waitName = (n, you) => (you && n === view.you.seat ? you : seatName(n)) + (seatHere(n) ? '' : ' ' + ASLEEP);
  const waitPill = n => seatHere(n) ? seatPill(n) : [seatPill(n, '', ' off'), h('span', { class: 'asleep' }, ASLEEP)];
  const seatPill = (n, mark, extra) => h('span', { class: 'sb ' + seatCls(n) + (extra || '') }, h('b', null, n), (mark ? mark + ' ' : '') + seatName(n));
  const reducedMotion = () => calm();   // the phone's setting, or "Less motion" in Settings (comfort settings)
  const decDone = [];          // ids already shown to the end: never shown (or rolled) again
  let decTimer = 0, flickTimer = 0, holdTimer = 0, holdActive = false, renderLater = false, retreatAt = 0, retreatTimer = 0;

  const SVG = 'http://www.w3.org/2000/svg';
  const GLYPHS = {
    candle: 'M9 21v-9h6v9zM7 21h10M12 12V9.500M12 9.500c-2.500-1.500-1.500-4 0-6.500 1.500 2.500 2.500 5 0 6.500',
    loathing: 'M2 12c5-7 15-7 20 0-5 7-15 7-20 0zM12 8.500v7',
    contract: 'M12 4a8 8 0 100 16 8 8 0 000-16zM12 1v6M12 17v6M1 12h6M17 12h6',
    fork: 'M12 21v-7M12 14L6 4M12 14l6-10M3.5 6.5L6 4l3 1M20.5 6.5L18 4l-3 1',
    node: 'M12 21V3M12 5h7l2 2.5-2 2.5h-7M12 12H6l-2 2.5L6 17h6',
    region: 'M2 20l6-11 4 6 3-4 7 9zM8 9V4l3 1.5L8 7',
    confession: 'M12 3c1 3 5 5 5 10a5 5 0 0 1-10 0c0-2 1-3 2-4 0 2 1 3 2 3 0-3-1-5 1-9z',
    shrine: 'M5 21V10a7 7 0 0 1 14 0v11M3 21h18M9 21v-8a3 3 0 0 1 6 0v8',
    lair: 'M3 20c0-9 4-15 9-15s9 6 9 15M3 20h18M8 20l1.5-4 1.5 4M13 20l1.5-4 1.5 4',
    recruit: 'M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM2 21c0-4 3-7 7-7s7 3 7 7M19 8v6M16 11h6',
    ready: 'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM7.5 12.5l3 3 6-7',
    generic: 'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.7.4-1 1-1 1.7M12 17v.5',
    inn: 'M3 11l9-7 9 7M5 10v10h14V10M10 20v-6h4v6',
    hospital: 'M9 3h6v6h6v6h-6v6H9v-6H3V9h6z',
    hoarder: 'M3 10a4 4 0 0 1 4-4h10a4 4 0 0 1 4 4v9H3zM3 12h18M12 11v3',
    road: 'M8 21L10 3M16 21L14 3M12 5v3M12 11v3M12 17v3'
  };
  function svgEl(tag, attrs) {
    const n = document.createElementNS(SVG, tag);
    for (const k in attrs) n.setAttribute(k, attrs[k]);
    return n;
  }
  function glyph(name) {
    const s = svgEl('svg', { viewBox: '0 0 24 24', width: 28, height: 28, 'aria-hidden': 'true' });
    s.appendChild(svgEl('path', { d: GLYPHS[name] || GLYPHS.generic, fill: 'none', stroke: 'currentColor', 'stroke-width': 1.7, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }));
    return s;
  }
  // A d20 seen from the front: a hexagon outline around one upright face.
  // The dice pictures are fetched once, ahead of the first roll. Until both are in the drawn die is used.
  let diceArt = 0;
  function loadDice() {
    if (loadDice.asked) return;
    let frames = '';   // 40 pictures, 8 x 5, evenly spaced: the slowing down is in the pictures
    for (let f = 0; f < 40; f++) frames += (f * 2.5) + '%{background-position:' + ((f % 8) * 100 / 7).toFixed(3) + '% ' + Math.floor(f / 8) * 25 + '%}';
    document.head.appendChild(h('style', null, '@keyframes diceroll{' + frames + '}'));
    loadDice.asked = ['a', 'b'].map(n => { const i = new Image(); i.onload = () => { diceArt++; }; i.src = AT + 'icon/dice/' + n + '.png'; return i; });
  }
  const diceUrl = (seat, n) => AT + 'icon/dice/' + (seat % 2 ? 'a' : 'b') + '_' + n + '.png';
  function dieEl(seat, value, cls, delayMs, land) {
    if (diceArt === 2) {
      const roll = h('i', { class: 'diebody' }), n = Number(land);
      const num = n >= 1 && n <= 20 ? h('i', { class: 'num' }) : null;   // the same pictures with that number on the face that ends on top
      if (num) num.style.backgroundImage = 'url(' + diceUrl(seat, n) + ')';
      if (delayMs) [roll, num].forEach(x => { if (x) x.style.animationDelay = '-' + Math.round(delayMs) + 'ms'; });   // a redraw must not restart the tumble
      return h('div', { class: 'die art ' + (seat % 2 ? '' : 'vb ') + seatCls(seat) + ' ' + cls, 'data-seat': seat }, roll, num, h('b', null, value));
    }
    const s = svgEl('svg', { viewBox: '0 0 78 78', 'aria-hidden': 'true' });
    s.appendChild(svgEl('polygon', { points: '39,3 72,21 72,57 39,75 6,57 6,21', fill: '#17110d', stroke: 'currentColor', 'stroke-width': 3, 'stroke-linejoin': 'round' }));
    s.appendChild(svgEl('path', { d: 'M39 19L63 55H15zM39 19V3M39 19L6 21M39 19L72 21M63 55L72 21M63 55L72 57M63 55L39 75M15 55L6 21M15 55L6 57M15 55L39 75',
      fill: 'none', stroke: 'currentColor', 'stroke-width': 1.3, 'stroke-linejoin': 'round', opacity: .55 }));
    const d = h('div', { class: 'die ' + seatCls(seat) + ' ' + cls, 'data-seat': seat }, s, h('b', null, value));
    if (delayMs) d.style.animationDelay = '-' + Math.round(delayMs) + 'ms';   // a redraw must not restart the tumble
    return d;
  }

  // ---- one request at a time for vote / ready / decline / propose, with the usual resend-once rule ----
  function clearD() { if (ui.dpend) { clearTimeout(ui.dpend.timer); ui.dpend = null; } }
  function dropWishes() {
    if (ui.dec) { ui.dec.want = null; ui.dec.queue = null; ui.dec.readyWant = null; }
    ui.proposing = null;
  }
  function armD(p) {
    clearTimeout(p.timer);
    p.timer = setTimeout(() => {
      if (ui.dpend !== p || !live) return;
      if (!p.resent && send(p.m)) { p.resent = true; dbg('no result in 3 s: same ' + p.m.type + ' sent again'); armD(p); return; }
      clearD(); dropWishes();
      ui.dbanner = 'No answer from the host. Try again.';
      render();
    }, ACT_WAIT);
  }
  function dsend(type, extra, after) {
    if (ui.dpend) return false;
    const m = Object.assign({ type, id: newId() }, extra);
    ui.dbanner = '';
    if (!send(m)) { ui.dbanner = 'Not connected. Try again in a moment.'; return false; }
    const p = ui.dpend = { m, sock: ws, resent: false, timer: 0, after };
    acted();
    armD(p);
    return true;
  }
  function onDecResult(msg, code) {
    const p = ui.dpend;
    clearD();
    if (code !== 'ok') { dropWishes(); ui.dbanner = str(msg.message, 200) || FALLBACK[code] || 'The host could not do that.'; }
    else if (p.after) p.after();
    render();
  }

  function pick(optId) {
    const s = ui.dec;
    if (!s || s.d.state !== 'open' || s.d.shape === 'ready') return;
    if ((s.want !== null ? s.want : s.d.yourPick) === optId) return;
    s.want = optId;                                   // shown at once; the views confirm or correct it
    if (ui.dpend) s.queue = optId;                    // a vote is still unanswered: remember only the latest wish
    else sendVote(s, optId);
    render();
  }
  function sendVote(s, optId) {
    s.queue = null;
    const ok = dsend('vote', { v: s.d.v, decision: s.id, option: optId }, () => {
      if (ui.dec !== s) return;
      if (s.queue !== null && s.queue !== optId) sendVote(s, s.queue);
      else { s.queue = null; setTimeout(() => { if (ui.dec === s && s.want === optId) { s.want = null; render(); } }, 4000); }
    });
    if (!ok) s.want = null;
  }
  function setReady(on) {
    const s = ui.dec;
    if (!s || s.d.state !== 'open' || ui.dpend) return;
    s.readyWant = on; s.armed = 0;
    if (!dsend('ready', { v: s.d.v, decision: s.id, ready: on }, () => setTimeout(() => { if (ui.dec === s && s.readyWant === on) { s.readyWant = null; render(); } }, 4000))) s.readyWant = null;
    render();
  }
  function decline() {
    const s = ui.dec;
    if (!s || s.d.state !== 'open' || ui.dpend) return;
    dsend('decline', { v: s.d.v, decision: s.id });
    render();
  }
  function propose(kind) {
    if (ui.dpend) return;
    ui.proposing = kind;
    if (!dsend('propose', { kind }, () => { ui.proposing = null; })) ui.proposing = null;
    render();
  }
  function retreatTap() {
    const now = Date.now();
    if (retreatAt && now - retreatAt <= PASS_WINDOW) { if (now - retreatAt < 250) return; retreatAt = 0; propose('retreat'); return; }
    retreatAt = now;
    clearTimeout(retreatTimer);
    retreatTimer = setTimeout(() => { if (retreatAt === now) { retreatAt = 0; render(); } }, PASS_WINDOW);
    render();
  }
  function retreatBtn(lock) {
    const can = !!view.place && view.place.canPropose.indexOf('retreat') >= 0;
    const armed = can && retreatAt && Date.now() - retreatAt <= PASS_WINDOW;
    return btn({ class: 'quiet', id: 'retreat', 'data-k': 'retreat', disabled: !can || lock || !!ui.dpend, click: retreatTap }, armed ? 'Tap again to suggest retreat' : 'Suggest retreat');
  }
  const dBanner = () => h('div', { class: 'banner', id: 'dbanner', role: 'alert' }, h('p', null, ui.dbanner),
    btn({ 'data-k': 'dbannerok', click: () => { ui.dbanner = ''; render(); } }, 'OK'));

  // ---- following the decision the host sends ----
  function endDecision(id, unfinished) {
    if (!unfinished && decDone.indexOf(id) < 0) { decDone.push(id); if (decDone.length > 24) decDone.shift(); }
    if (!ui.dec || ui.dec.id !== id) return;
    if (ui.dec.roll) clearTimeout(ui.dec.roll.timer);
    clearTimeout(decTimer); clearInterval(flickTimer); flickTimer = 0;
    if (holdActive && hold.fire) { holdActive = false; hold.fire = null; clearTimeout(holdTimer); }
    ui.dec = null;
  }
  function lingerThenEnd(s) {
    const ms = s.roll ? DICE_LINGER : LINGER;   // dice: as long as the Shared Screen shows them (HostDice.ReadMs)
    s.endAt = Date.now() + ms;
    clearTimeout(decTimer);
    decTimer = setTimeout(() => { endDecision(s.id); render(); }, ms);
  }
  function say(text) { el.live2.textContent = text; }
  function trackDecision(d) {
    if (d && decDone.indexOf(d.id) >= 0) d = null;
    let s = ui.dec;
    if (!d) {
      // Gone from the view. A result plate ends with it; dice in the air or just landed are allowed to finish. Dice that
      // wait for a press are over: the phone missed the few seconds in which the settled decision was still sent.
      if (!s) return;
      const r = s.roll;
      if (r && (s.endAt || r.rounds && !r.waiting)) s.gone = true;
      else endDecision(s.id, !s.endAt);   // withdrawn while open: it may come back
      return;
    }
    const isNew = !s || s.id !== d.id;
    if (isNew) {
      if (s) endDecision(s.id);
      s = ui.dec = { id: d.id, d, want: null, queue: null, readyWant: null, roll: null, endAt: 0, armed: 0, hint: false, popped: '' };
      ui.dbanner = ''; hold.hint = false; hold.armed = 0;
      if (d.state === 'open') {
        say((d.shape === 'ready' ? 'Ready check: ' : 'Decision: ') + (d.title || 'the party has to choose'));
        buzz(30);
      }
    }
    // A player was removed mid-roll and the dice came out again, or the others now agree: what was thrown is void.
    if (s.roll && (d.state === 'roll' && !d.rolled.length || d.state === 'resolved' && !(d.result && d.result.how === 'dice'))) { clearTimeout(s.roll.timer); s.roll = null; s.told = null; }
    const toldKey = d.rolled.length + (d.part ? 'p' : '') + ':' + d.held.join(',');
    if (d.state === 'roll' && s.told !== toldKey) {
      s.told = toldKey;
      const me = view.you.seat, others = d.tied.filter(n => n !== me), wait = d.held.length ? ' The dice wait for ' + d.held.map(seatName).join(' and ') + '.' : '';
      say((!d.rolled.length ? 'The picks differ. Anyone can roll the dice.' : d.part ? '' : d.tied.indexOf(me) >= 0 ? 'Tie! Roll again.' : 'Tie! ' + others.map(seatName).join(' and ') + ' roll again.') + wait);
      buzz(30);
    }
    s.d = d; s.gone = false;
    loadDice();
    const me = view.you.seat;
    if (s.want !== null && d.yourPick === s.want && !s.queue) s.want = null;
    if (s.readyWant !== null && (d.ready.indexOf(me) >= 0) === s.readyWant) s.readyWant = null;
    if (d.state !== 'open') { s.want = null; s.queue = null; s.readyWant = null; }
    const res = d.result, dice = res && res.how === 'dice' && res.dice.length ? res.dice : null;
    if (d.state === 'rolling' && !s.roll) startRoll(s);
    // A tie round thrown or waiting (one round per press, play test 2026-12-10): the rounds so far, landed in place after a reload.
    // Seen for the first time while it waits for a press (a reload): the dice lie there. Otherwise they are thrown before our eyes.
    if ((d.state === 'rolling' || d.state === 'roll') && d.rolled.length) { if (!s.roll) startRoll(s, d.state === 'roll' && isNew); feedRoll(s, d.rolled); }
    if (d.state === 'resolved' || d.state === 'cancelled') {
      if (dice) { if (!s.roll) startRoll(s); feedRoll(s, dice); }
      else if (!s.endAt) {
        lingerThenEnd(s);
        const t = plateText(s);
        say(t[0] + (t[1] ? ': ' + t[1] : '') + '.' + (t[2] ? ' ' + t[2] : ''));
      }
    }
  }
  // The party settled it, but the game would not do it: the host's words say why ("The game refused: ... The host decides
  // on the Shared Screen."). A host that marks it (refused: true) is believed as well.
  const refusal = r => r && (r.refused || /^The game refused/i.test(r.text)) ? r.text.replace(/^The game refused:\s*/i, '') || 'The host decides on the Shared Screen.' : '';
  function optLabel(d, id) { const o = d.options.find(x => x.id === id); return o ? o.label : ''; }
  function plateText(s) {
    const d = s.d, r = d.result, me = view.you.seat;
    if (d.shape === 'ready') {
      if (d.state === 'cancelled') return d.declinedBy !== null ? [(d.declinedBy === me ? 'You' : seatName(d.declinedBy)) + ' said no', 'Carrying on'] : ['Called off', 'Carrying on', d.why];
      return ['Everyone is ready', d.button || ''];
    }
    if (d.state === 'cancelled' || !r) return ['Decision called off', '', d.why];
    const label = optLabel(d, r.option), no = refusal(r);
    if (no) return ['The game refused this choice', label, no];
    if (r.how === 'agreed') return ['Agreed', label];
    if (r.how === 'host') return ['Host decided', label];
    if (r.how === 'single') return [(r.winnerSeat === me || r.winnerSeat === null ? 'You' : seatName(r.winnerSeat)) + ' chose', label];
    return ['Decided', label];
  }

  // ---- the dice: play once per decision, whatever views arrive meanwhile ----
  function startRoll(s, landed) {
    s.roll = { rounds: null, round: 0, stage: 'tumble', t0: performance.now(), timer: 0, landed: !!landed };
    flick();
  }
  function flick() {
    if (!flickTimer && !reducedMotion()) flickTimer = setInterval(() => {
      const r = ui.dec && ui.dec.roll;
      if (!r || r.stage !== 'tumble') return;
      el.screen.querySelectorAll('.die.tumble b').forEach(b => { b.textContent = 1 + Math.floor(Math.random() * 20); });
    }, 75);
  }
  function feedRoll(s, rounds) {
    const r = s.roll, n = rounds.length;
    // More dice of the round already showing: an away player's die, thrown by the host after the others (d.part).
    const grown = r.rounds && n === r.rounds.length && rounds[n - 1].length > r.rounds[n - 1].length;
    if (r.rounds && n <= r.rounds.length && !grown) return;
    const more = !!r.rounds;
    if (grown) {
      const had = r.rounds[n - 1].map(x => x.seat), fresh = rounds[n - 1].map(x => x.seat).filter(q => had.indexOf(q) < 0);
      r.rounds = rounds;
      fresh.forEach(q => { const x = rounds[n - 1].find(y => y.seat === q); new Image().src = diceUrl(x.seat, x.value); });
      if (r.round !== n - 1) return;                                       // an earlier round is still playing: it will get here
      r.fresh = r.stage === 'tumble' ? (r.fresh ? r.fresh.concat(fresh) : null) : fresh;   // dice still in the air keep tumbling
      clearTimeout(r.timer);
      r.waiting = false; r.stage = 'tumble'; r.t0 = performance.now();
      flick();
      r.timer = setTimeout(() => landRoll(s), reducedMotion() ? 0 : TUMBLE);
      return;
    }
    r.rounds = rounds;
    rounds.forEach(q => q.forEach(x => { new Image().src = diceUrl(x.seat, x.value); }));
    if (!more && r.landed) { r.round = rounds.length - 1; r.landed = false; landRoll(s); return; }   // a tie already lying there
    if (!more) { r.timer = setTimeout(() => landRoll(s), reducedMotion() ? 0 : Math.max(250, TUMBLE - (performance.now() - r.t0))); return; }
    if ((r.stage === 'tie' || r.stage === 'part') && r.waiting) nextRound(s);                       // someone rolled again
  }
  function nextRound(s) {
    const r = s.roll;
    r.waiting = false; r.fresh = null; r.round++; r.stage = 'tumble'; r.t0 = performance.now();
    flick();
    r.timer = setTimeout(() => landRoll(s), reducedMotion() ? 0 : TUMBLE);
    render();
  }
  function rollWinner(s) {
    const r = s.roll, res = s.d.result, last = r.rounds[r.rounds.length - 1];
    if (res && res.winnerSeat !== null) return res.winnerSeat;
    return last.slice().sort((a, b) => b.value - a.value)[0].seat;
  }
  function landRoll(s) {
    const r = s.roll;
    if (ui.dec !== s) return;
    const known = r.round >= r.rounds.length - 1, last = known && s.d.state === 'resolved';
    r.fresh = null;
    r.stage = last ? 'done' : known && s.d.part ? 'part' : 'tie';
    if (known && !last) {
      // A tie, and the next round is not thrown yet: it waits for a press from one of the tied players. Or ("part") some
      // dice of this round still lie there: an away player's, which the host throws.
      if (s.gone) { endDecision(s.id, true); render(); return; }   // the decision left the view meanwhile: nothing to press for
      r.waiting = true;
      buzz(20);
      render();
      return;
    }
    buzz(last ? [60, 60, 140] : 20);
    if (last) {
      clearInterval(flickTimer); flickTimer = 0;
      const me = view ? view.you.seat : 0, rolls = r.rounds[r.round].slice().sort((a, b) => (b.seat === me) - (a.seat === me));
      const label = s.d.result ? optLabel(s.d, s.d.result.option) : '';
      say((r.rounds.length > 1 ? 'After a tie: ' : '') + rolls.map(x => seatName(x.seat) + ' rolled ' + x.value).join(', ') + '. ' + (label ? label + ' wins.' : '') + (refusal(s.d.result) ? ' The game refused this choice. ' + refusal(s.d.result) : ''));
      lingerThenEnd(s);
    } else {
      r.timer = setTimeout(() => { if (ui.dec === s) nextRound(s); }, TIE_PAUSE);
    }
    render();
  }

  // ---- tap looks, hold chooses: the same rule everywhere a choice is made ----
  // A tap shows the thing on the Shared Screen, like the host's mouse resting on it. Holding for half a second chooses it.
  // Keyboard and assistive technology cannot hold: the first press looks, the second on the same thing chooses.
  // Only one press is followed at a time (pressing). A new press anywhere drops an unfinished one without choosing it, and a
  // press whose button left the page, lost its finger, or never heard the lift can never block the next tap (2026-12-10:
  // a skill stayed picked and other skills did not answer until a tap elsewhere).
  const PRESS_MS = 500;
  let pressing = null;   // { node, id, end }
  function tapHold(node, look, choose, looked) {
    let timer = 0, down = false;
    const end = () => {
      if (!down) return false;
      down = false; holdActive = false;
      if (pressing && pressing.node === node) pressing = null;
      clearTimeout(timer);
      node.classList.remove('pressing');
      if (renderLater) setTimeout(render, 0);
      return true;
    };
    node.classList.add('th');
    node.addEventListener('pointerdown', e => {
      if (e.button || node.disabled) return;
      if (pressing && pressing.node !== node) pressing.end();          // a second finger, or a press left behind: drop it
      else if (holdActive && !pressing) return;                      // the ready circle or the PC pad is being held
      down = holdActive = true;
      pressing = { node, id: e.pointerId, end };
      node.classList.add('pressing');
      timer = setTimeout(() => { if (end() && node.isConnected) { buzz(25); choose(); } }, PRESS_MS);
    });
    node.addEventListener('pointerup', () => { if (end() && node.isConnected) look(); });
    ['pointerleave', 'pointercancel', 'lostpointercapture'].forEach(n => node.addEventListener(n, end));
    node.addEventListener('contextmenu', e => e.preventDefault());
    node.addEventListener('click', e => { if (e.detail === 0 && !node.disabled) (looked() ? choose : look)(); });
    return node;
  }
  // The lift that ends a press may land somewhere else (the button was redrawn or moved under the finger): it still ends it.
  ['pointerup', 'pointercancel'].forEach(n => window.addEventListener(n, e => { if (pressing && (pressing.id === undefined || pressing.id === e.pointerId)) pressing.end(); }));
  function lookTarget(id) {
    if (!myTurn() || locked() || ui.skill == null) return;
    ui.aim = id; ui.unit = ui.off = null;
    send({ type: 'look', skill: ui.skill, target: id });
    render();
  }
  function lookOption(id) {
    const s = ui.dec;
    if (!s || s.d.state !== 'open') return;
    s.peek = id;
    send({ type: 'look', decision: s.id, option: id });
    render();
  }

  // ---- ready: every "is everyone ready?" in the game is this circle. Hold it until the ring is full; a tap takes it back. ----
  const hold = { fire: null, armed: 0, hint: false, at: 0 };
  function holdStart(node, fire) {
    if (holdActive || node.disabled) return;
    holdActive = true; hold.fire = fire;
    node.classList.add('holding');
    holdTimer = setTimeout(() => holdEnd(node, true), HOLD_MS);
  }
  function holdEnd(node, full) {
    if (!holdActive || !hold.fire) return;
    const fire = hold.fire;
    holdActive = false; hold.fire = null;
    clearTimeout(holdTimer);
    node.classList.remove('holding');
    hold.hint = !full; hold.armed = 0;
    if (full) { hold.at = Date.now(); buzz(35); fire(); }
    render();
  }
  // on = this player is ready. go / undo do the work; note is the line below the circle.
  function readyCircle(label, on, disabled, go, undo, note, noteId) {
    const ring = svgEl('svg', { viewBox: '0 0 100 100', 'aria-hidden': 'true' });
    ring.appendChild(svgEl('circle', { class: 'trk', cx: 50, cy: 50, r: 47 }));
    ring.appendChild(svgEl('circle', { class: 'prg', cx: 50, cy: 50, r: 47, pathLength: 100 }));
    const below = h('p', { class: 'dim', id: noteId || 'holdhint', role: 'status' }, !on && hold.hint ? 'Keep holding until the ring is full. ' : null, note);
    if (on) return h('div', { class: 'holdwrap' }, btn({ class: 'holdbtn done', id: 'undo', 'data-k': 'undo', disabled, 'aria-pressed': 'true', 'aria-label': 'You are ready. Tap to undo', click: () => { if (Date.now() - hold.at > 500) undo(); } }, ring,
      h('span', { class: 'hl' }, 'Ready'), h('span', { class: 'hs' }, 'tap to undo')), below);
    const armed = hold.armed && Date.now() - hold.armed < 3000;
    const b = btn({ class: 'holdbtn primary', id: 'ready', 'data-k': 'ready', 'data-hold': '1', disabled, 'aria-pressed': 'false', 'aria-label': label + ': press and hold to confirm' }, ring,
      h('span', { class: 'hl' }, label), h('span', { class: 'hs' }, armed ? 'activate again to confirm' : 'press and hold'));
    b.addEventListener('pointerdown', e => { if (!e.button) holdStart(b, go); });
    ['pointerup', 'pointerleave', 'pointercancel', 'blur'].forEach(ev => b.addEventListener(ev, () => holdEnd(b, false)));
    b.addEventListener('contextmenu', e => e.preventDefault());
    b.addEventListener('keydown', e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); if (!e.repeat) holdStart(b, go); } });
    b.addEventListener('keyup', e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); holdEnd(b, false); } });
    // A click with no press behind it comes from assistive technology, which cannot hold: ask twice instead.
    b.addEventListener('click', e => {
      if (e.detail !== 0 || holdActive) return;
      if (hold.armed && Date.now() - hold.armed < 3000) { hold.armed = 0; hold.at = 0; go(); } else { hold.armed = Date.now(); render(); }
    });
    return h('div', { class: 'holdwrap' }, b, below);
  }

  // ---- screens ----
  function plate(top, main, id, calm, note) {
    const s = ui.dec, fresh = s && s.popped !== id;
    if (s) s.popped = id;
    return h('div', { class: 'plate' + (calm ? ' calm' : '') + (fresh ? ' in' : ''), id, role: 'status' }, h('span', { class: 'eyebrow' }, top), main ? h('b', null, main) : null, note ? h('span', { class: 'pnote', id: 'platewhy' }, note) : null);
  }
  // The marks on an option's tags: never colour alone.
  const optTags = o => o.tags.length ? h('span', { class: 'tags' }, o.tags.map(t => h('span', { class: 'tag t-' + (t.tone === 'good' || t.tone === 'bad' ? t.tone : 'neutral') },
    (t.tone === 'good' ? '+ ' : t.tone === 'bad' ? '! ' : '· ') + t.text))) : null;
  // "Roll the dice" / "Roll again": says "Rolling…" and takes no second press until the dice come out (or 3 s pass).
  const rollAsk = { key: '', at: 0, fail: false, timer: 0 };
  function askRoll(key, m) {
    rollAsk.key = key; rollAsk.at = Date.now(); rollAsk.fail = !send(m);
    clearTimeout(rollAsk.timer);
    rollAsk.timer = setTimeout(() => { if (rollAsk.key === key) { rollAsk.key = ''; render(); } }, rollAsk.fail ? 5000 : 3000);
    render();
  }
  function rollBtn(key, m, label) {
    const mine = rollAsk.key === key, busy = mine && !rollAsk.fail && Date.now() - rollAsk.at < 3000;
    return [btn({ class: 'primary wide', id: 'rolldice', 'data-k': 'rolldice', disabled: busy, click: () => askRoll(key, m) }, busy ? 'Rolling…' : label),
      mine && rollAsk.fail ? h('p', { class: 'why', id: 'rollfail', role: 'alert' }, 'Not connected. Try again in a moment.') : null];
  }
  function voteBody(s) {
    const d = s.d, me = view.you.seat, open = d.state === 'open', res = d.result, roll = s.roll;
    if (!d.options.length) return [h('div', { class: 'plate calm', id: 'dwait' }, h('b', null, 'Waiting for the host…'))];
    const myPick = s.want !== null ? s.want : d.yourPick;
    const picks = d.picks.filter(q => q.seat !== me);
    if (myPick !== null) picks.unshift({ seat: me, option: myPick });
    const settled = d.state === 'resolved' && res && (!roll || roll.stage === 'done');
    const toRoll = d.state === 'roll';
    const disputed = roll || toRoll ? picks.map(q => q.option) : null;
    // As on the Shared Screen: look at one hero's suggestion and the others glow gold (agree) or red (disagree). Looking is not voting.
    const feel = !roll && !toRoll && d.options.some(o => o.yes.length || o.no.length), by = id => d.options.find(o => o.proposedBy === id);
    const seen = feel ? d.options.find(o => o.id === (s.peek != null ? s.peek : myPick)) : null, names = ids => ids.map(id => (heroById(id) || { name: '?' }).name).join(', ');
    const faces = feel ? [h('div', { class: 'faces', id: 'faces' }, view.heroes.slice().sort((a, b) => b.rank - a.rank).map(u => {
      const o = by(u.id), yes = !!seen && seen.yes.indexOf(u.id) >= 0, no = !!seen && seen.no.indexOf(u.id) >= 0, on = !!seen && seen.proposedBy === u.id;
      const b = btn({ class: 'faceb' + (on ? ' on' : yes ? ' yes' : no ? ' no' : ''), 'data-face': u.id, 'data-k': 'f' + u.id, 'aria-pressed': on ? 'true' : 'false', disabled: !o || !open });
      b.append(icon('fc' + u.id, u.icon, 'un face', initial(u.name)), u.name, h('small', null, on ? 'suggests' : yes ? 'agrees' : no ? 'disagrees' : ''));
      return o ? tapHold(b, () => lookOption(o.id), () => { s.peek = o.id; pick(o.id); }, () => false) : b;
    })), h('p', { class: 'dim' }, seen ? (heroById(seen.proposedBy) || { name: 'This hero' }).name + ': ' + seen.label : 'Tap a hero to see who agrees. Hold to vote.')] : [];
    const out = [faces, h('div', { class: 'opts' + (roll || toRoll ? ' rolling' : ''), id: 'opts' }, d.options.map((o, i) => {
      if (disputed && disputed.indexOf(o.id) < 0 && !(settled && res.option === o.id)) return null;   // the dice are out: only the options in dispute stay
      const isMine = myPick === o.id, who = picks.filter(q => q.option === o.id), hero = o.proposedBy !== null ? heroById(o.proposedBy) : null;
      const cls = 'opt' + (isMine ? ' mine ' + seatCls(me) : '') + (settled ? (res.option === o.id ? ' win' : ' lose') : '');
      return tapHold(btn({ class: cls + (open && s.peek === o.id ? ' look' : ''), 'data-opt': o.id, 'data-k': 'o' + o.id, 'aria-pressed': isMine ? 'true' : 'false', disabled: !open },
        // The picture: the game's icon; else the hero who suggests it; else the option's number (the same number the keyboard uses).
        o.icon || !hero ? icon('do' + d.id + ':' + o.id, o.icon, o.icon ? 'it' : 'it num', String(i + 1))
          : icon('dp' + d.id + ':' + o.id, hero.icon, 'un face', initial(hero.name)),
        h('span', { class: 'otext' },
          hero ? h('span', { class: 'prop' }, h('span', null, hero.name + ' suggests'), mine(hero) ? h('span', { class: 'tag you' }, 'yours') : null) : null,
          h('span', { class: 'lab' }, o.label),
          o.desc ? h('span', { class: 'odesc' }, o.desc) : null,
          feel && (o.yes.length || o.no.length) ? h('span', { class: 'feel' }, o.yes.length ? h('span', { class: 'yes' }, '▲ ' + names(o.yes)) : null, o.no.length ? h('span', { class: 'no' }, '▼ ' + names(o.no)) : null) : null,
          optTags(o),
          who.length ? h('span', { class: 'picks' }, who.map(q => seatPill(q.seat, q.seat === me ? '✓' : ''))) : null),
        open && i < 9 ? h('span', { class: 'kh', 'aria-hidden': 'true' }, i + 1) : null), () => lookOption(o.id), () => { s.peek = o.id; pick(o.id); }, () => s.peek === o.id);
    }))];
    if (toRoll && roll && roll.rounds) out.push(diceBox(s, picks), pressBox(s, picks));
    else if (toRoll) out.push(rollCard(picks.map(q => q.seat), 'The picks differ. Highest roll wins.', d.id + ':0', { type: 'roll', decision: d.id }, d.held));
    else if (roll) out.push(diceBox(s, picks));
    else if (settled || d.state === 'cancelled') { const t = plateText(s); out.push(plate(t[0], t[1], 'plate', false, t[2])); }
    else {
      // Everyone the vote waits for is named, an away player too: the vote does not go on without them until the host
      // presses Play for Them or Remove (docs/group-decisions.md), and the line under the names says so.
      const waiting = d.waitingOn.filter(n => !(n === me && myPick !== null)), others = waiting.filter(n => n !== me), meToo = waiting.indexOf(me) >= 0;
      out.push(h('div', { class: 'waitline', id: 'waitline', role: 'status' },
        !waiting.length ? 'Settling…'
          : meToo && !others.length ? (picks.length ? 'Everyone else has picked. Tap to look, hold to choose.' : 'Tap to look, hold to choose.')
          : [h('span', { class: 'ring', 'aria-hidden': 'true' }), h('span', null, meToo ? 'Tap to look, hold to choose. Also waiting for' : 'Waiting for'), others.map(waitPill)]));
      if (others.some(n => !seatHere(n))) out.push(h('p', { class: 'dim waitaway', id: 'waitaway' }, AWAY_HOLDS()));
    }
    return out;
  }
  // Whose dice still lie there. First throw: everyone with a pick whose die is not thrown yet; after a tie: the tied players.
  function toThrow(d, picks) {
    if (!d.part && d.rolled.length) return d.tied;
    if (d.rolled.length > 1) return d.tied;
    const cast = d.part ? d.rolled[0].map(x => x.seat) : [];
    return picks.map(q => q.seat).filter((n, i, a) => a.indexOf(n) === i && cast.indexOf(n) < 0);
  }
  // An away player's die is thrown by the host only (docs/group-decisions.md): said under the names, like for a vote.
  const DICE_HELD = () => view.you.isHost ? 'The dice wait until they are back, or until you press Roll for them.'
    : 'The dice wait until they are back, or until the host presses Roll for them on the Shared Screen.';
  // Under the dice while they wait for a press: my own Roll button if my die still lies there; on the host's phone "Roll for
  // <name>" for players who are away or played for (d.held); for everyone, who is being waited for.
  function pressBox(s, picks) {
    const d = s.d, me = view.you.seat, first = d.rolled.length < 2 && (d.part || !d.rolled.length);
    const left = toThrow(d, picks), mine = left.indexOf(me) >= 0 && d.held.indexOf(me) < 0, others = left.filter(n => n !== me);
    const cant = view.you.isHost ? d.held.filter(n => n !== me) : [], n = d.rolled.length ? d.rolled[d.rolled.length - 1].length : 0;
    return h('div', { class: 'reroll', id: 'reroll' }, mine || cant.length
      ? rollBtn(d.id + ':' + d.rolled.length + ':' + (d.part ? n : 0), { type: 'roll', decision: d.id }, mine ? (first ? 'Roll the dice' : 'Roll again') : 'Roll for ' + cant.map(seatName).join(' and '))
      : null,
      mine || !others.length ? null : h('p', { class: 'dim', id: 'rerollwait' }, 'Waiting for ', others.map(waitPill), first ? ' to roll.' : ' to roll again.'),   // no names yet while the tie is landing
      others.some(q => d.held.indexOf(q) >= 0) ? h('p', { class: 'dim waitaway', id: 'diceheld' }, DICE_HELD()) : null);
  }
  // One press by any player who is here throws their dice; the Shared Screen has the same button.
  function rollCard(seats, why, key, m, held) {
    held = held || [];
    return h('div', { class: 'dicebox rollcard', id: 'rollcard' }, h('div', { class: 'dicerow' }, seats.map(n => h('div', { class: 'dieslot' }, dieEl(n, '?', '', 0, 0), seatPill(n)))),
      h('p', { class: 'dstatus' }, why), rollBtn(key, m, 'Roll the dice'), h('p', { class: 'dim' }, 'Anyone can roll. One press is enough.'),
      held.length ? [h('p', { class: 'dim', id: 'rollheld' }, 'The dice also wait for ', held.map(waitPill), '.'), h('p', { class: 'dim waitaway', id: 'diceheld' }, DICE_HELD())] : null);
  }
  function diceBox(s, picks) {
    const d = s.d, r = s.roll, me = view.you.seat, cur = r.rounds ? r.rounds[Math.min(r.round, r.rounds.length - 1)] : null;
    let seats = cur ? cur.map(x => x.seat) : picks.map(q => q.seat).filter((n, i, a) => a.indexOf(n) === i);
    // Dice of this round that still lie there (an away player's, until the host throws it) keep their place, as "?".
    const lying = d.state === 'roll' && d.part && r.rounds && r.round === r.rounds.length - 1 ? toThrow(d, picks).filter(n => seats.indexOf(n) < 0) : [];
    seats = seats.concat(lying).sort((a, b) => (b === me) - (a === me));
    const done = r.stage === 'done', winner = done ? rollWinner(s) : null, tumbling = r.stage === 'tumble';
    const popKey = r.stage + r.round, pop = !tumbling && s.popped !== popKey;
    if (!tumbling) s.popped = popKey;
    const label = done && d.result ? optLabel(d, d.result.option) : '';
    return h('div', { class: 'dicebox', id: 'dice', 'data-stage': r.stage, 'data-round': r.round },
      h('h2', null, r.round > 0 ? 'Dice roll · again' : 'Dice roll'),
      h('div', { class: 'dicerow' }, seats.map(n => {
        const roll = cur ? cur.find(x => x.seat === n) : null;
        const air = tumbling && !!roll && (!r.fresh || r.fresh.indexOf(n) >= 0);   // only the dice just thrown tumble
        return h('div', { class: 'dieslot' },
          dieEl(n, air || !roll ? '?' : roll.value, (air ? 'tumble' : pop && roll ? 'pop' : '') + (done ? (n === winner ? ' win' : ' lose') : ''),
            air ? (diceArt === 2 ? performance.now() - r.t0 : (performance.now() - r.t0) % TUMBLE) : 0, roll ? roll.value : 0),
          h('span', { class: 'rolled' }, air || !roll ? '' : roll.value),
          seatPill(n, done && n === winner ? '★' : ''));
      })),
      h('p', { class: 'dstatus', id: 'dstatus' },
        tumbling ? 'The picks differ. Highest roll wins…' : r.stage === 'part' ? (lying.length ? 'The dice wait for ' + lying.map(n => waitName(n, 'you')).join(' and ') : 'The picks differ. Highest roll wins…') : r.stage === 'tie' ? (!r.waiting ? 'Tie! Rolling again' : !s.d.tied.length ? 'Tie!' : s.d.tied.indexOf(me) >= 0 ? 'Tie! Roll again' : 'Tie! ' + s.d.tied.filter(n => n !== me).map(n => waitName(n)).join(' and ') + ' roll again') : (winner === me ? 'You win' : seatName(winner) + ' wins') + ' the roll' + (label ? ': ' + label : '')),
      done && refusal(d.result) ? h('p', { class: 'why', id: 'platewhy', role: 'status' }, 'The game refused this choice. ' + refusal(d.result)) : null);
  }
  function readyBody(s) {
    const d = s.d, me = view.you.seat, open = d.state === 'open', busy = !!ui.dpend;
    const amReady = open && s.readyWant !== null ? s.readyWant : d.ready.indexOf(me) >= 0;
    const label = d.button || 'Ready', out = [];
    if (!open) { const t = plateText(s); out.push(plate(t[0], t[1], 'plate', d.state === 'cancelled', t[2])); }
    else {
      const rest = d.waitingOn.filter(n => n !== me);
      out.push(readyCircle(label, amReady, busy, () => setReady(true), () => setReady(false), amReady ? h('span', { id: 'imready' }, "You're ready. Waiting for " + (rest.length ? rest.map(n => waitName(n)).join(', ') : 'the others') + '.') : 'Hold the circle until the ring is full.'));
      if (d.canDecline) out.push(btn({ class: 'wide', id: 'decline', 'data-k': 'decline', disabled: busy, click: decline }, 'No, keep going'));
    }
    if (view.seats.length) {
      out.push(h('ul', { class: 'srows', id: 'srows' }, view.seats.map(x => {
        const here = seatHere(x.seat), ok = x.seat === me ? amReady : d.ready.indexOf(x.seat) >= 0, waited = open && d.waitingOn.indexOf(x.seat) >= 0;
        return h('li', { class: here || ok || waited ? '' : 'away', 'data-seat': x.seat }, seatPill(x.seat, '', here || ok ? '' : ' off'),
          ok ? h('span', { class: 'st ok' }, '✓ ready')
            : !here && waited ? h('span', { class: 'st' }, h('span', { class: 'ring', 'aria-hidden': 'true' }), 'waiting ' + ASLEEP)
            : !here ? h('span', { class: 'st' }, 'away (not waited for)')
            : d.declinedBy === x.seat ? h('span', { class: 'st' }, 'said no')
            : h('span', { class: 'st' }, open ? h('span', { class: 'ring', 'aria-hidden': 'true' }) : null, 'waiting'));
      })));
    }
    return out;
  }
  function decisionScreen() {
    const s = ui.dec, d = s.d, isReady = d.shape === 'ready';
    return [
      h('div', { class: 'dhead', id: 'dhead', 'data-decision': d.id, 'data-state': d.state },
        h('span', { class: 'medal' }, glyph(isReady ? 'ready' : d.moment)),
        h('div', null, h('h1', { id: 'dtitle' }, d.title || (isReady ? 'Ready?' : 'A decision for the party')), d.subtitle ? h('p', null, d.subtitle) : null)),
      ui.dbanner ? dBanner() : null,
      isReady ? readyBody(s) : voteBody(s)
    ];
  }
  const PROPOSE = { go: 'Continue', done: "I'm done here" };
  // The end of an Inn visit, on the Inn's own page: where next, what is still open, and one circle for everyone.
  function setOutBox(p, busy) {
    const me = view.you.seat, on = p.resting.indexOf(me) >= 0, wait = p.awake.filter(x => x !== me).map(n => waitName(n)), ready = p.resting.filter(x => x !== me).map(seatName);
    const mineIs = (p.wishes.find(q => q.seat === me) || { option: null }).option, pick = p.where.length > 0 && !p.wishes.length, unpaid = inn.d ? inn.d.offers.reduce((a, o) => a + o.n, 0) : 0;
    const open = (unpaid ? [unpaid + (unpaid === 1 ? ' thing in the cart is' : ' things in the cart are') + ' not paid for.'] : []).concat(inn.d ? p.lines : []);
    return h('div', { id: 'setout' },
      p.where.length ? [h('h2', null, 'Where to next?'), h('div', { class: 'opts', id: 'where' }, p.where.map((o, i) => btn({ class: 'opt' + (o.id === mineIs ? ' mine ' + seatCls(me) : ''), 'data-where': o.id, 'data-k': 'wh' + o.id, 'aria-pressed': o.id === mineIs ? 'true' : 'false', disabled: busy, click: () => { if (o.id !== mineIs) propose('where:' + o.id); } },
        icon('wh' + o.id, o.icon, o.icon ? 'it' : 'it num', String(i + 1)), h('span', { class: 'otext' }, h('span', { class: 'lab' }, o.label), o.desc ? h('span', { class: 'odesc' }, o.desc) : null,
          optTags(o),
          h('span', { class: 'picks' }, p.wishes.filter(q => q.option === o.id).map(q => seatPill(q.seat, q.seat === me ? '✓' : ''))))))),
        new Set(p.wishes.map(q => q.option)).size > 1 ? h('p', { class: 'dim', id: 'wheredice' }, 'You want different regions. The dice decide once everyone is ready.') : null] : null,
      open.length ? [h('h2', null, 'Before you go'), h('ul', { class: 'plines', id: 'beforego' }, open.map(x => h('li', null, x)))] : null,
      readyCircle('Set out', on, busy || pick, () => propose('rest'), () => propose('unrest'),
        pick ? 'Choose where to go next first.' : on ? (wait.length ? 'Waiting for ' + wait.join(', ') + '. You can still use the rooms.' : 'Everyone is ready. The coach is leaving.') : ready.length ? ready.join(', ') + (ready.length === 1 ? ' is' : ' are') + ' ready. Take your time.' : 'The coach leaves when everyone is ready.', 'restwait'));
  }
  function placeScreen() {
    const p = view.place, busy = !!ui.dpend, atInn = p.canPropose.indexOf('rest') >= 0;
    return [
      h('div', { class: 'dhead', id: 'place', 'data-place': p.kind }, h('span', { class: 'medal' }, glyph(GLYPHS[p.kind] ? p.kind : 'node')),
        h('div', null, h('h1', null, p.title || 'With the party'), h('p', null, inn.d && p.kind === 'inn' ? 'Visit the rooms, then set out together.' : p.kind === 'embark' ? 'The coach is about to leave. New relationships show on the Shared Screen.' : 'Look at the Shared Screen.'))),
      ui.dbanner ? dBanner() : null,
      p.lines.length && !(inn.d && p.kind === 'inn') ? h('ul', { class: 'plines', id: 'plines' }, p.lines.map(x => h('li', null, x))) : null,
      inn.d && p.kind === 'inn' ? innHub() : null,
      atInn ? setOutBox(p, busy) : null,
      p.canPropose.filter(k => PROPOSE[k]).map(k => btn({ class: 'primary wide readybtn', 'data-propose': k, 'data-k': 'pp' + k, disabled: busy, click: () => propose(k) },
        PROPOSE[k] + (ui.proposing === k ? ' …' : ''))),
      atInn && inn.d ? null : myCards(), noticeList()
    ];
  }
