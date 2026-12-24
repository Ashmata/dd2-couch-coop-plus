  // ---------- the player screen (2026-12-23): who is here, who plays which hero, passing heroes on and asking for them ----------
  // Opened with Party in the bottom bar. The rules are the PC's (Core/Session.Heroes.cs): a player passes their own hero
  // on, or asks for one and its player says yes or no; the host moves any hero at once and answers for someone who is away.
  // A hero waiting for an order goes over at once; one that is acting goes over when that is done.
  const crew = { ask: 0, note: '', bad: false, sig: '', body: null };
  const nameOf = n => { const x = seatInfo(n); return (x && x.name) || 'Seat ' + n; };
  function crewSay(m) {
    crew.note = ''; crew.ask = 0;
    if (!send(m)) { crew.note = 'Not connected. Try again in a moment.'; crew.bad = true; }
    render();
  }
  function onCrewNote(text, bad) {
    crew.note = text; crew.bad = bad;
    if (ui.sheet && ui.sheet.t === 'crew') render(); else if (text) toast(text);
  }
  function crewFoot() {
    const b = $('crewBtn'), on = !!(live && status === 'seated' && view), n = on ? view.asks.filter(x => x.answer).length : 0, badge = b.querySelector('.lbadge');
    b.hidden = !on;
    badge.hidden = !n; badge.textContent = n ? String(n) : '';
  }
  $('crewBtn').addEventListener('click', () => { if (view) { crew.note = ''; crew.ask = 0; crew.sig = ''; openSheet({ t: 'crew', hero: 0 }); } });
  const heroNamed = id => (view.heroes.find(x => x.id === id) || { name: 'this hero' }).name;
  // Someone asks for a hero I speak for: a card on the game screens, like a player who wants to join. Not in a fight, where it
  // would push the skills from under a finger: there a line pops up and Party in the bottom bar shows a number.
  function askCards() {
    if (!view || view.inCombat || ui.sheet && ui.sheet.t === 'crew') return null;
    return view.asks.filter(x => x.answer).map(askCard);
  }
  function askCard(x) {
    const u = view.heroes.find(q => q.id === x.hero), away = u && u.owner !== view.you.seat;
    return h('div', { class: 'wish', 'data-ask': x.id }, h('b', null, nameOf(x.from) + ' asks for ' + heroNamed(x.hero)), away ? h('span', { class: 'dim' }, nameOf(u.owner) + (seatHere(u.owner) ? ' lets you play' : ' is away') + ', so you decide.') : null,
      h('div', { class: 'acts' }, btn({ class: 'primary', 'data-k': 'ay' + x.id, click: () => crewSay({ type: 'hero', verb: 'answer', id: x.id, yes: true }) }, 'Hand over'), btn({ 'data-k': 'an' + x.id, click: () => crewSay({ type: 'hero', verb: 'answer', id: x.id, yes: false }) }, 'No')));
  }
  // A hero changed hands: said once, on the phones it matters to.
  function heroesMoved(prev) {
    for (const x of view.asks) if (x.answer && !prev.asks.some(q => q.id === x.id && q.answer)) { toast(nameOf(x.from) + ' asks for ' + heroNamed(x.hero) + (view.inCombat ? '. Tap Party below to answer' : ''), '', 9000); buzz(40); }
    for (const u of view.heroes) {
      const p = prev.heroes.find(x => x.id === u.id), me = view.you.seat;
      if (!p || p.owner === u.owner || prev.you.seat !== me) continue;
      if (u.owner === me) { toast('You play ' + u.name + ' now'); buzz(40); }
      else if (p.owner === me) toast(nameOf(u.owner) + ' plays ' + u.name + ' now');
    }
  }
  function crewSheet(s) {
    // The view arrives often: the same picture keeps the same buttons, so none is pulled from under a finger.
    const sig = JSON.stringify([s.hero, crew.ask, crew.note, crew.bad, view.you, view.seats, view.asks, shown === 'choose', rtt === null ? 0 : Math.round(rtt / 25), emptyCount(), !!inn.d, view.heroes.map(u => [u.id, u.name, u.cls, u.owner, u.rank, u.alive, u.icon, u.next, u.nextHost, u.was])]);
    if (sig !== crew.sig || !crew.body) { crew.sig = sig; crew.body = [view.asks.filter(x => x.answer).map(askCard), crewHeroes(s), crewPlayers()]; }
    return { title: 'Players and heroes', body: crew.body };
  }
  const crewNote = () => crew.note ? h('p', { class: crew.bad ? 'why' : 'state', id: 'crewnote', role: 'status' }, crew.note) : null;
  function crewHeroes(s) {
    if (shown === 'choose') return h('p', { class: 'dim', id: 'crewpick' }, 'Heroes are being chosen now: claim and give places on the Play tab.');
    const list = view.heroes.filter(u => u.rank > 0).sort((a, b) => b.rank - a.rank).slice(0, 4), u = list.find(x => x.id === s.hero && x.alive);
    if (!list.length) return h('p', { class: 'dim', id: 'crewpick' }, 'No expedition is running, so there are no heroes to hand out yet.');
    return [h('p', { class: 'dim' }, view.you.isHost ? 'Tap a hero to give them to someone.' : 'Tap your hero to pass them on, or someone else\u2019s to ask for them.'),
      h('div', { class: 'places', id: 'crewheroes' }, Array.from({ length: Math.min(emptyCount(), 4 - list.filter(x => x.alive).length) }, (_, i) => h('div', null,
        btn({ class: 'hole', 'data-crewempty': i, 'data-k': 'ce' + i, 'aria-label': 'Empty place: see who can join', click: () => { if (inn.d && inn.d.place === 'inn') closeSheet(); toFresh(); } }, h('span', { class: 'ic un', 'aria-hidden': 'true' }, '+'), h('b', { class: 'dim', 'aria-hidden': 'true' }, '\u00a0'), h('span', null, 'Empty')))), list.map(x => h('div', null,
        btn({ class: x === u ? 'on' : '', disabled: !x.alive, 'data-crew': x.id, 'data-k': 'cw' + x.id, 'aria-pressed': x === u ? 'true' : 'false', 'aria-label': x.name + ', ' + x.cls + ', played by ' + seatName(x.owner), click: () => { s.hero = x === u ? 0 : x.id; crew.note = ''; render(); } },
          icon('cw' + x.id, x.icon, 'un', initial(x.name)), h('b', { class: 'dim', 'aria-hidden': 'true' }, x.rank), h('span', null, x.alive ? x.name : 'Dead')),
        seatPill(x.owner, '', x.owner === view.you.seat ? ' you' : ''),
        x.next ? h('small', { class: 'dim' }, 'then ' + seatName(x.next)) : null))),
      u ? crewChoices(u) : null, crewNote()];
  }
  function crewChoices(u) {
    const me = view.you.seat, mine = u.owner === me, asked = view.asks.find(x => x.hero === u.id && x.from === me);
    const give = view.seats.filter(x => x.seat !== u.owner), move = seat => crewSay({ type: 'hero', verb: 'move', hero: u.id, seat });
    if (u.next) return h('div', { class: 'about', id: 'crewdo' }, h('p', null, u.name + ' goes to ' + seatName(u.next) + ' after this action.' + (u.nextHost && !view.you.isHost ? ' The host decided that.' : '')), mine && !u.nextHost || view.you.isHost ? btn({ class: 'wide', 'data-k': 'crewkeep', id: 'crewkeep', click: () => move(u.owner) }, 'Leave ' + u.name + ' with ' + (mine ? 'me' : nameOf(u.owner))) : null);
    if (mine || view.you.isHost) return h('div', { class: 'about', id: 'crewdo' }, h('p', null, 'Give ' + u.name + ' to:'), give.length ? h('div', { class: 'acts' }, give.map(x => btn({ 'data-give': x.seat, 'data-k': 'gv' + x.seat, disabled: x.state !== 'connected' && !view.you.isHost, click: () => move(x.seat) }, x.seat === me ? 'Me' : nameOf(x.seat) + (x.state === 'connected' ? '' : ' (away)'))))
      : h('p', { class: 'dim' }, 'Nobody else is here yet.'));
    return h('div', { class: 'about', id: 'crewdo' }, asked ? [h('p', null, 'You asked ' + nameOf(u.owner) + ' for ' + u.name + '.' + (seatHere(u.owner) ? '' : ' They are away, so the host decides.')), btn({ class: 'wide', id: 'crewback', 'data-k': 'crewback', click: () => crewSay({ type: 'hero', verb: 'withdraw', id: asked.id }) }, 'Take it back')]
      : [u.was === me ? h('p', null, 'You played ' + u.name + ' before.') : null, btn({ class: 'primary wide', id: 'crewask', 'data-k': 'crewask', click: () => crewSay({ type: 'hero', verb: 'ask', hero: u.id }) }, u.was === me ? 'Ask for ' + u.name + ' back' : 'Ask ' + nameOf(u.owner) + ' for ' + u.name)]);
  }
  // Everyone at the table. On the host's phone: Play for Them and Remove, the F8 panel's jobs (Coop/Hub/HostPhoneSeats.cs).
  function crewPlayers() {
    const me = view.you, state = s => s.state !== 'connected' ? 'Away' : s.slow ? 'Online, slow connection' : 'Online';
    return [h('h2', null, 'Players'), h('div', { id: 'seatsBox' }, view.seats.map(s => {
      const nm = nameOf(s.seat), guest = me.isHost && s.seat !== me.seat && s.seat !== 1;
      if (guest && crew.ask === s.seat) return h('div', { class: 'srow ask', 'data-seat': s.seat }, h('span', null, 'Remove ' + nm + '? Their phone is disconnected and their heroes go to you. They can join again as a new player.'),
        btn({ 'data-k': 'rmy' + s.seat, click: () => crewSay({ type: 'remove', seat: s.seat }) }, 'Remove'), btn({ 'data-k': 'rmn' + s.seat, click: () => { crew.ask = 0; render(); } }, 'Keep'));
      return h('div', { class: 'srow' + (s.state === 'connected' ? '' : ' off'), 'data-seat': s.seat }, h('span', { class: 'sb ' + seatCls(s.seat) }, h('b', null, s.seat)), h('span', null, h('b', null, nm + (s.seat === me.seat ? ' (you)' : '')),
        h('small', null, [s.seat === 1 ? 'Host' : '', s.takeover ? (me.isHost ? 'you play for them' : 'the host plays for them') : '', state(s) + (s.seat === me.seat && live && rtt !== null ? ', ' + rtt + ' ms' : '')].filter(Boolean).join(' \u00b7 '))),
        guest ? btn({ 'data-k': 'pf' + s.seat, click: () => crewSay({ type: 'playFor', seat: s.seat, on: !s.takeover }) }, s.takeover ? 'Give Back' : 'Play for Them') : null,
        guest ? btn({ 'data-k': 'rm' + s.seat, click: () => { crew.ask = s.seat; crew.note = ''; render(); } }, 'Remove') : null);
    })), view.heroes.length && shown !== 'choose' ? null : crewNote()];
  }
