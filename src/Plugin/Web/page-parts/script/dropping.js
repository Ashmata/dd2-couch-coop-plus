  // ---------- "Drop from bag" (Hub/Dropping.cs, docs/inn-screens.md) ----------
  // One list for the table, like the shopping cart: anyone adds or takes out, more than half press Drop. Lines count an
  // item by kind, not by its place in the bag. The Bag tab has the list; once someone wants to drop, the vote shows on
  // every screen outside a fight.
  const bagDrop = { open: false, why: '', stamp: 0, need: 1, of: 1, busy: false, votes: [], keep: [], items: [] };
  function onDrop(m) {
    const was = JSON.stringify(bagDrop);
    Object.assign(bagDrop, { open: m.open === true, why: str(m.why, 200), stamp: int(m.stamp, 0), need: int(m.need, 1), of: int(m.of, 1), busy: m.busy === true, votes: arr(m.votes).map(x => int(x, 0)),
      keep: arr(m.keep).slice(0, 80).map(x => ({ id: str(obj(x).id, 128), why: str(obj(x).why, 120) })),
      items: arr(m.items).slice(0, 40).map(x => { x = obj(x); return { id: str(x.id, 128), name: str(x.name, 80), n: int(x.n, 1), have: int(x.have, 1), by: int(x.by, 0) }; }).filter(x => x.id) });
    if (was !== JSON.stringify(bagDrop)) render();
  }
  function askDrop(verb, extra) { if (!send(Object.assign({ type: 'drop', verb }, extra))) toast('Not connected. Try again in a moment.', 'no'); }
  const inDrop = it => bagDrop.open ? bagDrop.items.find(x => x.id === it.id) || null : null;
  const dropTag = it => { const l = inDrop(it); return l ? h('span', { class: 'droptag' }, l.have > 1 ? 'Drop ' + l.n : 'Drop') : null; };
  const dropCount = l => h('span', { class: 'count' }, btn({ class: 'quiet', 'data-keep': l.id, 'data-k': 'dk-' + l.id, 'aria-label': (l.n > 1 ? 'Drop one less: ' : 'Keep ') + l.name, disabled: bagDrop.busy, click: () => askDrop('take', { item: l.id, n: 1 }) }, '\u2212'), h('b', null, l.n),
    btn({ class: 'quiet', 'data-dropmore': l.id, 'data-k': 'dm-' + l.id, 'aria-label': 'Drop one more: ' + l.name, disabled: bagDrop.busy || !!bagDrop.why || l.n >= l.have, click: () => askDrop('add', { item: l.id, n: 1 }) }, '+'));
  function dropVote() {
    if (!bagDrop.items.length) return null;
    if (bagDrop.busy) return h('p', { class: 'dim', id: 'dropbusy' }, 'Dropping\u2026');
    if (bagDrop.why) return h('p', { class: 'why', id: 'dropwhy' }, bagDrop.why + '.');
    const me = view.you.seat, mineIn = bagDrop.votes.indexOf(me) >= 0, others = bagDrop.votes.filter(x => x !== me).map(seatName), n = bagDrop.votes.length;
    return h('div', { class: 'votebox' }, n ? h('p', { id: 'dropvotes' }, (others.length ? others.join(', ') + (mineIn ? ' and you' : '') : 'You') + (others.length === 1 && !mineIn ? ' wants' : ' want') + ' to drop this' + (mineIn ? '. Waiting for the others.' : '.')) : null,
      h('div', { class: 'acts' }, mineIn ? null : btn({ class: 'primary', id: 'dropgo', 'data-k': 'dropgo', click: () => askDrop('vote', { list: bagDrop.stamp }) }, 'Drop' + (bagDrop.of > 1 ? ' \u00b7 ' + n + '/' + bagDrop.need : '')),
        n ? btn({ class: 'quiet', id: 'dropwait', 'data-k': 'dropwait', click: () => askDrop('wait') }, mineIn ? 'Take back my vote' : 'Not yet') : null));
  }
  function dropBox() {
    if (!bagDrop.open || !bagDrop.items.length) return null;
    return h('div', { id: 'dropbox' }, h('h2', null, 'Drop from bag'), h('p', { class: 'dim' }, 'Dropped items are gone for good.' + (bagDrop.of > 1 ? ' More than half of you must agree.' : '')),
      bagDrop.items.map(l => { const it = view.bag && view.bag.items.find(x => x.id === l.id);
        return h('div', { class: 'cartrow', 'data-drop': l.id }, icon('dr' + l.id, it && it.icon, 'it', initial(l.name)), h('span', null, h('b', null, l.name), h('small', { class: 'dim' }, l.by === view.you.seat ? 'You added this' : l.by ? seatName(l.by) + ' added this' : '')), dropCount(l)); }), dropVote());
  }
  // The item's own card: into the list (the whole stack), or out of it again.
  function dropAdd(it) {
    if (!bagDrop.open) return null;
    const kept = bagDrop.keep.find(x => x.id === it.id), l = inDrop(it), have = l ? l.have : 0;
    if (kept && !l) return h('p', { class: 'dim', id: 'dropkept' }, kept.why + '.');
    if (l) return h('div', { class: 'incart', id: 'indrop' }, h('span', null, 'In "Drop from bag"' + (have > 1 ? ': ' + l.n + ' of ' + have : '')), btn({ class: 'quiet', id: 'dropout', 'data-k': 'dropout', disabled: bagDrop.busy, click: () => askDrop('take', { item: it.id, n: l.n }) }, 'Keep it'));
    return btn({ class: 'wide', id: 'dropadd', 'data-k': 'dropadd', disabled: !!bagDrop.why || bagDrop.busy, click: () => askDrop('add', { item: it.id, n: it.qty }) }, bagDrop.why ? 'Drop from bag: ' + bagDrop.why.toLowerCase() : 'Add to "Drop from bag"' + (it.qty > 1 ? ' \u00b7 \u00d7' + it.qty : ''));
  }
  // Someone wants to drop something: the vote comes to whatever screen is open. The Bag tab shows the list itself.
  function dropCards() {
    if (!view || view.inCombat || !bagDrop.open || !bagDrop.votes.length || bagDrop.why || ui.tab === 'bag') return null;
    const names = bagDrop.items.map(l => l.name + (l.n > 1 ? ' \u00d7' + l.n : ''));
    return h('div', { class: 'wish', id: 'dropcard' }, h('b', null, 'Drop from bag'), h('span', { class: 'dim' }, names.slice(0, 4).join(', ') + (names.length > 4 ? ' and ' + (names.length - 4) + ' more' : '')), dropVote());
  }
