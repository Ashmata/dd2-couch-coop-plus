  // ---------- keyboard ----------
  document.addEventListener('keydown', e => {
    if (e.ctrlKey || e.metaKey || e.altKey || e.repeat) return;
    const tg = e.target;
    if (tg && /^(INPUT|TEXTAREA|SELECT)$/.test(tg.tagName || '')) return;
    const k = (e.key || '').toLowerCase();
    if (ui.sheet) { if (k === 'escape') { closeSheet(); e.preventDefault(); } return; }
    if (GAME_SCREENS.indexOf(shown) >= 0 && !e.shiftKey) {
      const tab = { b: 'battle', m: 'map', h: 'heroes', g: 'bag' }[k];
      if (tab) { setTab(tab); e.preventDefault(); return; }
      if (k === 'r' && !(shown === 'turn' && ui.skill != null)) { showBonds(); e.preventDefault(); return; }   // with a skill picked, R is an ally's rank
      if (k === 'i') {
        const a = document.activeElement, row = a && a.closest ? a.closest('.rowi') : null, b = row && row.querySelector('.info');
        if (b && !b.disabled) { b.click(); e.preventDefault(); }
        return;
      }
      if (k === 'escape' && closeCards()) { render(); e.preventDefault(); return; }
      if (k === 'escape' && ui.swap) { ui.swap = null; render(); e.preventDefault(); return; }
    }
    const c = /^(?:Digit|Numpad)([1-9])$/.exec(e.code || '');
    const digit = c ? +c[1] : (/^[1-9]$/.test(e.key || '') ? +e.key : 0);
    if (shown === 'decision') {
      const d = ui.dec && ui.dec.d;
      if (d && d.shape !== 'ready' && d.state === 'open' && digit && !e.shiftKey && d.options[digit - 1]) { const o = d.options[digit - 1].id; if (ui.dec.peek === o) pick(o); else lookOption(o); e.preventDefault(); }
      return;
    }
    if (shown !== 'turn' || !myTurn() || locked()) return;
    const t = view.turn;
    const sk = ui.skill != null ? t.skills.find(s => s.id === ui.skill) : null;
    let used = true;
    if (!sk) {
      if (digit && !e.shiftKey && t.skills[digit - 1] && t.skills[digit - 1].targets.length) pickSkill(t.skills[digit - 1].id);
      else if (k === 'p' && t.canPass) passTap(true);
      else used = false;
    } else if (k === 'escape' || k === 'backspace') changeSkill();
    else {
      let rank = 0, hero = false;
      if (digit && digit <= 4) { rank = digit; hero = e.shiftKey; }
      else if (k.length === 1 && 'qwer'.indexOf(k) >= 0) { rank = 'qwer'.indexOf(k) + 1; hero = true; }
      const u = rank ? (hero ? view.heroes : view.enemies).find(x => x.rank === rank && sk.targets.indexOf(x.id) >= 0) : null;
      if (u) { if (ui.aim === u.id) act('skill', sk.id, u.id); else lookTarget(u.id); }
      else used = false;
    }
    if (used) e.preventDefault();
  });

  el.rename.addEventListener('click', () => { ui.naming = true; render(true); });
  el.tabs.addEventListener('click', e => { const b = e.target.closest ? e.target.closest('button[data-tab]') : null; if (b) setTab(b.getAttribute('data-tab')); });
  el.turnbar.addEventListener('click', () => setTab('battle'));
  // The log and the debug list roll up out of the footer; one at a time.
  function roll(panel, button) {
    const open = $(panel).hidden;
    [['noticePanel', 'logbar'], ['debugPanel', 'debugBtn'], ['menu', 'menuBtn'], ['reactPanel', 'reactBtn']].forEach(q => {
      const on = open && q[0] === panel;
      $(q[0]).hidden = !on;
      $(q[1]).setAttribute('aria-expanded', on ? 'true' : 'false');
    });
  }
  $('panelBtn').addEventListener('click', () => send({ type: 'panel' }));
  $('logbar').addEventListener('click', () => roll('noticePanel'));
  const showFocus = () => $('focusBtn').setAttribute('aria-checked', autoFocus ? 'true' : 'false');
  showFocus();
  $('focusBtn').addEventListener('click', () => { autoFocus = !autoFocus; store(K_FOCUS, autoFocus ? '1' : '0'); showFocus(); followTurn(); render(); });
  $('debugBtn').addEventListener('click', () => roll('debugPanel'));
  $('menuBtn').addEventListener('click', () => roll($('debugPanel').hidden ? 'menu' : 'debugPanel'));   // with the debug list open it closes that
  ['panelBtn', 'fullBtn', 'rename'].forEach(n => $(n).addEventListener('click', () => { if (!$('menu').hidden) roll('menu'); }));
  // A tap outside the footer closes whatever rolled up out of it: Settings, the log, quick reactions, the debug list.
  document.addEventListener('pointerdown', e => { if (e.target.closest && e.target.closest('#dock')) return; const p = ['menu', 'noticePanel', 'reactPanel', 'debugPanel'].find(x => !$(x).hidden); if (p) roll(p); }, true);
  el.decbar.addEventListener('click', () => setTab('battle'));

  if (mode === 'v3') {
    $('lockText').textContent = 'Private link';
    $('lock').title = 'Private link' + (location.protocol === 'https:' ? ', secure page' : '');
    $('lock').hidden = false;
  }
  dbg('page opened: ' + (mode === 'v3' ? 'private link (v3, sealed)' : mode === 'legacy' ? 'legacy link (not sealed)' : 'no link') +
    ', secure context: ' + (window.isSecureContext === true ? 'yes' : 'no'));
  render(true);
  if (typedFirst) joinByCode(typedFirst); else connect();
})();
