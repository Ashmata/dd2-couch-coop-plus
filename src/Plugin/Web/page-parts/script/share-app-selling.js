  // ---------- screen share: watch the host's game (docs/screen-share.md) ----------
  // One viewer for both ways in: a player's Watch button (a small box in a corner, or big over the page; it floats, so
  // the fight screen never moves) and the watch link (#k=...&w=1), whose whole page is the picture plus the code to
  // join as a player. The host's share page sends the picture straight to this browser (WebRTC); the host only passes
  // the set-up messages, sealed. Sound needs a tap on phones: the Watch tap itself, or "Tap for sound".
  const K_TV = 'dd2ss.watch', TV_LIMIT = 20000;
  const TV_BLOCKED = 'Your network blocks direct video; use Discord or a call for now.';
  const TV_CORNERS = ['br', 'bl', 'tl', 'tr'];   // the corner button goes round them in this order
  const tv = (() => {
    // corner: where the small box sits (tl, tr, bl, br), dragged there or moved with its corner button, remembered.
    // stats: the readout for bug reports. Off on every visit, never remembered (it stayed on for good after one press).
    const d = { vol: 1, muted: false, corner: 'br', stats: false };
    try {
      const s = JSON.parse(store(K_TV) || '{}'); if (typeof s.vol === 'number') d.vol = Math.max(0, Math.min(1, s.vol)); d.muted = s.muted === true;
      d.corner = TV_CORNERS.includes(s.corner) ? s.corner : s.left === true ? 'bl' : 'br';   // older pages kept only left/right
    } catch (e) {}
    return Object.assign(d, { share: { on: false, audio: false, app: false, watching: 0 }, want: WATCH, held: false, asked: false, endTimer: 0, big: false, w: 0, pc: null, say: '', bad: false,
      needTap: false, timer: 0, playing: false, qr: null });
  })();
  const tvVideo = h('video', { playsinline: true, autoplay: true, 'aria-label': 'The host\'s game' });
  tvVideo.setAttribute('webkit-playsinline', '');
  const tvSay = h('p', { class: 'say', role: 'status', 'aria-live': 'polite' });
  const tvAgain = btn({ class: 'primary tap', id: 'tvAgain', hidden: true, click: () => { tv.held = false; tvAsk(); tvApply(); } }, 'Watch again');
  const tvTap = btn({ class: 'primary tap', id: 'tvTap', hidden: true, click: () => { if (!tv.playing && tv.muted) { tv.needTap = false; tvApply(); tvPlay(); } else tvSound(); } }, 'Tap for sound');   // a viewer who muted keeps it
  const tvMute = btn({ id: 'tvMute', class: 'tvwide', 'aria-pressed': 'false', click: () => { tv.muted = !tv.muted; tvApply(); tvKeep(); if (!tv.muted) tvSound(); } }, 'Mute');
  const tvVol = h('input', { type: 'range', id: 'tvVol', class: 'tvwide', min: 0, max: 100, step: 5, 'aria-label': 'Volume', title: 'Volume' });
  tvVol.addEventListener('input', () => { tv.vol = (+tvVol.value || 0) / 100; if (tv.vol > 0) tv.muted = false; tvApply(); tvKeep(); });
  const tvSize = btn({ id: 'tvSize', click: () => { tv.big = !tv.big; tvDraw(); } }, 'Bigger');
  const tvSide = btn({ id: 'tvSide', 'aria-label': 'Move to the next corner', click: () => { tv.corner = TV_CORNERS[(TV_CORNERS.indexOf(tv.corner) + 1) % 4]; tvKeep(); tvDraw(); } }, '⤡');
  const tvFull = btn({ id: 'tvFull', class: 'tvwide', click: () => tvFullscreen() }, 'Full screen');
  // Picture-in-picture where the browser has it (Chrome and Edge on Android and PCs, Safari): the game floats over other apps.
  const tvPipOk = !!(document.pictureInPictureEnabled && tvVideo.requestPictureInPicture) ||
    !!(tvVideo.webkitSupportsPresentationMode && tvVideo.webkitSupportsPresentationMode('picture-in-picture'));
  const tvPip = tvPipOk ? btn({ id: 'tvPip', class: 'tvwide', click: () => tvPictureInPicture() }, 'Pop out') : null;
  const tvStopBtn = btn({ id: 'tvStop', click: () => tvStop() }, 'Stop');
  // Watch page only: a small line with what really arrives (resolution, frame rate, bitrate), on and off, off on every visit.
  // The readout is plain lines (what arrives, loss/jitter/delay, the browser), refreshed every 10 s with "updated N s ago",
  // and a Copy button puts the same text on the clipboard for a bug report. Nothing in it names an address or a key.
  const tvStatsText = h('span', { id: 'tvStatsText' });
  const tvStatsAge = h('span', { id: 'tvStatsAge', class: 'age' });
  const tvStatsCopy = btn({ id: 'tvStatsCopy', click: () => tvStatsCopyNow() }, 'Copy');
  const tvStatsLine = h('p', { class: 'stats', id: 'tvStats', 'aria-live': 'off' }, tvStatsText, tvStatsAge, tvStatsCopy);
  const tvStatsBtn = WATCH ? btn({ id: 'tvStatsBtn', 'aria-pressed': tv.stats ? 'true' : 'false', click: () => {
    tv.stats = !tv.stats; tvKeep(); tvStatsBtn.setAttribute('aria-pressed', tv.stats ? 'true' : 'false'); tvStatsLine.hidden = !tv.stats; tvStatsStart(); } }, 'Stats') : null;
  tvStatsLine.hidden = !tv.stats;
  // The buttons. Under the small box they are a plain row. On the watch page and in the big view they lie over the
  // bottom edge of the picture and fade out when nothing is touched (tvWake below), as in any video player.
  const tvCtl = h('div', { class: 'ctl' }, WATCH ? null : tvSize, WATCH ? null : tvSide, tvFull, tvPip, tvMute, tvVol, tvStatsBtn, WATCH ? null : tvStopBtn);
  const tvPic = h('div', { class: 'pic' }, tvVideo, tvTap, tvAgain, tvSay, WATCH ? tvCtl : null);
  const tvBox = h('div', { class: 'tvbox', id: 'tvbox' }, tvPic, WATCH ? null : tvCtl, WATCH ? tvStatsLine : null);
  if (WATCH) [tvFull, tvPip, tvMute, tvVol].forEach(x => x && x.classList.remove('tvwide'));   // the watch page has the room
  const tvLayer = $('tv');
  if (!WATCH) tvLayer.appendChild(tvBox);
  const tvKeep = () => store(K_TV, JSON.stringify({ vol: tv.vol, muted: tv.muted, corner: tv.corner }));
  // The buttons over the picture: shown by a mouse move, a touch or a key, gone 3 s after the last one ("idle" on the
  // box; the style sheet only hides them where they lie over the picture). They stay while there is no picture yet,
  // while the mouse rests on them, and while a key has the focus on one. On a touch screen a tap on the picture shows
  // them and a second tap puts them away at once.
  const TV_IDLE_MS = 3000;
  let tvIdleTimer = 0, tvOver = false, tvWasIdle = false;
  // Asked of the video itself, not of tv.playing: a play() that the browser cuts short (a new picture replaces the old
  // one mid-start) never reports back, and the buttons would then stay for good.
  const tvShows = () => !!tvVideo.srcObject && !tvVideo.paused && tvVideo.readyState >= 2;
  function tvWake() {
    tvBox.classList.remove('idle');
    clearTimeout(tvIdleTimer);
    tvIdleTimer = setTimeout(() => { if (tvOver || !tvShows()) tvWake(); else tvBox.classList.add('idle'); }, TV_IDLE_MS);
  }
  tvVideo.addEventListener('playing', tvWake);     // the picture arrived: the three seconds count from here
  tvBox.addEventListener('pointerdown', () => { tvWasIdle = tvBox.classList.contains('idle'); }, true);
  ['pointermove', 'pointerdown', 'keydown', 'focusin'].forEach(ev => tvBox.addEventListener(ev, tvWake, { passive: true }));
  tvCtl.addEventListener('pointerenter', e => { tvOver = e.pointerType === 'mouse'; });
  tvCtl.addEventListener('pointerleave', () => { tvOver = false; });
  tvVideo.addEventListener('pointerup', e => { if (e.pointerType !== 'mouse' && !tvWasIdle && tvShows()) { clearTimeout(tvIdleTimer); tvBox.classList.add('idle'); } });
  // The small box can be dragged by its picture to any corner: it snaps to the nearest one when let go.
  if (!WATCH) {
    const pic = tvPic;
    let drag = null;
    pic.addEventListener('pointerdown', e => {
      if (tv.big || e.button > 0 || (e.target.closest && e.target.closest('button'))) return;
      const r = tvLayer.getBoundingClientRect();
      drag = { id: e.pointerId, x: e.clientX, y: e.clientY, cx: r.left + r.width / 2, cy: r.top + r.height / 2, moved: false };
      try { pic.setPointerCapture(e.pointerId); } catch (x) {}
    });
    pic.addEventListener('pointermove', e => {
      if (!drag || e.pointerId !== drag.id) return;
      const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
      if (!drag.moved && Math.hypot(dx, dy) < 10) return;
      drag.moved = true;
      tvLayer.classList.add('dragging');
      tvLayer.style.transform = 'translate(' + dx + 'px,' + dy + 'px)';
    });
    const drop = e => {
      if (!drag || e.pointerId !== drag.id) return;
      const d = drag; drag = null;
      tvLayer.classList.remove('dragging');
      tvLayer.style.transform = '';
      if (!d.moved || e.type === 'pointercancel') return;
      const x = d.cx + e.clientX - d.x, y = d.cy + e.clientY - d.y;
      tv.corner = (y < innerHeight / 2 ? 't' : 'b') + (x < innerWidth / 2 ? 'l' : 'r');
      tvKeep(); tvDraw();
    };
    pic.addEventListener('pointerup', drop);
    pic.addEventListener('pointercancel', drop);
  }
  function tvApply() {
    tvVideo.volume = tv.vol;
    tvVideo.muted = tv.muted || tv.needTap;
    tvVol.value = Math.round(tv.vol * 100);
    tvMute.textContent = tv.muted ? 'Unmute' : 'Mute';
    tvMute.setAttribute('aria-pressed', tv.muted ? 'true' : 'false');
    tvTap.hidden = !tv.needTap || !tvVideo.srcObject;
    tvTap.textContent = tv.playing ? 'Tap for sound' : 'Tap to play';
    tvAgain.hidden = !(WATCH && tv.held && tv.share.on);
    // The Full screen button says what a press does now (also after Esc or the browser leaves full screen by itself).
    const fs = tvIsFull(), fsWords = fs ? 'Exit full screen' : 'Full screen';
    if (tvFull.textContent !== fsWords) tvFull.textContent = fsWords;
    tvFull.setAttribute('aria-label', fsWords);
  }
  // Esc, the browser's own exit and our own button all end up here (Safari's older name too).
  ['fullscreenchange', 'webkitfullscreenchange'].forEach(ev => document.addEventListener(ev, () => tvApply()));
  function tvSet(text, bad) { tv.say = text || ''; tv.bad = !!bad; tvSay.textContent = tv.say; tvSay.className = 'say' + (tv.bad ? ' bad' : ''); }
  // Plays with sound where the browser allows it; otherwise muted, with "Tap for sound" on the picture.
  function tvPlay() {
    tvVideo.muted = tv.muted;
    const p = tvVideo.play();
    if (p && p.catch) p.then(() => { tv.playing = true; tvApply(); }, e => {
      if (e && e.name === 'NotAllowedError') dbg('screen share: the browser wants a tap before the sound plays');
      // Muted or not: some phones (an iPhone in Low Power Mode) start no video by themselves at all, so the button shows
      // either way and its tap starts the picture.
      if (e && e.name === 'NotAllowedError') { tv.needTap = true; if (!tv.muted) { tvVideo.muted = true; tvVideo.play().then(() => { tv.playing = true; tvApply(); }, () => {}); } tvApply(); }
    });
  }
  function tvSound() { tv.needTap = false; tv.muted = false; tvApply(); tvPlay(); tvKeep(); }
  // Full screen for the picture only. The controller's own full screen (the whole page, on phones) is left alone: the
  // picture goes full screen on top of it, and leaving the picture's full screen returns to it.
  const tvFsBox = () => WATCH ? tvBox : tvLayer;
  const tvIsFull = () => { const f = document.fullscreenElement; return !!f && (f === tvFsBox() || tvFsBox().contains(f)); };
  function tvFullscreen() {
    const box = tvFsBox();
    try {
      if (tvIsFull()) { document.exitFullscreen().catch(() => {}); return; }
      if (box.requestFullscreen) { tv.big = true; tvDraw(); box.requestFullscreen().catch(() => {}); }
      else if (tvVideo.webkitEnterFullscreen) tvVideo.webkitEnterFullscreen();   // iPhone: the video's own full screen
    } catch (e) {}
  }
  function tvPictureInPicture() {
    try {
      if (document.pictureInPictureElement === tvVideo) { document.exitPictureInPicture().catch(() => {}); return; }
      if (tvVideo.requestPictureInPicture) tvVideo.requestPictureInPicture().catch(e => dbg('screen share: picture-in-picture refused (' + (e && e.name) + ')'));
      else tvVideo.webkitSetPresentationMode(tvVideo.webkitPresentationMode === 'picture-in-picture' ? 'inline' : 'picture-in-picture');
    } catch (e) {}
  }
  function tvClose() {
    clearTimeout(tv.timer); tv.timer = 0;
    if (tv.pc) { try { tv.pc.close(); } catch (e) {} }
    tv.pc = null; tv.w = 0; tv.playing = false; tv.asked = false; tv.lost = false; tvPrev = null;
    tvVideo.srcObject = null;
    tvApply();
  }
  // The Watch tap (a player) or the watch page's first tap: the tap itself lets the sound play later.
  function tvStart() {
    tv.want = true; tv.needTap = false; tv.held = false;
    tvVideo.muted = tv.muted;
    try { const p = tvVideo.play(); if (p && p.catch) p.catch(() => {}); } catch (e) {}
    tvAsk();
    tvDraw();
  }
  function tvAsk() {
    if (tvResume()) return;
    if (!tv.want || tv.w || tv.pc || tv.held || tv.asked) return;   // asked once: a second ask would restart the watch
    if (!tv.share.on) { tvSet('The host is not sharing right now. The picture starts as soon as they do.'); return; }
    tvSet('Connecting to the host\'s screen…');
    tv.asked = send({ type: 'watch', on: true }) !== false;
  }
  function tvStop() {
    tv.want = false; tv.big = false;
    if (live) send({ type: 'watch', on: false });
    tvClose(); tvSet('');
    if (tvIsFull()) { try { document.exitFullscreen().catch(() => {}); } catch (e) {} }   // only the picture's, never the controller's
    try { if (document.pictureInPictureElement === tvVideo) document.exitPictureInPicture().catch(() => {}); } catch (e) {}
    tvDraw();
  }
  function tvDraw() {
    if (!WATCH) {
      tvLayer.hidden = !tv.want;
      tvLayer.classList.toggle('big', tv.big);
      tvLayer.classList.toggle('left', tv.corner[1] === 'l');
      tvLayer.classList.toggle('top', tv.corner[0] === 't');
      tvSize.textContent = tv.big ? 'Smaller' : 'Bigger';
      tvSide.hidden = tv.big;
      if (tv.want && tv.big) rotateHint('tv');
    }
    tvWake();
    tvApply();
    foot();
  }
  // The socket was replaced. The picture does not run through it (WebRTC, straight from the host's PC), so a picture that
  // still plays goes on: the host keeps the watch a moment and we take it up again (tvResume, from the "share" message
  // that follows). A picture that stopped is asked for again. (Play test 2026-12-23: a short drop ended the picture and
  // its full screen.)
  const tvLives = () => !!tv.pc && tv.pc.connectionState === 'connected';
  const tvMay = () => !!tv.pc && !!tv.pc.ran && /^(connected|disconnected)$/.test(tv.pc.connectionState);   // Wi-Fi gone: picture and line break off together, and the picture often comes back by itself
  function tvLost() { if (tvMay()) tv.lost = true; else tvClose(); }
  function tvResume() {
    if (!tv.lost) return false;
    tv.lost = false;
    if (!tv.want || !tv.w || !tvMay()) { tvClose(); return false; }
    send({ type: 'watch', on: true, keep: tv.w });     // not kept any more: the host sends a new offer instead
    tvSent = null; tvView();
    return true;
  }
  let tvTold = false;
  function onShare(m) {
    const was = tv.share.on;
    tv.share = { on: m.on === true, audio: m.audio === true, app: m.app === true, watching: int(m.watching, 0) };
    if (!tv.share.on) { tv.held = false; clearTimeout(tv.endTimer); if (tv.pc || tv.w) tvClose(); if (tv.want) tvSet(was ? 'The host stopped sharing.' : 'The host is not sharing right now. The picture starts as soon as they do.'); }
    else if (tv.want) tvAsk();
    if (WATCH && shown === 'watch') render(); else foot();
    // Once per page load: the Watch button appears in the bottom bar without a word otherwise.
    if (tv.share.on && !tvTold && !WATCH && !tv.want && !$('tvBtn').hidden) { tvTold = true; toast('The host is sharing the game: tap Watch below.'); }
  }
  function onShareNote(m) {
    const text = str(m.text, 200);
    if (m.ok === true) { tvSet(text); return; }
    tv.asked = false;
    if (tv.want) tvSet(text, true);
    if (!WATCH) toast(text, 'no');
  }
  const TV_BROKE_MS = 6000;
  function tvAgainNow() {
    dbg('screen share: the picture broke off');
    tvClose();
    if (live && (status === 'seated' || status === 'watch')) tvAsk(); else tvSet('Reconnecting…');    // off line: the "share" message after the reconnect asks
  }
  async function onRtc(m) {
    const w = int(m.w, 0), kind = str(m.kind, 10);
    if (kind === 'offer') {
      if (!tv.want) { send({ type: 'watch', on: false }); return; }
      tvClose();
      tv.w = w;
      const ice = arr(m.ice).map(x => ({ urls: str(obj(x).urls, 200) })).filter(x => /^stuns?:/.test(x.urls));
      let pc;
      try { pc = new RTCPeerConnection({ iceServers: ice }); } catch (e) { tvSet('This browser cannot show video.', true); return; }
      tv.pc = pc;
      pc.ontrack = e => {
        if (tv.pc !== pc) return;
        // No extra buffering: ask for the smallest jitter buffer (the browser still adds what the network's jitter needs).
        try { if ('jitterBufferTarget' in e.receiver) e.receiver.jitterBufferTarget = 0; else if ('playoutDelayHint' in e.receiver) e.receiver.playoutDelayHint = 0; } catch (x) {}
        tvVideo.srcObject = e.streams[0] || new MediaStream([e.track]); tvPlay(); };
      pc.onicecandidate = e => { if (tv.pc === pc) send({ type: 'rtc', w, kind: 'cand', c: e.candidate ? e.candidate.candidate : '', mid: e.candidate ? e.candidate.sdpMid : null, ml: e.candidate ? e.candidate.sdpMLineIndex : null }); };
      pc.onconnectionstatechange = () => {
        if (tv.pc !== pc) return;
        const st = pc.connectionState;
        if (st === 'connected') { pc.ran = true; clearTimeout(tv.timer); tvSet(''); dbg('screen share: video connected'); tvSent = null; tvView(true); if (WATCH && tv.stats) tvStatsStart(); }
        // A picture that ran and broke off (Wi-Fi gone, another network): ask for a new one. Only one that never came is "blocked".
        else if (pc.ran && (st === 'failed' || st === 'disconnected')) { clearTimeout(tv.timer); tv.timer = setTimeout(() => { if (tv.pc === pc && !tvLives()) tvAgainNow(); }, st === 'failed' ? 0 : TV_BROKE_MS); }
        else if (st === 'failed') tvBlocked();
      };
      clearTimeout(tv.timer);
      tv.timer = setTimeout(() => { if (tv.pc === pc && pc.connectionState !== 'connected') tvBlocked(); }, TV_LIMIT);
      try {
        await pc.setRemoteDescription({ type: 'offer', sdp: str(m.sdp, 60000) });
        await tvCodecs(pc, str(m.sdp, 60000));
        if (tv.pc !== pc) return;
        const answer = await pc.createAnswer();
        let sdp = answer.sdp;
        // Ask for the game's sound in stereo (Opus sends mono unless the receiver says it takes stereo).
        sdp = sdp.replace(/(a=fmtp:\d+ [^\r\n]*useinbandfec=1)(?![^\r\n]*stereo=1)/g, '$1;stereo=1;sprop-stereo=1');
        try { await pc.setLocalDescription({ type: 'answer', sdp }); } catch (e) { await pc.setLocalDescription(answer); }
        if (tv.pc === pc) send({ type: 'rtc', w, kind: 'answer', sdp: pc.localDescription.sdp });
      } catch (e) { dbg('screen share: ' + e.message); tvSet('The video could not start. Tap Watch again.', true); }
    } else if (kind === 'cand') {
      if (!tv.pc || w !== tv.w || !m.c) return;
      try { await tv.pc.addIceCandidate({ candidate: str(m.c, 1000), sdpMid: m.mid == null ? null : str(m.mid, 32), sdpMLineIndex: typeof m.ml === 'number' ? m.ml : null }); } catch (e) {}
    } else if (kind === 'end') {
      if (w !== tv.w) return;
      // The host ended this video. If sharing stops with it (the "share" message follows at once), keep waiting and
      // pick up the picture when the host shares again; if sharing goes on, the host removed this watcher: never ask
      // again by itself.
      const why = str(m.why, 200) || 'The video ended.';
      tvClose();
      tvSet(why);
      clearTimeout(tv.endTimer);
      tv.held = true;
      tv.endTimer = setTimeout(() => {
        if (!tv.share.on || !tv.held) return;
        if (!WATCH) { tv.want = false; tv.big = false; tvSet(''); toast(why, '', 6000); tvDraw(); }
        else tvApply();
      }, 1500);
    }
  }
  // 4K: the host offers AV1 or VP9 first only when its PC encodes them in hardware. Take them only if THIS device
  // decodes them in hardware too (Media Capabilities, "powerEfficient"); otherwise answer with the host's next choice
  // (H.264), which phones decode in hardware. Offers that start with H.264 are left exactly as they are.
  async function tvCodecs(pc, sdp) {
    try {
      const pts = (/^m=video \S+ \S+ ([\d ]+)/m.exec(sdp) || [])[1];
      if (!pts) return;
      const names = {};
      sdp.replace(/^a=rtpmap:(\d+) ([\w-]+)\//gm, (_, pt, n) => { names[pt] = 'video/' + n.toLowerCase(); return ''; });
      const order = [];
      for (const pt of pts.trim().split(' ')) { const n = names[pt]; if (n && !order.includes(n)) order.push(n); }
      if (order[0] !== 'video/av1' && order[0] !== 'video/vp9') return;
      const mc = navigator.mediaCapabilities, caps = RTCRtpReceiver.getCapabilities && RTCRtpReceiver.getCapabilities('video');
      if (!caps) return;
      const slow = new Set();
      for (const n of ['video/av1', 'video/vp9']) {
        if (!order.includes(n)) continue;
        let ok = false;
        try {
          const r = mc && mc.decodingInfo ? await mc.decodingInfo({ type: 'webrtc', video: { contentType: n === 'video/av1' ? 'video/AV1' : 'video/VP9', width: 3840, height: 2160, bitrate: 10000000, framerate: 30 } }) : null;
          ok = !!(r && r.supported && r.powerEfficient);
        } catch (e) {}
        if (!ok) slow.add(n);
      }
      tv.dec = order.filter(n => !slow.has(n))[0] || order[0];
      if (!slow.size) return;
      dbg('screen share: no hardware decoder for ' + [...slow].join(', ') + ', asking for ' + tv.dec);
      const rank = n => { const i = order.indexOf(n); return slow.has(n) ? 100 + i : i < 0 ? 200 : i; };
      const list = caps.codecs.filter(c => order.includes(c.mimeType.toLowerCase()) || /rtx|red|ulpfec/i.test(c.mimeType))
        .map((c, i) => [c, i]).sort((a, b) => (rank(a[0].mimeType.toLowerCase()) - rank(b[0].mimeType.toLowerCase())) || (a[1] - b[1])).map(x => x[0]);
      for (const t of pc.getTransceivers())
        if (t.receiver && t.receiver.track && t.receiver.track.kind === 'video' && t.setCodecPreferences) t.setCodecPreferences(list);
    } catch (e) { dbg('screen share: codec choice left to the browser (' + (e && e.message) + ')'); }
  }
  // Tell the host how big the picture really is on this screen (device pixels; the screen in full screen), so it never
  // sends more pixels than can be seen: the small box gets about 480p, a phone about 1080p at most, a 4K TV 4K.
  // Pixel density counts up to 2: past that (phones at 3x) nobody sees the difference at arm's length.
  let tvSent = null, tvViewTimer = 0;
  function tvViewSize() {
    const dpr = Math.min(2, window.devicePixelRatio || 1);
    const fs = tvIsFull();
    const w = fs ? screen.width : tvVideo.clientWidth, hh = fs ? screen.height : tvVideo.clientHeight;
    return [Math.round(w * dpr), Math.round(hh * dpr)];
  }
  function tvView(now) {
    clearTimeout(tvViewTimer);
    if (!now) { tvViewTimer = setTimeout(() => tvView(true), 400); return; }
    if (!tv.pc || !tv.w || tv.pc.connectionState !== 'connected') return;
    const [vw, vh] = tvViewSize(), s = tvSent && tvSent.w === tv.w ? tvSent : null;
    // Hidden (this tab in the background, or the picture has no size on screen): the host pauses this video and keeps
    // the sound going; seen again, it resumes with a fresh key frame.
    if (document.visibilityState === 'hidden' || vw < 1 || vh < 1) {
      if (s && s.show === 0) return;
      const m = { type: 'rtc', w: tv.w, kind: 'view', vw: s ? s.vw : 1, vh: s ? s.vh : 1, show: 0 };
      if (send(m) !== false) tvSent = { w: tv.w, vw: m.vw, vh: m.vh, ms: s ? s.ms : -1, at: Date.now(), show: 0 };
      return;
    }
    // ms: this side's share of the delay (jitter buffer + decoding), so the host's page can show the whole delay.
    const ms = tv.lat ? Math.min(60000, Math.round(tv.lat.buf + tv.lat.dec)) : -1;
    if (s && s.show !== 0 && Math.abs(vw - s.vw) <= s.vw * 0.08 && Math.abs(vh - s.vh) <= s.vh * 0.08 &&
      (ms < 0 || (Math.abs(ms - s.ms) < 15 && Math.abs((tv.lat ? tv.lat.fps : -1) - (s.fps == null ? -1 : s.fps)) < 4 && Date.now() - s.at < 10000))) return;
    const m = { type: 'rtc', w: tv.w, kind: 'view', vw: Math.min(8192, vw), vh: Math.min(8192, vh), show: 1 };
    if (ms >= 0) m.ms = ms;
    if (tv.lat) {        // what this browser decodes, for the host's game log (the hub checks and forwards each field)
      m.fps = Math.max(0, Math.min(1000, tv.lat.fps)); m.drop = Math.min(1000000, tv.lat.drop); m.ua = tvBrowser; m.mob = tvMobile ? 1 : 0;
      if (tv.lat.dec_) m.dec = tv.lat.dec_;
      if (tv.lat.dhw >= 0) m.dhw = tv.lat.dhw;
      if (tv.lat.dimpl) m.dimpl = tv.lat.dimpl;
    }
    if (send(m) !== false) tvSent = { w: tv.w, vw, vh, ms, at: Date.now(), show: 1, fps: tv.lat ? tv.lat.fps : -1 };
  }
  document.addEventListener('visibilitychange', () => tvView(true));
  // Every 2 s while watching: the delay this side adds (jitter buffer and decoding, per frame, over the last 2 s).
  let tvLatPrev = null;
  setInterval(async () => {
    const pc = tv.pc;
    if (!pc || pc.connectionState !== 'connected') { tvLatPrev = null; tv.lat = null; return; }
    let r; try { r = await pc.getStats(); } catch (e) { return; }
    let inb = null, pair = null, tr = null;
    const codecs = new Map();
    r.forEach(x => { if (x.type === 'inbound-rtp' && x.kind === 'video') inb = x; else if (x.type === 'transport') tr = x; else if (x.type === 'codec') codecs.set(x.id, x); });
    if (tr && tr.selectedCandidatePairId) pair = r.get(tr.selectedCandidatePairId);
    if (!inb) return;
    // Firefox lacks some of Chrome's counters (jitterBufferEmittedCount, totalDecodeTime on older versions): fall back to frames decoded
    // for the divisor and report no decode time rather than nothing at all (then the host never saw this side's delay).
    const now = { t: performance.now(), buf: inb.jitterBufferDelay || 0, out: typeof inb.jitterBufferEmittedCount === 'number' ? inb.jitterBufferEmittedCount : (inb.framesDecoded || 0),
      dec: inb.totalDecodeTime || 0, n: inb.framesDecoded || 0, drop: inb.framesDropped || 0 };
    const p = tvLatPrev; tvLatPrev = now;
    if (!p || now.out <= p.out || now.n <= p.n) return;
    const c = inb.codecId && codecs.get(inb.codecId), mime = c ? String(c.mimeType || '').toLowerCase().replace('video/', '') : '';
    tv.lat = { buf: 1000 * (now.buf - p.buf) / (now.out - p.out), dec: 1000 * (now.dec - p.dec) / (now.n - p.n),
      rtt: pair && typeof pair.currentRoundTripTime === 'number' ? pair.currentRoundTripTime * 1000 : 0,
      // For the host's game log, through the same message: decoded frames a second, frames dropped since last time, the codec and
      // whether the decoder is hardware (Chrome and Safari tell; Firefox does not: then the field is left out).
      fps: Math.round(1000 * (now.n - p.n) / (now.t - p.t)), drop: Math.max(0, now.drop - p.drop),
      dec_: ['h264', 'vp8', 'vp9', 'av1', 'h265'].includes(mime) ? mime : '', dhw: inb.powerEfficientDecoder === true ? 1 : inb.powerEfficientDecoder === false ? 0 : -1,
      dimpl: typeof inb.decoderImplementation === 'string' ? inb.decoderImplementation.replace(/[^A-Za-z0-9._ \-]/g, '').slice(0, 32) : '' };
    tvView(true);
  }, 2000);
  // The browser family (never the full user-agent text) for the host's log and the Stats readout.
  const tvBrowser = (() => {
    const u = navigator.userAgent || '';
    return /Edg(e|A|iOS)?\//.test(u) ? 'edge' : /Firefox\/|FxiOS\//.test(u) ? 'firefox' : /Chrome\/|CriOS\//.test(u) ? 'chrome' : /Safari\//.test(u) ? 'safari' : 'other';
  })();
  const tvMobile = /Mobi|Android|iPhone|iPad/i.test(navigator.userAgent || '');
  try { new ResizeObserver(() => tvView()).observe(tvVideo); } catch (e) { window.addEventListener('resize', () => tvView()); }
  document.addEventListener('fullscreenchange', () => tvView());
  // The watch page's Stats readout: what really arrives (picture, codec and decoder, rate, loss, jitter, round trip, delay), the
  // browser family. Taken every 10 s (a baseline first, the first figures 2 s later), with "updated N s ago" and a Copy button.
  // Light on purpose: one getStats, no timers while Stats is off. Rates are over the time since the last reading.
  const TV_STATS_MS = 10000;
  let tvPrev = null, tvStatsTimer = 0, tvStatsAt = 0, tvStatsPlain = '';
  function tvStatsStart() {
    clearTimeout(tvStatsTimer); tvStatsTimer = 0; tvPrev = null; tvStatsAt = 0;
    tvStatsAgeDraw();
    if (!tv.stats) { tvStatsText.textContent = ''; tvStatsPlain = ''; return; }
    tvStatsTick();
  }
  function tvStatsLater(ms) { clearTimeout(tvStatsTimer); tvStatsTimer = tv.stats ? setTimeout(() => tvStatsTick(), ms) : 0; }
  const tvFmt = (v, d) => typeof v === 'number' && isFinite(v) ? v.toFixed(d) : '?';
  async function tvStatsTick() {
    if (!tv.stats) return;
    if (!tv.pc) { tvStatsText.textContent = 'Stats: no picture yet.'; tvStatsPlain = ''; tvPrev = null; tvStatsAt = 0; tvStatsAgeDraw(); tvStatsLater(2000); return; }
    let r; try { r = await tv.pc.getStats(); } catch (e) { tvStatsLater(TV_STATS_MS); return; }
    let inb = null, tr = null, pair = null, a = null; const codecs = new Map();
    r.forEach(x => { if (x.type === 'inbound-rtp' && x.kind === 'video') inb = x; else if (x.type === 'inbound-rtp' && x.kind === 'audio') a = x; else if (x.type === 'codec') codecs.set(x.id, x); else if (x.type === 'transport') tr = x; });
    if (tr && tr.selectedCandidatePairId) pair = r.get(tr.selectedCandidatePairId);
    if (!inb) { tvStatsText.textContent = 'Stats: waiting for the picture…'; tvStatsLater(2000); return; }
    const now = performance.now(), p = tvPrev, dt = p ? (now - p.t) / 1000 : 0;
    const kbps = p && dt > 0 ? Math.max(0, (inb.bytesReceived - p.b) * 8 / dt / 1000) : null;
    const fps = p && dt > 0 && typeof inb.framesDecoded === 'number' ? Math.max(0, (inb.framesDecoded - p.n) / dt) : (inb.framesPerSecond || 0);
    const dropped = p ? Math.max(0, (inb.framesDropped || 0) - p.d) : 0;
    const lostN = p ? Math.max(0, (inb.packetsLost || 0) - p.l) : 0, gotN = p ? Math.max(0, (inb.packetsReceived || 0) - p.pk) : 0;
    tvPrev = { t: now, b: inb.bytesReceived || 0, n: inb.framesDecoded || 0, d: inb.framesDropped || 0, l: inb.packetsLost || 0, pk: inb.packetsReceived || 0 };
    const c = inb.codecId && codecs.get(inb.codecId), dpr = window.devicePixelRatio || 1;
    const name = c ? String(c.mimeType).replace('video/', '') : '';
    const dec = inb.powerEfficientDecoder === true ? 'hardware decode' : inb.powerEfficientDecoder === false ? 'software decode' : 'decoder not reported by this browser';
    const rtt = pair && typeof pair.currentRoundTripTime === 'number' ? pair.currentRoundTripTime * 1000 : tv.lat ? tv.lat.rtt : null;
    const jit = typeof inb.jitter === 'number' ? inb.jitter * 1000 : null;
    const loss = p && lostN + gotN > 0 ? 100 * lostN / (lostN + gotN) : null;
    const l1 = (inb.frameWidth ? inb.frameWidth + '×' + inb.frameHeight : '…') + ' · ' + Math.round(fps) + ' fps · ' + (kbps == null ? '…' : (kbps / 1000).toFixed(kbps < 1000 ? 2 : 1)) + ' Mbit/s' +
      (name ? ' · ' + name : '') + (inb.powerEfficientDecoder === true ? ' (hardware)' : inb.powerEfficientDecoder === false ? ' (software)' : '') +
      ' · shown at ' + Math.round(tvVideo.clientWidth * dpr) + '×' + Math.round(tvVideo.clientHeight * dpr);
    const l2 = 'Decoder: ' + dec + (inb.decoderImplementation ? ' (' + String(inb.decoderImplementation).replace(/[^A-Za-z0-9._ \-]/g, '').slice(0, 32) + ')' : '') + ' · frames dropped: ' + dropped;
    const l3 = 'Packet loss: ' + tvFmt(loss, 1) + ' % · jitter: ' + tvFmt(jit, 0) + ' ms · round trip: ' + tvFmt(rtt, 0) + ' ms' +
      (tv.lat ? ' · delay here ' + Math.round(tv.lat.rtt / 2 + tv.lat.buf + tv.lat.dec) + ' ms (network ' + Math.round(tv.lat.rtt / 2) + ', buffer ' + Math.round(tv.lat.buf) + ', decode ' + Math.round(tv.lat.dec) + ')' : '');
    const l4 = 'Browser: ' + tvBrowser + (tvMobile ? ' (phone or tablet)' : ' (computer)') + (a && typeof a.packetsLost === 'number' ? ' · sound packets lost: ' + a.packetsLost : '');
    tvStatsPlain = [l1, l2, l3, l4].join('\n');
    tvStatsText.textContent = tvStatsPlain + '\n';
    tvStatsAt = Date.now(); tvStatsAgeDraw();
    tvStatsLater(p ? TV_STATS_MS : 2000);     // a baseline now, the first rates 2 s later, then every 10 s
  }
  function tvStatsAgeDraw() {
    tvStatsAge.textContent = !tv.stats || !tvStatsAt ? '' : 'updated ' + Math.max(0, Math.round((Date.now() - tvStatsAt) / 1000)) + ' s ago ';
  }
  setInterval(() => { if (tv.stats && tvStatsAt) tvStatsAgeDraw(); }, 1000);
  // Plain text for a bug report: the readout and the age, no addresses or keys (none of them is in it).
  async function tvStatsCopyNow() {
    const text = 'DD2 Couch Co-op+ watch stats\n' + (tvStatsPlain || tvStatsText.textContent.trim() || 'no readout yet') + (tvStatsAt ? '\n(updated ' + Math.max(0, Math.round((Date.now() - tvStatsAt) / 1000)) + ' s ago)' : '');
    let ok = false;
    try { if (navigator.clipboard && navigator.clipboard.writeText) { await navigator.clipboard.writeText(text); ok = true; } } catch (e) {}
    if (!ok) {         // plain http on the home network is not a secure page: the older way
      try { const ta = h('textarea', { 'aria-hidden': 'true', readonly: true, style: 'position:fixed;left:-9999px;top:0' }); ta.value = text; document.body.appendChild(ta); ta.select(); ok = document.execCommand('copy'); ta.remove(); } catch (e) {}
    }
    tvStatsCopy.textContent = ok ? 'Copied' : 'Copy failed';
    setTimeout(() => { tvStatsCopy.textContent = 'Copy'; }, 1600);
  }
  function tvBlocked() {
    dbg('screen share: no direct connection');
    tvClose();
    tv.want = WATCH;                                     // a player's box closes; the watch page keeps its message
    tv.held = true;                                      // and never retries by itself (a tap on "Watch again" does)
    if (live) send({ type: 'watch', on: false });
    tvSet(TV_BLOCKED, true);
    if (!WATCH) { toast(TV_BLOCKED, 'no', 9000); tvDraw(); } else tvApply();
  }
  // Footer button for players: only while the host shares (or while this phone watches).
  function tvFoot() {
    const b = $('tvBtn');
    b.hidden = WATCH || !live || status !== 'seated' || (!tv.share.on && !tv.want);
    b.setAttribute('aria-pressed', tv.want ? 'true' : 'false');
    b.setAttribute('aria-label', tv.want ? 'Stop watching the host\'s screen' : 'Watch the host\'s screen');
  }
  $('tvBtn').addEventListener('click', () => { if (tv.want) tvStop(); else tvStart(); });
  document.addEventListener('fullscreenchange', () => { if (!tvIsFull() && !WATCH) tvDraw(); });

  // ---- the watch link's page: the picture, then the code to join as a player on a phone ----
  function onJoinQr(m) {
    const n = int(m.size, 0), rows = arr(m.rows).map(r => str(r, 200)), link = str(m.link, 400);
    if (n < 21 || n > 177 || rows.length !== n || rows.some(r => !/^[01]+$/.test(r) || r.length !== n) || !/^https?:\/\/[^#\s]+#k=[A-Za-z0-9_-]{43}$/.test(link)) return;
    tv.qr = { n, rows, link };
    if (shown === 'watch') render();
  }
  function qrCanvas(q) {
    const quiet = 4, size = q.n + quiet * 2, c = h('canvas', { width: size * 4, height: size * 4, id: 'joinqr', role: 'img', 'aria-label': 'Controller QR code: join as a player' });
    const g = c.getContext('2d');
    g.fillStyle = '#fff'; g.fillRect(0, 0, c.width, c.height); g.fillStyle = '#000';
    q.rows.forEach((r, y) => { for (let x = 0; x < q.n; x++) if (r[x] === '1') g.fillRect((x + quiet) * 4, (y + quiet) * 4, 4, 4); });
    return c;
  }
  let watchRoot = null;
  // Built once; later calls only change the words and the join box. The picture's box is never taken out and put back:
  // that would end its full screen and pause the video (it did, for every watcher, whenever anyone else started or
  // stopped watching, 2026-12-11).
  let watchHead = null, watchJoin = null, watchJoinKey = null;
  function watchScreen() {
    if (!tv.want) tvStart();
    if (!watchRoot) {
      watchRoot = h('div', { class: 'watchpage', id: 'watchpage' });
      watchHead = h('p', { class: 'dim', id: 'watchhead' });
      watchJoin = h('div', { class: 'join', id: 'joinbox' });
      watchRoot.append(watchHead, tvBox, watchJoin);
    }
    watchHead.textContent = !live ? 'Connection lost. Reconnecting…' : 'Watching as ' + (serverName || name) + (tv.share.on ? tv.share.app ? ' · game sound' : tv.share.audio ? ' · sound' : ' · no sound' : ' · the host is not sharing yet');
    const q = tv.qr;
    if (watchJoinKey === (q ? q.link : '')) { if (!q && live) send({ type: 'qr', base: location.origin + AT }); tvApply(); return watchRoot; }
    watchJoinKey = q ? q.link : '';
    const copy = q ? btn({ id: 'copyJoin', click: () => { try { navigator.clipboard.writeText(q.link).then(() => toast('Link copied.', 'ok', 1600), () => {}); } catch (e) {} } }, 'Copy the player link') : null;
    watchJoin.replaceChildren(
      q ? qrCanvas(q) : h('div', { class: 'spin', 'aria-hidden': 'true' }),
      h('div', null, h('h2', null, 'To play: scan this with your phone or tablet'),
        h('p', null, 'It becomes your controller. The host then lets you in.'),
        q ? h('p', { class: 'link', id: 'joinlink' }, q.link) : h('p', { class: 'dim' }, 'Getting the code…'), copy));
    if (!q && live) send({ type: 'qr', base: location.origin + AT });
    tvApply();
    return watchRoot;
  }

  // ---------- installable app (dd2-app-install; relay/README.md, "Installable app") ----------
  // Only on the relay's secure address: the app's name card (manifest) and service worker come from the relay, never
  // from a host. The service worker keeps nothing but its offline page, so this page always comes fresh, in the version
  // of the host's mod. On home Wi-Fi (plain http) none of this runs: a browser installs nothing there.
  // var, not const: foot() may run before this line has (then nothing shows yet).
  var APP = ROOM_PAGE && window.isSecureContext === true, installAsk = null, rotSeen = new Set();
  var IOS = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  function standalone() { try { return navigator.standalone === true || matchMedia('(display-mode: standalone)').matches; } catch (e) { return false; } }
  // For the start screen's "Rejoin last game": this game's address and key, on this device only, once the host answered.
  function rememberRoom() {
    if (ROOM_PAGE && !WATCH && mode === 'v3' && linkText && linkKid) store('dd2ss.room', JSON.stringify({ p: AT, k: linkText, kid: linkKid, t: Date.now() }));
  }
  if (APP) {
    const l = document.createElement('link');
    l.rel = 'manifest'; l.href = '/app.webmanifest';
    document.head.appendChild(l);
    const t = document.querySelector('link[rel="apple-touch-icon"]');
    if (t) t.href = '/app/apple-touch-icon.png';
    try { navigator.serviceWorker.register('/sw.js').catch(e => dbg('app: no service worker (' + (e && e.name) + ')')); } catch (e) {}
    window.addEventListener('beforeinstallprompt', e => { e.preventDefault(); installAsk = e; appFoot(); });
    window.addEventListener('appinstalled', () => { installAsk = null; dbg('app: installed'); appFoot(); });
  }
  // iPhone: no install button exists, so "Install app" in Settings says how. Never by itself: an installed app on an
  // iPhone has its own storage, so installing in the middle of a game means joining again as a new player.
  function iosHint() {
    if ($('ioshint')) return;
    const p = h('p', { class: 'tip', id: 'ioshint', role: 'note' }, h('span', null, 'Install it: tap Share, then ', h('b', null, 'Add to Home Screen'), '.'),
      btn({ id: 'iosx', 'aria-label': 'Close', click: () => p.remove() }, '×'));
    $('pings').appendChild(p);
  }
  function appFoot() {
    const iosCan = APP && IOS && !standalone();
    $('installBtn').hidden = !(installAsk || iosCan);
    $('startBtn').hidden = !(APP && standalone());
  }
  $('installBtn').addEventListener('click', () => {
    if (installAsk) { const a = installAsk; installAsk = null; Promise.resolve(a.prompt()).catch(() => {}); appFoot(); }
    else if (IOS) { roll('menu'); iosHint(); }
  });
  $('startBtn').addEventListener('click', () => { location.href = '/'; });
  // "Turn sideways": once per page load for each view that is bigger on its side, only on a phone held upright.
  // A toast, so nothing on the screen moves; it stays still under "Less motion" like every toast.
  function rotateHint(kind) {
    if (!rotSeen || rotSeen.has(kind)) return;
    let upright = false;
    try { upright = matchMedia('(orientation: portrait) and (pointer: coarse) and (max-width: 600px)').matches; } catch (e) {}
    if (!upright) return;
    rotSeen.add(kind);
    toast(kind === 'tv' ? 'Turn your phone sideways for the big view.' : 'Turn your phone sideways to drive with both thumbs.', '', 5000);
  }

  applyComfort();   // once every section above has added its switches

  // ---------- selling from the shared bag (Hub/Selling.cs, docs/inn-screens.md) ----------
  // Open while the game buys (an Inn that buys, the Hoarder). The bag is shared: anyone sells anything in it, unless
  // the host made spending host-only. Two taps: the first arms the button, the second (within 5 s) sells. The request
  // names the stack and the price this phone saw, so a changed price or a double tap never sells twice.
  const sell = { open: false, may: false, stuck: false, why: '', title: '', where: '', items: [], armed: '', at: 0 };
  function onSelling(m) {
    const n = { open: m.open === true, may: m.may === true, stuck: m.stuck === true, why: str(m.why, 200), title: str(m.title, 80), where: str(m.where, 10),
      items: arr(m.items).map(x => { x = obj(x); return { key: str(x.key, 128), id: str(x.id, 80), qty: int(x.qty, 1), price: int(x.price, 0), cur: str(x.cur, 80), money: str(x.money, 40) }; }).filter(x => x.key && x.price > 0) };
    const was = { open: sell.open, may: sell.may, stuck: sell.stuck, why: sell.why, title: sell.title, where: sell.where, items: sell.items };
    Object.assign(sell, n);
    if (sell.armed && !sell.items.some(x => x.key === sell.armed)) sell.armed = '';
    if (!sameJson(was, n)) render();
  }
  const saleOf = it => sell.open && !sell.stuck ? sell.items.find(x => x.key === it.key && x.id === it.id) || null : null;
  const saleTag = it => { const o = saleOf(it); return o ? h('span', { class: 'sale', title: 'Sells for ' + o.price + ' ' + o.money }, o.price) : null; };
  const moneyIcon = o => { const c = view && view.bag ? view.bag.currencies.find(x => x.id === o.cur) : null; return c && c.icon ? icon('sl' + o.cur, c.icon, 'it coinpic', initial(o.money)) : null; };
  function sellLine() {
    if (!sell.open) return null;
    if (sell.stuck) return h('p', { class: 'why stuck', id: 'sellline' }, (sell.title || 'The Shared Screen needs a click') + ': ' + (sell.why || 'sell on the Shared Screen.'));
    const where = sell.where === 'inn' ? 'The Inn buys' : 'The seller here buys';
    return h('p', { class: 'dim', id: 'sellline' }, where + ' items from the bag. Tap one to see its price.' + (sell.may || !sell.why ? '' : ' ' + sell.why + '.'));
  }
  function sellBox(it) {
    if (!sell.open) return null;
    if (sell.stuck) return h('div', { class: 'sellbox', id: 'sellbox' }, h('p', { class: 'why' }, (sell.title || 'The Shared Screen needs a click') + '. ' + sell.why + '.'));
    const o = saleOf(it);
    if (!o) return h('div', { class: 'sellbox', id: 'sellbox' }, h('p', { class: 'dim', id: 'nosale' }, 'Nobody here buys this.'));
    const armed = sell.armed === o.key && Date.now() - sell.at < 5000, what = (o.qty > 1 ? 'all ' + o.qty : 'it');
    return h('div', { class: 'sellbox', id: 'sellbox' },
      h('p', { id: 'saleprice' }, moneyIcon(o), ' Sells for ', h('b', null, o.price + ' ' + o.money), o.qty > 1 ? ' (the whole stack of ' + o.qty + ')' : ''),
      sell.may ? btn({ class: 'wide' + (armed ? ' armed' : ''), id: 'sellBtn', 'data-k': 'sellBtn', click: () => {
        if (!armed) { sell.armed = o.key; sell.at = Date.now(); render(); setTimeout(() => { if (sell.armed === o.key && Date.now() - sell.at >= 5000) { sell.armed = ''; render(); } }, 5100); return; }
        if (Date.now() - sell.at < 250) return;   // a bounced double tap is not a confirmation
        sell.armed = '';
        if (!send({ type: 'sell', key: o.key, qty: o.qty, price: o.price })) toast('Not connected. Try again in a moment.', 'no');
        render();
      } }, armed ? 'Tap again to sell ' + what + ' for ' + o.price + ' ' + o.money : 'Sell ' + what + ' for ' + o.price + ' ' + o.money) : h('p', { class: 'why', id: 'sellwhy' }, sell.why));
  }
