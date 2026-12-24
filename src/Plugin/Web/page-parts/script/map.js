  // ---------- the map: one bounded canvas, kept across redraws ----------
  // The gate is at the bottom and the end of the region at the top, as on the game's own map. Positions are the game's map units.
  const ROADS = { safe: 'Safe', rough_patch: 'Rough', hazard: 'Hazard', combat: 'Fight', gang_combat: 'Big fight', oblivion_tear: 'Oblivion', unknown: 'Unscouted' };
  const PAD_X = 44, PAD_Y = 58;
  const map = { d: null, pos: null, k: 0, x: 0, y: 0, follow: true, sel: null, box: null, world: null, coach: null, find: null, pts: new Map(), moved: false, pinch: 0 };
  function onMap(msg) {
    const nodes = arr(msg.nodes).slice(0, 80).map(o => obj(o)).map(o => ({ id: str(o.id, 30), row: int(o.row, 0), x: int(o.x, 0) / 10, y: int(o.y, 0) / 10, state: str(o.state, 20),
      kind: str(o.kind, 40), name: str(o.name, 60), icon: iconUrl(o.icon), option: o.option == null ? null : str(o.option, 20),
      desc: str(o.desc, 240), candles: o.candles == null ? null : str(o.candles, 6), loathing: o.loathing === true, contract: o.contract === true })).filter(n => n.id);
    if (!nodes.length) { dbg('map without stops ignored'); return; }
    const by = {}; nodes.forEach(n => { by[n.id] = n; });
    const fresh = !map.d || map.d.nodes[0].id !== nodes[0].id || map.d.region !== str(msg.region, 60);
    const xs = nodes.map(n => n.x), ys = nodes.map(n => n.y);
    map.d = { region: str(msg.region, 60), distance: str(msg.distance, 80), goals: arr(msg.goals).slice(0, 6).map(g => str(g, 160)), nodes, by,
      roads: arr(msg.roads).slice(0, 200).map(o => obj(o)).map(o => ({ a: by[str(o.from, 30)], b: by[str(o.to, 30)], kind: ROADS[o.kind] ? o.kind : 'unknown', name: str(o.name, 60), taken: o.taken === true, icon: iconUrl(o.icon) })).filter(r => r.a && r.b),
      x0: Math.min(...xs), x1: Math.max(...xs), y0: Math.min(...ys), y1: Math.max(...ys) };
    if (fresh) { map.k = 0; map.follow = true; map.sel = null; map.pos = null; }
    if (shown === 'map') render();
  }
  function onPos(msg) {
    map.pos = { x: int(msg.x, 0) / 10, y: int(msg.y, 0) / 10 };
    if (shown === 'map' && map.d) { if (map.follow) toCoach(); placeMap(true); }
  }
  // Sideways the region always fills the box, however far out it is zoomed, so stops in a row stay apart.
  const kx = () => Math.max(map.k, mapLimits().wide);
  const mapW = () => (map.d.x1 - map.d.x0) * kx() + 2 * PAD_X, mapH = () => (map.d.y1 - map.d.y0) * map.k + 2 * PAD_Y;
  const px = x => (x - map.d.x0) * kx() + PAD_X, py = y => (map.d.y1 - y) * map.k + PAD_Y;
  function mapLimits() {
    const w = map.box.clientWidth, t = map.box.clientHeight, d = map.d, dx = Math.max(1, d.x1 - d.x0), dy = Math.max(1, d.y1 - d.y0);
    const wide = Math.max(.1, Math.min(1.8, (w - 2 * PAD_X) / dx)), whole = Math.max(.1, (t - 2 * PAD_Y) / dy);
    return { wide, min: Math.min(whole, 1.3), start: 1.3, max: 2.4 };
  }
  // Never past the first or last stop; a side that is smaller than the box is centred.
  function clampMap() {
    const w = map.box.clientWidth, t = map.box.clientHeight, W = mapW(), H = mapH();
    map.x = W <= w ? (w - W) / 2 : Math.min(0, Math.max(w - W, map.x));
    map.y = H <= t ? (t - H) / 2 : Math.min(0, Math.max(t - H, map.y));
  }
  // A position far off the map (a stop the minimap cannot place, such as a town) would hide the coach: the current stop is used instead.
  const withinMap = p => { const d = map.d, mx = Math.max(50, (d.x1 - d.x0) / 4), my = Math.max(50, (d.y1 - d.y0) / 4); return p.x >= d.x0 - mx && p.x <= d.x1 + mx && p.y >= d.y0 - my && p.y <= d.y1 + my; };
  function coachAt() { return (map.pos && withinMap(map.pos) ? map.pos : null) || map.d.nodes.find(n => n.state === 'current') || map.d.nodes[0]; }
  function centreOn(p, low) { map.x = map.box.clientWidth / 2 - px(p.x); map.y = map.box.clientHeight * (low ? .68 : .5) - py(p.y); }
  function toCoach() { centreOn(coachAt(), true); }
  function placeMap(glide) {
    clampMap();
    const on = glide && !reducedMotion() ? 'transform .3s linear' : 'none', c = coachAt();
    map.world.style.transition = map.follow ? on : 'none';
    map.world.style.transform = 'translate(' + map.x.toFixed(1) + 'px,' + map.y.toFixed(1) + 'px)';
    map.coach.style.transition = on;
    map.coach.style.transform = 'translate(' + px(c.x).toFixed(1) + 'px,' + py(c.y).toFixed(1) + 'px)';
    map.find.hidden = map.follow;
  }
  function zoomMap(f, cx, cy) {
    const l = mapLimits(), k = Math.min(l.max, Math.max(l.min, map.k * f)), g = k / map.k, gx = Math.max(k, l.wide) / kx();
    if (Math.abs(g - 1) < .001) return;
    map.x = cx - ((cx - map.x - PAD_X) * gx + PAD_X);
    map.y = cy - ((cy - map.y - PAD_Y) * g + PAD_Y);
    map.k = k;
    if (map.follow) toCoach();
    drawWorld();
    placeMap(false);
  }
  const voteNo = n => { const d = ui.dec && ui.dec.d; return d && d.state === 'open' && n.option !== null ? d.options.findIndex(o => o.id === n.option) + 1 : 0; };
  const stopName = n => n.kind === 'unknown' ? 'Unscouted stop' : n.name || 'A stop';
  function drawWorld() {
    const d = map.d, svg = svgEl('svg', { width: mapW(), height: mapH(), 'aria-hidden': 'true' });
    d.roads.slice().sort((a, b) => a.taken - b.taken).forEach(r => {
      const at = { x1: px(r.a.x), y1: py(r.a.y), x2: px(r.b.x), y2: py(r.b.y) };
      if (r.taken) svg.appendChild(svgEl('line', Object.assign({ class: 'took' }, at)));
      svg.appendChild(svgEl('line', Object.assign({ class: 'road r-' + r.kind + (r.a.state === 'unreachable' || r.b.state === 'unreachable' ? ' off' : '') }, at)));
    });
    const last = d.nodes[d.nodes.length - 1].row;
    map.world.style.setProperty('--z', Math.min(1, Math.max(.75, (d.y1 - d.y0) * map.k / Math.max(1, last) / 56)).toFixed(2));   // smaller stops when rows are close, never under 36 px across
    map.world.style.width = mapW() + 'px'; map.world.style.height = mapH() + 'px';
    const signs = d.roads.filter(r => r.icon).map(r => {
      const s = icon('rd' + r.a.id + r.b.id, r.icon, 'rdi' + (r.a.state === 'unreachable' || r.b.state === 'unreachable' ? ' off' : ''), '');
      s.style.left = (px(r.a.x) + px(r.b.x)) / 2 + 'px'; s.style.top = (py(r.a.y) + py(r.b.y)) / 2 + 'px';
      return s;
    });
    map.world.replaceChildren(svg, ...signs, ...d.nodes.map(n => {
      const v = voteNo(n), hidden = n.kind === 'unknown';
      const b = btn({ class: 'stop st-' + n.state + (n.id === map.sel ? ' sel' : '') + (v ? ' vote' : ''), 'data-stop': n.id, 'data-k': 'stop' + n.id,
        'aria-label': stopName(n) + (n.state === 'current' ? ', you are here' : n.state === 'visited' ? ', visited' : n.state === 'unreachable' ? ', out of reach' : '') + (v ? ', choice ' + v + ' in the vote' : ''),
        click: () => { map.sel = map.sel === n.id ? null : n.id; render(); } },
        icon('map' + n.id, n.icon, 'stopic', hidden ? '?' : (n.name || '•').charAt(0)), v ? h('b', { class: 'vno' }, v) : null,
        n.candles !== null || n.loathing || n.contract ? h('span', { class: 'mmarks', 'aria-hidden': 'true' }, n.candles !== null ? h('i', { class: 'cnd' }, glyph('candle'), n.candles) : null, n.loathing ? h('i', { class: 'lth' }, glyph('loathing')) : null, n.contract ? h('i', { class: 'ctr' }, glyph('contract')) : null) : null);
      b.style.left = px(n.x) + 'px'; b.style.top = py(n.y) + 'px';
      return b;
    }), ...[['Start', 0, 34], ['End of the region', last, -46]].map(q => {
      const n = d.nodes.find(z => z.row === q[1]), s = h('span', { class: 'mend', 'aria-hidden': 'true' }, q[0]);
      if (!n) return null;   // a map with no stop in that row: no label, the map itself still shows
      s.style.left = mapW() / 2 + 'px'; s.style.top = py(n.y) + q[2] + 'px';
      return s;
    }).filter(Boolean), map.coach);
  }
  function makeMap() {
    const s = svgEl('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true' });
    s.appendChild(svgEl('path', { d: 'M2 5h14v1.5h-1V14H3V6.500H2zM15 10h6v1.500h-1.500V14H15z', fill: '#1c0f03' }));      // cabin with a roof, driver's bench in front
    s.appendChild(svgEl('path', { d: 'M5 8h3v3H5zM10 8h3v3h-3z', fill: '#f39a45' }));
    [[6, 4], [18, 3]].forEach(w => s.appendChild(svgEl('circle', { cx: w[0], cy: 20 - w[1], r: w[1], fill: '#f39a45', stroke: '#1c0f03', 'stroke-width': 1.6 })));
    map.coach = h('div', { class: 'coach', id: 'coach', 'aria-hidden': 'true' }, s);
    map.world = h('div', { class: 'world' });
    map.box = h('div', { id: 'map', role: 'group', 'aria-label': 'Map of the region. Drag to look around.' }, map.world);
    map.find = btn({ id: 'findcoach', 'data-k': 'findcoach', click: () => { map.follow = true; toCoach(); placeMap(true); } }, 'Find the coach');
    const box = map.box, spot = e => { const r = box.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; };
    box.addEventListener('pointerdown', e => { if (e.button) return; if (!map.pts.size) map.moved = false; map.pts.set(e.pointerId, spot(e)); map.pinch = 0; });
    box.addEventListener('pointermove', e => {
      const was = map.pts.get(e.pointerId), now = spot(e);
      if (!was) return;
      if (!map.moved && Math.hypot(now.x - was.x, now.y - was.y) < 7) return;      // still a tap
      if (!map.moved) { map.moved = true; map.follow = false; }
      try { box.setPointerCapture(e.pointerId); } catch (x) {}
      map.pts.set(e.pointerId, now);
      if (map.pts.size === 2) {
        const [a, b] = [...map.pts.values()], gap = Math.hypot(a.x - b.x, a.y - b.y);
        if (map.pinch) zoomMap(gap / map.pinch, (a.x + b.x) / 2, (a.y + b.y) / 2);
        map.pinch = Math.max(1, gap);
      } else { map.x += now.x - was.x; map.y += now.y - was.y; placeMap(false); }
    });
    const up = e => { if (!map.pts.delete(e.pointerId)) return; map.pinch = 0; if (map.pts.size) return; setTimeout(() => { if (!map.pts.size) map.moved = false; }, 50); if (renderLater) setTimeout(render, 0); };
    // Listen on the window too: a finger that never moved is not captured and may be lifted outside the box.
    ['pointerup', 'pointercancel'].forEach(n => window.addEventListener(n, up));
    box.addEventListener('click', e => { if (map.moved) { e.stopPropagation(); e.preventDefault(); map.moved = false; } }, true);
    box.addEventListener('wheel', e => {
      e.preventDefault();
      const p = spot(e);
      if (e.ctrlKey) { zoomMap(Math.exp(-e.deltaY / 250), p.x, p.y); return; }
      map.follow = false; map.x -= e.deltaX; map.y -= e.deltaY; placeMap(false);
    }, { passive: false });
    box.addEventListener('focusin', e => {
      box.scrollTop = box.scrollLeft = 0;      // the browser scrolls to a focused stop by itself; move the map instead
      const n = map.d && e.target.matches(':focus-visible') && map.d.by[e.target.getAttribute('data-stop')];
      if (n) { map.follow = false; centreOn(n); placeMap(false); }
    });
    window.addEventListener('resize', () => { if (shown === 'map' && map.d) showMap(); });   // the address bar sliding away is a resize too: nothing jumps
  }
  // After the box is on the page (it needs its size).
  function showMap() {
    if (!map.d || !map.box || !map.box.clientWidth) return;
    // A new width (the phone was turned) starts over at the coach; a new height only keeps what is shown inside the box.
    const w = map.box.clientWidth, l = mapLimits();
    if (map.wide && map.wide !== w) map.k = 0;
    map.wide = w;
    if (!map.k) { map.k = l.start; map.follow = true; }
    else map.k = Math.min(l.max, Math.max(l.min, map.k));
    if (map.follow) toCoach();
    drawWorld();
    placeMap(false);
  }
  function mapTab() {
    const d = map.d;
    if (!d) return [h('h1', null, 'Map'), h('p', { class: 'dim' }, 'The map appears once the party is on the road.')];
    if (!map.box) makeMap();
    const n = map.sel && d.by[map.sel], v = n ? voteNo(n) : 0;
    const ways = n ? d.roads.filter(r => r.b === n && r.a.state !== 'unreachable').map(r => r.kind === 'unknown' ? 'Unscouted road' : r.name || ROADS[r.kind]) : [];
    const kinds = Object.keys(ROADS).filter(k => d.roads.some(r => r.kind === k));
    const zoom = f => () => zoomMap(f, map.box.clientWidth / 2, map.box.clientHeight / 2);
    return [
      h('div', { class: 'mhead' }, h('h1', null, d.region || 'Map'), h('p', { class: 'dim' }, d.distance),
        h('div', { class: 'mzoom' }, btn({ 'aria-label': 'Zoom out', 'data-k': 'zout', click: zoom(1 / 1.35) }, '−'), btn({ 'aria-label': 'Zoom in', 'data-k': 'zin', click: zoom(1.35) }, '+'))),
      mayPc() ? btn({ class: 'wide', id: 'todrive', 'data-k': 'todrive', click: () => setTab('pc') }, 'Drive the coach') : null,
      h('div', { class: 'mapwrap' }, map.box, map.find),
      n ? h('div', { class: 'plate calm', id: 'stopinfo', role: 'status' }, h('b', null, stopName(n)),
        h('span', { class: 'dim' }, n.state === 'current' ? 'You are here' : n.state === 'visited' ? 'Already visited' : n.state === 'unreachable' ? 'Out of reach now' : 'Roads here: ' + ([...new Set(ways)].join(', ') || 'unknown road')),
        n.desc ? h('span', null, n.desc) : null,
        n.candles !== null ? h('span', null, 'Candles of Hope' + (n.candles ? ': ' + n.candles : '')) : null, n.loathing ? h('span', null, 'Loathing') : null, n.contract ? h('span', null, 'Contract target') : null,
        v ? btn({ class: 'primary', 'data-k': 'tovote', click: () => setTab('battle') }, 'Choice ' + v + ' · go to the vote') : null) : null,
      h('ul', { class: 'mkey', 'aria-label': 'Roads' }, kinds.map(k => h('li', null, h('i', { class: 'k-' + k }), ROADS[k]))),
      d.goals.length ? h('ul', { class: 'plines' }, d.goals.map(g => h('li', null, g))) : null
    ];
  }

  function build() {
    if (mode === 'none' && (ROOM_PAGE || HOME_PAGE || tc.busy || typedFirst)) return ['code', codeScreen()];
    if (mode === 'none') return ['nocode', msgScreen(badLink ? 'This link is incomplete' : 'No access code', 'Open the full link from the host (or scan the code on their screen).')];
    if (ui.naming || !name && !asHost && !hostClaim) return ['name', nameScreen()];
    if (stopped) return [stopped.kind, msgScreen(stopped.title, stopped.text, { btn: stopped.btn, click: connectAgain })];
    if (!live && gameFull) return ['full', msgScreen('The game is full right now.', 'Try again in a moment.', { btn: 'Try again', click: connectAgain })];
    // Watching: a short drop leaves the picture and its full screen alone (taking the box out of the page would end both).
    if (!live && everLive && WATCH && watchRoot && watchRoot.isConnected && (tvLives() || attempt < 5)) return ['watch', watchScreen()];
    if (!live) { const note = netNote(), lost = note === LAN_LOST; return [everLive ? 'reconnecting' : 'connecting', msgScreen(attempt >= 5 || lost || note === LNA_BLOCKED ? 'Can\'t reach the game' : everLive ? 'Reconnecting…' : 'Connecting…', lost ? LAN_ASK : note, { spin: true, bad: lost ? 'lanLost' : note === LNA_BLOCKED })]; }
    if (status === 'pending' && asHost) return ['pending', msgScreen('Confirm on the PC', 'Press \u201CYes, That\u2019s Me\u201D at the top of the F8 panel. This phone then becomes your controller.', { spin: true })];
    if (status === 'pending') return ['pending', msgScreen(WATCH ? 'Waiting for the host to let ' + (serverName || name) + ' watch…' : 'Waiting for the host to let ' + (serverName || name) + ' in…', claimStale ? welcomeNote : '', { spin: true })];
    if (WATCH) return status === 'watch' ? ['watch', watchScreen()] : ['waiting', msgScreen('You are in', 'Waiting for the host…', { spin: true })];
    if (status !== 'seated' || !view) return ['waiting', msgScreen('You are in', 'Waiting for the game…', { spin: true })];
    if (ui.tab === 'pc' && mayPc()) return ['pc', pcTab()];
    if (ui.tab === 'map') return ['map', mapTab()];
    if (ui.tab === 'heroes') return ['heroes', heroesTab()];
    if (ui.tab === 'bag') return ['bag', bagTab()];
    if (blockCard()) return ['screen', screenScreen()];
    if (ui.dec) return ['decision', decisionScreen()];
    if (loot.d) return ['loot', lootScreen()];
    if (camp.d && !view.inCombat && camp.d.screen === 'heroSelect') return ['choose', heroSelectScreen()];
    if (inn.d && !view.inCombat && inn.d.place !== 'inn') return ['shop', innScreen()];
    if (inn.d && !view.inCombat && ROOM[inn.at]) return ['innroom', innScreen()];
    if (camp.d && !view.inCombat && camp.d.screen === 'altar') return ['altar', altarScreen()];
    if (!view.inCombat || view.turn.phase === 'idle') return view.place ? ['place', placeScreen()] : ['lobby', lobby()];
    return myTurn() ? ['turn', turnScreen()] : ['wait', waitScreen()];
  }

  function foot() {
    const s = stopped ? 'down' : live ? 'live' : (attempt >= 4 ? 'down' : 'wait');
    el.dot.setAttribute('data-s', s);
    el.conn.textContent = stopped ? 'Closed' : live ? 'Live' + (rtt !== null ? ' ' + rtt + ' ms' : '') : mode !== 'none' && name ? 'Offline' : 'Not connected';
    const n = (view && view.you.name) || serverName || name, st = (view && view.you.seat) || seat;
    el.who.textContent = n || (st ? 'Seat ' + st : '');
    el.who.title = st ? 'Seat ' + st : '';
    $('ping').textContent = live ? 'Connected' + (rtt !== null ? ', ' + rtt + ' ms' : '') : 'Not connected';
    $('fullBtn').hidden = !canFull || !!document.fullscreenElement;
    $('panelBtn').hidden = !live || status !== 'seated' || !view || !view.you.isHost;   // the host's panel: only for the host's own phone
    crewFoot();
    $('reactBtn').hidden = !live || status !== 'seated' || !view;
    legendFoot();
    thanksFoot();
    tvFoot();
    el.rename.hidden = !name || mode === 'none' || shown === 'name';
    appFoot();
  }

  // The phone follows the game: whenever the situation changes, the tab that matters now opens by itself.
  // A fight, my turn or a decision takes over at once, from any tab. Softer changes (the road, the host opening the
  // character sheet, bag, shop or map) wait until Heroes or Bag has not been touched for a few seconds.
  // Between changes a tab the player opened stays open. At the Inn everyone walks around on their own, and the game keeps
  // its bag open there: the host's screens are not followed.
  const IDLE_MS = 5000;
  let lastPlace = '', followKey = null, followTab = null, followTimer = 0, touchedAt = 0;
  ['pointerdown', 'keydown', 'wheel', 'click'].forEach(n => document.addEventListener(n, () => { touchedAt = Date.now(); }, true));
  function situation() {
    const p = view.place ? view.place.kind : '', sc = blockCard();
    if (sc) return ['screen ' + sc.key, 'battle', true];
    if (ui.dec) return ['decision ' + ui.dec.id, 'battle', true];
    if (loot.d) return ['loot', 'battle', true];
    if (inn.d && inn.d.roll && !view.inCombat) return ['inn roll', 'battle', true];   // the Roll card is on the battle tab
    if (view.inCombat) return myTurn() ? ['turn ' + view.turn.v, 'battle', true] : ['fight' + (autoFocus ? ' ' + view.turn.actor : ''), 'battle', !/^(fight|turn) /.test(followKey || '')];   // Auto-Focus: every new turn, softly
    if (camp.d && camp.d.screen) return ['camp ' + camp.d.screen, 'battle', true];
    if (inn.d && inn.d.place !== 'inn') return ['shop', 'battle', true];
    if (view.hostScreen === 'drive') return ['host drive' + (mayPc() ? '' : ' no'), mayPc() ? 'pc' : 'battle', false];   // the main menu
    if (view.hostScreen && p !== 'inn') return ['host ' + view.hostScreen, view.hostScreen, false];
    // Whoever may drive gets the reins. After a fight on the road the coach is still parked at that stop ('node' until
    // it moves on), and only driving leaves it, so a stop with nothing to decide hands out the reins too.
    const drive = (p === 'road' || p === 'node') && mayPc();
    return ['place ' + p + (drive ? ' drive' : ''), drive ? 'pc' : p === 'road' ? 'map' : 'battle', false];
  }
  function autoTab() {
    if (!view || status !== 'seated' || !live) return;
    let [key, tab, now] = situation();
    // Arriving at the Inn or a hospital takes over even from Drive: once per visit, so the mouse can still be used there.
    if (/^(place |host drive)/.test(key) && key !== lastPlace) { if (lastPlace && /^place (inn|hospital)$/.test(key)) now = true; lastPlace = key; }
    if (key !== followKey) {
      const first = followKey === null, quiet = /^fight/.test(key) && /^turn /.test(followKey || '');   // my turn just ended: nothing new to see
      followKey = key;
      followTab = quiet || (first && tab === 'battle') ? null : tab;                                // after a reload keep the tab that was open
      if (now && followTab) touchedAt = 0;
    }
    if (ui.tab === 'pc' && mayPc() && !now) followTab = null;   // in use as the mouse
    if (!followTab) return;
    const wait = ui.tab === 'heroes' || ui.tab === 'bag' || ui.tab === 'map' && view.inCombat ? touchedAt + IDLE_MS - Date.now() : 0;
    clearTimeout(followTimer);
    if (ui.sheet && !now) return;   // someone is reading: closeSheet comes back to this
    if (ui.mpend || wait > 0) { followTimer = setTimeout(render, Math.max(300, wait)); return; }
    if (ui.tab !== followTab) { ui.tab = followTab; ui.swap = null; ui.sheet = null; try { window.scrollTo(0, 0); } catch (e) {} }
    followTab = null;
  }

  // Returns false if drawing failed (the caller may fall back to the last good view).
  function render(force) {
    if (shown === 'name' && ui.naming && !force && el.screen.firstChild) { foot(); return true; }   // do not wipe what is being typed
    if (map.pts.size && shown === 'map' && !force) { renderLater = true; return true; }   // a finger is on the map
    if (holdActive && !force) { renderLater = true; return true; }   // a button is being held: do not pull it from under the finger
    renderLater = false;
    autoTab();
    bagRoom();
    leftCards();
    let kind, node;
    renders++;
    try { [kind, node] = build(); } catch (e) { dbg('error drawing the screen: ' + e.message); return false; }
    const a = document.activeElement, fk = a && a.getAttribute ? a.getAttribute('data-k') : null;
    const game = GAME_SCREENS.indexOf(kind) >= 0;
    // The watch page keeps its one root (with the playing video) in place: moving a playing video can make it stutter.
    if (!(kind === 'watch' && el.screen.childNodes.length === 1 && el.screen.firstChild === node))
      el.screen.replaceChildren(...[].concat(game ? joinCards() : null, game ? askCards() : null, game ? dropCards() : null, game ? deathCards() : null, node).flat(4).filter(Boolean));
    el.screen.setAttribute('data-screen', kind);
    document.body.classList.toggle('title', el.screen.contains(logo));
    document.body.classList.toggle('fight', kind === 'turn' || kind === 'wait');
    if (infoBox.isConnected) infoBox.scrollTop = infoTop;
    if (kind !== shown && el.screen.animate && !reducedMotion()) el.screen.animate([{ opacity: .35 }, { opacity: 1 }], 160);
    if (kind === 'name' && shown !== 'name') { const i = $('name'); try { i.focus(); i.select(); } catch (e) {} }
    shown = kind;
    if (kind === 'pc') rotateHint('pc');
    if (kind === 'map') showMap(); else map.pts.clear();
    drawSheet(kind);
    chrome(kind);
    drawMarks();
    extrasHints();
    tellRoom();
    showPick();
    if (fk) {
      const n = [...document.querySelectorAll('[data-k]')].find(x => x.getAttribute('data-k') === fk);
      if (n && !n.disabled) n.focus({ preventScroll: true });   // a redraw never moves what is being read
    }
    if (kind === 'decision' && ui.dec && ui.dec.focused !== ui.dec.id) {      // a ready check: Space or Enter should work at once
      ui.dec.focused = ui.dec.id;
      const b = $('ready');
      try { if (b && !b.disabled && (!document.activeElement || document.activeElement === document.body)) b.focus({ preventScroll: true }); } catch (e) {}
    }
    foot();
    syncWake();
    return true;
  }
