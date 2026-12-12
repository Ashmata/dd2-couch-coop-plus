// The relay: guests find a host's game here. One Room per host passes locked messages both ways.
// It never has the key to those messages. Plain words: relay/README.md.
import { DurableObject } from 'cloudflare:workers';
import pages from '../pages/index.json';
import { app } from './app.js';

const ROOM = /^\/g\/([a-z2-7]{16})\/(.*)$/, HALF = /^[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$/, ICON = /^icon\/[a-z0-9_]{1,64}\/[a-z0-9_]{1,64}\.png$/, KID = /^[A-Za-z0-9_-]{11}$/;
const MAX_GUESTS = 12, MAX_GUEST_TEXT = 16 * 1024, MAX_PENDING = 64, ICON_WAIT_MS = 8000;
// A guest must keep up: after ASK_AFTER characters it has to answer, and BEHIND unanswered characters end the line.
const ASK_AFTER = 1024 * 1024, BEHIND = 4 * 1024 * 1024, MAX_TEXTS_PER_10S = 1000;
// The host's side has limits too, so a made-up host cannot run up the bill: 1 MB a message, 3000 messages in 10 seconds.
// A room is closed after a day, or after an hour with no guest in it; a real game just calls again and keeps its address.
// Tests shorten both with the variables ROOM_AGE_MS and ROOM_IDLE_MS (wrangler dev --var); online they are not set.
const MAX_HOST_BYTES = 1024 * 1024, MAX_HOST_PER_10S = 3000, ROOM_AGE_MS = 24 * 60 * 60 * 1000, ROOM_IDLE_MS = 60 * 60 * 1000;
const FULL = 4503;   // close code for a guest: the room is full, or too many typed-code guests at once (the page says "The game is full right now.")
const TOO_OLD = 4408, NO_GUEST = 4410;   // close codes for the host: the room is a day old / nobody joined for an hour
// Typed codes (docs/typed-code.md): the first half finds the room for 10 minutes; at most 3 code guests at once per room.
const CODE_MS = 10 * 60 * 1000, MAX_CODE_GUESTS = 3, CLAIM_GAP_MS = 1000, CODE_ALPHABET = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';
const VERSIONS = ['1'];   // how the mod talks to the relay; a mod that says another number is told to update
const known = page => Object.hasOwn(pages, page || '');

const SAFE = { 'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer', 'Cache-Control': 'no-store' };
const plain = (status, text) => new Response(text, { status, headers: { ...SAFE, 'Content-Type': 'text/plain; charset=utf-8' } });
const say = (status, title, text) => new Response(`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>DD2 Couch Co-op+</title>
<style>body{margin:0;min-height:100vh;display:grid;place-items:center;background:#0d0b0a;color:#d9cdb8;font:18px/1.5 Georgia,serif;text-align:center}main{padding:24px;max-width:30em}h1{color:#c8a15a;font-weight:400}</style>
<main><h1>${title}</h1><p>${text}</p></main></html>`, { status, headers: { ...SAFE, 'Content-Type': 'text/html; charset=utf-8',
  'Content-Security-Policy': "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'" } });

// A host's room name is a fingerprint of its secret, so only that host can open the room and nothing needs to be stored.
async function roomOf(secret) {
  const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode('dd2-relay-room:' + secret)));
  let bits = 0, n = 0, out = '';
  for (const byte of hash) {
    bits = (bits << 8) | byte; n += 8;
    while (n >= 5 && out.length < 16) { out += 'abcdefghijklmnopqrstuvwxyz234567'[(bits >> (n - 5)) & 31]; n -= 5; }
    bits &= (1 << n) - 1;
  }
  return out;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url), socket = request.headers.get('Upgrade')?.toLowerCase() === 'websocket';
    if (request.method !== 'GET') return plain(405, 'GET only');
    const own = await app(url, env, CODE_ALPHABET);   // the start screen and the installable app's files
    if (own) return own;
    if (url.pathname === '/health') return plain(200, 'ok');
    const from = request.headers.get('CF-Connecting-IP') || 'local';
    const limit = url.pathname === '/host' || url.pathname.endsWith('/ws') || url.pathname.startsWith('/c/') ? env.CALLS : env.LOADS;
    if (!(await limit.limit({ key: from })).success) return plain(429, 'too many requests');
    if (url.pathname.startsWith('/c/')) {
      // A typed code's first half: which room? The second half stays in the fragment, which the browser keeps across the redirect.
      const half = url.pathname.slice(3).toUpperCase();
      const room = HALF.test(half) ? await (await codeDesk(env, half).fetch('https://code/find')).text() : '';
      if (!room) return say(404, 'No game has that code', 'Check the code, or ask the host for a new one.<br><br><a href="/">Try again</a>');
      return new Response(null, { status: 302, headers: { ...SAFE, Location: `/g/${room}/` } });
    }
    if (url.pathname === '/host') {
      const secret = /^Bearer ([A-Za-z0-9_-]{43})$/.exec(request.headers.get('Authorization') || '')?.[1];
      if (!socket || !secret || request.headers.has('Origin')) return plain(403, 'forbidden');   // a web page always sends Origin; the mod does not
      const page = url.searchParams.get('page'), kid = url.searchParams.get('kid') || '', n = url.searchParams.get('n') || '';
      if (!KID.test(kid) || !/^\d{1,9}$/.test(n)) return plain(400, 'bad request');
      if (!VERSIONS.includes(url.searchParams.get('v') || '1')) return turnAway(4427, 'update the mod');
      if (!known(page)) return turnAway(4426, 'unknown mod version');
      const room = await roomOf(secret);
      return env.ROOMS.get(env.ROOMS.idFromName(room)).fetch(new Request(new URL(`/host?page=${page}&kid=${kid}&n=${n}&room=${room}`, url), { headers: { Upgrade: 'websocket' } }));
    }
    const m = ROOM.exec(url.pathname);
    if (!m) return plain(404, 'not found');
    const [, room, path] = m;
    const ask = (to, headers) => env.ROOMS.get(env.ROOMS.idFromName(room)).fetch(new Request(new URL(to, url), { headers }));
    if (path === 'ws') {
      const kid = url.searchParams.get('kid') || '', code = url.searchParams.get('code');
      if (!socket || request.headers.get('Origin') !== url.origin || (code === null ? !KID.test(kid) : !HALF.test(code))) return plain(403, 'forbidden');
      return ask(code === null ? '/guest?kid=' + kid : '/guest?code=' + code, { Upgrade: 'websocket', 'X-Guest': request.headers.get('CF-Connecting-IP') || '' });
    }
    if (ICON.test(path)) return ask('/' + path);
    if (path === 'here') {   // the start screen's "Rejoin last game": is this game still on, with this link? (204 yes, 410 no)
      const kid = url.searchParams.get('kid') || '';
      const page = KID.test(kid) ? await (await ask('/here?kid=' + kid)).text() : '';
      return new Response(null, { status: known(page) ? 204 : 410, headers: SAFE });
    }
    if (path !== '') return plain(404, 'not found');
    const page = await (await ask('/page')).text();
    if (!known(page)) return say(503, 'The host\'s game is not connected', 'If they restarted the game, this link is old: ask them for a new one. Otherwise ask them to turn remote play on, then reload this page.<br><br><a href="/">Start screen</a>');
    // The page comes from here, never from the host. Only its own scripts may run; it may start the app's service worker.
    const file = await env.PAGES.fetch(new URL('/' + page + '.html', url));
    if (!file.ok) return plain(500, 'page missing');
    return new Response(file.body, { headers: { ...SAFE, 'Content-Type': 'text/html; charset=utf-8',
      'Content-Security-Policy': `default-src 'self'; script-src ${pages[page].map(h => `'sha256-${h}'`).join(' ')}; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ${url.origin.replace(/^http/, 'ws')}; worker-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'` } });
  }
};

// Lines between relay and host: one letter, a guest or request number, a colon, the rest.
//   to the host:    o = guest arrived (key id, address)   n = guest arrived with a typed code (first half, address)
//                   m = message   c = guest left   g = picture wanted   t0:<first half> = the code asked for ("t0:" = none)
//   from the host:  m = message   c = send this guest away (code)   k = new link key id   binary = a picture (4-byte number, then the file)
//                   t0: = make a typed code's first half   x0: = forget it
export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.pending = new Map();
    this.flow = new Map();   // per guest, in memory only: how far behind, how many messages
    this.ageMs = Number(env.ROOM_AGE_MS) || ROOM_AGE_MS;
    this.idleMs = Number(env.ROOM_IDLE_MS) || ROOM_IDLE_MS;
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair('p', 'q'));   // "still there?" without waking the room
  }
  host() { return this.ctx.getWebSockets('host').find(w => w.readyState === WebSocket.OPEN && !w.deserializeAttachment()?.old); }
  guest(id) { return this.ctx.getWebSockets('g' + id)[0]; }
  guests(but) { return this.ctx.getWebSockets('guest').filter(w => w !== but && w.readyState === WebSocket.OPEN); }
  number() { return crypto.getRandomValues(new Uint32Array(1))[0] >>> 1; }

  async fetch(request) {
    const url = new URL(request.url), host = this.host();
    if (url.pathname === '/page') return new Response(host?.deserializeAttachment().page || '');
    if (url.pathname === '/here') return new Response(host && host.deserializeAttachment().kid === url.searchParams.get('kid') ? host.deserializeAttachment().page : '');
    if (url.pathname.startsWith('/icon/')) return this.icon(host, url.pathname);
    const [mine, theirs] = Object.values(new WebSocketPair());
    if (url.pathname === '/host') {
      const n = Number(url.searchParams.get('n'));
      if (host && host.deserializeAttachment().n > n) return plain(409, 'a newer start is connected');
      for (const w of this.ctx.getWebSockets('host')) { w.serializeAttachment({ old: true }); shut(w, 4000, 'replaced'); }
      this.sendAllAway();
      this.ctx.acceptWebSocket(theirs, ['host']);
      theirs.serializeAttachment({ page: url.searchParams.get('page'), kid: url.searchParams.get('kid'), n, born: Date.now(), room: url.searchParams.get('room') });
      await this.wake(theirs, false);
    } else {
      const code = url.searchParams.get('code');
      // A page cannot read an HTTP status, so a guest hears "no such code" (4404) and "full" or "busy" (4503) as close codes.
      if (code !== null && (host?.deserializeAttachment().half !== code || Date.now() > host.deserializeAttachment().halfUntil)) return turnAway(4404, 'no such code');
      if (!host) return plain(503, 'no host');
      const at = host.deserializeAttachment();
      if (code === null && at.kid !== url.searchParams.get('kid')) return plain(403, 'old link');   // the host never hears of it
      if (this.ctx.getWebSockets('guest').length >= MAX_GUESTS) return turnAway(FULL, 'full');
      if (code !== null && this.ctx.getWebSockets('code').length >= MAX_CODE_GUESTS) return turnAway(FULL, 'busy');
      const id = this.number();
      this.ctx.acceptWebSocket(theirs, code === null ? ['guest', 'g' + id] : ['guest', 'g' + id, 'code']);
      theirs.serializeAttachment({ id });
      host.send(code === null ? `o${id}:${url.searchParams.get('kid')} ${request.headers.get('X-Guest') || ''}` : `n${id}:${code} ${request.headers.get('X-Guest') || ''}`);
      await this.wake(host, true);
    }
    return new Response(null, { status: 101, webSocket: mine });
  }

  // One alarm per room: when it turns a day old, or an hour after the last guest left (or the host came, if nobody did).
  // An alarm wakes a sleeping room; no timer keeps it awake.
  async wake(host, anyone) {
    const born = host?.deserializeAttachment()?.born;
    if (!born) return this.ctx.storage.deleteAlarm();
    const old = born + this.ageMs;
    await this.ctx.storage.setAlarm(anyone ? old : Math.min(old, Date.now() + this.idleMs));
  }
  async alarm() {
    const host = this.host(), born = host?.deserializeAttachment()?.born, now = Date.now();
    if (host && born && now < born + this.ageMs && this.guests().length) return this.wake(host, true);   // still in use
    const [code, why] = born && now >= born + this.ageMs ? [TOO_OLD, 'room too old'] : [NO_GUEST, 'no guest for an hour'];
    for (const w of this.ctx.getWebSockets('host')) { w.serializeAttachment({ old: true }); shut(w, code, why); }
    this.sendAllAway();
  }

  async icon(host, path) {
    if (!host || this.pending.size >= MAX_PENDING) return plain(503, 'busy');
    const id = this.number();
    const body = await new Promise(done => {
      const timer = setTimeout(() => done(null), ICON_WAIT_MS);
      this.pending.set(id, b => { clearTimeout(timer); done(b); });
      host.send(`g${id}:${path}`);
    });
    this.pending.delete(id);
    const type = pictureType(body);   // pictures only: a host can never slip in a page or a script
    return type ? new Response(body, { headers: { ...SAFE, 'Content-Type': type, 'Cache-Control': 'private, max-age=3600' } }) : plain(404, 'not found');
  }

  webSocketMessage(ws, data) {
    const at = ws.deserializeAttachment() || {};
    if (at.id !== undefined) {
      if (typeof data !== 'string' || data.length > MAX_GUEST_TEXT) return shut(ws, 1009, 'too big');
      const f = this.flowOf(at.id), now = Date.now();
      if (data[0] === '~') { if (data === f.ask) { f.ask = ''; f.sent = f.after; } return; }
      if (now - f.since > 10000) { f.since = now; f.texts = 0; }
      if (++f.texts > MAX_TEXTS_PER_10S) return shut(ws, 1013, 'too fast');
      const host = this.host();
      return host ? host.send(`m${at.id}:${data}`) : shut(ws, 1012, 'host left');
    }
    if (at.old) return;
    const f = this.flowOf('host'), now = Date.now();
    if (now - f.since > 10000) { f.since = now; f.texts = 0; }
    if (++f.texts > MAX_HOST_PER_10S || (typeof data === 'string' ? data.length : data.byteLength) > MAX_HOST_BYTES) {
      ws.serializeAttachment({ old: true });
      this.sendAllAway();
      return shut(ws, 1013, 'too much');
    }
    if (typeof data !== 'string') {
      if (data.byteLength >= 4) this.pending.get(new DataView(data).getUint32(0))?.(new Uint8Array(data, 4));
      return;
    }
    const m = /^([mcktx])(\d{1,10}):/.exec(data);
    if (m?.[1] === 'k') { const kid = data.slice(m[0].length); if (KID.test(kid)) ws.serializeAttachment({ ...at, kid }); return; }
    if (m?.[1] === 't') return this.claim(ws);
    if (m?.[1] === 'x') return this.unclaim(ws);
    const guest = m && this.guest(m[2]);
    if (!guest) return;
    const rest = data.slice(m[0].length);
    if (m[1] === 'm') this.pass(guest, Number(m[2]), rest);
    else shut(guest, /^(1000|1008|1009|1011|1012|1013|[34]\d{3})$/.test(rest) ? Number(rest) : 1011, '');
  }
  // Typed codes: a free first half for this room, held by a Code object named after it.
  async claim(ws) {
    const now = Date.now();
    if (now - (this.claimed || 0) < CLAIM_GAP_MS) return ws.send('t0:');
    this.claimed = now;
    await this.unclaim(ws);
    const room = ws.deserializeAttachment()?.room;
    for (let i = 0; room && i < 8; i++) {
      const b = crypto.getRandomValues(new Uint8Array(4)), half = Array.from(b, x => CODE_ALPHABET[x & 31]).join('');
      const r = await codeDesk(this.env, half).fetch(`https://code/claim?room=${room}`);
      if (!r.ok) continue;
      if (ws.readyState !== WebSocket.OPEN) return;
      ws.serializeAttachment({ ...ws.deserializeAttachment(), half, halfUntil: now + CODE_MS });
      return ws.send('t0:' + half);
    }
    try { ws.send('t0:'); } catch {}
  }
  async unclaim(ws) {
    const at = ws.deserializeAttachment() || {};
    if (!at.half) return;
    ws.serializeAttachment({ ...at, half: undefined, halfUntil: undefined });
    await codeDesk(this.env, at.half).fetch(`https://code/drop?room=${at.room}`);
  }
  flowOf(id) {
    if (!this.flow.has(id)) this.flow.set(id, { sent: 0, after: 0, ask: '', since: 0, texts: 0 });
    return this.flow.get(id);
  }
  pass(guest, id, text) {
    const f = this.flowOf(id);
    f.sent += text.length; f.after += text.length;
    if (f.sent > BEHIND) return shut(guest, 1013, 'too slow');
    try {
      guest.send(text);
      if (!f.ask && f.sent > ASK_AFTER) { f.ask = '~' + crypto.randomUUID(); f.after = 0; guest.send(f.ask); }
    } catch {}
  }
  async webSocketClose(ws) { shut(ws, 1000, ''); await this.left(ws); }
  async webSocketError(ws) { await this.left(ws); }
  async left(ws) {
    const at = ws.deserializeAttachment() || {};
    this.flow.delete(at.id);
    if (at.id !== undefined) {
      const host = this.host();
      try { host?.send(`c${at.id}:`); } catch {}
      if (host && !this.guests(ws).length) return this.wake(host, false);   // the room is empty again: the hour starts now
    }
    else if (!at.old) this.sendAllAway();
  }
  sendAllAway() { for (const w of this.ctx.getWebSockets('guest')) shut(w, 1012, 'host left'); }
}
// One per typed code's first half: which room it belongs to, for 10 minutes. Nothing else is kept.
export class Code extends DurableObject {
  async fetch(request) {
    const url = new URL(request.url), now = Date.now(), room = url.searchParams.get('room') || '';
    const held = await this.ctx.storage.get('held');
    const live = held && held.until > now ? held : null;
    if (url.pathname === '/find') return new Response(live ? live.room : '');
    if (url.pathname === '/claim') {
      if (!/^[a-z2-7]{16}$/.test(room) || (live && live.room !== room)) return plain(409, 'taken');
      await this.ctx.storage.put('held', { room, until: now + CODE_MS });
      await this.ctx.storage.setAlarm(now + CODE_MS);
      return plain(200, 'ok');
    }
    if (url.pathname === '/drop' && live && live.room === room) await this.ctx.storage.deleteAll();
    return plain(200, 'ok');
  }
  async alarm() { await this.ctx.storage.deleteAll(); }
}
const codeDesk = (env, half) => env.CODES.get(env.CODES.idFromName('code:' + half));

// The front page (the start screen) lives in app.js with the rest of the installable app.

// Says why in a way the mod can read: it only sees the close code.
function turnAway(code, why) {
  const [mine, theirs] = Object.values(new WebSocketPair());
  theirs.accept(); theirs.close(code, why);
  return new Response(null, { status: 101, webSocket: mine });
}
function pictureType(body) {
  const word = (at, n) => String.fromCharCode(...body.subarray(at, at + n));
  if (!body || body.length < 16) return null;
  return word(1, 3) === 'PNG' && body[0] === 137 ? 'image/png' : word(0, 4) === 'RIFF' && word(8, 4) === 'WEBP' ? 'image/webp' : null;
}
function shut(ws, code, reason) { try { ws.close(code, reason); } catch {} }
