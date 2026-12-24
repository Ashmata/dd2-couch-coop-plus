  // ---------- version 2: managing heroes and the shared bag ----------
  // A hero is "mine" when I own it, or I am the host and takeover is on for its owner.
  function mine(u) {
    const me = view.you;
    if (u.owner === me.seat) return true;
    return me.isHost && view.seats.some(s => s.seat === u.owner && s.takeover);
  }
  const canEdit = u => !!view.manage && view.manage.open && mine(u);
  const canItems = u => canEdit(u) && view.manage.itemsOpen;
  const canGive = () => !!view.manage && view.manage.open && view.manage.itemsOpen;   // the bag is shared: anyone may fill an empty slot, on any hero
  const itemsHeld = () => !!view.manage && view.manage.open && !view.manage.itemsOpen;   // skills yes, items not now
  const itemsWhy = () => (view.manage.itemsWhy || 'Not right now') + ': skills can be changed, but trinkets and combat items have to wait.';
  const mbusy = () => !!ui.mpend || ui.msettle;
  const heroById = id => view.heroes.find(u => u.id === id) || null;
  const KIND_LABEL = { trinket: 'trinket', combat: 'combat item', inn: 'Inn item', stagecoach: 'coach item', other: 'other' };

  // One change at a time. `ctl` names the control that shows "busy"; `then` runs only after an ok result (used by the swap).
  function manage(hero, verb, extra, ctl, then) {
    if (mbusy() || !view || !view.manage || !view.manage.open) return false;
    const m = Object.assign({ type: 'manage', id: newId(), v: view.manage.v, hero, verb }, extra);
    ui.mbanner = '';
    if (!send(m)) { ui.mbanner = 'Not connected. Try again in a moment.'; render(); return false; }
    const p = ui.mpend = { m, sock: ws, resent: false, timer: 0, ctl, then, viewed: false };
    acted();
    armM(p);
    render();
    return true;
  }
  function clearM() { if (ui.mpend) { clearTimeout(ui.mpend.timer); ui.mpend = null; } }
  function armM(p) {
    clearTimeout(p.timer);
    p.timer = setTimeout(() => {
      if (ui.mpend !== p || !live) return;
      if (!p.resent && send(p.m)) { p.resent = true; dbg('no result in 3 s: same change sent again'); armM(p); return; }
      clearM();
      ui.mbanner = 'No answer from the host. Check what changed, then try again.';
      render();
    }, ACT_WAIT);
  }
  function onManageResult(msg, code) {
    const p = ui.mpend;
    clearM();
    if (code !== 'ok') ui.mbanner = str(msg.message, 200) || FALLBACK[code] || 'The host could not do that.';
    else if (p.then) { if (!p.then()) ui.mbanner = ui.mbanner || 'The second half of the swap could not be sent. Check the skills and try again.'; }
    else {
      ui.sheet = null;
      // The truth arrives in the next view. If none has come since we asked, hold the controls briefly so nobody toggles twice.
      if (!p.viewed) { ui.msettle = true; clearTimeout(settleTimer); settleTimer = setTimeout(() => { ui.msettle = false; render(); }, 1500); }
    }
    render();
  }

  // Cards that explain something close on a tap anywhere that is not a button, and whenever the screen goes somewhere else.
  function closeCards() {
    const unit = ui.unit !== null && ui.unit !== undefined, had = !!(inn.look || camp.look || loot.look || ui.off || unit);
    if (!had) return false;
    if (unit) send({ type: 'look', actor: 0 });
    if (inn.look) inn.note = '';
    if (camp.look) camp.note = '';
    if (loot.look) loot.note = '';
    inn.look = camp.look = loot.look = ui.off = ui.unit = null;
    inn.heroes = [];
    return true;
  }
  let wasAt = '';
  function leftCards() {
    const at = [ui.tab, ui.dec ? ui.dec.id : '', !!loot.d, camp.d ? camp.d.screen : '', camp.area, inn.d ? inn.d.place : '', inn.at, view ? view.inCombat : '', view && view.place ? view.place.kind : '', (blockCard() || { key: '' }).key].join('|');
    if (at !== wasAt) { wasAt = at; closeCards(); hold.hint = false; hold.armed = 0; }   // "Keep holding" belongs to the circle it was said on
  }
  document.addEventListener('click', e => { if (e.target.closest && !e.target.closest('button, input, a, label, [data-pics], #sheet, #tabs, #info, #dock') && closeCards()) render(); });
  // One step back: what is open closes first, then the room, then the tab. False = nothing to go back from.
  function goBack() {
    if (ui.naming && everLive) { ui.naming = false; render(true); return true; }
    if (GAME_SCREENS.indexOf(shown) < 0) return false;
    if (ui.sheet) { closeSheet(); return true; }
    if (closeCards()) { render(); return true; }
    if (ui.swap) { ui.swap = null; render(); return true; }
    if (ui.tab !== 'battle') { setTab('battle'); return true; }
    if ((shown === 'innroom' || shown === 'shop') && inn.at) { leaveRoom(); return true; }
    if (shown === 'choose' && camp.hero) { closeHero(); return true; }
    if (shown === 'altar' && camp.area) { leaveArea(); return true; }
    if (shown === 'turn' && ui.skill != null && !locked()) { ui.skill = null; ui.aim = null; render(); return true; }
    return false;
  }
  // The phone's own Back button takes that step instead of leaving the game. Pressed often enough with nothing open, it still leaves.
  let deep = history.state && history.state.deep || 0;
  document.addEventListener('click', () => { if (live && status === 'seated') while (deep < 3) history.pushState({ deep: ++deep }, ''); }, true);
  window.addEventListener('popstate', e => { const to = e.state && e.state.deep || 0, back = to < deep; deep = to; if (back) goBack(); });

  function setTab(t) {
    if (TABS.indexOf(t) < 0) return;
    if (t === 'battle' && ui.tab === t) { inn.at = inn.from = ''; camp.area = null; }   // Play, tapped again: back to its first page
    ui.tab = t; ui.swap = null; ui.sheet = null; followTab = null;
    store(K_TAB, t, true);
    render();
    try { window.scrollTo(0, 0); } catch (e) {}
  }

  // Bottom sheet. `s` only names what to show; the content is rebuilt from the latest view every time.
  function openSheet(s) {
    const a = document.activeElement;
    ui.sheetFrom = a && a.getAttribute ? a.getAttribute('data-k') : null;
    ui.sheet = s; ui.sheetNew = true;
    drawSheet(shown);
    const c = $('sheetClose');
    if (c) c.focus();
  }
  function closeSheet() {
    if (!ui.sheet) return;
    const back = !followTab && ui.sheet.back;   // the list of pictures goes back to the item or quirk it came from
    ui.sheet = null;
    if (back) { openSheet(back); return; }
    drawSheet(shown);
    if (followTab) render();   // the tab change that waited for this sheet
    const n = ui.sheetFrom && [...document.querySelectorAll('[data-k]')].find(x => x.getAttribute('data-k') === ui.sheetFrom);
    if (n && !n.disabled) n.focus();
  }
  function infoBtn(about, label, key, disabled) {
    return btn({ class: 'info', 'aria-label': 'About ' + label, 'data-k': key, disabled, click: () => openSheet(about) }, 'i');
  }
  // Long press opens the description; the click that follows the release is swallowed by the control's own handler.
  function holdInfo(node, about) {
    let timer = 0;
    node.addEventListener('pointerdown', () => { clearTimeout(timer); node._held = false; timer = setTimeout(() => { node._held = true; openSheet(about); }, 550); });
    ['pointerup', 'pointerleave', 'pointercancel'].forEach(ev => node.addEventListener(ev, () => clearTimeout(timer)));
    node.addEventListener('contextmenu', e => e.preventDefault());
  }

  function mBanner(id) {
    return ui.mbanner ? h('div', { class: 'banner', id, role: 'alert' }, h('p', null, ui.mbanner),
      btn({ 'data-k': id + 'ok', click: () => { ui.mbanner = ''; render(); } }, 'OK')) : null;
  }
  function manageTop() {
    const mg = view.manage;
    return [
      mg && !mg.open ? h('p', { class: 'why', id: 'why' }, (mg.why || 'Not right now') + ': you can look, but changes have to wait.') : null,
      itemsHeld() ? h('p', { class: 'why', id: 'itemswhy' }, itemsWhy()) : null,
      ui.sheet ? null : mBanner('mbanner')
    ];
  }
  const notAvailable = () => h('p', { class: 'dim', id: 'na' }, 'Not available yet.');
  const ownerName = u => { const s = view.seats.find(x => x.seat === u.owner); return (s && s.name) || 'Seat ' + u.owner; };

  const bondTone = b => (b.tone > 0 ? ' good' : b.tone < 0 ? ' bad' : '') + (b.formed ? ' formed' : '');
  const bondBar = b => { const f = h('i'); f.style.width = Math.max(0, Math.min(100, 100 * b.score / b.max)) + '%'; return h('span', { class: 'bbar', 'aria-hidden': 'true' }, f); };
  // R, as in the game: the relationships of the hero shown on the Heroes tab.
  function showBonds() {
    setTab('heroes');
    const n = $('bondshead');
    if (n) n.scrollIntoView({ block: 'center' });
  }

  function heroesTab() {
    const list = view.heroes.slice().sort((a, b) => (mine(b) ? 1 : 0) - (mine(a) ? 1 : 0));
    const out = [h('h1', { class: 'sr' }, 'Heroes')];
    if (!list.length) return out.concat(notAvailable());
    const u = list.find(x => x.id === ui.heroSel) || list[0];
    ui.heroSel = u.id;
    const own = mine(u), edit = canEdit(u), busy = mbusy(), sh = u.sheet, ctl = ui.mpend ? ui.mpend.ctl : null;
    out.push(manageTop());
    out.push(h('div', { class: 'hsel', id: 'hsel' }, list.map(x =>
      btn({ class: 'hpick' + (x.id === u.id ? ' on' : ''), 'data-hero': x.id, 'data-k': 'h' + x.id, 'aria-pressed': x.id === u.id ? 'true' : 'false',
          click: () => { ui.heroSel = x.id; ui.swap = null; render(); } },
        icon('p' + x.id, x.icon, 'un', initial(x.name)), h('span', { class: 'nm' }, x.name),
        mine(x) ? h('span', { class: 'tag you' }, 'yours') : null)),
      Array.from({ length: emptyCount() }, (_, i) => btn({ class: 'hpick hole', 'data-empty': i, 'data-k': 'hole' + i, 'aria-label': 'Empty place: see who can join', click: toFresh }, h('span', { class: 'ic un', 'aria-hidden': 'true' }, '+'), h('span', { class: 'nm' }, 'Empty')))));
    out.push(emptyPlace());
    const pips = h('span', { class: 'pips', 'aria-hidden': 'true' });
    for (let i = 0; i < 10; i++) pips.appendChild(h('i', { class: i < u.stress ? 'on' : null }));
    out.push(h('div', { class: 'card', id: 'herohead' },
      h('div', { class: 'ctop' }, icon('hd' + u.id, u.icon, 'un', initial(u.name)),
        h('div', null, h('b', null, u.name), h('span', { class: 'dim' }, [u.cls, sh && sh.path].filter(Boolean).join(' · ')))),
      h('div', null, h('span', { class: 'tag' + (own ? ' you' : ''), id: 'ownerlabel' }, u.owner === view.you.seat ? 'Your hero' : ownerName(u) + "'s hero" + (own ? ' · you are acting for them' : ''))),
      u.alive ? bar(u) : null,
      h('div', { class: 'line2' }, h('span', { class: 'num' }, u.alive ? 'HP ' + u.hp + '/' + u.hpMax : 'Dead'), h('span', { class: 'num' }, 'Stress ' + u.stress)),
      pips));
    if (!sh) return out.concat(notAvailable(), noticeList());

    // relationships: the game's R page, for the hero picked above
    const bonds = sh.bonds.filter(b => heroById(b.hero));
    if (bonds.length) {
      out.push(h('h2', { id: 'bondshead' }, 'Relationships'), h('div', { class: 'bonds', id: 'bonds' }, bonds.map(b => {
        const o = heroById(b.hero);
        return btn({ class: 'bond' + bondTone(b), 'data-bond': b.hero, 'data-k': 'b' + u.id + ':' + b.hero, click: () => openSheet({ t: 'bond', hero: u.id, other: b.hero }) },
          icon('bo' + o.id, o.icon, 'un', initial(o.name)), h('span', { class: 'nm' }, o.name), h('b', null, b.label), bondBar(b), h('span', { class: 'num dim' }, b.score + ' / ' + b.max));
      })));
    }

    // skills
    const eq = sh.skills.filter(s => s.equipped).length, full = sh.skillSlots > 0 && eq >= sh.skillSlots;
    let swap = ui.swap;
    if (swap && !(swap.hero === u.id && edit && sh.skills.some(s => s.id === swap.skill && !s.equipped && !s.locked))) swap = ui.swap = null;
    out.push(h('div', { class: 'h2row' }, h('h2', null, 'Skills'), h('span', { class: 'num dim', id: 'eqcount' }, eq + ' / ' + sh.skillSlots + ' equipped')));
    if (swap) {
      out.push(h('div', { class: 'swapbar', id: 'swap', role: 'status' },
        h('p', null, 'Tap an equipped skill to swap it for ' + sh.skills.find(s => s.id === swap.skill).name),
        btn({ id: 'swapcancel', 'data-k': 'swapcancel', click: () => { ui.swap = null; render(); } }, 'Cancel')));
    }
    out.push(h('div', { class: 'tiles', id: 'tiles' }, sh.skills.map(s => {
      const k = 'k' + u.id + ':' + s.id, about = { t: 'skill', hero: u.id, skill: s.id };
      const kids = [icon(k, s.icon, 'sk', ''), h('span', { class: 'nm' }, s.name),
        s.mastered ? h('span', { class: 'tag', title: 'Mastered' }, '★', h('span', { class: 'sr' }, ' mastered')) : null,
        s.locked ? h('span', { class: 'tag' }, 'locked') : null,
        ctl === k ? h('span', { class: 'tag' }, '…') : null,
        h('span', { class: 'mark', 'aria-hidden': 'true' }, s.equipped ? '✓' : ''),
        h('span', { class: 'sr' }, s.equipped ? ' equipped' : ' not equipped')];
      const cls = 'tile' + (s.equipped ? ' on' : '') + (swap && s.equipped && !s.locked ? ' rep' : '') + (swap && swap.skill === s.id ? ' want' : '');
      let main;
      if (!own) main = h('div', { class: cls, 'data-tile': s.id }, kids);
      else {
        main = btn({ class: cls, 'data-act': 'skill', 'data-tile': s.id, 'data-k': k, 'aria-pressed': s.equipped ? 'true' : 'false',
          disabled: !edit || busy || s.locked || (swap && !s.equipped),
          click: () => {
            if (main._held) { main._held = false; return; }
            if (ui.swap) {
              const want = ui.swap.skill;
              ui.swap = null;
              manage(u.id, 'unequipSkill', { skill: s.id }, k, () => manage(u.id, 'equipSkill', { skill: want }, 'k' + u.id + ':' + want));
            } else if (s.equipped) manage(u.id, 'unequipSkill', { skill: s.id }, k);
            else if (full) { ui.swap = { hero: u.id, skill: s.id }; render(); }
            else manage(u.id, 'equipSkill', { skill: s.id }, k);
          } }, kids);
      }
      holdInfo(main, about);
      return h('div', { class: 'rowi' }, main, infoBtn(about, s.name, 'i' + k));
    })));
    if (!sh.skills.length) out.push(h('p', { class: 'dim' }, 'No skills listed.'));

    // equipment
    const slots = sh.trinkets.map((it, i) => ({ what: 'trinket', slot: i, it, label: 'Trinket ' + (i + 1) }));
    slots.push({ what: 'combat', slot: 0, it: sh.combatItem, label: 'Combat item' });
    const slotBtn = x => {
      const k = 'e' + u.id + x.what + x.slot, about = { t: 'slot', hero: u.id, what: x.what, slot: x.slot, filled: !!x.it };
      const kids = [icon(k, x.it ? x.it.icon : '', 'it', x.it ? initial(x.it.name) : '+'),
        h('span', { class: 'nm' }, h('span', { class: 'dim' }, x.label), h('b', null, x.it ? x.it.name : 'Empty')),
        ctl === k ? h('span', { class: 'tag' }, '…') : null];
      if (x.it) return btn({ class: 'eq', 'data-slot': x.what + x.slot, 'data-k': k, click: () => openSheet(about) }, kids);
      return btn({ class: 'eq empty', 'data-act': 'slot', 'data-slot': x.what + x.slot, 'data-k': k, disabled: !canGive() || busy, click: () => openSheet(about) }, kids);
    };
    // Trinkets and the combat item apart, each under its own heading: side by side they read as one row.
    out.push(h('h2', null, 'Trinkets'), h('div', { class: 'eqs', id: 'eqs' }, slots.filter(x => x.what === 'trinket').map(slotBtn)),
      h('h2', null, 'Combat item'), h('div', { class: 'eqs combat', id: 'eqcombat' }, slots.filter(x => x.what === 'combat').map(slotBtn)));

    // at a glance, quirks and stats
    out.push(heroFacts(sh.facts));
    if (sh.quirks.length) {
      out.push(h('h2', null, 'Quirks'), h('div', { class: 'chips', id: 'quirks' }, sh.quirks.map((q, i) => {
        const kids = [h('span', { 'aria-hidden': 'true' }, q.good > 0 ? '+' : q.good < 0 ? '−' : '·'), q.name,
          q.good ? h('span', { class: 'sr' }, q.good > 0 ? ' (good)' : ' (bad)') : null];
        return q.desc ? btn({ class: 'chip', 'data-k': 'q' + u.id + ':' + i, click: () => openSheet({ t: 'quirk', hero: u.id, i, name: q.name }) }, kids)
          : h('span', { class: 'chip' }, kids);
      })));
    }
    out.push(h('h2', null, 'Stats'), statList(u.hpMax, sh.facts.stats));
    return out.concat(noticeList());
  }

  const BAGSORTS = [['', 'All', 'All'], ['combat', 'Combat items', 'Combat'], ['inn', 'Inn items', 'Inn'], ['trinket', 'Trinkets', 'Trinkets'], ['stagecoach', 'Coach items', 'Coach']];
  // The game keeps the coach still while the bag holds too much.
  const tooFull = () => view.bagOver > 0 ? h('p', { class: 'why', id: 'bagover', role: 'status' }, 'The bag holds ' + view.bagOver + (view.bagOver === 1 ? ' stack' : ' stacks') + ' too many, so the coach cannot drive on. Put something on a hero, or tap an item and add it to "Drop from bag".') : null;
  // Room again: say so at once, with the way on. It stays until the player leaves the Bag tab or the coach reaches an Inn, also after the mod has closed the game's bag window.
  let roomAgain = false;
  function bagRoom() {
    if (!view || view.inCombat || ui.tab !== 'bag' || view.bagOver > 0 || view.place && view.place.kind === 'inn') roomAgain = false;
    else if (view.bagOver === 0) roomAgain = true;
  }
  const roomLine = () => roomAgain ? h('div', { class: 'wish', id: 'bagroom', role: 'status' }, h('b', null, 'There is room again'), h('p', null, 'The coach can drive on.'),
    h('div', { class: 'acts' }, btn({ class: 'primary', id: 'bagon', 'data-k': 'bagon', click: () => setTab(mayPc() ? 'pc' : 'map') }, mayPc() ? 'Drive' : 'Map'))) : null;
  function bagTab() {
    const bag = view.bag, out = [h('h1', { class: 'sr' }, 'Bag')];
    if (!bag) return out.concat(notAvailable());
    out.push(manageTop());
    if (bag.currencies.length) {
      out.push(h('div', { class: 'cur', id: 'cur' }, bag.currencies.map((c, i) =>
        h('div', null, icon('cu' + i, c.icon, 'it', initial(c.name)), h('b', null, c.amount), h('span', { class: 'dim' }, c.name)))));
    }
    out.push(h('div', { class: 'h2row' }, h('h2', null, 'Shared bag'),
      h('span', { class: 'num dim', id: 'bagcount' }, bag.slots ? bag.used + ' / ' + bag.slots + ' slots' : bag.items.length + ' items')));
    out.push(tooFull(), roomLine());
    out.push(dropBox());
    out.push(sellLine());
    const has = k => !k || bag.items.some(x => x.kind === k), on = has(ui.bagSort || '') ? ui.bagSort || '' : '', list = bag.items.filter(x => !on || x.kind === on);
    const free = on ? 0 : Math.max(0, Math.min(60, bag.slots) - bag.used);
    out.push(h('div', { class: 'sorts', id: 'bagsorts' }, BAGSORTS.map(q => btn({ class: 'quiet' + (q[0] === on ? ' sel' : ''), 'data-bagsort': q[0], 'data-k': 'bs' + q[0], 'aria-label': q[1], 'aria-pressed': q[0] === on ? 'true' : 'false', disabled: !has(q[0]), click: () => { ui.bagSort = q[0]; render(); } }, sortArt(q[0]), h('small', null, q[2])))));
    // Two stacks of the same thing are two tiles: each keeps its own picture box and focus (the second, third... by number).
    const nth = new Map(), tileKey = new Map();
    bag.items.forEach(it => { const n = (nth.get(it.id) || 0) + 1; nth.set(it.id, n); tileKey.set(it, 'b' + it.id + (n > 1 ? '#' + n : '')); });
    out.push(h('div', { class: 'wall', id: 'items' }, list.map(it =>
      btn({ class: 'gi', 'data-item': it.id, 'data-k': tileKey.get(it), click: () => openSheet({ t: 'item', key: it.key, id: it.id, rep: null }) },
        icon(tileKey.get(it), it.icon, 'it', initial(it.name)), it.qty > 1 ? h('span', { class: 'qty' }, '×' + it.qty) : null,
        h('span', { class: 'nm' }, it.name), h('span', { class: 'sr' }, ' ' + (KIND_LABEL[it.kind] || it.kind)), dibsBadge(it), wishBadge(it.id, it.name), saleTag(it), dropTag(it))), Array.from({ length: free }, () => h('span', { class: 'gi void', 'aria-hidden': 'true' }))));
    if (!bag.items.length) out.push(h('p', { class: 'dim' }, 'The bag is empty.'));
    else if (bagDrop.open && !bagDrop.items.length) out.push(h('p', { class: 'dim', id: 'drophint' }, 'To drop an item, tap it and add it to "Drop from bag".'));
    out.push(wishlistBox());
    return out.concat(noticeList());
  }

  // What a sheet shows, from the latest view. Returns null when the thing it was about is gone (the sheet then closes).
  function sheetBody(s) {
    if (s.t === 'gloss') return glossSheet(s);
    if (s.t === 'pics') return picSheet(s);
    if (s.t === 'legend') return legendSheet(s);
    if (s.t === 'thanks') return thanksSheet();
    if (s.t === 'crew') return crewSheet(s);
    const busy = mbusy(), mg = view.manage, closed = mg && !mg.open;
    const whyLine = () => closed ? h('p', { class: 'why' }, (mg.why || 'Not right now') + ': changes have to wait.')
      : itemsHeld() ? h('p', { class: 'why' }, itemsWhy()) : null;
    if (s.t === 'skill' || s.t === 'quirk' || s.t === 'bond' || s.t === 'slot') {
      const u = heroById(s.hero), sh = u && u.sheet;
      if (!sh) return null;
      if (s.t === 'skill') {
        const k = sh.skills.find(x => x.id === s.skill);
        if (!k) return null;
        return { title: k.name, icon: icon('sh' + k.id, k.icon, 'sk', ''), body: [
          h('div', { class: 'tags' }, h('span', { class: 'tag' }, k.equipped ? '✓ equipped' : 'not equipped'),
            k.mastered ? h('span', { class: 'tag' }, '★ mastered') : null, k.locked ? h('span', { class: 'tag' }, 'locked') : null),
          h('div', { class: 'desc skfx', id: 'sheetDesc' }, skillFacts(k))] };
      }
      if (s.t === 'bond') {
        const b = sh.bonds.find(x => x.hero === s.other), o = heroById(s.other);
        if (!b || !o) return null;
        return { title: u.name + ' and ' + o.name, icon: icon('sb' + o.id, o.icon, 'un', initial(o.name)), body: [
          h('div', { class: 'bondbig bond' + bondTone(b) }, h('b', null, b.label), bondBar(b), h('span', { class: 'num dim' }, 'Affinity ' + b.score + ' / ' + b.max)),
          b.desc ? h('p', { class: 'desc', id: 'sheetDesc' }, descLines(b.desc)) : null,
          btn({ class: 'wide', id: 'bondgo', 'data-k': 'bondgo', click: () => { ui.sheet = null; ui.heroSel = o.id; ui.swap = null; render(); } }, 'Show ' + o.name)] };
      }
      if (s.t === 'quirk') {
        const q = sh.quirks[s.i];
        if (!q || q.name !== s.name) return null;
        return { title: q.name, body: [q.good ? h('div', { class: 'tags' }, h('span', { class: 'tag' }, q.good > 0 ? '+ good quirk' : '− bad quirk')) : null,
          h('p', { class: 'desc', id: 'sheetDesc' }, q.desc ? descLines(q.desc) : 'No description yet.')] };
      }
      const it = s.what === 'combat' ? sh.combatItem : sh.trinkets[s.slot], label = s.what === 'combat' ? 'Combat item' : 'Trinket ' + (s.slot + 1);
      if (!!it !== s.filled || (s.what === 'trinket' && s.slot >= sh.trinkets.length)) return null;
      if (it) {
        return { title: it.name, icon: icon('sh' + it.id, it.icon, 'it', initial(it.name)), body: [
          h('div', { class: 'tags' }, h('span', { class: 'tag' }, label + ' · ' + u.name)),
          h('p', { class: 'desc', id: 'sheetDesc' }, it.desc ? descLines(it.desc) : 'No description yet.'),
          s.what === 'trinket' ? wishBox(it.id, it.name) : null,
          mine(u) ? whyLine() : null,
          it.locked ? h('p', { class: 'why', id: 'itemlocked' }, 'The game does not let this item be taken off.') : null,
          mine(u) ? btn({ class: 'primary wide', id: 'ret', 'data-act': 'return', 'data-k': 'ret', disabled: !canItems(u) || it.locked || busy,
            click: () => manage(u.id, 'unequipItem', { slot: s.slot, what: s.what }, 'e' + u.id + s.what + s.slot) }, 'Return to bag') : null] };
      }
      if (!canGive()) return null;
      const fits = view.bag ? view.bag.items.filter(x => x.kind === s.what && x.usableBy.indexOf(u.id) >= 0) : [];
      return { title: label + ' · ' + u.name, body: [
        fits.length ? h('p', { class: 'dim' }, 'Pick something from the bag.') : h('p', { class: 'dim', id: 'nofit' }, 'Nothing in the bag fits here.'),
        h('div', { class: 'eqs', id: 'picks' }, fits.map(x => btn({ class: 'eq', 'data-act': 'pick', 'data-pick': x.id, 'data-k': 'pk' + x.id, disabled: busy,
            click: () => manage(u.id, 'equipItem', { item: x.key, slot: s.slot }, 'e' + u.id + s.what + s.slot) },
          icon('pk' + x.id, x.icon, 'it', initial(x.name)), h('span', { class: 'nm' }, h('b', null, x.name), h('span', { class: 'dim' }, descLines(x.desc, true))),
          x.qty > 1 ? h('span', { class: 'num' }, '×' + x.qty) : null)))] };
    }
    if (s.t === 'item') {
      const items = view.bag ? view.bag.items : [];
      // Keys are only good for one view: find the same stack again, or the same kind of item, or give up.
      const it = items.find(x => x.key === s.key && x.id === s.id) || items.find(x => x.id === s.id);
      if (!it) return null;
      s.key = it.key;
      const body = [h('div', { class: 'tags' }, h('span', { class: 'tag' }, KIND_LABEL[it.kind] || it.kind), it.qty > 1 ? h('span', { class: 'tag' }, '×' + it.qty) : null),
        h('p', { class: 'desc', id: 'sheetDesc' }, it.desc ? descLines(it.desc) : 'No description yet.'), sellBox(it), dibsBox(it), it.kind === 'trinket' ? wishBox(it.id, it.name) : null];
      if (it.kind === 'trinket' || it.kind === 'combat') {
        const who = view.heroes.filter(u => u.sheet && it.usableBy.indexOf(u.id) >= 0).sort((a, b) => (mine(b) ? 1 : 0) - (mine(a) ? 1 : 0));
        if (!who.length) body.push(h('p', { class: 'why', id: 'cant' }, 'No hero in the party can use this.'));
        else {
          body.push(whyLine(), h('h2', null, 'Give to…'));
          const dis = closed || !mg || !mg.itemsOpen || busy, word = it.kind === 'combat' ? 'Combat item' : 'Trinket';
          body.push(h('div', { class: 'eqs', id: 'equipon' }, who.map(u => {
            const have = it.kind === 'combat' ? [u.sheet.combatItem] : u.sheet.trinkets, free = have.indexOf(null);
            const slotName = j => it.kind === 'combat' ? 'Combat item slot' : 'Trinket slot ' + (j + 1);
            const go = j => manage(u.id, 'equipItem', { item: it.key, slot: j }, 'on' + u.id);
            const face = icon('on' + u.id, u.icon, 'un', initial(u.name));
            const more = it.kind === 'combat' && have[0] && have[0].id === it.id, of = mine(u) ? '' : ' · ' + ownerName(u);
            if (!have.length) return h('div', { class: 'eq empty' }, face, h('span', { class: 'nm' }, h('b', null, u.name), h('span', { class: 'dim' }, 'No ' + word.toLowerCase() + ' slot')));
            if (free >= 0 || more) return btn({ class: 'eq', 'data-act': 'equipon', 'data-on': u.id, 'data-k': 'on' + u.id, disabled: dis, click: () => go(Math.max(0, free)) },
              face, h('span', { class: 'nm' }, h('b', null, u.name), h('span', { class: 'dim' }, (more ? 'Carries some already: add more' : slotName(free) + ' (empty)') + of)));
            if (!mine(u)) return h('div', { class: 'eq empty', 'data-full': u.id }, face, h('span', { class: 'nm' }, h('b', null, u.name), h('span', { class: 'dim' }, 'No room. ' + ownerName(u) + ' has to take something off first.')));
            if (s.rep !== u.id) return btn({ class: 'eq', 'data-act': 'choose', 'data-on': u.id, 'data-k': 'on' + u.id, disabled: dis, click: () => { s.rep = u.id; render(); } },
              face, h('span', { class: 'nm' }, h('b', null, u.name), h('span', { class: 'dim' }, 'No free slot: choose what to replace')));
            return [h('div', { class: 'eq' }, face, h('span', { class: 'nm' }, h('b', null, u.name), h('span', { class: 'dim' }, 'Replace which? The old one goes back to the bag.')))]
              .concat(have.map((old, j) => btn({ class: 'eq', 'data-act': 'replace', 'data-rep': j, 'data-k': 'rp' + u.id + ':' + j, disabled: dis || old.locked, click: () => go(j) },
                icon('rp' + u.id + ':' + j, old.icon, 'it', initial(old.name)),
                h('span', { class: 'nm' }, h('b', null, 'Replace ' + old.name), h('span', { class: 'dim' }, slotName(j) + (old.locked ? ' · cannot be taken off' : ''))))));
          })));
        }
      } else if ((it.kind === 'inn' || it.kind === 'stagecoach') && inn.d && inn.d.place === 'inn' && !view.inCombat) {
        // At the Inn these are used in the Inn's own rooms. The bag used to say only "Used at the Inn.", a dead end
        // (2026-12-21): one button now goes to that room with this thing already picked.
        const rest = it.kind === 'inn';
        body.push(h('p', { class: 'dim', id: 'viewonly' }, rest ? 'Used in the Inn items room. You pick who it is for there.' : 'Fitted to the coach at the Wainwright.'),
          btn({ class: 'primary wide', id: 'toroom', 'data-k': 'toroom', click: () => innFromBag(it) }, rest ? 'Use it now' : 'Put it on the coach'));
      } else {
        body.push(h('p', { class: 'dim', id: 'viewonly' }, it.kind === 'inn' ? 'Used at the Inn.' : it.kind === 'stagecoach' ? 'Fitted to the coach at the Inn.' : 'Nothing to do with this from the phone yet.'));
      }
      body.push(dropAdd(it));
      return { title: it.name, icon: icon('sh' + it.id, it.icon, 'it', initial(it.name)), body };
    }
    return null;
  }

  function drawSheet(kind) {
    let c = null;
    if (ui.sheet && view && GAME_SCREENS.indexOf(kind) >= 0) {
      try { c = sheetBody(ui.sheet); } catch (e) { dbg('error drawing the sheet: ' + e.message); }
    }
    const on = !!c;
    if (!on) { ui.sheet = null; el.sheet.replaceChildren(); }
    else {
      const panel = h('div', { class: 'panel' + (ui.sheetNew ? ' in' : ''), role: 'dialog', 'aria-modal': 'true', 'aria-label': c.title },
        h('div', { class: 'shead' }, c.icon, h('h1', { id: 'sheetTitle' }, c.title), btn({ id: 'sheetClose', 'data-k': 'sheetClose', click: closeSheet }, 'Close')),
        ui.mpend ? h('p', { class: 'state', id: 'sheetState', role: 'status' }, 'Sending…') : null,
        mBanner('sbanner'), c.body);
      const was = ui.sheetNew ? null : el.sheet.querySelector('.panel'), top = was ? was.scrollTop : 0;   // a redraw keeps the reader's place
      el.sheet.replaceChildren(h('div', { class: 'veil', click: closeSheet }), panel);
      if (top) panel.scrollTop = top;
      ui.sheetNew = false;
    }
    el.sheet.hidden = !on;
    el.screen.inert = el.tabs.inert = el.foot.inert = on;   // keep focus and taps inside the sheet while it is open
  }

  // Tab bar, "your turn" bar and the dot on the Battle tab.
  function chrome(kind) {
    const on = GAME_SCREENS.indexOf(kind) >= 0, turn = on && myTurn();
    const deciding = on && !!ui.dec && ['open', 'roll', 'rolling'].indexOf(ui.dec.d.state) >= 0;
    el.tabs.hidden = !on;
    const pcTab = mayPc();
    if (kind !== 'pc' && document.pointerLockElement) document.exitPointerLock();
    $('tab-pc').hidden = !pcTab; el.tabs.classList.toggle('five', pcTab);
    drawNotices(on);
    document.body.classList.toggle('tabbed', on);
    el.tabs.querySelectorAll('button').forEach(b => {
      const t = b.getAttribute('data-tab');
      if (t === ui.tab) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
      if (t === 'battle') {
        b.querySelector('.tdot').hidden = !turn && !deciding;
        b.setAttribute('aria-label', deciding ? 'Play: a decision is waiting' : turn ? 'Play: your turn' : 'Play');
      }
    });
    const away = turn && ui.tab !== 'battle', dAway = deciding && ui.tab !== 'battle';
    el.turnbar.hidden = !away;
    el.turnbar.textContent = away ? 'Your turn: ' + (view.turn.actorName || 'your hero') + ' · tap to go to Play' : '';
    el.decbar.hidden = !dAway;
    el.decbar.textContent = dAway ? 'Decision waiting: ' + (ui.dec.d.title || 'the party has to choose') : '';
    const next = upNextBar(on);
    el.bars.hidden = !away && !dAway && !next;
  }
