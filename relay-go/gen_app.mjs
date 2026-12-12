// Makes relay-go/assets/app.json from relay/src/app.js, so the Go relay serves exactly the same start screen,
// offline page, manifest and service worker (and the same script hashes) as the Worker. Run by build.sh.
//   node gen_app.mjs <output file>
import { writeFileSync } from 'node:fs';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const { app } = await import(pathToFileURL(resolve(here, '../relay/src/app.js')).href);
const ALPHABET = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';   // CODE_ALPHABET in relay/src/relay.js
const env = { PAGES: { fetch: async () => ({ ok: false }) } };   // icons are served by the Go program itself

const out = {};
for (const path of ['/', '/offline', '/app.webmanifest', '/sw.js']) {
  const r = await app(new URL('https://relay.invalid' + path), env, ALPHABET);
  if (!r) throw new Error('app.js has no route for ' + path);
  out[path] = { status: r.status, headers: Object.fromEntries(r.headers), body: await r.text() };
}
writeFileSync(process.argv[2], JSON.stringify(out, null, 1) + '\n');
console.log('app.json:', Object.keys(out).join(' '));
