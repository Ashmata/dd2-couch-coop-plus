  // ---------- the dice: one real d20, drawn live (docs/group-decisions.md, "How the dice are drawn") ----------
  // Every face carries its number all the time (art/dice/d20_layout.py: opposite faces add up to 21). A throw is worked
  // out from what every device already has: the decision, the round, the seat and the value. So every phone and the
  // Shared Screen (Coop/Decisions/DiceTrack.cs, the same sums line for line) show the same tumble and the same resting
  // die, and nothing here may use Math.random or anything that differs between devices.
  const D20_FACES = [9,11,10,6,0,2,7,11,3,2,8,4,6,4,10,1,3,8,5,10,11,7,1,0,8,3,9,0,5,7,8,9,4,0,6,5,4,9,10,8,2,1,6,10,5,1,7,3,7,5,11,2,4,6,3,11,9,0,1,2];
  const DIE_SPAN = 1.26, DIE_LIFT = 0.1518, DIE_RIM = 0.014;   // how a face picture lies on its triangle (art/dice/bake_dice.py)
  const DIE_WIDE = 3.5, DIE_TALL = 4.4;                         // the canvas, in die radii: room for the throw (it comes from above)
  const DIE_LIGHT = [-0.42, 0.48, 0.77];                        // toward the candle: upper left, in front of the screen
  const D20 = (() => {
    const phi = (1 + Math.sqrt(5)) / 2, k = Math.sqrt(1 + phi * phi), c = [];
    [-1, 1].forEach(a => [-phi, phi].forEach(b => c.push([0, a / k, b / k], [a / k, b / k, 0], [b / k, 0, a / k])));
    const faces = [];
    for (let n = 0; n < 20; n++) {
      const a = c[D20_FACES[n * 3]], b = c[D20_FACES[n * 3 + 1]], d = c[D20_FACES[n * 3 + 2]];
      const mid = [(a[0] + b[0] + d[0]) / 3, (a[1] + b[1] + d[1]) / 3, (a[2] + b[2] + d[2]) / 3];
      const ml = Math.hypot(mid[0], mid[1], mid[2]), nor = [mid[0] / ml, mid[1] / ml, mid[2] / ml];
      const ux = a[0] - mid[0], uy = a[1] - mid[1], uz = a[2] - mid[2], ul = Math.hypot(ux, uy, uz), up = [ux / ul, uy / ul, uz / ul];
      const right = [up[1] * nor[2] - up[2] * nor[1], up[2] * nor[0] - up[0] * nor[2], up[0] * nor[1] - up[1] * nor[0]];
      faces.push({ mid, right, up, nor });
    }
    return { corners: c, faces, edge: Math.hypot(c[0][0] - c[2][0], c[0][1] - c[2][1], c[0][2] - c[2][2]) };
  })();
  function diceSeed(key) {
    let x = 2166136261;
    for (let i = 0; i < key.length; i++) { x ^= key.charCodeAt(i) & 255; x = Math.imul(x, 16777619); }
    return x >>> 0;
  }
  function diceRandom(seed) {
    let a = seed >>> 0;
    return () => {
      a = (a + 0x6D2B79F5) >>> 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }
  // 3 x 3 matrices as nine numbers, row by row; they turn the die's own directions into the screen's (x right, y up, z out).
  function turnAbout(x, y, z, angle) {
    const c = Math.cos(angle), s = Math.sin(angle), t = 1 - c;
    return [t * x * x + c, t * x * y - s * z, t * x * z + s * y, t * x * y + s * z, t * y * y + c, t * y * z - s * x, t * x * z - s * y, t * y * z + s * x, t * z * z + c];
  }
  function turnTimes(a, b) {
    const m = [];
    for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) m.push(a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j]);
    return m;
  }
  const diceKey = (decision, round, seat, value) => decision + '|' + round + '|' + seat + '|' + value;
  // The throw of one die. Everything about it comes from the key.
  function diceThrow(key, value) {
    const r = diceRandom(diceSeed(key)), f = D20.faces[Math.max(1, Math.min(20, value)) - 1];
    const from = (60 + 60 * r()) * Math.PI / 180, off = 0.55 + 0.35 * r(), spin = Math.PI * (3 + 2 * r());
    const yaw = (r() < 0.5 ? -1 : 1) * (0.8 + 1.2 * r()), sway = (r() - 0.5) * 1.6, t1 = 0.17 + 0.05 * r();
    return { rest: f.right.concat(f.up, f.nor), from, off, spin, yaw, sway, t1 };
  }
  const DIE_ROLL_END = 0.84, DIE_HOPS = [[0.22, 0.5], [0.16, 0.22], [0.11, 0.07]];
  // Where the die is and how it is turned, u = 0 (just thrown) to 1 (at rest). x, y in die radii from its resting place, y up;
  // h is its height over the table; s how much bigger it looks for being nearer.
  function dicePose(th, u) {
    u = Math.max(0, Math.min(1, u));
    const x = Math.min(1, u / DIE_ROLL_END), rem = Math.pow(1 - x, 2.2);
    let m;
    if (x < 1) {
      const a = th.from - Math.PI / 2 + th.sway * (1 - x);
      m = turnTimes(turnAbout(0, 0, 1, th.yaw * (1 - x) * (1 - x)), turnTimes(turnAbout(Math.cos(a), Math.sin(a), 0, -th.spin * rem), th.rest));
    } else {
      // it has stopped rolling: one small rock, then still
      const k = Math.min(1, (u - DIE_ROLL_END) / 0.12), a = th.from - Math.PI / 2;
      m = turnTimes(turnAbout(Math.cos(a), Math.sin(a), 0, 0.07 * Math.sin(3 * Math.PI * k) * (1 - k) * (1 - k)), th.rest);
    }
    let h = 0, a = th.t1;
    if (u < a) h = 0.9 * (1 - (u / a) * (u / a));
    else for (let i = 0; i < DIE_HOPS.length; i++) {
      const b = a + DIE_HOPS[i][0];
      if (u < b) { h = 4 * DIE_HOPS[i][1] * (u - a) * (b - u) / ((b - a) * (b - a)); break; }
      a = b;
    }
    return { m, x: th.off * rem * Math.cos(th.from), y: th.off * rem * Math.sin(th.from), h, s: 1 + 0.2 * h };
  }
  // A die that is not thrown yet lies on a corner's five faces, so no number is "the one on top". Which corner and how it is
  // turned come from the decision and the seat.
  function diceLying(key) {
    const r = diceRandom(diceSeed(key)), c = D20.corners[Math.min(11, Math.floor(r() * 12))], yaw = r() * 2 * Math.PI;
    const l = Math.hypot(c[1], c[0]);
    return { m: turnTimes(turnAbout(0, 0, 1, yaw), turnAbout(c[1] / l, -c[0] / l, 0, Math.acos(Math.max(-1, Math.min(1, c[2]))))), x: 0, y: 0, h: 0, s: 1 };
  }
  const diceLit = z => Math.min(1, 0.34 + 0.86 * Math.max(0, z));   // how bright a face is, from how far it faces the candle

  // ---- drawing ----
  // The face pictures: one sheet, 5 x 4, number 1 first. Until it has arrived the same die is drawn with plain shapes and
  // numerals, in the same pose: never a blank face, never a made-up number.
  const diceArt = { img: null, small: null, asked: false };
  const diceLive = [];
  let diceRaf = 0;
  function loadDice() {
    if (diceArt.asked) return;
    diceArt.asked = true;
    const i = new Image();
    i.onload = () => {
      diceArt.img = i;
      // A half-size copy for screens that draw the die small: shrinking a picture a lot in one go makes it gritty.
      try {
        const c = document.createElement('canvas');
        c.width = i.naturalWidth >> 1; c.height = i.naturalHeight >> 1;
        const x = c.getContext('2d');
        x.imageSmoothingQuality = 'high';
        x.drawImage(i, 0, 0, c.width, c.height);
        diceArt.small = c;
      } catch (e) { diceArt.small = null; }
      diceLive.forEach(c => { if (c.isConnected) paintDie(c, performance.now()); });
    };
    i.src = AT + 'icon/dice/faces.png';
  }
  // spec: { key, value, t0 } for a thrown die (t0 = when it was thrown, on this phone's clock; null = it lies at rest), or
  // { lying: key } for one that waits to be thrown. radius = the die's radius in CSS pixels.
  function dieCanvas(spec, radius) {
    const c = document.createElement('canvas'), w = Math.round(radius * DIE_WIDE), t = Math.round(radius * DIE_TALL), dpr = Math.max(1, Math.min(3, window.devicePixelRatio || 1));
    c.className = 'diec';
    c.setAttribute('aria-hidden', 'true');
    c.width = Math.round(w * dpr); c.height = Math.round(t * dpr);
    c.style.width = w + 'px'; c.style.height = t + 'px';
    loadDice();
    c._die = Object.assign({ radius, dpr, th: spec.lying ? null : diceThrow(spec.key, spec.value) }, spec);
    paintDie(c, performance.now());
    diceLive.push(c);
    if (c._die.moving && !diceRaf) diceRaf = requestAnimationFrame(diceTick);
    return c;
  }
  function diceTick(now) {
    diceRaf = 0;
    let busy = false;
    for (let i = diceLive.length - 1; i >= 0; i--) {
      const c = diceLive[i];
      if (!c.isConnected) { diceLive.splice(i, 1); continue; }
      if (c._die.moving) { paintDie(c, now); busy = busy || c._die.moving; }
    }
    if (busy) diceRaf = requestAnimationFrame(diceTick);
  }
  function paintDie(c, now) {
    const d = c._die;
    const u = d.lying ? 1 : d.t0 === null || reducedMotion() ? 1 : Math.max(0, Math.min(1, (now - d.t0) / TUMBLE));
    const pose = d.lying ? diceLying(d.lying) : dicePose(d.th, u);
    d.moving = u < 1;
    drawDie(c.getContext('2d'), c.width, c.height, pose, d.radius * d.dpr);
    // What was drawn, for the page checks: the same die must give the same line on every device.
    c.setAttribute('data-u', u.toFixed(3));
    if (!d.moving) c.setAttribute('data-pose', poseLine(pose));
  }
  const poseLine = p => [p.x, p.y, p.h].concat(p.m).map(v => (Math.round(v * 1000) / 1000 || 0).toFixed(3)).join(' ');
  function drawDie(g, wide, tall, pose, R) {
    const m = pose.m, S = R * pose.s, cx = wide / 2 + pose.x * R, cy = tall / 2 - pose.y * R;
    const sheet = diceArt.img, small = diceArt.small && DIE_SPAN * S < 110 ? diceArt.small : null, pic = small || sheet;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.clearRect(0, 0, wide, tall);
    // its shadow on the table: plain and dark, further away and fainter the higher the die is
    g.fillStyle = 'rgba(0,0,0,' + (0.5 / (1 + 1.5 * pose.h)).toFixed(3) + ')';
    g.beginPath();
    g.arc(cx + (0.06 + 0.3 * pose.h) * R, cy + (0.08 + 0.3 * pose.h) * R, 0.9 * R, 0, 2 * Math.PI);
    g.fill();
    const top = D20.edge / Math.sqrt(3), grow = (top / 2 + DIE_RIM) / (top / 2);   // the triangle, grown by the rim
    for (let n = 0; n < 20; n++) {
      const f = D20.faces[n];
      const nz = m[6] * f.nor[0] + m[7] * f.nor[1] + m[8] * f.nor[2];
      if (nz <= 0.01) continue;                                              // it faces away
      const nx = m[0] * f.nor[0] + m[1] * f.nor[1] + m[2] * f.nor[2], ny = m[3] * f.nor[0] + m[4] * f.nor[1] + m[5] * f.nor[2];
      const lit = diceLit(nx * DIE_LIGHT[0] + ny * DIE_LIGHT[1] + nz * DIE_LIGHT[2]);
      const px = cx + (m[0] * f.mid[0] + m[1] * f.mid[1] + m[2] * f.mid[2]) * S, py = cy - (m[3] * f.mid[0] + m[4] * f.mid[1] + m[5] * f.mid[2]) * S;
      const rx = m[0] * f.right[0] + m[1] * f.right[1] + m[2] * f.right[2], ry = -(m[3] * f.right[0] + m[4] * f.right[1] + m[5] * f.right[2]);
      const ux = m[0] * f.up[0] + m[1] * f.up[1] + m[2] * f.up[2], uy = -(m[3] * f.up[0] + m[4] * f.up[1] + m[5] * f.up[2]);
      // From here on one unit is one die radius on this face: x along the numeral, y DOWN it.
      g.setTransform(S * rx, S * ry, -S * ux, -S * uy, px, py);
      if (pic) {
        const t = pic.width / 5;
        g.drawImage(pic, (n % 5) * t, Math.floor(n / 5) * t, t, t, -DIE_SPAN / 2, -DIE_SPAN / 2 - DIE_LIFT, DIE_SPAN, DIE_SPAN);
      } else {
        g.fillStyle = '#d6c7a1';
        g.beginPath(); g.moveTo(0, -top); g.lineTo(-D20.edge / 2, top / 2); g.lineTo(D20.edge / 2, top / 2); g.closePath(); g.fill();
        g.lineWidth = 0.07; g.lineJoin = 'round'; g.strokeStyle = '#120d0a'; g.stroke();
        g.fillStyle = '#120d0a';
        g.save(); g.scale(0.01, 0.01);                                       // letters this small need a bigger unit
        g.font = '700 38px Georgia, "Times New Roman", serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
        g.fillText(String(n + 1), 0, 2);
        if (n === 5 || n === 8) g.fillRect(-11, 19, 22, 3.5);
        g.restore();
      }
      if (lit < 0.995) {
        g.fillStyle = 'rgba(0,0,0,' + (1 - lit).toFixed(3) + ')';
        g.beginPath(); g.moveTo(0, -top * grow); g.lineTo(-D20.edge / 2 * grow, top / 2 * grow); g.lineTo(D20.edge / 2 * grow, top / 2 * grow); g.closePath(); g.fill();
      }
    }
    g.setTransform(1, 0, 0, 1, 0, 0);
  }
  // One die in its slot. cls: '' | 'air' | 'lying' | 'out', plus ' win' or ' lose'. shown = the number for the checks and
  // the caption ('?' while it is not known or still in the air).
  function dieEl(seat, shown, cls, spec, radius) {
    const d = h('div', { class: 'die ' + seatCls(seat) + ' ' + cls, 'data-seat': seat, 'data-key': spec.key || '', 'data-value': spec.value || 0 }, dieCanvas(spec, radius), h('b', null, shown));
    d.style.width = d.style.height = Math.round(radius * 2) + 'px';
    return d;
  }
  // Checks only: the pose of any die at any moment, as the line the canvas reports.
  // paint: a canvas with that die drawn at that moment (u = 1: at rest), for preview pictures.
  window.dd2dice = { paint: (key, value, u, radius) => { const c = dieCanvas({ key, value, t0: null }, radius); drawDie(c.getContext('2d'), c.width, c.height, dicePose(c._die.th, u), radius * c._die.dpr); return c; },
    pose: (key, value, u) => poseLine(dicePose(diceThrow(key, value), u)), lying: key => poseLine(diceLying(key)), art: () => !!diceArt.img };
