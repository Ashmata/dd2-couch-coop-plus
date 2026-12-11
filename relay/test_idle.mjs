// Rooms close by themselves, tested with short times. Started by test_relay.py against a relay run with
// wrangler dev --var ROOM_IDLE_MS:3000 --var ROOM_AGE_MS:9000.   node test_idle.mjs <relay> <page id>
const [, , base, page, idle = 3000, age = 9000] = process.argv;
const IDLE = Number(idle), AGE = Number(age), ws = base.replace(/^http/, 'ws'), kid = 'CCCCCCCCCCC';
const { createHash } = await import('node:crypto');
function roomOf(secret) {
  const hash = createHash('sha256').update('dd2-relay-room:' + secret).digest();
  let bits = '', room = '';
  for (const b of hash) bits += b.toString(2).padStart(8, '0');
  for (let i = 0; i < 16; i++) room += 'abcdefghijklmnopqrstuvwxyz234567'[parseInt(bits.slice(i * 5, i * 5 + 5), 2)];
  return room;
}
const ok = (name, good, why = '') => console.log((good ? 'ok ' : 'no ') + name + (good ? '' : ' ' + JSON.stringify(why)));
const nap = ms => new Promise(r => setTimeout(r, ms));
const closed = s => new Promise(r => { s.addEventListener('close', e => r({ code: e.code, at: Date.now() })); s.addEventListener('error', () => r({ code: 'refused', at: Date.now() })); });
const opened = s => new Promise((r, no) => { s.addEventListener('open', r); s.addEventListener('error', () => no(new Error('could not connect'))); });
// The moment a room closes, its address says the host is not here (503). The close itself can reach Node later.
async function gone(secret, from) {
  while (Date.now() - from < 30000) {
    if ((await fetch(`${base}/g/${roomOf(secret)}/`)).status === 503) return Date.now() - from;
    await nap(250);
  }
  return 'never';
}
const near = (t, want) => typeof t === 'number' && t >= want - 500 && t < want + 2500;
async function host(secret) {
  const h = new WebSocket(`${ws}/host?page=${page}&kid=${kid}&n=1&v=1`, { headers: { Authorization: 'Bearer ' + secret } }), end = closed(h);
  await opened(h);
  return { h, end, at: Date.now() };
}
async function guest(secret) {
  const g = new WebSocket(`${ws}/g/${roomOf(secret)}/ws?kid=${kid}`, { headers: { Origin: base } }), end = closed(g);
  await opened(g);
  return { g, end };
}

// Three rooms side by side, so the whole test takes about as long as the age limit.
const alone = (async () => {
  const secret = 'I'.repeat(43), a = await host(secret), t = await gone(secret, a.at), end = await a.end;
  ok('a room nobody joins closes after the quiet time, and tells the host why', near(t, IDLE) && end.code === 4410, [t, end.code]);
})();
const left = (async () => {
  const secret = 'J'.repeat(43), a = await host(secret);
  await nap(500);
  const b = await guest(secret);
  await nap(IDLE + 1500);
  ok('a room with a guest stays open past the quiet time', (await fetch(`${base}/g/${roomOf(secret)}/`)).status === 200);
  const from = Date.now();
  b.g.close();
  const t = await gone(secret, from), end = await a.end;
  ok('when the last guest leaves, the quiet time starts again', near(t, IDLE) && end.code === 4410, [t, end.code]);
})();
const old = (async () => {
  const secret = 'K'.repeat(43), a = await host(secret);
  await nap(500);
  const b = await guest(secret), t = await gone(secret, a.at), end = await a.end, out = await b.end;
  ok('a room in use still closes when it is too old', near(t, AGE) && end.code === 4408, [t, end.code]);
  ok('its guests are sent away with it', out.code === 1012, out.code);
})();
const deadline = setTimeout(() => { console.log('no the idle test finished in time'); process.exit(1); }, AGE + 30000);
await Promise.all([alone, left, old]);
clearTimeout(deadline);
process.exit(0);
