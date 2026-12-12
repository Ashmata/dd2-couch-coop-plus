// Typed codes through the relay (docs/typed-code.md), with a pretend host that runs the page's own CPace code as the
// game's end. Started by test_relay.py: node test_codes.mjs <relay> <page id> <folder with typedcode.js and sealed.js>
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import vm from 'node:vm';

const [, , base, page, parts] = process.argv;
const ws = base.replace(/^http/, 'ws'), secret = 'C'.repeat(43), kid = 'CCCCCCCCCCC';
const hash = createHash('sha256').update('dd2-relay-room:' + secret).digest();
let bits = '', room = '';
for (const b of hash) bits += b.toString(2).padStart(8, '0');
for (let i = 0; i < 16; i++) room += 'abcdefghijklmnopqrstuvwxyz234567'[parseInt(bits.slice(i * 5, i * 5 + 5), 2)];

// One set of typed arrays for both sides, as in a browser page (otherwise "instanceof Uint8Array" differs between the two).
const ctx = vm.createContext({ crypto: globalThis.crypto, TextEncoder, TextDecoder, setTimeout, clearTimeout, WebSocket, Uint8Array, Uint16Array, Uint32Array, Int32Array, Float64Array });
for (const f of ['sealed.js', 'typedcode.js']) vm.runInContext(readFileSync(`${parts}/${f}`, 'utf8') + `\n;this.${f === 'sealed.js' ? 'Dd2Sealed = Dd2Sealed' : 'Dd2Code = Dd2Code'};`, ctx);
const { Dd2Code: C, Dd2Sealed: S } = ctx;

const ok = (name, good, why = '') => console.log((good ? 'ok ' : 'no ') + name + (good || !why ? '' : '  [' + why + ']'));
const within = (ms, p) => Promise.race([p, new Promise(r => setTimeout(() => r('timeout'), ms))]);
const opened = s => new Promise((r, no) => { s.addEventListener('open', r); s.addEventListener('error', () => no(new Error('could not connect'))); });
const closed = s => new Promise(r => { s.addEventListener('close', e => r(e.code)); s.addEventListener('error', () => r('refused')); });
const open = u => new WebSocket(u, { headers: { Origin: base } });
const join = (code, extra = {}) => within(20000, new Promise(r => C.join(code, (err, key) => r({ err, key: key && S.b64uEncode(key) }), { room, url: `${ws}/g/${room}/ws`, open, ...extra })));

// The pretend game: answers "t0:" lines and code guests the way TypedCodeDesk does.
const link = S.b64uEncode(S.randomBytes(32));
let code = '', tagWait = null;
const runs = new Map(), arrivals = [];
const h = new WebSocket(`${ws}/host?page=${page}&kid=${kid}&n=1`, { headers: { Authorization: 'Bearer ' + secret } });
h.onmessage = e => {
  const m = /^([a-z])(\d+):(.*)$/s.exec(e.data);
  if (!m) return;
  const [, kind, id, rest] = m;
  if (kind === 't') { tagWait?.(rest); tagWait = null; }
  if (kind === 'n') {
    arrivals.push(rest);
    const run = C.hostRun(code, room);
    runs.set(id, { run, step: 0 });
    h.send(`m${id}:${run.hello()}`);
  }
  if (kind === 'm' && runs.has(id)) {
    const r = runs.get(id);
    if (r.step === 0) { r.step = 1; const a = r.run.answer(rest, link); h.send(a ? `m${id}:${a}` : `c${id}:4401`); }
    else { runs.delete(id); h.send(`c${id}:${r.run.confirm(rest) ? 1000 : 4401}`); }
  }
  if (kind === 'c') runs.delete(id);
};
await opened(h);
const ask = () => within(8000, new Promise(r => { tagWait = r; h.send('t0:'); }));

const half = await ask();
ok('the relay gives the game a first half for its code', /^[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$/.test(half), half);
code = half + 'Q7XD';

let r = await fetch(`${base}/c/${half}`, { redirect: 'manual' });
ok('the first half leads to the game', r.status === 302 && r.headers.get('location') === `/g/${room}/`, r.status + ' ' + r.headers.get('location'));
r = await fetch(`${base}/c/${half.toLowerCase()}`, { redirect: 'manual' });
ok('lower case works too', r.status === 302);
const unused = half === 'ZZZZ' ? 'YYYY' : 'ZZZZ';
r = await fetch(`${base}/c/${unused}`, { redirect: 'manual' });
ok('an unknown first half says so', r.status === 404 && (await r.text()).includes('No game has that code'));
ok('a malformed one too', (await fetch(`${base}/c/AB0I`, { redirect: 'manual' })).status === 404);

let j = await join(code.toLowerCase().slice(0, 4) + '-' + code.slice(4));
ok('the right code gets the link key through the relay', j.err === null && j.key === link, JSON.stringify(j));
ok('the game heard only the first half', arrivals.length === 1 && arrivals[0].startsWith(half + ' ') && !arrivals.join().includes('Q7XD'), arrivals.join('|'));
j = await join(half + 'Q7XE');
ok('a wrong second half gets nothing', j.err === 'wrong' && j.key === null, JSON.stringify(j));
j = await join(unused + 'Q7XD');
ok('a first half that is not live is told the code ran out', j.err === 'expired', JSON.stringify(j));
j = await join('K7MP-3QX');
ok('a short code is refused before anything is sent', j.err === 'format');

const held = [];
for (let i = 0; i < 3; i++) { const s = open(`${ws}/g/${room}/ws?code=${half}`); await opened(s); held.push(s); }
// A page cannot read an HTTP status: "busy" (and a full room) arrives as close code 4503 on an opened line.
ok('a fourth code guest at once is turned away with close code 4503', (await within(5000, closed(open(`${ws}/g/${room}/ws?code=${half}`)))) === 4503);
held.forEach(s => s.close());
await new Promise(res => setTimeout(res, 500));
ok('without Origin a code guest is refused', (await within(5000, closed(new WebSocket(`${ws}/g/${room}/ws?code=${half}`)))) === 'refused');

h.send('x0:');
await new Promise(res => setTimeout(res, 500));
r = await fetch(`${base}/c/${half}`, { redirect: 'manual' });
ok('after "forget it" the first half leads nowhere', r.status === 404, r.status);
j = await join(code);
ok('and a guest with it is told it ran out', j.err === 'expired', JSON.stringify(j));

const front = await fetch(base + '/');
const html = await front.text(), script = /<script>([\s\S]*?)<\/script>/.exec(html)?.[1] || '';
const sha = createHash('sha256').update(script).digest('base64');
ok('the front page has the code field, and its one script is allowed by hash', html.includes('id="code"') && (front.headers.get('content-security-policy') || '').includes(`'sha256-${sha}'`));
h.close();
