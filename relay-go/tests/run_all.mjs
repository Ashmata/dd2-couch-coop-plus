// Runs the original relay tests (relay/test_limits.mjs, test_codes.mjs, test_idle.mjs) against the Go relay, plus the
// restart test. Windows or Linux with node; the relay is started and stopped here, each with its own data folder.
//   node run_all.mjs <relay program> [page id]
// Stopping: a hard kill (a crash). The clean stop (SIGTERM) has its own driver, run_restart_linux.sh.
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const relayDir = resolve(here, '../../relay'), webDir = resolve(here, '../../src/Plugin/Web');
const exe = resolve(process.argv[2]);
const pageFile = join(webDir, 'page/index.html');
const page = process.argv[3] || createHash('sha256').update(readFileSync(pageFile)).digest('hex').slice(0, 16);
let port = 8800 + Math.floor(Math.random() * 100);
const nap = ms => new Promise(r => setTimeout(r, ms));
let yes = 0, no = 0;

function start(extraEnv = {}, dir) {
  const p = ++port, base = `http://127.0.0.1:${p}`;
  const proc = spawn(exe, ['-listen', `127.0.0.1:${p}`, '-data', dir], { env: { ...process.env, ...extraEnv }, stdio: ['ignore', 'ignore', 'inherit'] });
  return { proc, base, port: p };
}
async function up(r) {
  for (let i = 0; i < 60; i++) { try { if ((await fetch(r.base + '/health')).ok) return; } catch {} await nap(100); }
  throw new Error('the relay did not start');
}
function stop(r) { return new Promise(res => { r.proc.once('exit', res); r.proc.kill(); }); }
function node(args) {
  return new Promise(res => {
    let out = '';
    const p = spawn(process.execPath, args, { stdio: ['ignore', 'pipe', 'inherit'] });
    p.stdout.on('data', d => { out += d; process.stdout.write(d); });
    p.on('exit', code => res({ out, code }));
  });
}
function count(out) { for (const l of out.split('\n')) { if (l.startsWith('ok ')) yes++; else if (l.startsWith('no ')) no++; } }
const dataDir = () => mkdtempSync(join(tmpdir(), 'dd2-relaygo-'));

async function suite(title, script, extra, env = {}) {
  console.log(`--- ${title}`);
  const r = start(env, dataDir());
  await up(r);
  const { out } = await node([script, r.base, page, ...extra]);
  count(out);
  await stop(r);
}

await suite('test_limits.mjs (the 7 relay checks)', join(relayDir, 'test_limits.mjs'), []);
await suite('test_codes.mjs', join(relayDir, 'test_codes.mjs'), [join(webDir, 'page-parts')]);
await suite('test_idle.mjs (ROOM_IDLE_MS=3000 ROOM_AGE_MS=9000)', join(relayDir, 'test_idle.mjs'), [], { ROOM_IDLE_MS: '3000', ROOM_AGE_MS: '9000' });

console.log('--- test_restart.mjs (the relay is killed and started again on the same data folder)');
{
  const dir = dataDir(), state = join(dir, 'state.json'), env = { ROOM_IDLE_MS: '8000', ROOM_AGE_MS: '12000' };
  let r = start(env, dir);
  await up(r);
  const before = node([join(here, 'test_restart.mjs'), r.base, page, 'before', state]);
  for (let i = 0; i < 100 && !existsSync(state); i++) await nap(100);
  await nap(300);
  await stop(r);   // gone like a crash
  count((await before).out);
  await nap(2500);
  r = start(env, dir);   // another port; nothing in the room depends on it
  await up(r);
  count((await node([join(here, 'test_restart.mjs'), r.base, page, 'after', state, '12000'])).out);
  await stop(r);
}
console.log(`\n${yes} ok, ${no} no`);
process.exit(no ? 1 : 0);
