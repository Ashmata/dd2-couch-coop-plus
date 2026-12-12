// The relay is stopped and started again on the same data folder, and the state must still be there.
// Two phases, so a driver can stop and start the relay between them (run_all.mjs does it on Windows, run_restart_linux.sh
// does it with a real SIGTERM on Linux):
//   node test_restart.mjs <relay> <page id> before <state file>   makes a game, writes what it needs to the state file
//   node test_restart.mjs <relay> <page id> after  <state file> [age ms]   checks everything after the restart
// The relay must run with ROOM_AGE_MS=12000 ROOM_IDLE_MS=8000 (or pass the age as the last argument).
import { readFileSync, writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';

const [, , base, page, phase, stateFile, ageArg = '12000'] = process.argv;
const AGE = Number(ageArg), ws = base.replace(/^http/, 'ws'), secret = 'R'.repeat(43), kid = 'RRRRRRRRRRR';
const hash = createHash('sha256').update('dd2-relay-room:' + secret).digest();
let bits = '', room = '';
for (const b of hash) bits += b.toString(2).padStart(8, '0');
for (let i = 0; i < 16; i++) room += 'abcdefghijklmnopqrstuvwxyz234567'[parseInt(bits.slice(i * 5, i * 5 + 5), 2)];

const ok = (name, good, why = '') => console.log((good ? 'ok ' : 'no ') + name + (good || why === '' ? '' : '  ' + JSON.stringify(why)));
const nap = ms => new Promise(r => setTimeout(r, ms));
const within = (ms, p) => Promise.race([p, nap(ms).then(() => 'timeout')]);
const closed = s => new Promise(r => { s.addEventListener('close', e => r({ code: e.code, at: Date.now() })); s.addEventListener('error', () => r({ code: 'refused', at: Date.now() })); });
const opened = s => new Promise((r, no) => { s.addEventListener('open', r); s.addEventListener('error', () => no(new Error('could not connect'))); });
const host = n => new WebSocket(`${ws}/host?page=${page}&kid=${kid}&n=${n}&v=1`, { headers: { Authorization: 'Bearer ' + secret } });
const guest = () => new WebSocket(`${ws}/g/${room}/ws?kid=${kid}`, { headers: { Origin: base } });
const lines = s => { const q = [], w = []; s.addEventListener('message', e => { w.length ? w.shift()(e.data) : q.push(e.data); }); return () => q.length ? Promise.resolve(q.shift()) : new Promise(r => w.push(r)); };

if (phase === 'before') {
  const h = host(5), next = lines(h);
  await opened(h);
  const born = Date.now();
  h.send('t0:');
  let half = '';
  for (let i = 0; i < 5 && !half; i++) { const m = await within(5000, next()); if (typeof m === 'string' && m.startsWith('t0:')) half = m.slice(3); }
  ok('before: the game is up and has a typed code', /^[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$/.test(half), half);
  const g = guest();
  await opened(g);
  ok('before: a guest is in the room', (await within(5000, next())).startsWith('o'));
  await nap(300);   // the database is written just behind
  writeFileSync(stateFile, JSON.stringify({ born, half }));
  // The driver stops the relay now. What the lines saw is printed for the report: 1012 = "service restart" (clean stop).
  const [hc, gc] = await Promise.all([within(8000, closed(h)), within(8000, closed(g))]);
  console.log('info host line ended with', JSON.stringify(hc.code ?? hc), '- guest line ended with', JSON.stringify(gc.code ?? gc));
  process.exit(0);
}

if (phase === 'after') {
  const { born, half } = JSON.parse(readFileSync(stateFile, 'utf8'));
  let r = await fetch(`${base}/g/${room}/`);
  ok('after: the room is remembered, but the host is not here yet', r.status === 503, r.status);
  r = await fetch(`${base}/g/${room}/here?kid=${kid}`);
  ok('after: Rejoin says no until the host is back', r.status === 410, r.status);
  r = await fetch(`${base}/c/${half}`, { redirect: 'manual' });
  ok('after: the typed code\'s first half still leads to the room', r.status === 302 && r.headers.get('location') === `/g/${room}/`, [r.status, r.headers.get('location')]);
  ok('after: an older start number is refused', await within(5000, closed(host(4))).then(c => c.code === 'refused'));

  const h = host(5), next = lines(h), end = closed(h);
  await opened(h);
  r = await fetch(`${base}/g/${room}/`);
  ok('after: the same secret gets the same room, and its page', r.status === 200 && (await r.text()).includes('<'), r.status);
  r = await fetch(`${base}/g/${room}/here?kid=${kid}`);
  ok('after: Rejoin works again', r.status === 204, r.status);
  const g = guest();
  await opened(g);
  ok('after: the phone\'s old link lets a guest in', (await within(5000, next())).startsWith('o'));
  const done = await within(AGE + 8000, end);
  const since = done.at - born;
  ok('after: the room closes on its true schedule (age from the first start, not from the restart)', done.code === 4408 && since >= AGE - 500 && since < AGE + 2500, [done.code, since]);
  process.exit(0);
}
console.log('usage: test_restart.mjs <relay> <page id> before|after <state file>');
process.exit(2);
