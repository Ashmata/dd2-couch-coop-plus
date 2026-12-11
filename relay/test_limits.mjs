// The relay's own limits, with a pretend host and pretend guests. Started by test_relay.py: node test_limits.mjs <relay> <page id>
const [, , base, page] = process.argv;
const ws = base.replace(/^http/, 'ws'), secret = 'L'.repeat(43), kid = 'BBBBBBBBBBB';
const { createHash } = await import('node:crypto');
const hash = createHash('sha256').update('dd2-relay-room:' + secret).digest();
let bits = '', room = '';
for (const b of hash) bits += b.toString(2).padStart(8, '0');
for (let i = 0; i < 16; i++) room += 'abcdefghijklmnopqrstuvwxyz234567'[parseInt(bits.slice(i * 5, i * 5 + 5), 2)];

const ok = (name, good) => console.log((good ? 'ok ' : 'no ') + name);
const within = (ms, p) => Promise.race([p, new Promise(r => setTimeout(() => r('timeout'), ms))]);
const closed = s => new Promise(r => { s.addEventListener('close', e => r(e.code)); s.addEventListener('error', () => r('refused')); });
const host = (n, p = page) => new WebSocket(`${ws}/host?page=${p}&kid=${kid}&n=${n}`, { headers: { Authorization: 'Bearer ' + secret } });
const guest = () => new WebSocket(`${ws}/g/${room}/ws?kid=${kid}`, { headers: { Origin: base } });
const opened = s => new Promise((r, no) => { s.addEventListener('open', r); s.addEventListener('error', () => no(new Error('could not connect'))); });

ok('a mod that talks another way is told to update', await within(5000, closed(new WebSocket(`${ws}/host?page=${page}&kid=${kid}&n=1&v=99`, { headers: { Authorization: 'Bearer ' + secret } }))) === 4427);
ok('an unknown mod version gets its own close code', await within(5000, closed(host(1, 'constructor'))) === 4426);

const h = host(5);
await opened(h);
const arrivals = [], waiting = [];
h.onmessage = e => { if (e.data[0] === 'o') { const id = /^o(\d+):/.exec(e.data)[1]; waiting.length ? waiting.shift()(id) : arrivals.push(id); } };
const arrived = () => arrivals.length ? Promise.resolve(arrivals.shift()) : new Promise(r => waiting.push(r));

ok('an older start cannot push out a newer one', await within(5000, closed(host(4))) !== 'timeout' && h.readyState === 1);

const big = 'x'.repeat(250 * 1024);
async function feed(answer) {
  const g = guest(), end = closed(g);
  let got = 0;
  g.onmessage = e => { if (e.data[0] === '~') { if (answer) g.send(e.data); } else got++; };
  await opened(g);
  const id = await arrived();
  for (let i = 0; i < 40; i++) { h.send(`m${id}:${big}`); await new Promise(r => setTimeout(r, 25)); }
  const code = await within(answer ? 1500 : 15000, end);
  g.close();
  return { code, got };
}
const good = await feed(true), bad = await feed(false);
ok('a guest who keeps up gets everything', good.code === 'timeout' && good.got === 40);
ok('a guest who stops answering is dropped', bad.code === 1013 && bad.got < 20);

const g = guest(), end = closed(g);
await opened(g);
await arrived();
for (let i = 0; i < 1100; i++) g.send('m');
ok('a guest who floods is dropped', await within(5000, end) === 1013);
const flood = new WebSocket(`${ws}/host?page=${page}&kid=${kid}&n=1&v=1`, { headers: { Authorization: 'Bearer ' + 'F'.repeat(43) } }), over = closed(flood);
await opened(flood);
for (let i = 0; i < 3100; i++) flood.send('m1:x');
ok('a host who floods is dropped', await within(8000, over) === 1013);
process.exit(0);
