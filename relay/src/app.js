// The installable app (Ashmata, 2026-12-10: "installable web app now, app stores later"). Plain words: relay/README.md,
// "Installable app". Everything here is the same for every mod version: the start screen, the app's name card
// (manifest), its icons, a small service worker and the page it shows when the phone is offline.
// The controller page itself is never kept by the service worker: the relay hands out the page of the host's mod
// version, fresh every time, so an update can never leave a phone on an old page.

const BG = '#0d0b0a', GOLD = '#c8a15a';
const SAFE = { 'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer' };
const ICONS = new Set(['icon-192.png', 'icon-512.png', 'maskable-512.png', 'apple-touch-icon.png', 'favicon-48.png']);
const sha = async text => btoa(String.fromCharCode(...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text)))));

export const MANIFEST = JSON.stringify({
  id: '/', name: 'Couch Co-op+', short_name: 'Couch Co-op+',
  description: 'Play Darkest Dungeon II together: your phone is your controller.',
  start_url: '/', scope: '/', display: 'standalone', orientation: 'any', background_color: BG, theme_color: BG,
  icons: [
    { src: '/app/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
    { src: '/app/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any' },
    { src: '/app/maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' }
  ]
}, null, 1);

// Only pages being opened go through it, and only to show the offline page when there is no network. Nothing else is
// stored: not the controller page, not pictures, not keys. A new version of this file empties the old store.
export const SW = `// Couch Co-op+ app: makes the app installable and shows a friendly page when offline. Keeps nothing else.
const KEEP = 'dd2-offline-1';
self.addEventListener('install', e => e.waitUntil(caches.open(KEEP).then(c => c.add(new Request('/offline', { cache: 'reload' }))).then(() => self.skipWaiting())));
self.addEventListener('activate', e => e.waitUntil(caches.keys().then(ks => Promise.all(ks.filter(k => k !== KEEP).map(k => caches.delete(k)))).then(() => self.clients.claim())));
self.addEventListener('fetch', e => {
  if (e.request.mode !== 'navigate') return;   // pictures and the line to the game go straight to the network
  e.respondWith(fetch(e.request).catch(() => caches.match('/offline').then(r => r || Response.error())));
});
`;

const HEAD = `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<title>Couch Co-op+</title><meta name="theme-color" content="${BG}"><meta name="referrer" content="no-referrer">
<meta name="apple-mobile-web-app-capable" content="yes"><meta name="mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-title" content="Couch Co-op+"><meta name="apple-mobile-web-app-status-bar-style" content="black">
<link rel="manifest" href="/app.webmanifest"><link rel="icon" href="/app/favicon-48.png"><link rel="apple-touch-icon" href="/app/apple-touch-icon.png">`;
const STYLE = `body{margin:0;min-height:100vh;min-height:100dvh;display:grid;place-items:center;background:${BG};color:#d9cdb8;font:18px/1.5 Georgia,serif;text-align:center}
main{padding:24px max(16px,env(safe-area-inset-right)) calc(24px + env(safe-area-inset-bottom)) max(16px,env(safe-area-inset-left));max-width:26em;width:100%;box-sizing:border-box}
h1{color:${GOLD};font-weight:400;margin:.2em 0 .1em}img.logo{width:96px;height:96px;border-radius:20px;box-shadow:0 4px 18px #000}
p{margin:.6em 0}.dim{color:#9c8f7a;font-size:.9rem}[hidden]{display:none!important}
button,input{font:inherit;padding:12px 14px;border-radius:8px;border:1px solid #6b5a3e;background:#1a1512;color:#f0e6d2;min-height:48px;box-sizing:border-box}
button{cursor:pointer}button.big{display:block;width:100%;margin:10px 0}button.go{background:${GOLD};color:${BG};border-color:${GOLD};font-weight:700}
button:focus-visible,input:focus-visible,a:focus-visible{outline:3px solid #f0c674;outline-offset:2px}
input{width:9em;text-align:center;letter-spacing:.12em;text-transform:uppercase}#msg,#scanmsg{min-height:1.5em;color:#e07a5f}
.box{border:1px solid #3a2f26;border-radius:10px;padding:12px;margin:12px 0;background:#120d0a}
video{width:100%;max-height:50vh;border-radius:8px;background:#000}a{color:${GOLD}}
.tip{display:flex;gap:10px;align-items:center;text-align:left;font-size:.95rem}.tip span{flex:1}.tip button{min-height:44px;min-width:44px;padding:4px 10px}`;

// The start screen: also what the installed app opens on. Its only script is allowed by its hash.
const FRONT_JS = String.raw`(function () {
'use strict';
var $ = function (id) { return document.getElementById(id); };
var get = function (k) { try { return localStorage.getItem(k); } catch (e) { return null; } };
var put = function (k, v) { try { localStorage.setItem(k, v); } catch (e) {} };
var f = $('f'), i = $('code'), m = $('msg');
// Type a code: the first half finds the room, the whole code stays in the fragment (docs/typed-code.md).
f.addEventListener('submit', function (e) {
  e.preventDefault();
  var c = i.value.toUpperCase().replace(/[\s-]/g, '');
  if (!/^[ALPHABET]{8}$/.test(c)) { m.textContent = 'A code has 8 letters and digits, like K7MP-3QXD.'; return; }
  location.href = '/c/' + c.slice(0, 4) + '#c=' + c;
});
// Rejoin the last game: the controller page remembers it on this device once the host has answered.
var last = null;
try { last = JSON.parse(get('dd2ss.room') || 'null'); } catch (e) {}
if (last && typeof last.p === 'string' && /^\/g\/[a-z2-7]{16}\/$/.test(last.p) && /^[A-Za-z0-9_-]{43}$/.test(last.k || '') &&
    /^[A-Za-z0-9_-]{11}$/.test(last.kid || '') && Date.now() - (+last.t || 0) < 864e5) {
  fetch(last.p + 'here?kid=' + last.kid, { cache: 'no-store' }).then(function (r) {
    if (r.status === 204) $('rejoin').hidden = false; else $('ended').hidden = false;
  }, function () {});
}
$('rejoinBtn').addEventListener('click', function () { location.href = last.p + '#k=' + last.k; });
// Scan a code: the browser's own reader where it has one (Android Chrome, Mac), else a hint for the camera app.
var scan = { s: null, t: 0 }, v = $('video'), say = $('scanmsg');
function stopScan() {
  clearTimeout(scan.t);
  if (scan.s) scan.s.getTracks().forEach(function (t) { t.stop(); });
  scan.s = null; v.srcObject = null; v.hidden = true;
}
function where(text) {
  var u;
  try { u = new URL(text); } catch (e) { return null; }
  if (u.origin === location.origin && /^\/g\/[a-z2-7]{16}\/$/.test(u.pathname) && /^#k=[A-Za-z0-9_-]{43}(&w=1)?$/.test(u.hash)) return u.pathname + u.hash;
  if (/^https?:$/.test(u.protocol) && /#k=/.test(u.hash)) say.textContent = 'That code is for same-Wi-Fi play. Open it with your camera app instead.';
  else say.textContent = 'That is not a Couch Co-op+ code.';
  return null;
}
function look(d) {
  if (!scan.s) return;
  d.detect(v).then(function (found) {
    for (var n = 0; n < found.length; n++) { var w = where(found[n].rawValue); if (w) { stopScan(); location.href = w; return; } }
    scan.t = setTimeout(function () { look(d); }, 250);
  }, function () { scan.t = setTimeout(function () { look(d); }, 500); });
}
function noReader(text) { stopScan(); $('scanhint').hidden = false; say.textContent = text || ''; }
$('scanBtn').addEventListener('click', function () {
  $('scanbox').hidden = false; say.textContent = '';
  if (scan.s) return;
  if (!('BarcodeDetector' in window) || !navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) { noReader(); return; }
  BarcodeDetector.getSupportedFormats().then(function (fm) {
    if (fm.indexOf('qr_code') < 0) throw new Error('no qr');
    var d = new BarcodeDetector({ formats: ['qr_code'] });
    return navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' }, audio: false }).then(function (s) {
      scan.s = s; v.srcObject = s; v.hidden = false; $('scanhint').hidden = true;
      return v.play().then(function () { look(d); });
    });
  }).catch(function (e) { noReader(e && e.name === 'NotAllowedError' ? 'The camera was not allowed.' : ''); });
});
$('scanStop').addEventListener('click', function () { stopScan(); $('scanbox').hidden = true; });
document.addEventListener('visibilitychange', function () { if (document.hidden && scan.s) { stopScan(); $('scanbox').hidden = true; } });
// Install: Android and desktop Chrome or Edge offer it; an iPhone needs Share, then Add to Home Screen (said once).
var ask = null, ib = $('install');
var standalone = navigator.standalone === true || (window.matchMedia && matchMedia('(display-mode: standalone)').matches);
window.addEventListener('beforeinstallprompt', function (e) { e.preventDefault(); ask = e; ib.hidden = false; });
window.addEventListener('appinstalled', function () { ask = null; ib.hidden = true; });
ib.addEventListener('click', function () { if (!ask) return; var a = ask; ask = null; ib.hidden = true; a.prompt(); });
var ios = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
if (ios && !standalone && !get('dd2ss.ioshint')) { $('ioshint').hidden = false; put('dd2ss.ioshint', '1'); }
$('iosx').addEventListener('click', function () { $('ioshint').hidden = true; });
if ('serviceWorker' in navigator && window.isSecureContext) navigator.serviceWorker.register('/sw.js').catch(function () {});
})();`;

const FRONT_BODY = `<main>
<img class="logo" src="/app/icon-192.png" alt="" width="96" height="96"><h1>Couch Co-op+</h1>
<p>Join a Darkest Dungeon II game from your phone.</p>
<div id="rejoin" hidden><button class="big go" id="rejoinBtn">Rejoin last game</button></div>
<p class="dim" id="ended" hidden>Your last game has ended. Scan or type the new code.</p>
<button class="big" id="scanBtn">Scan a code</button>
<div class="box" id="scanbox" hidden><video id="video" playsinline muted hidden></video>
<p class="dim" id="scanhint" hidden>This browser cannot read codes here. Point your phone's camera app at the code on the Shared Screen, or type the code below.</p>
<p id="scanmsg" role="alert"></p><button id="scanStop">Close</button></div>
<form id="f" class="box"><label for="code">Type a code</label><br><input id="code" autocomplete="off" autocapitalize="characters" spellcheck="false" maxlength="12" placeholder="K7MP-3QXD" aria-describedby="msg"> <button class="go">Join</button></form>
<p id="msg" role="alert"></p>
<button class="big" id="install" hidden>Install app</button>
<div class="box tip" id="ioshint" role="note" hidden><span>Install it: tap Share, then <b>Add to Home Screen</b>.</span><button id="iosx" aria-label="Close">×</button></div>
</main>`;

const OFFLINE_JS = `document.getElementById('again').addEventListener('click',function(){location.reload();});`;
const OFFLINE_BODY = `<main><img class="logo" src="/app/icon-192.png" alt="" width="96" height="96"><h1>No connection</h1>
<p>Your phone is offline. Couch Co-op+ needs the internet to reach the game.</p><p><button class="big go" id="again">Try again</button></p>
<p><a href="/">Start screen</a></p></main>`;

let hashes;
async function scripts(alphabet) {
  if (!hashes) {
    const front = FRONT_JS.replace('ALPHABET', alphabet);
    hashes = { front, frontHash: await sha(front), offlineHash: await sha(OFFLINE_JS) };
  }
  return hashes;
}

// The routes of the app. Returns null for every other address.
export async function app(url, env, alphabet) {
  const p = url.pathname;
  if (p === '/' ) {
    const s = await scripts(alphabet);
    return new Response(`${HEAD}<style>${STYLE}</style></head><body>${FRONT_BODY}<script>${s.front}</script></body></html>`, { headers: { ...SAFE,
      'Cache-Control': 'no-store', 'Content-Type': 'text/html; charset=utf-8',
      'Content-Security-Policy': `default-src 'none'; script-src 'sha256-${s.frontHash}'; style-src 'unsafe-inline'; img-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'` } });
  }
  if (p === '/offline') {
    const s = await scripts(alphabet);
    return new Response(`${HEAD}<style>${STYLE}</style></head><body>${OFFLINE_BODY}<script>${OFFLINE_JS}</script></body></html>`, { headers: { ...SAFE,
      'Cache-Control': 'no-cache', 'Content-Type': 'text/html; charset=utf-8',
      'Content-Security-Policy': `default-src 'none'; script-src 'sha256-${s.offlineHash}'; style-src 'unsafe-inline'; img-src 'self'; manifest-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'` } });
  }
  if (p === '/app.webmanifest') return new Response(MANIFEST, { headers: { ...SAFE, 'Cache-Control': 'no-cache', 'Content-Type': 'application/manifest+json; charset=utf-8' } });
  // The browser looks for a new service worker by itself; no-cache makes sure it always gets the current one.
  if (p === '/sw.js') return new Response(SW, { headers: { ...SAFE, 'Cache-Control': 'no-cache', 'Content-Type': 'text/javascript; charset=utf-8',
    'Content-Security-Policy': "default-src 'none'; connect-src 'self'" } });
  if (p.startsWith('/app/') && ICONS.has(p.slice(5))) {
    const file = await env.PAGES.fetch(new URL(p, url));
    if (!file.ok) return null;
    return new Response(file.body, { headers: { ...SAFE, 'Content-Type': 'image/png', 'Cache-Control': 'public, max-age=86400' } });
  }
  return null;
}
