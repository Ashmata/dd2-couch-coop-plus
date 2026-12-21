  // ---------- who points at what: everyone's taps in their own colour ----------
  // The Shared Screen's look (PanelHighlight): per player a bar along the top edge, stacked downwards, and soft light
  // falling from the first one; no hard frame round the thing.
  const MARK = { unit: ['target', 'order', 'unit'], skill: ['skill', 'off'], opt: ['opt', 'face'], hero: ['pickhero'], sale: ['sale', 'wish'], master: ['master'], offer: ['offer'], area: ['area'], stop: ['stop'] };
  let marks = [], pointed = '';
  function drawMarks() {
    el.screen.querySelectorAll('[data-rings]').forEach(n => { n.style.boxShadow = ''; n.removeAttribute('data-rings'); n.removeAttribute('data-pt'); n.removeAttribute('data-ptn'); n.style.removeProperty('--pc'); });
    if (GAME_SCREENS.indexOf(shown) < 0) return;
    const by = {};
    marks.forEach(m => { (by[m.name] = by[m.name] || []).push(m.seat); });
    Object.keys(by).forEach(name => {
      const at = name.indexOf(':'), id = name.slice(at + 1), seats = by[name];
      (MARK[name.slice(0, at)] || []).forEach(a => el.screen.querySelectorAll('[data-' + a + ']').forEach(n => {
        if (n.getAttribute('data-' + a) !== id) return;
        const col = s => 'var(--seat' + (((s - 1) % 8) + 1) + ')';
        n.style.boxShadow = seats.map((s, i) => 'inset 0 ' + (i + 1) * 3 + 'px 0 ' + col(s)).concat('inset 0 26px 22px -16px ' + col(seats[0]), '0 -4px 12px -6px ' + col(seats[0])).join(', ');
        n.setAttribute('data-rings', seats.join(' '));
        // A skill's tile also gets the Shared Screen's numbered badge (a number needs no colour): the first player's number, in their colour.
        if (name.slice(0, at) === 'skill' && n.classList.contains('skill')) { n.setAttribute('data-pt', seats.join(' ')); n.setAttribute('data-ptn', seats[0] + (seats.length > 1 ? '+' : '')); n.style.setProperty('--pc', col(seats[0])); }
      }));
    });
  }
  // The picked tile stays in sight above its card.
  let seenPick = '';
  function showPick() {
    if (camp.seek && shown === 'choose' && $('heroinfo')) { camp.seek = false; $('herohead').scrollIntoView(); }
    const tip = $('tip'), n = tip && el.screen.querySelector('.gi.sel[data-sale], .gi.sel[data-master], .gi.sel[data-coach], .gi.sel[data-rest], .trk.sel, .dia.sel, .offer.sel'), key = n ? n.getAttribute('data-k') : '';
    if (key && key !== seenPick) { const low = n.getBoundingClientRect().bottom - (window.innerHeight - 56 - tip.offsetHeight); if (low > 0) window.scrollBy(0, low + 10); }
    seenPick = key;
  }
  function pointAt(e) {
    if (!live || status !== 'seated' || !e.target.closest) return;
    for (const kind in MARK) for (const a of MARK[kind]) {
      const n = e.target.closest('[data-' + a + ']');
      if (!n || n.disabled) continue;
      const name = kind + ':' + n.getAttribute('data-' + a);
      if (name !== pointed || !marks.some(m => m.name === name && view && m.seat === view.you.seat)) { pointed = name; send({ type: 'at', name }); }
      return;
    }
  }
  el.screen.addEventListener('pointerdown', pointAt, true);
  el.screen.addEventListener('click', e => { if (e.detail === 0) pointAt(e); }, true);

  // ---------- the host's phone: Play for Them and Remove, the F8 panel's "Who's Here" jobs (Coop/Hub/HostPhoneSeats.cs) ----------
  // In the Settings menu. Remove asks once more, in place; the answer comes back as a 'hostnote'.
  const hs = { ask: 0, note: '', bad: false, key: '' };
  function hostSeats() {
    const box = $('seatsBox'), me = view && view.you;
    const guests = live && status === 'seated' && me && me.isHost ? view.seats.filter(s => s.seat !== 1 && s.seat !== me.seat) : [];
    if (!guests.some(s => s.seat === hs.ask)) hs.ask = 0;
    if (!me || !me.isHost) hs.note = '';
    const key = JSON.stringify([guests, hs.ask, hs.note, hs.bad]);
    if (key === hs.key) return;   // foot() runs often: do not rebuild buttons under a finger for nothing
    hs.key = key;
    box.hidden = !guests.length && !hs.note;   // the last answer stays readable after the last guest was removed
    const say = (m, k) => { hs.note = ''; if (!send(m)) { hs.note = 'Not connected. Try again in a moment.'; hs.bad = true; } hs.ask = 0; foot(); };
    box.replaceChildren(...(box.hidden ? [] : [h('div', { class: 'mhead' }, 'Players'),
      ...guests.map(s => {
        const nm = s.name || 'Seat ' + s.seat, away = s.state !== 'connected';
        if (hs.ask === s.seat) return h('div', { class: 'srow ask', 'data-seat': s.seat }, h('span', null, 'Remove ' + nm + '? Their phone is disconnected and their heroes go to you. They can join again as a new player.'),
          btn({ 'data-k': 'rmy' + s.seat, click: () => say({ type: 'remove', seat: s.seat }) }, 'Remove'),
          btn({ 'data-k': 'rmn' + s.seat, click: () => { hs.ask = 0; foot(); } }, 'Keep'));
        return h('div', { class: 'srow', 'data-seat': s.seat }, h('span', null, h('b', null, nm), h('small', null, s.takeover ? 'You play for them' : away ? 'Away' : 'Connected')),
          btn({ 'data-k': 'pf' + s.seat, click: () => say({ type: 'playFor', seat: s.seat, on: !s.takeover }) }, s.takeover ? 'Give Back' : 'Play for Them'),
          btn({ 'data-k': 'rm' + s.seat, click: () => { hs.ask = s.seat; hs.note = ''; foot(); } }, 'Remove'));
      }),
      hs.note ? h('p', { class: hs.bad ? 'why' : 'dim', role: 'status' }, hs.note) : null]));
  }

  // ---------- the host's phone: let people in, and the PC's mouse and driving keys ----------
  const joinCards = () => view && view.you.isHost ? view.joins.map(x => h('div', { class: 'wish', 'data-join': x.id }, h('b', null, (x.name || 'Someone') + ' wants to join'),
    h('div', { class: 'acts' }, btn({ class: 'primary', 'data-k': 'jy' + x.id, click: () => send({ type: 'join', id: x.id, ok: true }) }, 'Accept'), btn({ 'data-k': 'jn' + x.id, click: () => send({ type: 'join', id: x.id, ok: false }) }, 'Refuse')))) : null;
  // One message 20 times a second while anything is touched: how far the finger moved and what is held. Silence lets everything go.
  const pc = { may: false, panel: false, front: true, dx: 0, dy: 0, wheel: 0, keys: new Map(), pads: new Map(), tap: [], timer: 0, sentKeys: '' };
  const mayPc = () => !!view && (view.you.isHost || pc.may);
  function pcSend() {
    const keys = [...new Set(pc.keys.values())].join(' '), dx = Math.round(pc.dx), dy = Math.round(pc.dy), wheel = Math.trunc(pc.wheel);
    if (dx || dy || wheel || keys || pc.tap.length || pc.sentKeys) send({ type: 'pc', dx, dy, wheel, keys, tap: pc.tap.join(' ') });
    pc.dx -= dx; pc.dy -= dy; pc.wheel -= wheel; pc.tap = []; pc.sentKeys = keys;
    if (!keys && !pc.pads.size) { clearInterval(pc.timer); pc.timer = 0; holdActive = false; if (renderLater) setTimeout(render, 0); }
  }
  function pcStart() { holdActive = true; if (!pc.timer) pc.timer = setInterval(pcSend, 50); }
  function pcLetGo() { pc.keys.clear(); pc.pads.clear(); pc.tap = []; if (pc.timer) pcSend(); }
  document.addEventListener('visibilitychange', () => { if (document.hidden) pcLetGo(); });
  window.addEventListener('blur', pcLetGo);
  document.addEventListener('contextmenu', e => { if (!(e.target.closest && e.target.closest('input'))) e.preventDefault(); });   // no picture or word search on a long press
  // On a computer: the real keys drive, and a click on the pad lends the real mouse until Esc.
  const PCKEYS = { KeyW: 'w', KeyA: 'a', KeyS: 's', KeyD: 'd', ArrowUp: 'w', ArrowLeft: 'a', ArrowDown: 's', ArrowRight: 'd', Space: 'space', Enter: 'enter' }, lent = () => !!document.pointerLockElement && shown === 'pc';
  document.addEventListener('keydown', e => {
    const key = PCKEYS[e.code], t = e.target;
    if (shown !== 'pc' || !key || ui.sheet || e.ctrlKey || e.metaKey || e.altKey || (key === 'space' || key === 'enter') && !lent() && t && t.closest && t.closest('button, input')) return;
    e.preventDefault(); e.stopPropagation();
    if (!e.repeat) { pc.keys.set(e.code, key); pc.tap.push(key); pcStart(); }
  }, true);
  document.addEventListener('keyup', e => { pc.keys.delete(e.code); }, true);
  document.addEventListener('mousemove', e => { if (lent()) { pc.dx += e.movementX; pc.dy += e.movementY; pcStart(); } });
  document.addEventListener('mousedown', e => { if (!lent()) return; e.preventDefault(); if (e.button === 0) { pc.keys.set('m0', 'lmb'); pc.tap.push('lmb'); pcStart(); } });
  document.addEventListener('mouseup', e => { pc.keys.delete('m' + e.button); });
  document.addEventListener('wheel', e => { if (lent()) { pc.wheel -= Math.sign(e.deltaY); pcStart(); } }, { passive: true });
  document.addEventListener('pointerlockchange', () => { pcLetGo(); render(); });
  function pcKey(key, text, cls) {
    const b = btn({ class: cls || '', 'data-pc': key, 'data-k': 'pc' + key }, text), up = e => { if (pc.keys.delete(e.pointerId)) b.classList.remove('down'); };
    b.addEventListener('pointerdown', e => { try { b.setPointerCapture(e.pointerId); } catch (x) {} pc.keys.set(e.pointerId, key); pc.tap.push(key); b.classList.add('down'); pcStart(); });
    ['pointerup', 'pointercancel', 'lostpointercapture'].forEach(n => b.addEventListener(n, up));
    b.addEventListener('contextmenu', e => e.preventDefault());
    b.addEventListener('click', e => { if (e.detail === 0) { pc.tap.push(key); pcStart(); } });
    return b;
  }
  const PCART = { item: 'M9 3h6M10 3v5l-4 5v7h12v-7l-4-5V3M6 15h12', skill: 'M4 4l11 11M20 4L9 15M13 17l4-4M11 17l-4-4M16 16l4 4M8 16l-4 4', coach: 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0zM14.5 12a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0zM12 3v6.500M12 14.500V21M4.200 7.500l5.600 3.250M14.200 13.250l5.600 3.250M4.200 16.500l5.600-3.250M14.200 10.750l5.600-3.250', rest: 'M6 8h10v12H6zM16 11h3v6h-3M6 8c0-4 3-4 4-3 2-2 6-1 6 3M9 12v5M13 12v5',
    left: 'M15 4L6 12l9 8', right: 'M9 4l9 8-9 8', back: 'M4 9l8 8 8-8', lmb: 'M12 3a6 6 0 0 1 6 6v6a6 6 0 0 1-12 0V9a6 6 0 0 1 6-6zM12 3v7M6 10h12M9 5v5',
    wheel: 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0zM14.500 12a2.500 2.500 0 1 1-5 0 2.500 2.500 0 0 1 5 0zM12 3v6.500M12 14.500V21M4.200 7.500l5.600 3.250M14.200 13.250l5.600 3.250M4.200 16.500l5.600-3.250M14.200 10.750l5.600-3.250' };
  function pcArt(name) {
    const s = svgEl('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true' });
    s.appendChild(svgEl('path', { d: PCART[name], fill: 'none', stroke: 'currentColor', 'stroke-width': 1.8, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }));
    return s;
  }
  function pcTab() {
    const road = !!view.place && view.place.kind === 'road' && !view.inCombat;
    const real = !!window.matchMedia && matchMedia('(hover: hover) and (pointer: fine)').matches && !!document.documentElement.requestPointerLock;
    const pad = h('div', { class: 'pad' + (lent() ? ' on' : ''), id: 'pad' }, h('span', null, real ? (lent() ? 'Your mouse now moves the game. On a touchpad, tap with one finger to click. Press Esc to get your mouse back.' : 'Click here to use your mouse in the game. W A S D or the arrow keys drive.') : 'Slide to move the mouse. Tap to click. Two fingers scroll.'));
    const glow = e => { const r = pad.getBoundingClientRect(); pad.style.setProperty('--x', e.clientX - r.left + 'px'); pad.style.setProperty('--y', e.clientY - r.top + 'px'); };   // lantern light under the finger
    if (real) pad.addEventListener('click', e => { if (!lent() && e.detail) { try { const p = document.documentElement.requestPointerLock(); if (p && p.catch) p.catch(() => {}); } catch (x) {} } });
    pad.addEventListener('pointerdown', e => { if (real && e.pointerType === 'mouse') return; try { pad.setPointerCapture(e.pointerId); } catch (x) {} pc.pads.set(e.pointerId, { x: e.clientX, y: e.clientY, t: Date.now(), far: pc.pads.size > 0 ? 99 : 0 }); pad.classList.add('on'); glow(e); pcStart(); });
    pad.addEventListener('pointermove', e => {
      const p = pc.pads.get(e.pointerId);
      if (!p) return;
      const dx = e.clientX - p.x, dy = e.clientY - p.y;
      glow(e);
      p.x = e.clientX; p.y = e.clientY; p.far += Math.abs(dx) + Math.abs(dy);
      if (pc.pads.size > 1) { pc.wheel += dy / 50; return; }
      if (p.far > 10) { const fast = 1.6 + Math.min(2.4, (Math.abs(dx) + Math.abs(dy)) / 8); pc.dx += dx * fast; pc.dy += dy * fast; }
    });
    const up = e => { const p = pc.pads.get(e.pointerId); if (p && pc.pads.delete(e.pointerId) && e.type === 'pointerup' && p.far <= 10 && Date.now() - p.t < 450) pc.tap.push('lmb'); if (!pc.pads.size) pad.classList.toggle('on', lent()); };
    ['pointerup', 'pointercancel', 'lostpointercapture'].forEach(n => pad.addEventListener(n, up));   // a lost finger must not hold every button
    return [h('div', { class: 'pcdeck' + (road ? ' road' : '') },
      h('div', { class: 'pchead' }, pcArt(road ? 'wheel' : 'lmb'), h('div', null, h('h1', null, road ? 'Take the reins' : 'PC controls'), h('p', { class: 'dim' }, road ? (map.d && [map.d.region, map.d.distance].filter(Boolean).join(' · ')) || 'On the road' : 'Mouse and keys for the Shared Screen'))),
      pc.front ? null : h('p', { class: 'why', id: 'pcfront' }, 'The game is not in front on the PC. Click its window there once.'), pc.panel ? h('p', { class: 'why', id: 'pcpanel' }, 'The F8 panel is open on the Shared Screen. You can drive, but clicks wait until it is closed.') : null,
      pad,
      h('div', { class: 'pcmouse' }, pcKey('lmb', [pcArt('lmb'), 'Click'])),
      h('div', { class: 'pcnav' }, pcKey('esc', 'Esc'), pcKey('enter', 'Enter'), pcKey('space', 'Space')),
      h('div', { class: 'reins' }, pcKey('a', [pcArt('left'), 'Left']), pcKey('d', [pcArt('right'), 'Right']), pcKey('w', [pcArt('wheel'), 'Drive']), pcKey('s', [pcArt('back'), 'Back'])))];
  }
