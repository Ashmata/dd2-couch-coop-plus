  // ---------- after a fight: the spoils (docs/inn-screens.md) ----------
  const loot = { d: null, look: null, note: '', sure: '', at: 0 };
  function onLoot(m) {
    const log = !!loot.d && loot.d.title === 'Travelogue';
    loot.d = m.open !== true ? null : { title: str(m.title, 40), text: str(m.text, 160), gains: arr(m.gains).slice(0, 6).map(x => str(x, 60)),
      items: arr(m.items).slice(0, 40).map(x => { x = obj(x); return { key: str(x.key, 128), name: str(x.name, 80), desc: str(x.desc, 420), qty: int(x.qty, 1), fits: x.fits !== false, icon: iconUrl(x.icon) || null }; }) };
    if (!loot.d) { loot.look = null; loot.note = loot.sure = ''; }
    if (log && !loot.d) { inn.at = inn.from = ''; ui.tab = 'battle'; ui.sheet = null; window.scrollTo(0, 0); }   // whoever pressed Continue: everyone starts on the Inn's first page, from any tab
    render();
  }
  function askLoot(verb, key) { loot.note = send({ type: 'loot', verb, key: key || '' }) ? '' : 'Not connected. Try again in a moment.'; render(); }
  // Twice within 4 seconds, like Pass; a bounced double tap is not a confirmation.
  function leaveRest(what) {
    const now = Date.now(), since = now - loot.at;
    if (loot.sure === what && since < 4000) {
      if (since < 250) return;
      loot.sure = '';
      askLoot('leave', what);
      return;
    }
    loot.sure = what; loot.at = now;
    setTimeout(() => { if (loot.at === now && loot.sure) { loot.sure = ''; render(); } }, 4050);
    render();
  }
  function lootScreen() {
    const d = loot.d, it = d.items.find(x => x.key === loot.look), what = d.items.length ? d.items.length + ':' + d.items[0].key : '', sure = !!what && loot.sure === what && Date.now() - loot.at < 4000;   // things are lost for good, so the same player taps twice
    return [h('h1', null, d.title), d.gains.length ? h('p', { id: 'gains' }, d.gains.join(' · ')) : null,
      d.items.length ? h('div', { class: 'wall', id: 'spoils' }, d.items.map(x => btn({ class: 'gi' + (x === it ? ' sel' : ''), 'data-loot': x.key, 'data-k': 'lo' + x.key, click: () => { loot.look = x === it ? null : x.key; loot.note = ''; render(); } },
        icon('lo' + x.key, x.icon, 'it', initial(x.name)), x.qty > 1 ? h('span', { class: 'qty' }, '×' + x.qty) : null, h('span', { class: 'nm' }, x.name)))) : h('p', { class: 'dim' }, d.text || 'Nothing left to take.'),
      loot.note ? h('p', { class: 'why', id: 'lootnote', role: 'status' }, loot.note) : null,
      d.items.length ? [btn({ class: 'primary wide', id: 'takeall', 'data-k': 'takeall', click: () => askLoot('all') }, 'Take all'),
        btn({ class: 'wide', id: 'lootleave', 'data-k': 'lootleave', click: () => leaveRest(what) }, sure ? 'Sure? Tap again to leave it' : 'Leave the rest'),
        d.items.some(x => !x.fits) ? h('p', { class: 'dim' }, 'The bag has no room for some of it. On the Bag tab you can suggest things to drop.') : null] : btn({ class: 'primary wide', id: 'lootleave', 'data-k': 'lootleave', click: () => askLoot('leave') }, 'Continue'),
      it ? tip(icon('tip' + it.key, it.icon, 'it', initial(it.name)), it.name, h('p', null, descLines(it.desc)),
        btn({ class: 'primary wide', id: 'takeone', 'data-k': 'takeone', disabled: !it.fits, click: () => askLoot('take', it.key) }, it.fits ? 'Take' + (it.qty > 1 ? ' ' + it.qty : '') : 'No room in the bag')) : null];
  }

  // ---------- screens no other card covers (Coop/Screens/ScreenFeed.cs) ----------
  // Run end: everyone holds the Ready circle, the last one moves the game on. Tutorial / "needs a click": anyone presses it.
  // Memory: the hero's owner chooses. Hero death: a card only the owner sees, on top of whatever is showing.
  const scr = { cards: [], note: '', bad: false, busy: '' };
  function onScreens(m) {
    scr.cards = arr(m.cards).slice(0, 8).map(x => { x = obj(x); return { kind: str(x.kind, 12), key: str(x.key, 80), title: str(x.title, 120), text: str(x.text, 1200),
      lines: arr(x.lines).slice(0, 12).map(l => str(l, 800)).filter(Boolean), may: x.may === true, button: str(x.button, 30) || 'Continue', hero: int(x.hero, 0),
      chooserName: str(x.chooserName, 24), ready: arr(x.ready).map(n => int(n, 0)), waiting: arr(x.waiting).map(n => int(n, 0)),
      options: arr(x.options).slice(0, 12).map(o => { o = obj(o); return { id: str(o.id, 140), name: str(o.name, 80), desc: str(o.desc, 420) }; }).filter(o => o.id) }; }).filter(c => c.key && c.kind);
    if (!scr.cards.some(c => c.key === scr.busy)) scr.busy = '';
    if (!blockCard()) scr.note = '';
    render();
  }
  const blockCard = () => scr.cards.find(c => c.kind !== 'heroDeath');
  function askScreen(c, verb, option) {
    scr.note = ''; scr.busy = c.key;
    if (!send({ type: 'screen', key: c.key, verb, option: option || '' })) { scr.note = 'Not connected. Try again in a moment.'; scr.bad = true; scr.busy = ''; }
    render();
  }
  function screenScreen() {
    const c = blockCard(), me = view.you.seat, busy = scr.busy === c.key;
    let acts;
    if (c.kind === 'runEnd') {
      const ready = c.ready.includes(me);
      // The same circle as every other ready-up: hold it until the ring is full, tap it to take it back.
      acts = [readyCircle(c.button, ready, false, () => askScreen(c, 'ready'), () => askScreen(c, 'unready'),
        c.waiting.length ? 'Waiting for ' + c.waiting.map(n => waitName(n, 'you')).join(', ') : 'Everyone is ready', 'swait')];
    } else if (c.kind === 'memory') {
      acts = [c.may ? null : h('p', { class: 'dim', id: 'swho' }, (c.chooserName || 'Their player') + ' chooses this memory.'),
        h('div', { id: 'sopts' }, c.options.map(o => btn({ class: 'wide', 'data-opt': o.id, 'data-k': 'so' + o.id, disabled: !c.may || busy, click: () => askScreen(c, 'choose', o.id) },
          h('b', null, o.name), o.desc ? h('small', null, descLines(o.desc, true)) : null)))];
    } else acts = [btn({ class: 'primary wide', id: 'sgo', 'data-k': 'sgo', disabled: busy, click: () => askScreen(c, 'continue') }, c.button)];
    return [h('div', { class: 'head', id: 'scard', 'data-kind': c.kind }, h('h1', null, c.title), c.text ? h('p', null, c.text) : null),
      c.lines.length ? h('div', { id: 'slines' }, c.lines.map(l => h('p', null, l))) : null, acts,
      scr.note ? h('p', { class: scr.bad ? 'why' : 'dim', id: 'snote', role: 'status' }, scr.note) : null];
  }
  const deathCards = () => view ? scr.cards.filter(c => c.kind === 'heroDeath').map(c => h('div', { class: 'wish death', 'data-death': c.hero, role: 'status' }, h('b', null, c.title), h('p', null, c.text),
    h('div', { class: 'acts' }, btn({ 'data-k': 'dk' + c.hero, click: () => askScreen(c, 'ok') }, c.button)))) : null;

  // ---------- the Inn (docs/inn-screens.md): one purse, one shopping cart, and a vote to check out ----------
  const inn = { d: null, at: '', look: null, note: '', sort: '', hero: null, heroes: [], told: '', plays: 0 };
  let rooms = [];
  function onInn(m) {
    const shares = x => arr(obj(x).shares).map(s => { s = obj(s); return { seat: int(s.seat, 0), n: int(s.n, 0) }; }), c = obj(m.cart);
    inn.d = m.open !== true ? null : { roll: m.roll === true, place: str(m.place, 10), done: arr(m.done).map(x => int(x, 0)), points: shares(m.points), money: arr(m.money).slice(0, 6).map(x => ({ id: str(obj(x).id, 80), name: str(obj(x).name, 40), icon: iconUrl(obj(x).icon), have: int(obj(x).have, 0), cart: int(obj(x).cart, 0) })),
      cart: { stamp: int(c.stamp, 0), need: int(c.need, 1), of: int(c.of, 1), busy: c.busy === true, short: str(c.short, 80), votes: arr(c.votes).map(x => int(x, 0)) },
      heroes: arr(m.heroes).slice(0, 8).map(x => ({ id: int(obj(x).id, 0), name: str(obj(x).name, 40) })),
      offers: arr(m.offers).slice(0, 80).map(x => { x = obj(x); return { id: str(x.id, 128), kind: str(x.kind, 10), sort: str(x.sort, 12), name: str(x.name, 80), desc: str(x.desc, 320), hero: int(x.hero, 0), qty: int(x.qty, 1), cost: int(x.cost, 0), cur: str(x.cur, 80), icon: iconUrl(x.icon) || null, n: int(x.n, 0), itemId: str(x.itemId, 80) }; }),
      armor: int(m.armor, 0), armorMax: int(m.armorMax, 0), wheels: int(m.wheels, 0), wheelsMax: int(m.wheelsMax, 0),
      pickers: arr(m.pickers).map(x => int(x, 0)), joining: int(m.joining, 0), recruits: arr(m.recruits).slice(0, 40).map(x => { x = obj(x); return { id: int(x.id, 0), name: str(x.name, 40), cls: str(x.cls, 40), icon: iconUrl(x.icon) || null }; }),
      rest: arr(m.rest).slice(0, 40).map(x => { x = obj(x); return { key: str(x.key, 128), name: str(x.name, 80), desc: str(x.desc, 420), qty: int(x.qty, 1), targets: int(x.targets, 0), icon: iconUrl(x.icon) || null }; }),
      coach: arr(m.coach).slice(0, 60).map(x => { x = obj(x); return { key: str(x.key, 128), kind: str(x.kind, 12), name: str(x.name, 80), desc: str(x.desc, 420), fixed: x.fixed === true, locked: x.locked === true, icon: iconUrl(x.icon) || null }; }),
      skills: arr(m.skills).slice(0, 80).map(x => { x = obj(x); return { hero: int(x.hero, 0), id: str(x.id, 100), name: str(x.name, 80), desc: str(x.desc, 320), cost: int(x.cost, 1), icon: iconUrl(x.icon) || null }; }) };
    if (!inn.d) { inn.look = null; inn.note = ''; inn.at = ''; inn.heroes = []; }
    render();
  }
  function askInn(verb, extra) { inn.note = ''; inn.good = false; if (!send(Object.assign({ type: 'inn', verb }, extra))) inn.note = 'Not connected. Try again in a moment.'; render(); }
  const shareOf = (list, seat) => list.find(x => x.seat === seat) || { n: 0 };
  const ROOM = { item: 'Provisioner', skill: 'Trainer', coach: 'Wainwright', rest: 'Inn items', list: 'Shopping cart', fresh: 'New hero' }, SORTS = [['', 'All'], ['combat', 'Combat items'], ['inn', 'Inn items'], ['trinket', 'Trinkets'], ['stagecoach', 'Coach items'], ['flame', 'Flames'], ['pet', 'Pets']];
  // The shop's filters as pictures, in the game's order: [filled shape, lines].
  const SORTART = { '': ['M3 3h8v8H3zM13 3h8v8h-8zM3 13h8v8H3zM13 13h8v8h-8z'],
    combat: ['M10 5.6C14 3 18 2.8 21.2 4.8 22.2 11.500 20 16.800 15.200 20.200L13.600 18.200C17.400 15.400 19 11.600 18.700 6.700 16.500 5.900 14 6.400 11.600 7.900ZM2 2 5.600 3.500 13.200 13 11 14.800 3.300 6ZM7.800 16.500 14.600 10.900 16 12.600 9.200 18.200ZM12.400 16.800 14.200 15.300 17.200 19 15.400 20.500Z'],
    inn: ['M2 21V9l4-5.500L10 9v5h4V9l4-5.500L22 9v12h-3v-4h-2v4h-3v-3h-4v3H7v-4H5v4zM5 9.500v2.500h2V9.500zM17 9.500v2.500h2V9.500z'],
    trinket: ['M9 1.500h6l1.600 2.300L14 6.500h-4L7.400 3.800zM12 7.200a7.600 7.600 0 1 0 .01 0zM12 10.200a4.600 4.600 0 1 1-.01 0z'],
    stagecoach: ['M12 1.800a10.200 10.200 0 1 0 .01 0zM12 4.400a7.600 7.600 0 1 1-.01 0zM12 9.200a2.800 2.800 0 1 0 .01 0z', 'M12 4v16M4 12h16M6.300 6.300l11.400 11.400M17.700 6.300 6.300 17.700'],
    flame: ['M5 3.500 8.500 6 12 1l3.500 5L19 3.500 17.500 11h-11zM10.500 12.500h3V18H16l-4 5-4-5h2.500z'],
    pet: ['M4.500 1 9 7.500h6L19.500 1 21 11l-3.500 8L12 23l-5.500-4L3 11zM6.800 11.500 10.500 15 7.600 14.600zM17.200 11.500 13.500 15l2.900-.4z'] };
  function sortArt(id) {
    const s = svgEl('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true' });
    s.appendChild(svgEl('path', { d: SORTART[id][0], fill: 'currentColor', 'fill-rule': 'evenodd' }));
    if (SORTART[id][1]) s.appendChild(svgEl('path', { d: SORTART[id][1], fill: 'none', stroke: 'currentColor', 'stroke-width': 1.7 }));
    return s;
  }
  const there = room => rooms.filter(x => x.room === room && (!view || x.seat !== view.you.seat));
  const face = (u, sel, click, extra, attr) => btn(Object.assign({ class: 'gi' + (sel ? ' sel' : ''), 'data-k': 'fc' + u.id, 'aria-pressed': sel ? 'true' : 'false', click }, attr), icon('fc' + u.id, u.icon, 'un', initial(u.name)), h('span', { class: 'nm' }, u.name), extra);
  const heroPic = id => view.heroes.find(x => x.id === id) || { id, name: (inn.d.heroes.find(x => x.id === id) || { name: '?' }).name, icon: null };
  const money = (n, id) => { if (id === 'free') return h('span', { class: 'coin free' }, 'Free'); const c = inn.d.money.find(x => x.id === id); return coin(n, id, c ? c.name : '', c && c.icon); };
  // The party's purse, and what the cart leaves of it.
  const purse = c => h('div', { class: 'purse', 'data-money': c.id }, h('span', { class: 'have' }, money(c.have, c.id)), c.cart ? [h('span', { class: 'dim' }, 'Cart ', money(c.cart, c.id)), h('span', { class: c.cart > c.have ? 'no' : 'dim' }, c.cart > c.have ? ['Short ', money(c.cart - c.have, c.id)] : ['Left ', money(c.have - c.cart, c.id)])] : null);
  const purses = () => h('div', { class: 'purses' }, inn.d.money.map(purse));   // side by side
  const innNote = () => inn.note ? h('p', { class: inn.good ? 'state' : 'why', id: 'innnote', role: 'status' }, inn.note) : null;
  function goRoom(id) { inn.from = id === 'list' ? inn.at : ''; inn.at = id; inn.look = null; inn.note = ''; inn.heroes = []; render(); try { window.scrollTo(0, 0); } catch (e) {} }
  const leaveRoom = () => goRoom(inn.at === 'list' ? inn.from || '' : '');
  // From the Bag tab at the Inn: to the room where this thing is used (Inn items, or the Wainwright for coach items),
  // with it already picked. The bag and the Inn name a stack the same way (bag slot and item id); the name is the fallback.
  function innFromBag(it) {
    const rest = it.kind === 'inn', list = rest ? inn.d.rest : inn.d.coach.filter(c => c.kind === 'bag');
    const hit = list.find(x => x.key === (rest ? it.key : 'bag:' + it.key)) || list.find(x => x.name === it.name);
    setTab('battle');
    goRoom(rest ? 'rest' : 'coach');
    if (hit) { inn.look = rest ? hit.key : 'c' + hit.key; render(); }
  }
  const backBar = title => backTo(inn.at === 'list' && inn.from ? ROOM[inn.from] : inn.d.place === 'inn' ? 'Inn' : inn.d.place === 'hospital' ? 'Hospital' : 'Shop', title, 'innback', leaveRoom);

  // Who else wants to check out, as a line; and the button that votes.
  const forHero = o => { const u = o.hero && inn.d.heroes.find(x => x.id === o.hero); return u ? u.name : ''; };
  function voteBox() {
    const c = inn.d.cart, me = view.you.seat, mineIn = c.votes.indexOf(me) >= 0, others = c.votes.filter(x => x !== me).map(seatName), n = c.votes.length;
    if (!inn.d.offers.some(o => o.n)) return null;
    if (c.busy) return h('p', { class: 'dim', id: 'cartbusy' }, 'Checking out on the Shared Screen.');
    return h('div', { class: 'votebox', id: 'votebox' }, n ? h('p', { id: 'cartvotes' }, (others.length ? others.join(', ') + (mineIn ? ' and you' : '') : 'You') + (others.length === 1 && !mineIn ? ' wants' : ' want') + ' to check out' + (mineIn ? '. Waiting for the others.' : '.')) : null,
      h('div', { class: 'acts' }, mineIn ? null : btn({ class: 'primary', id: 'checkout', 'data-k': 'checkout', disabled: !!c.short, click: () => askInn('vote', { cart: c.stamp }) }, c.short || 'Check out' + (c.of > 1 ? ' · ' + n + '/' + c.need : '')),
        n ? btn({ class: 'quiet', id: 'cartwait', 'data-k': 'cartwait', click: () => askInn('wait') }, mineIn ? 'Take back my vote' : 'Not yet') : null));
  }
  const count = o => h('span', { class: 'count' }, btn({ class: 'quiet', 'data-take': o.id, 'data-k': 'tk' + o.id, 'aria-label': 'Take one out', disabled: inn.d.cart.busy, click: () => askInn('take', { offer: o.id }) }, '\u2212'), h('b', null, o.n),
    btn({ class: 'quiet', 'data-more': o.id, 'data-k': 'mo' + o.id, 'aria-label': 'One more', disabled: inn.d.cart.busy || o.n >= o.qty, click: () => askInn('add', { offer: o.id }) }, '+'));
  const saleTile = o => { const c = inn.d.money.find(x => x.id === o.cur);
    return btn({ class: 'gi' + (inn.look === o.id ? ' sel' : '') + (o.n ? ' has' : ''), 'data-sale': o.id, 'data-k': 'sl' + o.id, 'aria-pressed': inn.look === o.id ? 'true' : 'false', click: () => { inn.look = inn.look === o.id ? null : o.id; render(); } },
      icon('sl' + o.id, o.icon, 'it', initial(o.name)), o.qty > 1 ? h('span', { class: 'qty' }, '×' + o.qty) : null, wishBadge(offerItem(o), o.name), h('span', { class: 'nm' }, o.name), h('span', { class: 'cost' + (!o.n && c && c.have - c.cart < o.cost ? ' no' : '') }, o.n ? (o.n > 1 ? o.n + ' in cart' : 'In cart') : money(o.cost, o.cur))); };
  // The card for the picked offer: what it does, and in or out of the cart.
  function saleCard() {
    const o = inn.d.offers.find(x => x.id === inn.look);
    if (!o) return null;
    return tip(icon('tip' + o.id, o.icon, 'it', initial(o.name)), o.name + (forHero(o) ? ' · ' + forHero(o) : ''), o.desc ? h('p', null, descLines(o.desc)) : null, innNote(),
      o.sort === 'trinket' || wishedBy(offerItem(o), o.name).length ? wishBox(offerItem(o), o.name) : null,
      o.n ? h('div', { class: 'incart' }, h('span', null, 'In the cart ', money(o.n * o.cost, o.cur)), count(o)) : btn({ class: 'primary wide', id: 'addcart', 'data-k': 'addcart', disabled: inn.d.cart.busy, click: () => askInn('add', { offer: o.id }) }, 'Add to cart · ', money(o.cost, o.cur)));
  }
  // The way to the cart, the same in every shop. Once someone wants to check out, the vote is right here.
  function listBtn() {
    const n = inn.d.offers.reduce((a, o) => a + o.n, 0), c = inn.d.cart;
    return [btn({ class: 'listbtn' + (n ? ' has' : ''), id: 'tolist', 'data-k': 'tolist', click: () => goRoom('list') }, h('span', null, 'Shopping cart'), h('span', { class: 'dim' }, (n ? n + (n === 1 ? ' thing' : ' things') : 'empty') + ' \u203a')), c.votes.length || c.busy ? voteBox() : null];
  }
  function listRoom() {
    const list = inn.d.offers.filter(o => o.n);
    return [backBar('Shopping cart'), purses(), innNote(), list.length ? null : h('p', { class: 'dim' }, 'Nothing in the cart yet. Tap something in a shop to add it.'),
      list.map(o => h('div', { class: 'cartrow', 'data-cart': o.id }, icon('wi' + o.id, o.icon, 'it', initial(o.name)), h('span', null, h('b', null, o.name), forHero(o) ? h('small', { class: 'dim' }, forHero(o)) : null, money(o.n * o.cost, o.cur)), count(o))), voteBox()];
  }
  function shelf(list) {
    const has = q => !q[0] || list.some(o => o.sort === q[0]), on = SORTS.some(q => q[0] === inn.sort && has(q)) ? inn.sort : '';
    return [SORTS.filter(has).length > 2 ? h('div', { class: 'sorts', id: 'sorts' }, SORTS.filter((q, i) => i < 5 || has(q)).map(q => btn({ class: 'quiet' + (q[0] === on ? ' sel' : ''), 'aria-label': q[1], title: q[1], disabled: !has(q), 'aria-pressed': q[0] === on ? 'true' : 'false', 'data-k': 'so' + q[0], click: () => { closeCards(); inn.sort = q[0]; render(); } }, sortArt(q[0])))) : null,
      list.length ? h('div', { class: 'wall' }, list.filter(o => !on || o.sort === on).map(saleTile)) : h('p', { class: 'dim' }, 'Sold out.')];
  }

  function roadShop() {
    if (inn.at === 'list') return listRoom();
    const d = inn.d, me = view.you, done = d.done.indexOf(me.seat) >= 0, left = view.seats.filter(s => d.done.indexOf(s.seat) < 0 && !s.takeover), heals = d.offers.filter(o => o.kind === 'heal');
    const sick = d.heroes.filter(u => heals.some(o => o.hero === u.id)), pick = sick.find(u => u.id === inn.hero) || sick.find(u => { const x = view.heroes.find(q => q.id === u.id); return x && mine(x); }) || sick[0];
    return [h('h1', null, d.place === 'hospital' ? 'Field Hospital' : 'Shop'),
      purses(), listBtn(), inn.look ? null : innNote(),
      pick ? [h('h2', null, 'Treatments'), h('div', { class: 'faces' }, sick.map(u => face(heroPic(u.id), u.id === pick.id, () => { inn.hero = u.id; inn.look = null; render(); }))),
        heals.filter(o => o.hero === pick.id).map(o => btn({ class: 'offer' + (inn.look === o.id ? ' sel' : ''), 'data-sale': o.id, 'data-k': 'sl' + o.id, click: () => { inn.look = inn.look === o.id ? null : o.id; render(); } }, h('span', null, h('b', null, o.name), o.n ? h('small', { class: 'dim' }, 'In cart') : null), money(o.cost, o.cur)))] : null,
      h('h2', null, 'For sale'), shelf(d.offers.filter(o => o.kind !== 'heal')), readyCircle('Done here', done, false, () => askInn('done'), () => askInn('done'), done && left.length ? 'Waiting for ' + left.map(s => waitName(s.seat, 'you')).join(', ') : d.offers.some(o => o.n) ? 'Check out before you leave: the cart is not paid for yet.' : 'The shop closes when everyone is done.', 'shopwait'), saleCard()];
  }
  function trainer() {
    const d = inn.d, me = view.you, left = shareOf(d.points, me.seat).n, u = view.heroes.find(x => x.id === inn.hero && x.sheet) || view.heroes.find(x => mine(x) && x.sheet) || view.heroes.find(x => x.sheet);
    const open = u ? d.skills.filter(k => k.hero === u.id) : [], all = u ? u.sheet.skills : [], sk = all.find(x => u.id + ':' + x.id === inn.look), can = sk && open.find(k => k.id === sk.id);
    return [backBar('Trainer'), h('div', { class: 'purse', id: 'points' }, h('span', null, 'Mastery points: you ', h('b', null, left + ' ★')), d.points.filter(x => x.seat !== me.seat).map(x => h('span', { class: 'dim' }, seatName(x.seat) + ' ' + x.n + ' ★'))), sk ? null : innNote(),
      h('div', { class: 'faces', id: 'trainees' }, view.heroes.filter(x => x.sheet && x.alive).map(x => face(x, u && x.id === u.id, () => { inn.hero = x.id; inn.look = null; render(); }, h('small', { class: 'dim' }, x.sheet.skills.filter(k => k.mastered).length + ' ★')))),
      u ? h('div', { class: 'wall' }, all.map(k => { const key = u.id + ':' + k.id, up = open.some(q => q.id === k.id); return btn({ class: 'gi' + (inn.look === key ? ' sel' : '') + (k.mastered || up ? '' : ' none'), 'data-master': key, 'data-k': 'ms' + key, 'aria-pressed': inn.look === key ? 'true' : 'false',
        click: () => { inn.look = inn.look === key ? null : key; render(); } }, icon('ms' + k.id, k.icon, 'sk', ''), h('span', { class: 'nm' }, k.name), h('span', { class: 'star' }, k.mastered ? '★' : '')); })) : notAvailable(),
      sk ? tip(icon('tip' + sk.id, sk.icon, 'sk', ''), sk.name + (sk.mastered ? ' ★' : ''), skillFacts(Object.assign({}, sk, { desc: sk.desc || (can && can.desc) || '' })), innNote(),
        sk.mastered ? h('p', { class: 'dim' }, 'Already mastered.') : !can ? h('p', { class: 'dim' }, 'Cannot be mastered at this Inn.') : btn({ class: 'primary wide', id: 'domaster', 'data-k': 'domaster', disabled: left < can.cost, click: () => askInn('master', { hero: u.id, skill: sk.id }) },
          left >= can.cost ? 'Master · ' + can.cost + ' ★' : left > 0 ? 'Not enough mastery points' : 'You have no points left')) : null];
  }
  const COACHART = { wheels: ['M12 2.500a9.500 9.500 0 1 0 .01 0zM12 9.500a2.500 2.500 0 1 0 .01 0zM12 2.500v7M12 14.500v7M2.500 12h7M14.500 12h7M5.300 5.300l4.900 4.900M13.800 13.800l4.900 4.900M18.700 5.300l-4.900 4.900M10.200 13.800l-4.900 4.900'], armor: ['M12 2.500 20 5v7c0 4.500-3 7.700-8 9.700C7 19.700 4 16.500 4 12V5z'],
    hammer: ['M3 6.500 7 2.500l5 3.500-2 2 11 11-2.500 2.500-11-11-1.500 1.500zM21 3 11.500 12.500M21 3v5l-2 .500-.500 2-2 .500-.500 2-2 .500M9.500 15 4 20.500'], general: ['M9.500 4h5v5.500H20v5h-5.500V20h-5v-5.500H4v-5h5.500z', 1], lock: ['M7 10V7.500a5 5 0 0 1 10 0V10h2.500v11h-15V10zM9.500 10h5V7.500a2.500 2.500 0 0 0-5 0z', 1],
    trophy: ['M7 3h10v2h4v3c0 3-2 5-4.600 5.300A5 5 0 0 1 13.200 15.500V18H16v3H8v-3h2.800v-2.500A5 5 0 0 1 7.600 13.300C5 13 3 11 3 8V5h4zM5 7v1c0 1.500.700 2.600 2 3V7zM17 7v4c1.300-.4 2-1.500 2-3V7z', 1], pet: [SORTART.pet[0], 1], flame: ['M12 1.500c1 4 6.500 6.500 6.500 13a6.500 7 0 0 1-13 0c0-3 1.500-5 3-6.500 0 2 .800 3 1.800 3.500C9.800 8 10.500 4.500 12 1.500z', 1] };
  // As in the game, the Wainwright only repairs and fits. Coach items are sold by the Provisioner.
  function wainwright() {
    const d = inn.d, on = d.coach.filter(c => c.kind !== 'bag'), bag = d.coach.filter(c => c.kind === 'bag'), c = d.coach.find(x => 'c' + x.key === inn.look && x.name);
    const art = (id, cls) => { const g = svgEl('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true', class: cls || '' }); g.appendChild(svgEl('path', { d: COACHART[id][0], fill: COACHART[id][1] ? 'currentColor' : 'none', 'fill-rule': 'evenodd', stroke: 'currentColor', 'stroke-width': COACHART[id][1] ? 0 : 1.9, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' })); return g; };
    const tile = x => btn({ class: 'gi' + (inn.look === 'c' + x.key ? ' sel' : '') + (x.name ? '' : ' none'), 'data-coach': x.key, 'data-k': 'co' + x.key, disabled: !x.name, click: () => { inn.look = inn.look === 'c' + x.key ? null : 'c' + x.key; render(); } },
      x.name ? icon('co' + x.key + x.name, x.icon, 'it', initial(x.name)) : h('span', { class: 'ic it hole' }, art(x.locked ? 'lock' : COACHART[x.kind] ? x.kind : 'general')), h('span', { class: 'nm' }, x.name || (x.locked ? 'Locked' : x.kind === 'general' ? 'Empty' : x.kind.charAt(0).toUpperCase() + x.kind.slice(1))));
    const row = list => { const w = h('div', { class: 'wall' }, list.map(tile)); w.style.gridTemplateColumns = 'repeat(' + Math.min(5, Math.max(4, list.length)) + ', minmax(0, 1fr))'; return w; };
    // Wheels and armor as the game shows them: lit = whole, dim = broken. The hammer puts one repair in the cart; those light up in teal.
    const fixing = (name, n, max, id) => { const o = d.offers.find(q => q.kind === 'repair' && q.name.toLowerCase().includes(id)), cart = o ? o.n : 0;
      return h('div', { class: 'fix', 'data-fix': id }, h('div', { class: 'pips', role: 'img', 'aria-label': name + ' ' + n + ' of ' + max }, Array.from({ length: Math.min(12, Math.max(0, max)) }, (_, i) => art(id, i < n ? 'full' : i < n + cart ? 'soon' : ''))),
        h('div', { class: 'fixrow' }, cart ? btn({ class: 'quiet', 'data-take': o.id, 'data-k': 'tk' + o.id, 'aria-label': 'Take one repair out of the cart', disabled: d.cart.busy, click: () => askInn('take', { offer: o.id }) }, '\u2212') : null,
          btn({ class: 'hammer', 'data-repair': id, 'data-k': 'rp' + id, 'aria-label': 'Repair ' + name.toLowerCase(), disabled: !o || cart >= o.qty || d.cart.busy, click: () => askInn('add', { offer: o.id }) }, art('hammer'), n >= max ? 'Full' : !o ? 'Not here' : cart >= o.qty ? 'In cart' : money(o.cost, o.cur)))); };
    return [backBar('Wainwright'), purses(), listBtn(), inn.look ? null : innNote(), h('h2', null, 'Repairs'), h('div', { class: 'fixes' }, fixing('Wheels', d.wheels, d.wheelsMax, 'wheels'), fixing('Armor', d.armor, d.armorMax, 'armor')),
      h('h2', null, 'On the coach'), h('div', { id: 'coachon' }, row(on.filter(x => x.kind === 'general')), row(on.filter(x => x.kind !== 'general'))), bag.length ? [h('h2', null, 'In the bag'), h('div', { class: 'wall', id: 'coachbag' }, bag.map(tile))] : null,
      c ? tip(icon('tip' + c.key, c.icon, 'it', initial(c.name)), c.name, h('p', null, descLines(c.desc)), innNote(),
        c.fixed && c.kind !== 'bag' ? h('p', { class: 'dim' }, 'The game does not let this be taken off.') : btn({ class: 'primary wide', id: 'docoach', 'data-k': 'docoach', click: () => askInn('coach', { offer: c.key }) }, c.kind === 'bag' ? 'Put on the coach' : 'Take off')) : saleCard()];
  }
  function restRoom() {
    const d = inn.d, it = d.rest.find(x => x.key === inn.look), need = it ? it.targets : 0;
    if (!it) inn.heroes = [];
    const toggle = id => { const i = inn.heroes.indexOf(id); if (i >= 0) inn.heroes.splice(i, 1); else { if (inn.heroes.length >= need) inn.heroes.shift(); inn.heroes.push(id); } render(); };
    return [backBar('Inn items'), h('p', { class: 'dim' }, d.rest.length ? 'Food, drink and games from the shared bag. Pick one, then who it is for.' : 'No Inn items in the bag. The Provisioner may sell some.'), it ? null : innNote(),
      h('div', { class: 'wall', id: 'restitems' }, d.rest.map(x => btn({ class: 'gi' + (x === it ? ' sel' : ''), 'data-rest': x.key, 'data-k': 'rs' + x.key, click: () => { inn.look = x === it ? null : x.key; inn.heroes = []; render(); } }, icon('rs' + x.key, x.icon, 'it', initial(x.name)), x.qty > 1 ? h('span', { class: 'qty' }, '×' + x.qty) : null, h('span', { class: 'nm' }, x.name)))),
      it ? tip(icon('tip' + it.key, it.icon, 'it', initial(it.name)), it.name, h('p', null, descLines(it.desc)), innNote(),
        need ? h('div', { class: 'faces' }, d.heroes.map(u => face(heroPic(u.id), inn.heroes.indexOf(u.id) >= 0, () => toggle(u.id), null, { 'data-resthero': u.id }))) : h('p', { class: 'dim' }, 'For the whole party.'),
        btn({ class: 'primary wide', id: 'dorest', 'data-k': 'dorest', disabled: inn.heroes.length !== need, click: () => askInn('rest', { offer: it.key, heroes: inn.heroes.join(' ') }) }, inn.heroes.length !== need ? 'Pick ' + need + (need === 1 ? ' hero' : ' heroes') : 'Use')) : null];
  }
  // Empty places in the party, for every player (play test 2026-12-23): whoever lost the hero picks the new one; a loss
  // nobody saw (0 in pickers) is open to everyone; the host fills any place for anyone; the others can look and suggest.
  const mayFill = () => !!inn.d && inn.d.pickers.length > 0 && (view.you.isHost || inn.d.pickers.indexOf(0) >= 0 || inn.d.pickers.indexOf(view.you.seat) >= 0);
  const whoFills = () => { const p = inn.d.pickers, me = view.you.seat, others = [...new Set(p.filter(n => n && n !== me))].map(nameOf);
    return [p.indexOf(me) >= 0 ? 'You lost a hero, so you choose who comes next.' : '', others.length ? others.join(' and ') + (others.length > 1 ? ' choose' : ' chooses') + ' for a lost hero.' : '', p.indexOf(0) >= 0 ? 'Anyone can choose a new hero.' : ''].filter(Boolean).join(' '); };
  // How many places are empty, for the Heroes tab and the player screen too. 0 while heroes are being chosen for a new expedition.
  const emptyCount = () => !view || camp.d || !view.heroes.length ? 0 : inn.d && inn.d.place === 'inn' ? Math.min(4, inn.d.pickers.length) : view.inCombat ? 0 : Math.max(0, 4 - view.heroes.length);
  function toFresh() {
    if (!(inn.d && inn.d.place === 'inn')) { toast('A new hero can join at the next Inn'); return; }
    setTab('battle'); goRoom('fresh');
  }
  function emptyPlace() {
    const d = inn.d, n = d ? d.pickers.length : 0, joins = n && d.recruits.find(x => x.id === d.joining);
    if (!n || d.place !== 'inn') return null;
    return h('div', { class: 'wish', id: 'emptyplace' }, h('b', null, joins ? joins.name + ' is joining\u2026' : n === 1 ? 'A place in the party is empty' : n + ' places in the party are empty'),
      h('span', { class: 'dim' }, d.recruits.length ? whoFills() : 'No hero is free to join now.'),
      d.recruits.length && !joins ? h('div', { class: 'acts' }, btn({ class: mayFill() ? 'primary' : '', id: 'gorecruit', 'data-k': 'gorecruit', click: toFresh }, mayFill() ? 'Choose a new hero' : 'See who can join')) : null);
  }
  function recruitRoom() {
    const d = inn.d, x = d.recruits.find(q => 'r' + q.id === inn.look), inf = x && inn.info && inn.info.id === x.id ? inn.info : null, joins = d.recruits.find(q => q.id === d.joining);
    const look = q => { inn.look = 'r' + q.id; inn.info = null; askInn('about', { hero: q.id }); }, path = inf && inf.paths.find(p => p.on);
    if (!d.pickers.length) return [backBar('New hero'), h('p', { class: 'dim', id: 'partyfull' }, 'The party is complete.')];
    // The host says who plays them; at first whoever the place belongs to.
    const me = view.you.seat, may = mayFill(), host = view.you.isHost && view.seats.length > 1, own = d.pickers.indexOf(me) >= 0 || d.pickers.indexOf(0) >= 0;
    const plays = host && view.seats.some(q => q.seat === inn.plays) ? inn.plays : own || !may ? me : d.pickers[0];
    return [backBar('New hero'), h('p', { class: 'dim', id: 'whofills' }, (d.recruits.length ? '' : 'No hero is free to join now. ') + whoFills() + (may ? '' : ' You can suggest one, and ask for them later on the player screen.')), h('p', { class: 'dim' }, 'Free heroes: unlocked, not in the party, and alive.'), joins ? h('p', { class: 'state', role: 'status' }, joins.name + ' is joining\u2026') : x ? null : innNote(),
      h('div', { class: 'camp', id: 'recruits' }, d.recruits.map(q => btn({ class: q === x ? 'on' : '', 'data-recruit': q.id, 'data-k': 'rc' + q.id, 'aria-label': q.cls || q.name, click: () => look(q) }, icon('ch' + q.id, q.icon, 'un', initial(q.cls || q.name)), h('span', { class: 'nm' }, q.cls || q.name)))),
      x ? tip(icon('tiprc' + x.id, x.icon, 'un', initial(x.name)), x.name + (x.cls && x.cls !== x.name ? ', ' + x.cls : ''), innNote(),
        host ? h('div', { class: 'faces', id: 'whoplays', role: 'group', 'aria-label': 'Who plays them' }, view.seats.map(q => btn({ class: 'small' + (q.seat === plays ? ' on' : ''), 'data-plays': q.seat, 'data-k': 'pl' + q.seat, 'aria-pressed': q.seat === plays ? 'true' : 'false', click: () => { inn.plays = q.seat; render(); } }, q.seat === me ? 'Me' : nameOf(q.seat)))) : null,
        may ? btn({ class: 'primary wide', id: 'dorecruit', 'data-k': 'dorecruit', disabled: !!d.joining, click: () => { inn.plays = 0; askInn('recruit', host ? { hero: x.id, seat: plays } : { hero: x.id }); } }, plays === me ? 'Take ' + x.name : 'Take ' + x.name + ' for ' + nameOf(plays))
          : btn({ class: 'wide', id: 'dosuggest', 'data-k': 'dosuggest', disabled: !!d.joining, click: () => askInn('suggest', { hero: x.id }) }, 'Suggest ' + x.name),
        !inf ? h('p', { class: 'dim' }, 'Loading\u2026') : [heroFacts(inf.facts, inf.quote), path ? h('p', null, h('b', null, 'Path: '), path.name) : null,
          h('p', null, h('b', null, 'Skills: '), inf.skills.filter(k => k.on).map(k => k.name).join(', ')),
          inf.quirks.length ? h('ul', { class: 'list' }, inf.quirks.map(k => h('li', null, h('b', null, (k.good ? '+ ' : '- ') + k.name), k.desc ? ': ' + descFlat(k.desc) : ''))) : null]) : null];
  }
  // The Inn itself: four rooms. Everyone walks around on their own; the tags show who is where.
  function innHub() {
    const d = inn.d, me = view.you, room = (id, line, things) => btn({ 'data-inn': id, 'data-k': 'in' + id, click: () => goRoom(id) }, pcArt(id), h('b', null, ROOM[id]), h('small', null, line), things && things.some(x => x.icon) ? h('span', { class: 'glimpse', 'aria-hidden': 'true' }, things.filter(x => x.icon).slice(0, 3).map((x, i) => icon('gl' + id + i, x.icon, 'it', ''))) : null, h('span', { class: 'here' }, there(ROOM[id]).map(x => seatPill(x.seat)))), pts = shareOf(d.points, me.seat).n, goods = d.offers.filter(o => o.kind === 'item' || o.kind === 'coach');
    return [innRoll(), emptyPlace(), innNote(), purses(), h('div', { class: 'rooms', id: 'innrooms' },
      room('item', goods.length + (goods.length === 1 ? ' thing' : ' things') + ' for sale', goods), room('skill', pts ? pts + (pts === 1 ? ' point' : ' points') + ' to spend' : 'No points left'),
      room('coach', 'Armor ' + d.armor + '/' + d.armorMax + ', wheels ' + d.wheels + '/' + d.wheelsMax), room('rest', d.rest.length ? d.rest.reduce((a, x) => a + x.qty, 0) + ' to use' : 'None in the bag', d.rest)), listBtn()];
  }
  // The odd mastery point: anyone rolls, from any page at the Inn (play test 2026-12-10: the card was only inside a room,
  // and everyone arrives on the Inn's first page, so only the Shared Screen's Roll could be pressed).
  const innRoll = () => inn.d && inn.d.roll ? rollCard(inn.d.points.map(x => x.seat), 'A mastery point is left over. Highest roll gets it.', 'inn', { type: 'roll' }) : null;
  function innScreen() { return [innRoll(), innRoom()]; }
  function innRoom() {
    const d = inn.d;
    if (d.place !== 'inn') return roadShop();
    if (inn.at === 'skill') return trainer();
    if (inn.at === 'coach') return wainwright();
    if (inn.at === 'rest') return restRoom();
    if (inn.at === 'list') return listRoom();
    if (inn.at === 'fresh') return recruitRoom();
    if (inn.at !== 'item') return innHub();
    return [backBar('Provisioner'), purses(), listBtn(), inn.look ? null : innNote(), shelf(d.offers.filter(o => o.kind === 'item' || o.kind === 'coach')), saleCard()];
  }
  // Tell the others which room I am in.
  function tellRoom() {
    const on = shown === 'shop' ? (inn.d && inn.d.place === 'hospital' ? 'Field Hospital' : 'Shop') : shown === 'innroom' ? ROOM[inn.at] || '' : shown === 'altar' ? 'Altar of Hope' : '';
    if (on !== inn.told && live && status === 'seated' && send({ type: 'at', room: on })) inn.told = on;
  }
