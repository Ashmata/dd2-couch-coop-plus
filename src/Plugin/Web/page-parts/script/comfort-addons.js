  // ---------- comfort settings (Ashmata's "Ideas for later", 2026-12-09): kept on this phone only ----------
  // Left-handed layout, text size, high contrast, less motion, and switches for vibration and the fight alerts below.
  // "Less motion" follows the phone's own setting; the switch can add it, not take it away from a phone that asks for it.
  const K_COMFORT = 'dd2ss.comfort', TEXT_SIZES = [['Normal', 100], ['Large', 115], ['Larger', 130]];
  const comfort = (() => {
    const d = { left: false, size: 0, contrast: false, motion: 'auto', haptics: true, upNext: true, moments: true };
    try { const s = JSON.parse(store(K_COMFORT) || '{}'); for (const k in d) if (typeof s[k] === typeof d[k]) d[k] = s[k]; } catch (e) {}
    d.size = Math.max(0, Math.min(TEXT_SIZES.length - 1, Math.round(d.size) || 0));
    if (d.motion !== 'less') d.motion = 'auto';
    return d;
  })();
  function phoneCalm() { try { return matchMedia('(prefers-reduced-motion: reduce)').matches; } catch (e) { return false; } }
  function calm() { return comfort.motion === 'less' || phoneCalm(); }
  // Every vibration goes through here. `moment`: a fight alert, which also stays still under less motion.
  function buzz(pattern, moment) {
    if (!comfort.haptics || moment && calm()) return;
    try { if (navigator.vibrate) navigator.vibrate(pattern); } catch (e) {}
  }
  const COMFORT_SWITCHES = [   // [key, label, description]; later sections add their own
    ['left', 'Left-handed', 'Settings, Pass and Close sit on the left.'],
    ['contrast', 'High contrast', 'Brighter text and borders on black.'],
    ['motion', 'Less motion', 'No sliding, glowing or flashing. On by itself when your phone asks for less motion.'],
    ['haptics', 'Vibration', 'Short buzzes on your turn, votes and dice.']
  ];
  function comfortOn(k) { return k === 'motion' ? calm() : comfort[k] === true; }
  function setComfort(k, v) {
    comfort[k] = v;
    store(K_COMFORT, JSON.stringify(comfort));
    applyComfort();
    render();
  }
  function applyComfort() {
    const c = root.classList;
    c.toggle('lefty', comfort.left); c.toggle('hc', comfort.contrast); c.toggle('calm', calm()); c.toggle('tsize', comfort.size > 0);
    root.style.fontSize = comfort.size ? TEXT_SIZES[comfort.size][1] + '%' : '';
    drawComfort();
  }
  function drawComfort() {
    const box = $('comfortBox'), a = document.activeElement, back = a && box.contains(a) ? a.id : '';
    const sw = ([k, label, about]) => btn({ class: 'sw', id: 'cf-' + k, role: 'switch', 'aria-checked': comfortOn(k) ? 'true' : 'false',
      click: () => setComfort(k, k === 'motion' ? (comfort.motion === 'less' ? 'auto' : 'less') : !comfort[k]) },
      h('span', null, label), h('small', null, k === 'motion' && phoneCalm() ? 'Your phone asks for less motion, so it stays on.' : about), h('i', { 'aria-hidden': 'true' }));
    box.replaceChildren(h('div', { class: 'ctitle' }, 'Comfort'),
      h('div', { class: 'seg', role: 'group', 'aria-label': 'Text size' }, h('span', { 'aria-hidden': 'true' }, 'Text size'),
        TEXT_SIZES.map((x, i) => btn({ id: 'cf-size' + i, 'data-pct': x[1], 'aria-pressed': comfort.size === i ? 'true' : 'false', click: () => setComfort('size', i) }, x[0]))),
      ...COMFORT_SWITCHES.map(sw));
    if (back && $(back)) $(back).focus();
  }
  try { matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change', applyComfort); } catch (e) {}

  // ---------- "Up next" (dd2-48): one turn before my hero acts, a calm notice at the top of every tab ----------
  // From the view's turn order only: the next living unit after whoever acts now (the first one when the game's list does
  // not hold the one acting now). Nothing is guessed past the end of the known order. One short buzz per new notice.
  COMFORT_SWITCHES.push(['upNext', 'Up next alert', 'One turn before your hero acts, a calm notice and a short buzz.']);
  let upNextKey = '';
  const upBox = $('upnext');   // kept by reference: the info frame's redraw takes it out of the page
  function upNextHero() {
    if (!view || !view.inCombat || view.turn.phase === 'idle' || !comfort.upNext || myTurn()) return null;
    const o = view.order, at = o.indexOf(view.turn.actor);
    for (let i = at + 1; i < o.length; i++) {
      const u = unitById(o[i]);
      if (u && u.alive) return u.hero && u.owner === view.you.seat && u.id !== view.turn.actor ? u : null;
    }
    return null;
  }
  // Called from chrome() after every redraw; true while the notice shows in the bars on top. In the fight itself the
  // screen never changes shape, so there the notice sits at the top of the info frame and the hero's tile is marked.
  function upNextBar(on) {
    const u = on ? upNextHero() : null, box = upBox, key = u ? view.turn.actor + '>' + u.id : '', fight = shown === 'wait' && infoBox.isConnected;
    if (key !== upNextKey) {
      upNextKey = key;
      box.replaceChildren(...(u ? [h('b', null, 'UP NEXT'), h('span', null, u.name + ' acts after this turn. Get ready.')] : []));
      if (u) { say('Up next: ' + u.name + '.'); buzz(30, true); }
    }
    box.hidden = !u;
    if (u && fight) { infoBox.prepend(box); const t = el.screen.querySelector('button[data-order="' + u.id + '"]'); if (t) t.parentNode.classList.add('next'); }
    else if (box.parentNode !== el.bars) el.bars.appendChild(box);
    return !!u && !fight;
  }

  // ---------- glossary (dd2-50): tap an effect, token or resistance to read what it does ----------
  // First the game's own words when the host sent them (the unit answer's "Name: description" lines), then a short note
  // in plain words. The notes are the mod's own text, said so on screen, written from how DD2's tokens work.
  const GLOSS = {
    'block': 'The next hit that does damage is halved.', 'block+': 'The next hit that does damage does only a quarter of its damage.',
    'dodge': 'Even chance (50%) that the next attack on them misses.', 'dodge+': 'Three in four chance (75%) that the next attack on them misses.',
    'strength': 'Their next attack does half again as much damage.', 'crit': 'Their next skill that can land a critical hit will.',
    'riposte': 'They strike back at the next attacker that hurts them.', 'guarded': 'Someone else takes the next attack aimed at them.',
    'guard': 'They take the next attack aimed at the one they guard.', 'speed': 'As a number: the higher, the earlier they act in a round. As a token: they act early in the next round.',
    'stealth': 'Most attacks that pick one target cannot pick them while someone else can be picked.', 'taunt': 'Enemies have to attack them if they can.',
    'weak': 'Their next attack does half damage.', 'weakness': 'Their next attack does half damage.', 'blind': 'Even chance (50%) that their next attack misses.',
    'vulnerable': 'The next hit that does damage hurts them half again as much.', 'daze': 'Their next action waits until the end of the round.',
    'stun': 'They lose their next turn, then resist stuns better for a turn.', 'stunned': 'They lose their next turn, then resist stuns better for a turn.',
    'immobilize': 'They cannot move or be moved.', 'immobilized': 'They cannot move or be moved.', 'combo': 'A marker. Some skills use it up for an extra effect.',
    'bleed': 'They lose health at the start of each of their turns until it runs out.', 'bleeding': 'They lose health at the start of each of their turns until it runs out.',
    'blight': 'They lose health at the start of each of their turns until it runs out.', 'blighted': 'They lose health at the start of each of their turns until it runs out.',
    'burn': 'They lose health at the start of each of their turns until it runs out.', 'burning': 'They lose health at the start of each of their turns until it runs out.',
    'horror': 'They gain stress at the start of each of their turns until it runs out.', 'regen': 'They heal at the start of each of their turns until it runs out.',
    "death's door": 'At no health. Any hit can kill them; their Deathblow resist is the chance to live through it.',
    'stress': 'Goes up from scares and wounds. At 10 a hero has a meltdown, which hurts them badly.',
    'health': 'At none, a hero is at Death’s Door; an enemy dies (some leave a corpse behind).', 'rank': 'Where they stand: 1 is the front. Most skills only work from, or reach, some ranks.'
  };
  const RESIST_GLOSS = {
    stun: 'Chance to shrug off a Stun or Daze.', move: 'Chance to stay put when pushed or pulled.', debuff: 'Chance to shrug off bad tokens such as Weak, Blind or Vulnerable.',
    bleed: 'Chance to shrug off a new Bleed.', blight: 'Chance to shrug off a new Blight.', burn: 'Chance to shrug off a new Burn.',
    disease: 'Chance not to catch a disease.', deathblow: 'At Death’s Door: the chance to live through each hit that would kill.', death: 'At Death’s Door: the chance to live through each hit that would kill.'
  };
  // "Block x2: Receive 50% less ..." -> name "Block x2", the game's words, and the plain note for "block".
  function glossFind(term) {
    const t = String(term || '').replace(/^[+-]\s+/, ''), i = t.indexOf(': '), name = (i > 0 ? t.slice(0, i) : t).trim(), game = i > 0 ? t.slice(i + 2).trim() : '';
    const low = name.toLowerCase().replace(/\s+x\d+$/, '').replace(/\s+\d+(\s+for\s+\d+\s+turns?)?$/, '').trim(), rm = /^(.*?)\s+resist(ance)?$/.exec(low);
    let note = rm ? RESIST_GLOSS[rm[1]] : GLOSS[low];
    if (!note && !rm) { const k = Object.keys(GLOSS).filter(k => low.indexOf(k) === 0 && !/[a-z]/.test(low.charAt(k.length))).sort((a, b) => b.length - a.length)[0]; if (k) note = GLOSS[k]; }
    return { name, game, note: note || '' };
  }
  const glossAttrs = term => { const g = glossFind(term); return g.note || g.game ? { 'data-gloss': term, role: 'button', tabindex: '0', 'aria-label': g.name + ': tap to read what it does' } : null; };
  const effectList = lines => lines.length ? h('ul', null, lines.map(x => h('li', glossAttrs(x), x))) : null;
  function glossSheet(s) {
    const g = glossFind(s.term);
    return { title: g.name, icon: null, body: h('div', { class: 'gloss', id: 'gloss' },
      g.game ? [h('h2', null, 'In the game'), h('p', { id: 'glossGame' }, g.game)] : null,
      g.note ? [h('h2', null, 'In plain words'), h('p', { id: 'glossNote' }, g.note), h('p', { class: 'whose' }, 'A note from Couch Co-op+, not the game’s own text.')] : null,
      g.note || g.game ? null : h('p', { class: 'dim' }, 'No description for this one yet.')) };
  }
  document.addEventListener('click', e => { const g = e.target.closest ? e.target.closest('[data-gloss]') : null; if (g && view) openSheet({ t: 'gloss', term: g.getAttribute('data-gloss') }); });
  document.addEventListener('keydown', e => {
    const g = e.target && e.target.closest ? e.target.closest('[data-gloss]') : null;
    if (g && (e.key === 'Enter' || e.key === ' ') && !e.repeat) { e.preventDefault(); e.stopPropagation(); openSheet({ t: 'gloss', term: g.getAttribute('data-gloss') }); }
  }, true);

  // ---------- icon legend (Ashmata, 2026-12-10): what the marks on screen mean right now, like holding Ctrl in the game ----------
  // A footer button in a fight (the dock is fixed, so the fight itself never moves). Tokens and effects on anyone alive
  // now: the game's own words when a unit answer carried them, else the glossary note, marked as the mod's. Then the
  // phone's own marks, all marked as Couch Co-op+'s.
  const legendBtn = $('legendBtn');
  // Made easier to notice (Ashmata, 2026-12-22: "easily missed, looks like part of the game config"): a "?" with the word
  // Icons, a count of the effects on the field that this phone has never opened the key for, a short glow while there are
  // some (three pulses, none under less motion), and one hint the first time a fight is seen.
  const LEGEND_SEEN = 'dd2ss.legendseen', LEGEND_TIP = 'dd2ss.legendtip';
  let legendSeen = new Set(), legendTold = false;
  try { legendSeen = new Set(JSON.parse(store(LEGEND_SEEN) || '[]')); } catch (e) {}
  function legendNames() {
    const s = new Set();
    if (view && view.inCombat) view.heroes.concat(view.enemies).filter(u => u.alive).forEach(u => u.status.forEach(q => s.add(q.name.toLowerCase())));
    return s;
  }
  legendBtn.addEventListener('click', () => {
    if (!view) return;
    legendNames().forEach(n => legendSeen.add(n));
    store(LEGEND_SEEN, JSON.stringify([...legendSeen].slice(-200)));
    const t = $('legendtip'); if (t) t.remove();
    legendFoot();
    openSheet({ t: 'legend' });
  });
  function legendHint() {
    if ($('legendtip')) return;
    const p = h('p', { class: 'tip', id: 'legendtip', role: 'note' }, h('span', null, 'Not sure what a mark means? Tap ', h('b', null, 'Icons'), ' below.'),
      btn({ id: 'legendtipx', 'aria-label': 'Close', click: () => p.remove() }, '×'));
    $('pings').appendChild(p);
    setTimeout(() => p.remove(), 14000);
  }
  function legendFoot() {
    const on = !!(live && status === 'seated' && view && view.inCombat);
    legendBtn.hidden = !on;
    if (!on) return;
    const fresh = [...legendNames()].filter(n => !legendSeen.has(n)).length, b = legendBtn.querySelector('.lbadge');
    b.hidden = !fresh; b.textContent = fresh ? String(fresh) : '';
    legendBtn.classList.toggle('fresh', fresh > 0);
    legendBtn.classList.toggle('pulse', fresh > 0 && !calm());
    legendBtn.title = fresh ? 'What the icons mean (' + fresh + ' new)' : 'What the icons mean';
    if (!legendTold && !store(LEGEND_TIP)) { store(LEGEND_TIP, '1'); legendHint(); }
    legendTold = true;
  }

  // ---------- special thanks (Ashmata, 2026-12-22) ----------
  // Shown once per game when a phone joins, in a quiet moment (not the host's own phone; see thanksCalm), and any time
  // from Settings. If a fight or a vote starts while the automatic card is up, it closes by itself. Thanks first; the tip link is one soft line. Nexus's rules forbid hinting that
  // development depends on donations, so the words only thank and say it is never needed.
  const TIP_URL = 'https://ko-fi.com/ashmatonia';
  const THANKS = [['Maxamillion', 'Supporting staff and playtest'], ['Clay G.', 'Dev ops'], ['Cosmo M.', 'Supporter and playtest'], ['Wynnie', 'Supporter and playtest']];
  let thanksTimer = 0, thanksDone = false, thanksAuto = false;
  function thanksSheet() {
    return { title: 'Thank you for playing', icon: null, body: h('div', { class: 'thanks', id: 'thanks' },
      h('img', { class: 'by', src: AT + 'icon/brand/studio.png', alt: 'Ashmatonia Studios', draggable: 'false' }),
      h('p', null, 'DD2 Couch Co-op+ is free, made by Ashmatonia Studios. We are glad you are here.'),
      h('h2', null, 'Special thanks'),
      h('ul', { id: 'thanksList' }, THANKS.map(x => h('li', null, h('b', null, x[0]), ' ', h('span', { class: 'dim' }, x[1])))),
      h('p', { class: 'dim', id: 'thanksAsk' }, 'If you enjoyed your evening and would like to say thanks, you are welcome to leave a tip. It is never needed: the mod stays free and works the same for everyone.'),
      h('div', { class: 'xbtns' },
        h('a', { class: 'btnlink', id: 'thanksTip', href: TIP_URL, target: '_blank', rel: 'noopener noreferrer' }, 'Leave a tip on Ko-fi'),
        btn({ id: 'thanksOk', 'data-k': 'thanksOk', click: closeSheet }, 'Continue'))) };
  }
  // A quiet moment only: nothing the group is waiting on (a fight, a vote or dice, loot, the Inn, a card to answer),
  // nothing under a finger, and not behind the big Watch view.
  function thanksCalm() {
    return !!(live && status === 'seated' && view && !view.you.isHost && !view.inCombat && !ui.dec && !loot.d && !camp.d && !inn.d
      && !blockCard() && !holdActive && !tv.big && ['lobby', 'place', 'map'].indexOf(shown) >= 0);
  }
  // Once per game: the game's key id is remembered, so a reload, a reconnect or scanning the code again does not repeat it,
  // and next evening's game (a new key) shows it once more. With storage blocked it is once per page load.
  const thanksGame = () => linkKid || 'plain';
  function thanksMaybe() {
    if (thanksAuto && !(ui.sheet && ui.sheet.t === 'thanks')) thanksAuto = false;
    if (thanksAuto && !thanksCalm()) { thanksAuto = false; closeSheet(); return; }   // the game moved on: get out of the way
    if (thanksDone || thanksTimer || ui.sheet || !thanksCalm()) return;
    if (store('dd2ss.thanked') === thanksGame()) { thanksDone = true; return; }
    thanksTimer = setTimeout(() => {
      thanksTimer = 0;
      if (thanksDone || ui.sheet || !thanksCalm()) return;
      thanksDone = true; store('dd2ss.thanked', thanksGame());
      thanksAuto = true; openSheet({ t: 'thanks' });
    }, 2500);
  }
  $('thanksBtn').addEventListener('click', () => { if (!$('menu').hidden) roll('menu'); if (view) openSheet({ t: 'thanks' }); });
  function thanksFoot() { $('thanksBtn').hidden = !live || status !== 'seated' || !view; }
  function gameWords(name) {
    const low = name.toLowerCase();
    for (const q of infos.values()) for (const line of q.lines) { const g = glossFind(line); if (g.game && g.name.toLowerCase().replace(/\s+x\d+$/, '') === low) return g.game; }
    return '';
  }
  // What the moves could add (Ashmata, 2026-12-23: "the ones that COULD be added that turn by looking at all available moves").
  // Read by the PC from the game's own skill data when the key is open: on a hero's turn the moves they can use now, else all
  // they have equipped. Asked again when the turn moves on, and a few times more while a picture is still on its way.
  const could = { key: '', hero: 0, turn: false, list: null, tries: 0, timer: 0 };
  function couldHero(s) {
    const ok = view.heroes.filter(u => u.alive), by = f => ok.find(f);
    return by(u => u.id === s.hero) || by(u => u.id === view.turn.actor) || by(mine) || ok[0] || null;
  }
  function askMoves(s) {
    const u = couldHero(s), key = u ? u.id + '|' + view.turn.v + '|' + view.turn.actor : '';
    if (key === could.key) return u;
    could.key = key; could.tries = 0; clearTimeout(could.timer);
    if (u && could.hero !== u.id) could.list = null;
    if (u) send({ type: 'look', moves: u.id });
    return u;
  }
  function onMoves(m) {
    could.hero = int(m.hero, 0); could.turn = m.turn === true;
    could.list = arr(m.effects).slice(0, 40).map(x => { x = obj(x); return { name: str(x.name, 60), tone: str(x.tone, 8), desc: str(x.desc, 300), icon: iconUrl(x.icon) || null, by: arr(x.by).slice(0, 12).map(b => ({ skill: str(obj(b).skill, 60), on: str(obj(b).on, 20) })) }; }).filter(x => x.name);
    clearTimeout(could.timer);
    if (could.list.some(x => !x.icon) && could.tries++ < 3) could.timer = setTimeout(() => { if (ui.sheet && ui.sheet.t === 'legend' && view && view.inCombat) send({ type: 'look', moves: could.hero }); }, 1300);
    if (ui.sheet && ui.sheet.t === 'legend') render();
  }
  function couldList(s, row, mk) {
    const u = askMoves(s), list = u && could.hero === u.id ? could.list : null, now = u && u.id === view.turn.actor;
    if (!u) return null;
    return [h('h2', { id: 'couldhead' }, now ? 'What ' + u.name + ' could add this turn' : 'What ' + u.name + '\u2019s moves could add'),
      h('div', { class: 'faces', id: 'couldwho' }, view.heroes.filter(x => x.alive).map(x => btn({ class: 'small' + (x === u ? ' on' : ''), 'data-could': x.id, 'data-k': 'cl' + x.id, 'aria-pressed': x === u ? 'true' : 'false', click: () => { s.hero = x.id; render(); } }, x.name))),
      !list ? h('p', { class: 'dim' }, 'Loading\u2026') : !list.length ? h('p', { class: 'dim', id: 'couldnone' }, now ? 'No move they can use now adds a token or effect.' : 'None of their moves adds a token or effect.')
        : h('ul', { id: 'legendCould' }, list.map(x => row(mk(x), x.name, x.desc, glossFind(x.name).note, 'mv:' + x.name.toLowerCase(), 0,
          h('p', { class: 'by' }, x.by.map((b, i) => [i ? ', ' : '', h('b', null, b.skill), b.on ? ' (' + b.on + ')' : ''])))))];
  }
  function legendSheet(s) {
    if (!view.inCombat) return null;
    const seen = new Map(), alive = view.heroes.concat(view.enemies).filter(u => u.alive);
    alive.forEach(u => u.status.forEach(q => { const k = q.name.toLowerCase(); if (!seen.has(k)) seen.set(k, q); }));
    const MOD = 'Couch Co-op+ note, not the game’s text.';
    const row = (pic, name, game, note, key, own, extra) => h('li', key ? { 'data-legend': key } : null, h('span', { class: 'lpic', 'aria-hidden': 'true' }, pic), h('div', null, h('b', null, name),
      game ? h('p', { class: 'lgame' }, game) : null, !game && note ? [h('p', null, note), own ? null : h('p', { class: 'whose' }, MOD)] : null, extra || null));
    const mk = q => h('span', { class: 'mk ' + (q.tone === 'good' || q.tone === 'bad' || q.tone === 'dot' ? q.tone : '') + (q.icon ? ' pic' : '') }, q.icon ? icon('lg' + q.name, q.icon, 'mkp', short(q.name)) : short(q.name));
    const toks = [...seen.values()].map(q => { const g = glossFind(q.name); return row(mk(q), q.name, gameWords(q.name), g.note || (q.tone === 'good' ? 'A good token or effect.' : q.tone === 'bad' ? 'A bad token or effect.' : q.tone === 'dot' ? 'Damage (or healing) at the start of each of their turns.' : ''), 'st:' + q.name.toLowerCase()); });
    if (alive.some(u => u.door)) toks.push(row(h('span', { class: 'lsw door' }, '0'), 'Death’s Door', '', GLOSS["death's door"], 'door'));
    const sw = (cls, text) => h('span', { class: 'lsw ' + cls }, text || '');
    const mine = [
      row(sw('acting'), 'Gold glow', '', 'Whose turn it is now.', 'acting', 1),
      row(sw('mine', 'Aa'), 'Teal name', '', 'One of your heroes.', 'mine', 1),
      row(sw('hp'), 'Bar and dots', '', 'The bar is health; the dots under a hero are stress, out of 10.', 'hp', 1),
      row(sw('picked'), 'Thick outline and a tick', '', 'The skill you chose or are reading, in your colour. The tick shows it without colour.', 'picked', 1),
      row(sw('looking'), 'Bar and number on top', '', 'A skill another player is looking at: their number and colour on the top bar, like their bracket on the Shared Screen. It never changes what you are reading.', 'looking', 1),
      row(sw('grey'), 'Grey skill', '', 'Cannot be used now. Tap it to see why.', 'grey', 1),
      row(sw('next'), 'Dashed teal edge', '', 'Your hero acts next (turn order).', 'next', 1),
      row(sw('sugg'), 'Dashed gold edge', '', 'What another player suggested.', 'sugg', 1),
      row(sw('reach'), 'Ember fill', '', 'Who the skill being looked at can reach.', 'reach', 1)
    ].concat(view.seats.filter(x => x.seat > 0).map(x => row(h('span', { class: 'lsw seatglow ' + seatCls(x.seat) }, h('b', null, x.seat)), 'Player ' + x.seat + ' glow', '',
      seatName(x.seat) + (x.seat === view.you.seat ? ' point' : ' points') + ' at things in this colour, here and on the Shared Screen.', 'seat' + x.seat, 1)));
    return { title: 'What the icons mean', icon: null, body: h('div', { class: 'legend', id: 'legend' },
      h('h2', null, 'Tokens and effects in this fight'), toks.length ? h('ul', { id: 'legendTokens' }, toks) : h('p', { class: 'dim', id: 'legendNone' }, 'Nobody has a token or effect right now.'),
      couldList(s, row, mk),
      h('h2', null, 'Marks on this phone'), h('p', { class: 'whose' }, 'These are Couch Co-op+’s own marks, not the game’s.'), h('ul', { id: 'legendMarks' }, mine)) };
  }

  // ---------- your hero's moments (dd2-46): crits, Death's Door, meltdowns, on the owner's phone only ----------
  // From what every view already carries: the host's log lines ("Vann used Wicked Slice: Cultist 7 damage (crit)", as
  // HitLog writes them), each hero's deathsDoor, and stress reaching 10. A flash and a buzz; under less motion, neither
  // (screen readers still hear one line). Nothing fires for what was already there when the page (re)connected.
  COMFORT_SWITCHES.push(['moments', 'Hero moments', 'Your hero\u2019s crits, Death\u2019s Door and meltdowns flash on screen and buzz.']);
  const momentBox = $('moment');
  let seenNotice = -1, momentTimer = 0;
  const meltedAt = {};   // hero id -> when its meltdown was shown: the host's line and stress 10 may come in different views
  const esc = t => t.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  function heroMoments(prev) {
    const me = view.you.seat, mineNow = view.heroes.filter(u => u.owner === me), top = view.noticeLog.reduce((m, n) => Math.max(m, n.v), 0);
    const fresh = prev && seenNotice >= 0 ? view.noticeLog.filter(n => n.v > seenNotice) : [];
    seenNotice = Math.max(seenNotice, top);
    const on = comfort.moments && view.inCombat;
    document.body.classList.toggle('doorbeat', on && !calm() && mineNow.some(u => u.alive && u.door));
    if (!prev || !on) return;
    const was = id => prev.heroes.find(x => x.id === id);
    for (const u of mineNow) {
      const p = was(u.id), name = esc(u.name);
      if (!p || !u.alive) continue;
      const melt = u.stress >= 10 && p.stress < 10 || fresh.some(n => new RegExp('^' + name + ' has a meltdown', 'i').test(n.text));
      if (melt && Date.now() - (meltedAt[u.id] || 0) < 15000) continue;
      if (melt) { meltedAt[u.id] = Date.now(); moment('bad', 'Meltdown!', u.name + '\u2019s stress broke', [200, 100, 200]); continue; }
      if (u.door && !p.door) { moment('bad', 'Death\u2019s Door', u.name + ': any hit could kill', [70, 110, 70, 400, 70, 110, 70]); continue; }
      const dealt = fresh.find(n => new RegExp('^' + name + ' (used|acted)\\b').test(n.text) && /\(crit\)/.test(n.text));
      const taken = fresh.find(n => n !== dealt && new RegExp('(^|: |; )' + name + ' [^;]*damage \\(crit\\)').test(n.text));
      if (dealt) moment('good', 'Critical hit!', u.name, [40, 40, 90]);
      else if (taken) moment('bad', 'Critical hit taken', u.name, [120]);
    }
  }
  function moment(tone, big, small, pattern) {
    say(big + ' ' + small + '.');
    buzz(pattern, true);
    if (calm()) return;
    clearTimeout(momentTimer);
    momentBox.className = tone;
    momentBox.replaceChildren(big, h('small', null, small));
    momentBox.hidden = false;
    void momentBox.offsetWidth;   // start the flash again even if one is still showing
    momentBox.classList.add('go');
    momentTimer = setTimeout(() => { momentBox.hidden = true; }, 1600);
  }

  // ---------- table extras (docs/protocol-addons.md): pings, dibs, wishlist ----------
  // None of these acts in the game. Pings and suggestions are toasts over the screen (the fight never changes shape);
  // dibs and wishes are marks on the bag and shop.
  const ext = { dibs: [], lists: [], hint: null };
  const REACTS = [['nice', 'Nice!'], ['careful', 'Careful!'], ['wait', 'Wait'], ['go', 'Go!'], ['help', 'Help!'], ['thanks', 'Thanks']];
  const sameJson = (a, b) => JSON.stringify(a) === JSON.stringify(b);
  function toast(text, cls, ms) {
    const box = $('pings'), p = h('p', { class: cls || '' }, text);
    box.appendChild(p);
    while (box.childNodes.length > 3) box.removeChild(box.firstChild);
    setTimeout(() => p.remove(), ms || 4500);
  }
  // ---- pings and suggestions (dd2-42) ----
  function signal(m) { if (!send(Object.assign({ type: 'signal' }, m))) toast('Not connected. Try again in a moment.', 'no'); }
  $('reacts').replaceChildren(...REACTS.map(([k, w]) => btn({ 'data-react': k, click: () => { signal({ kind: 'react', react: k }); roll('reactPanel'); } }, w)));
  $('reactBtn').addEventListener('click', () => roll('reactPanel'));
  // Missed pings (docs/protocol-addons.md): after a reconnect the hub resends what a dead line swallowed, marked
  // missed:true with ago (seconds). The ids shown are kept for this tab and this game (link key id), so a resent one
  // that did arrive is skipped, and the newest goes out in hello as signalSeen.
  const K_SIG = 'dd2ss.sig';
  let sigMem = null;
  function sigLoad() {
    const scope = linkKid || 'plain';
    if (sigMem && sigMem.scope === scope) return sigMem;
    let s = null;
    try { s = JSON.parse(store(K_SIG, undefined, true) || 'null'); } catch (e) {}
    sigMem = { scope, ids: s && s.scope === scope && Array.isArray(s.ids) ? s.ids.filter(n => Number.isInteger(n) && n > 0).slice(-32) : [] };
    return sigMem;
  }
  function sigSeen() { const ids = sigLoad().ids; return ids.length ? Math.max(...ids) : 0; }
  function sigMark(id) {
    const s = sigLoad();
    if (s.ids.includes(id)) return;
    s.ids.push(id);
    if (s.ids.length > 32) s.ids.shift();
    store(K_SIG, JSON.stringify(s), true);
  }
  function onSignal(m) {
    const text = str(m.text, 200), to = int(m.to, 0), hero = idOrNull(m.hero), me = view ? view.you.seat : 0;
    const id = int(m.id, 0), missed = m.missed === true, ago = Math.max(0, Math.min(int(m.ago, 0), 3600));
    if (!text) return;
    if (id > 0) {
      if (missed && sigLoad().ids.includes(id)) return;   // it did arrive before the line died
      sigMark(id);
    }
    // A missed one is quieter: no ember edge, no animation, and how long ago it was sent. Toasts never buzz or sound.
    if (missed) toast(text + ' · ' + (ago < 1 ? 'just now' : ago + ' s ago'), 'missed');
    else toast(text, to && to === me ? 'to' : '');
    const u = view && hero !== null ? view.heroes.find(x => x.id === hero) : null;
    if (m.kind !== 'react' && u && (to === me || !to && u.owner === me)) { ext.hint = { hero, skill: str(m.skill, 80), target: idOrNull(m.target), at: Date.now() - ago * 1000 }; render(); }
  }
  function onAddonNote(m) {
    const text = str(m.text, 200);
    if (text) toast(text, m.ok === true ? 'ok' : 'no', m.ok === true ? 1600 : 4500);   // the rate limit's "Easy there" included
  }
  // Whoever chooses for this hero: suggestions go to that seat (everyone when it is me).
  const askSeat = u => u && u.hero && u.owner && u.owner !== view.you.seat ? u.owner : 0;
  function offExtras(u, s) {
    if (!view.inCombat || !u.hero) return null;
    const theirs = askSeat(u);
    return theirs ? h('div', { class: 'xbtns' },
      btn({ id: 'suggestSkill', 'data-k': 'suggestSkill', click: () => signal({ kind: 'skill', to: theirs, hero: u.id, skill: s.id }) }, 'Suggest to ' + seatName(theirs))) : null;
  }
  function unitExtras(u) {
    if (!view.inCombat || u.hero || !u.alive) return null;
    const a = unitById(view.turn.actor), to = view.turn.phase === 'choose' ? askSeat(a) : 0;
    return h('div', { class: 'xbtns' }, btn({ id: 'suggestTarget', 'data-k': 'suggestTarget', click: () => signal(Object.assign({ kind: 'target', target: u.id }, to ? { to, hero: a.id } : {})) },
      to ? 'Suggest ' + u.name + ' to ' + seatName(to) : 'Point out ' + u.name));
  }
  // Outlines: what a partner suggested for the hero acting now.
  function extrasHints() {
    const mark = (sel, cls) => { const n = el.screen.querySelector(sel); if (n) n.classList.add(cls); };
    const t = view && view.inCombat ? view.turn : null, hn = ext.hint;
    if (!t) return;
    if (hn && hn.hero === t.actor && Date.now() - hn.at < 60000) {
      if (hn.skill) mark('button[data-skill="' + hn.skill + '"], button[data-off="' + hn.skill + '"]', 'sugg');
      if (hn.target !== null) mark('[data-target="' + hn.target + '"], [data-unit="' + hn.target + '"]', 'sugg');
    }
  }
  // ---- dibs on loot (dd2-47): marks only, never blocks ----
  function onDibs(m) {
    const d = arr(m.items).map(x => { x = obj(x); return { key: str(x.key, 128), id: str(x.id, 80), seats: arr(x.seats).map(n => int(n, 0)).filter(n => n > 0), names: arr(x.names).map(n => str(n, 24)), yours: x.yours === true }; }).filter(x => x.key && x.seats.length);
    if (!sameJson(d, ext.dibs)) { ext.dibs = d; render(); }
  }
  const dibsOf = it => ext.dibs.find(x => x.key === it.key) || null;
  const dibsBadge = it => { const d = dibsOf(it); return d ? h('span', { class: 'dib', title: 'Dibs: ' + d.names.join(', ') }, d.seats.map(n => h('i', { class: seatCls(n), style: 'background:var(--seat' + seatCls(n).slice(1) + ')' }, n))) : null; };
  function dibsBox(it) {
    const d = dibsOf(it), me = view.you.seat, who = d ? d.seats.map((n, i) => (n === me ? 'you' : d.names[i] || seatName(n)) + (i === 0 && d.seats.length > 1 ? ' (first)' : '')) : [];
    return h('div', { class: 'dibs', id: 'dibsbox' }, h('h2', null, 'Dibs'),
      h('p', { class: 'dim', id: 'dibswho' }, d ? 'Called by ' + who.join(', ') + '. Dibs never block anyone.' : 'Nobody has called dibs. Dibs only tell the others; they block nothing.'),
      btn({ id: 'dibsBtn', 'data-k': 'dibsBtn', click: () => { if (!send({ type: 'dibs', item: it.key, on: !(d && d.yours) })) toast('Not connected. Try again in a moment.', 'no'); } }, d && d.yours ? 'Release my dibs' : 'Call dibs'));
  }
  // ---- wishlist (dd2-53): trinkets each player hopes to find ----
  function onWishlist(m) {
    const l = arr(m.lists).map(x => { x = obj(x); return { seat: int(x.seat, 0), name: str(x.name, 24), yours: x.yours === true, items: arr(x.items).map(i => ({ id: str(obj(i).id, 80), name: str(obj(i).name, 64) })).filter(i => i.id) }; }).filter(x => x.seat > 0 && x.items.length);
    if (!sameJson(l, ext.lists)) { ext.lists = l; render(); }
  }
  // A shop offer names no item id; its picture's address does (/icon/item/<id>.png), when there is one.
  const offerItem = o => { const m = /\/icon\/item\/([a-z0-9_]+)\.png$/.exec(o.icon || ''); return o.itemId || (m ? m[1] : ''); };   // "itemId" if a later host sends it
  const sameThing = (w, id, name) => !!id && w.id.toLowerCase().replace(/[^a-z0-9_]/g, '_') === id.toLowerCase().replace(/[^a-z0-9_]/g, '_') || !!name && !!w.name && w.name.toLowerCase() === name.toLowerCase();
  const wishedBy = (id, name) => ext.lists.filter(l => l.items.some(w => sameThing(w, id, name)));
  function wishBadge(id, name) { const by = wishedBy(id, name).filter(l => !l.yours); return by.length ? h('span', { class: 'wish', title: by.map(l => l.name).join(', ') + ' would like this' }, '★', by.map(l => l.seat)) : null; }
  function wishBox(id, name) {
    const by = wishedBy(id, name), mineOn = by.some(l => l.yours), others = by.filter(l => !l.yours).map(l => l.name || seatName(l.seat));
    return h('div', { class: 'wishbox', id: 'wishbox' }, others.length ? h('p', { id: 'wishwho' }, '★ ' + others.join(', ') + (others.length > 1 ? ' want' : ' wants') + ' this') : null,
      id ? btn({ id: 'wishBtn', 'data-k': 'wishBtn', 'aria-pressed': mineOn ? 'true' : 'false', click: () => { if (!send({ type: 'wish', item: id, name, on: !mineOn })) toast('Not connected. Try again in a moment.', 'no'); } }, mineOn ? '★ On my wishlist (remove)' : '☆ Add to my wishlist') : null);
  }
  function wishlistBox() {
    if (!ext.lists.length) return null;
    return h('div', { id: 'wishlists' }, h('h2', null, 'Wishlists'), ext.lists.map(l => h('div', null, h('b', null, l.yours ? 'You' : l.name || seatName(l.seat)),
      h('ul', null, l.items.map(w => h('li', null, h('span', null, w.name || w.id), l.yours ? btn({ class: 'quiet', 'data-unwish': w.id, 'aria-label': 'Remove ' + (w.name || w.id), click: () => send({ type: 'wish', item: w.id, on: false }) }, '×') : null))))));
  }
