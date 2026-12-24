  // ---------- before a run (docs/camp-screens.md): choosing heroes, and the Altar of Hope ----------
  const camp = { d: null, hero: null, info: null, recruit: null, area: null, look: null, note: '', bad: false, busy: 0, skill: null };
  function onCamp(m) {
    const was = camp.d ? camp.d.screen : '';
    camp.d = { screen: str(m.screen, 12), set: m.set === true, full: m.full === true, ready: arr(m.ready).map(x => int(x, 0)), wait: arr(m.wait).map(x => int(x, 0)), in: int(m.in, 0), candles: int(m.candles, 0), guests: m.guests !== false,
      slots: arr(m.slots).slice(0, 4).map(x => { x = obj(x); return { hero: int(x.hero, 0), seat: int(x.seat, 1) }; }),
      heroes: arr(m.heroes).slice(0, 40).map(x => { x = obj(x); return { id: int(x.id, 0), name: str(x.name, 40), cls: str(x.cls, 40), icon: iconUrl(x.icon) || null }; }),
      areas: arr(m.areas).slice(0, 12).map(x => { x = obj(x); return { id: str(x.id, 128), name: str(x.name, 60), locked: x.locked === true, hostOnly: x.hostOnly === true, why: str(x.why, 200), icon: iconUrl(x.icon) || null,
        entries: arr(x.entries).slice(0, 40).map(e => { e = obj(e); return { id: str(e.id, 128), name: str(e.name, 60), next: str(e.next, 220), why: str(e.why, 120), have: int(e.have, 0), total: int(e.total, 0),
          cost: int(e.cost, 0), can: e.can === true, give: e.give === true, spent: int(e.spent, 0), goal: int(e.goal, 0), marks: arr(e.marks).slice(0, 40).map(q => int(q, 0)), icon: iconUrl(e.icon) || null }; }) }; }) };
    if (was !== camp.d.screen) {
      camp.hero = camp.info = camp.area = camp.look = camp.recruit = null; camp.note = '';
    }
    render();
  }
  function onHeroInfo(m) {
    const list = (x, f) => arr(x).slice(0, 30).map(q => f(obj(q)));
    const id = int(m.id, 0), recruit = shown === 'innroom' && inn.look === 'r' + id;
    if (!recruit && camp.hero && id !== camp.hero) return;   // pictures for a hero this player has left
    const info = { id: int(m.id, 0), hpMax: int(m.hpMax, 0), slots: int(m.slots, 0), facts: readFacts(m), quote: str(m.quote, 200),
      quirks: list(m.quirks, x => ({ name: str(x.name, 60), good: x.good === true, desc: str(x.desc, 220) })),
      skills: list(m.skills, x => Object.assign(readSkill(x), { id: str(x.id, 100), name: str(x.name, 60), on: x.on === true, locked: x.locked === true, desc: str(x.desc, 420), icon: iconUrl(x.icon) || null })),
      paths: list(m.paths, x => ({ id: str(x.id, 100), name: str(x.name, 60), on: x.on === true, locked: x.locked === true, lines: arr(x.lines).slice(0, 12).map(q => str(q, 300)).filter(Boolean) })) };
    // The game's text starts with the path's own name and "Vestal Path": the card says that already.
    info.paths.forEach(x => { while (x.lines.length > 1 && (x.lines[0] === x.name || / Path$/.test(x.lines[0]))) x.lines.shift(); });
    if (recruit) inn.info = info; else camp.info = info;
    render();
  }
  function askCamp(verb, extra) { camp.note = ''; if (!send(Object.assign({ type: 'camp', verb }, extra))) { camp.note = 'Not connected. Try again in a moment.'; camp.bad = true; } render(); }
  function pickHero(id) {
    camp.hero = id;
    if (!camp.info || camp.info.id !== id) camp.info = null;
    askCamp('info', { hero: id });
    send({ type: 'camp', verb: 'show', hero: id });   // the Shared Screen shows the same hero
  }
  function closeHero() { camp.hero = null; camp.seek = false; camp.keepHold = null; render(); const n = $('roster'); if (n) n.scrollIntoView({ block: 'center' }); }
  const campNote = () => camp.note ? h('p', { class: camp.bad ? 'why' : 'state', id: 'campnote', role: 'status' }, camp.note) : null;
  // "1 of 3 Ready to Embark": the same words as on the Shared Screen. Nobody else to wait for: no count.
  const readyCount = () => { const d = camp.d, all = d.in + d.wait.length; return all > 1 ? h('b', null, d.in + ' of ' + all + ' Ready to Embark') : null; };
  const readyNames = () => camp.d.in && camp.d.wait.length ? 'Waiting for ' + camp.d.wait.map(s => s === view.you.seat ? 'you' : seatName(s)).join(', ') : '';
  // With everyone else gone, a ready player's next press sets out instead of taking it back.
  function embarkBox(label, can, why) {
    const on = camp.d.ready.includes(view.you.seat) && camp.d.wait.length > 0, names = readyNames(), count = can ? readyCount() : null;
    return h('div', { class: 'embark' }, readyCircle(label, on, !can, () => askCamp('ready', { on: true }), () => askCamp('ready', { on: false }),
      [count, count && can ? h('br') : null, !can ? why : names || (count ? 'The party embarks when everyone is ready.' : '')], 'readywait'));
  }
  function heroSelectScreen() {
    const d = camp.d, me = view.you, byId = id => d.heroes.find(x => x.id === id), at = id => d.slots.findIndex(x => x.hero === id);
    const u = byId(camp.hero), inf = u && camp.info && camp.info.id === u.id ? camp.info : null, where = u ? at(u.id) : -1;
    const own = i => i >= 0 && !!d.slots[i] && (d.slots[i].seat === me.seat || me.isHost), edit = own(where) && !d.set;
    const rec = !d.set && byId(camp.recruit), any = d.slots.some((s, i) => own(i));
    const recruit = id => { if (d.set) return; camp.recruit = id; camp.note = ''; camp.seek = false; render(); window.scrollTo(0, 0); };
    const out = [h('h1', null, 'Choose the party'), rec ? h('div', { class: 'swapbar', id: 'recruiting', role: 'status' }, h('p', null, any ? 'Choose a lit place for the ' + (rec.cls || rec.name) + '.' : 'Claim a place for the ' + (rec.cls || rec.name) + ' first.'),
        btn({ id: 'norecruit', 'data-k': 'norecruit', click: () => { camp.recruit = null; render(); } }, 'Cancel')) : h('p', { class: 'dim' }, d.set ? 'The party is set. Look at the Shared Screen.' : 'Tap a hero to read about them, then Recruit.'),
      h('div', { class: 'places', id: 'places' }, d.slots.map((s, i) => {
        const x = byId(s.hero), yours = s.seat === me.seat, take = !yours && (s.seat === 1 || me.isHost);
        return h('div', null,
          btn({ class: rec ? (own(i) && s.hero !== rec.id ? 'pickme' : 'shut') : x && x.id === camp.hero ? 'on' : '', disabled: rec && !(own(i) && s.hero !== rec.id), 'data-place': i, 'data-k': 'pl' + i, 'aria-label': 'Place ' + (i + 1) + ': ' + (x ? x.cls || x.name : 'empty'),
            click: () => { if (rec) { camp.recruit = null; askCamp('place', { slot: i, hero: rec.id }); } else if (x) { camp.seek = true; pickHero(x.id); } else { camp.note = 'Tap a hero below, then Recruit.'; camp.bad = false; render(); } } }, icon('c' + s.hero + i, x && x.icon, 'un', x ? initial(x.cls || x.name) : '+'), h('b', { class: 'dim', 'aria-hidden': 'true' }, i + 1), h('span', null, x ? x.cls || x.name : 'Empty')),
          seatPill(s.seat, '', yours ? ' you' : ''),
          d.set || !(yours && !me.isHost || take) ? null : btn({ class: 'quiet small', 'data-seat': i, 'data-k': 'st' + i, click: () => askCamp('seat', { slot: i }) }, yours ? 'Yield' : 'Claim'));
      }).reverse()),   // place 1 (the front) on the right, as in the game
      d.set ? null : embarkBox('Ready', d.full, 'Fill all four places to get ready.'), campNote(),
      h('h2', null, 'Heroes'),
      h('div', { class: 'camp', id: 'roster' }, d.heroes.map(x => tapHold(btn({ class: (x.id === camp.hero ? 'on' : '') + (at(x.id) >= 0 ? ' in' : ''), 'data-pickhero': x.id, 'data-k': 'ph' + x.id,
        'aria-label': (x.cls || x.name) + (at(x.id) >= 0 ? ', in the party' : '') }, icon('ch' + x.id, x.icon, 'un', initial(x.cls || x.name)), h('span', { class: 'nm' }, x.cls || x.name)),
        () => { camp.seek = true; pickHero(x.id); }, () => { if (at(x.id) < 0 || own(at(x.id))) recruit(x.id); }, () => camp.hero === x.id)))];
    if (!u) return out;
    out.push(h('span', { id: 'herohead' }), backTo('Heroes', u.name + (u.cls && u.cls !== u.name ? ', ' + u.cls : ''), 'heroback', closeHero));
    if (!inf) return out.concat(h('p', { class: 'dim' }, 'Loading…'));
    if (!d.set) out.push(where < 0 ? btn({ class: 'primary wide', id: 'recruit', 'data-k': 'recruit', click: () => recruit(u.id) }, 'Recruit')
      : own(where) ? btn({ class: 'wide', id: 'recruit', 'data-k': 'recruit', click: () => recruit(u.id) }, 'In place ' + (where + 1) + ' \u00b7 Move') : h('p', { class: 'dim' }, seatName(d.slots[where].seat) + ' plays this hero.'));
    out.push(h('div', { id: 'heroinfo' }, heroFacts(inf.facts, inf.quote)));
    if (inf.paths.length) out.push(h('h2', null, 'Path'), inf.paths.map(x => tapHold(btn({ class: 'sk1' + (x.on ? ' on' : ''), 'data-path': x.id, 'data-k': 'pt' + x.id, 'aria-pressed': x.on ? 'true' : 'false' },
      h('b', null, x.name, x.on || x.locked || edit ? h('span', { class: 'tag' }, x.on ? 'Chosen' : x.locked ? 'Locked' : camp.keepHold === x.id ? 'Keep holding\u2026' : 'Hold to choose') : null), x.lines.map(t => h('span', { class: 'dim' + (/^["\u201c]/.test(t) ? ' quote' : '') }, t))),
      () => { if (edit && !x.on && !x.locked) { camp.keepHold = x.id; render(); } }, () => { camp.keepHold = null; if (edit && !x.on && !x.locked) askCamp('path', { hero: u.id, path: x.id }); }, () => true)));
    out.push(h('div', { class: 'h2row' }, h('h2', null, 'Skills'), h('span', { class: 'dim' }, inf.skills.filter(x => x.on).length + ' / ' + inf.slots + ' equipped')));
    if (!edit && !d.set) out.push(h('p', { class: 'dim' }, 'Recruit this hero to change paths and skills.'));
    const sk = inf.skills.find(x => x.id === camp.skill) || inf.skills[0];
    out.push(h('div', { class: 'campskills' }, inf.skills.map(x => tapHold(btn({ class: 'gi' + (x.on ? ' on' : '') + (x.locked ? ' lock' : '') + (x === sk ? ' look' : ''), 'data-campskill': x.id, 'data-k': 'cs' + x.id, 'aria-pressed': x.on ? 'true' : 'false' },
      icon('cs' + x.id, x.icon, 'sk', ''), h('span', { class: 'nm' }, x.name)),
      () => { camp.skill = x.id; render(); }, () => { camp.skill = x.id; if (edit && !x.locked) askCamp('skill', { hero: u.id, skill: x.id, on: !x.on }); else render(); }, () => camp.skill === x.id))));
    if (sk) out.push(h('div', { class: 'about', id: 'campskill' }, h('h3', null, sk.name), skillFacts(sk), h('p', { class: 'dim' }, sk.locked ? 'Locked: unlock it at the Altar of Hope or a Shrine.' : (sk.on ? 'Equipped.' : 'Not equipped.') + (edit ? sk.on ? ' Hold its picture to take it off.' : ' Hold its picture to equip it.' : ''))));
    out.push(h('h2', null, 'Stats'), statList(inf.hpMax, inf.facts.stats));
    if (inf.quirks.length) out.push(h('h2', null, 'Quirks'), h('ul', { class: 'list' }, inf.quirks.map(x => h('li', null, h('b', null, (x.good ? '+ ' : '- ') + x.name), x.desc ? ': ' + x.desc : ''))));
    return out;
  }
  // A track's line: milestones sit by price, but never so close that the diamonds touch (the game does the same).
  function trackLine(x) {
    const goal = x.goal || 1, steps = x.marks.map((m, i) => Math.max(m - (i ? x.marks[i - 1] : 0), goal * .06)), sum = steps.reduce((a, b) => a + b, 0) || 1;
    let at = 0;
    const pos = steps.map(s => at += s / sum * 100);
    const i = x.marks.findIndex(m => m > x.spent), from = i > 0 ? x.marks[i - 1] : 0, left = i > 0 ? pos[i - 1] : 0;
    const bar = h('span', { class: 'fill' });
    bar.style.width = (i < 0 ? 100 : left + (pos[i] - left) * (x.spent - from) / Math.max(1, x.marks[i] - from)) + '%';
    return h('span', { class: 'tline', 'aria-hidden': 'true' }, bar, x.marks.map((m, k) => { const n = h('i', { class: x.spent >= m ? 'on' : '' }); n.style.left = pos[k] + '%'; return n; }));
  }
  function openArea(id) { camp.area = id; camp.look = null; camp.note = ''; render(); window.scrollTo(0, 0); }
  const leaveArea = () => openArea(null);
  const altarTop = (...left) => h('div', { class: 'ahead' }, left, there('Altar of Hope').map(x => seatPill(x.seat)), h('span', { class: 'adia', id: 'candles' }, candle(camp.d.candles)));
  function altarOverview() {
    const d = camp.d;
    return [altarTop(h('h1', null, 'Altar of Hope')),
      h('div', { class: 'agrid', id: 'areas' }, d.areas.map(x => { const can = x.entries.some(q => q.can);
        return btn({ 'data-area': x.id, 'data-k': 'ar' + x.id, class: (can ? 'can' : '') + (x.locked ? ' lock' : ''), click: () => openArea(x.id) }, icon('ar' + x.id, x.icon, 'un', initial(x.name.replace(/^The /, ''))), h('b', null, x.name),
          h('span', { class: 'dim' }, x.locked ? 'Locked' : x.hostOnly ? 'On the Shared Screen' : can ? 'Something to unlock' : 'Nothing to buy now')); })),
      embarkBox('Embark', !d.set, 'The party is setting out.'), campNote()];
  }
  function altarScreen() {
    const d = camp.d, a = d.areas.find(x => x.id === camp.area), may = d.guests || view.you.isHost;
    if (!a) return altarOverview();
    const e = a.entries.find(x => x.id === camp.look), done = x => x.have >= x.total;
    const buy = (x, give) => {
      if (!(give ? x.give : x.can) || !may) { camp.look = x.id; camp.note = !may ? 'The host has turned off spending for guests.' : done(x) ? 'Everything here is unlocked.' : x.why || 'Not enough candles.'; camp.bad = true; render(); return; }
      if (Date.now() - camp.busy < (give ? 1000 : 3000)) return;   // one purchase at a time
      camp.busy = Date.now();
      askCamp('buy', Object.assign({ id: newId(), entry: x.id, cost: x.cost }, give ? { give } : null));
    };
    const pick = (x, cls, ...kids) => tapHold(btn({ class: cls + (x === e ? ' sel' : '') + (done(x) ? ' done' : '') + (x.why ? ' off' : ''), 'data-offer': x.id, 'data-k': 'of' + x.id }, kids),
      () => { camp.look = camp.look === x.id ? null : x.id; camp.note = ''; render(); }, () => buy(x), () => camp.look === x.id);
    const pic = x => h('span', { class: 'adia' }, icon('of' + x.id, x.icon, 'un', initial(x.name)));
    const lines = a.entries.filter(x => x.marks.length), gifts = a.entries.filter(x => !x.marks.length), big = gifts.length <= 4;
    const sum = f => gifts.reduce((n, x) => n + x[f], 0);
    return [altarTop(btn({ id: 'altarback', 'data-k': 'altarback', click: leaveArea }, '\u2039 Altar of Hope'), h('span', { class: 'grow' })), h('h1', { class: 'aname' }, a.name),
      d.in && d.wait.length ? h('p', { class: 'dim', id: 'readywait', role: 'status' }, readyCount(), ' \u00B7 ' + readyNames()) : null,
      h('div', { id: 'areas', class: 'atabs' }, d.areas.map(x => btn({ 'data-area': x.id, 'data-k': 'ar' + x.id, class: (x === a ? 'on' : '') + (x.entries.some(q => q.can) ? ' can' : ''), 'aria-label': x.name, 'aria-pressed': x === a ? 'true' : 'false',
        click: () => openArea(x.id) }, icon('ar' + x.id, x.icon, 'un', initial(x.name.replace(/^The /, '')))))),
      e ? null : campNote(),
      a.locked ? h('p', { class: 'why' }, a.why || 'Locked') : a.hostOnly ? h('p', { class: 'dim' }, 'This one is used on the Shared Screen. The Drive tab works there too.') : may ? null : h('p', { class: 'dim' }, 'The host has turned off spending for guests.'),
      lines.map(x => pick(x, 'trk', pic(x), h('span', null, h('span', { class: 'tt' }, h('span', null, x.name), candle(x.spent + '/' + x.goal)), trackLine(x)))),
      gifts.length && big ? h('p', { class: 'recol' }, sum('have') + ' / ' + sum('total') + ' unlocked') : null,
      gifts.length ? h('div', { class: 'dias' + (big ? ' big' : '') }, gifts.map(x => pick(x, 'dia', pic(x), h('b', null, x.name), h('span', { class: 'dim' }, x.have + '/' + x.total), done(x) ? 'Done' : candle(x.cost)))) : null,
      !a.locked && !a.hostOnly && a.why ? h('p', { class: 'dim' }, a.why) : null,
      a.locked ? null : btn({ class: 'quiet wide', id: 'altarshow', 'data-k': 'altarshow', click: () => askCamp('area', { area: a.id }) }, 'Show this area on the Shared Screen'),
      e ? tip(icon('tip' + e.id, e.icon, 'un', initial(e.name)), e.name, h('p', null, done(e) ? 'Everything here is unlocked.' : 'Next: ' + (e.next || 'an upgrade')), e.why ? h('p', { class: 'dim' }, e.why) : null, campNote(),
        done(e) ? null : h('div', { class: 'acts' },
          e.give && e.cost > 1 ? tapHold(btn({ id: 'giveone', 'data-k': 'giveone', disabled: !may }, 'Hold to put in ', candle(1)), () => { camp.note = 'Hold the button to put in one candle.'; camp.bad = false; render(); }, () => buy(e, 1), () => true) : null,
          tapHold(btn({ class: 'primary', id: 'doaltar', 'data-k': 'doaltar', disabled: !e.can || !may }, e.can ? 'Hold to unlock ' : 'Costs ', candle(e.cost)), () => { camp.note = 'Hold the button to buy.'; camp.bad = false; render(); }, () => buy(e), () => true))) : null];
  }
