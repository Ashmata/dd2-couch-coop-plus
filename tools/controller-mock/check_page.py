#!/usr/bin/env python3
"""Automated checks for the controller page: starts the mock, drives a real headless browser, prints PASS/FAIL.

Standard library only. Uses Chrome/Chromium on Linux/WSL, or Edge/Chrome when run with the Windows python.exe.

    python3 check_page.py [--shots DIR]

Exit code 0 = every check passed. Screenshots go to --shots (default: <temp>/opencode/dd2).
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import argparse, base64, json, os, re, socket, struct, subprocess, sys, tempfile, time, urllib.parse, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
BROWSERS = [
    "/usr/bin/google-chrome", "/usr/bin/chromium", "/usr/bin/chromium-browser",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
]
sys.path.insert(0, HERE)
import sealed, sync_sealed, build_page

TOKEN = "c0ffee00c0ffee00c0ffee00c0ffee00"                     # legacy (?t=) access code, for the small legacy run
KEY = sealed.key_text(bytes(range(1, 33)))                     # version 3 link key for the main run
PAGE_HOST = "dd2ss.test"   # mapped to 127.0.0.1 in the browser: a non-localhost name, so NOT a secure context (like LAN play)
CSP = ("default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; "
       "connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")
# Runs in every page before its own scripts: records Content-Security-Policy violations (kept across reloads in
# sessionStorage) and puts a counting stand-in where navigator.wakeLock would be.
EARLY = r"""
(() => {
  window.__wl = 0; window.__wlReleased = 0;
  document.addEventListener('securitypolicyviolation', e => {
    try { sessionStorage.setItem('test.csp', (sessionStorage.getItem('test.csp') || '') + e.violatedDirective + ' <- ' + e.blockedURI + '\n'); } catch (x) {}
  });
  // page_checks_lan.py: a refused "local network" permission, and a socket to the PC that never opens.
  try {
    const lna = sessionStorage.getItem('test.lna');   // headless Chrome answers 'denied' by itself, so each check says which
    if (lna && navigator.permissions) {
      const q = navigator.permissions.query.bind(navigator.permissions);
      navigator.permissions.query = d => /local-network/.test(d && d.name) ? Promise.resolve({ state: lna, onchange: null }) : q(d);
    }
    if (sessionStorage.getItem('test.wsfail') === '1') {
      window.WebSocket = function () { const s = { readyState: 0, send() {}, close() {} }; setTimeout(() => { s.readyState = 3; if (s.onclose) s.onclose({ code: 1006 }); }, 60); return s; };
    }
  } catch (x) {}
  try {
    Object.defineProperty(navigator, 'wakeLock', { configurable: true, value: { request() {
      window.__wl++;
      return Promise.resolve({ release() { window.__wlReleased++; return Promise.resolve(); }, addEventListener(t, f) { if (t === 'release') window.__wlLost = f; } });
    } } });
  } catch (x) {}
})();
"""


class Cdp:
    """Just enough WebSocket client to talk to the browser's debugging port."""

    def __init__(self, url):
        hostport, path = url[len("ws://"):].split("/", 1)
        host, port = hostport.split(":")
        self.s = socket.create_connection((host, int(port)), timeout=60)
        key = base64.b64encode(os.urandom(16)).decode()
        self.s.sendall(("GET /%s HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                        "Sec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\n\r\n" % (path, hostport, key)).encode())
        head = b""
        while b"\r\n\r\n" not in head:
            head += self.s.recv(1)
        if b" 101 " not in head:
            raise RuntimeError("debug port refused: %r" % head[:80])
        self.n = 0

    def _read(self, count):
        out = b""
        while len(out) < count:
            chunk = self.s.recv(count - len(out))
            if not chunk:
                raise RuntimeError("browser closed the debug connection")
            out += chunk
        return out

    def _recv(self):
        data = b""
        while True:
            b0, b1 = self._read(2)
            n = b1 & 0x7F
            if n == 126:
                n = struct.unpack(">H", self._read(2))[0]
            elif n == 127:
                n = struct.unpack(">Q", self._read(8))[0]
            data += self._read(n)
            if b0 & 0x80:
                return json.loads(data.decode("utf-8")) if (b0 & 0x0F) in (0, 1) else None

    def call(self, method, **params):
        self.n += 1
        payload = json.dumps({"id": self.n, "method": method, "params": params}).encode()
        mask, n = os.urandom(4), len(payload)
        head = bytes([0x81]) + (bytes([0x80 | n]) if n < 126 else bytes([0xFE]) + struct.pack(">H", n) if n < 65536
                                else bytes([0xFF]) + struct.pack(">Q", n))
        self.s.sendall(head + mask + bytes(b ^ mask[i & 3] for i, b in enumerate(payload)))
        while True:
            msg = self._recv()
            if msg and msg.get("id") == self.n:
                if "error" in msg:
                    raise RuntimeError(str(msg["error"]))
                return msg["result"]

    def js(self, expression):
        r = self.call("Runtime.evaluate", expression=expression, awaitPromise=True, returnByValue=True)
        if "exceptionDetails" in r:
            raise RuntimeError("page script failed: " + json.dumps(r["exceptionDetails"])[:400])
        return r["result"].get("value")


HELPERS = r"""
window.__t = {
  scr: () => document.getElementById('screen').getAttribute('data-screen'),
  text: () => document.getElementById('screen').innerText,
  q: s => [...document.querySelectorAll(s)],
  until: async (fn, ms) => { const end = Date.now() + ms; while (Date.now() < end) { try { if (fn()) return true; } catch (e) {} await new Promise(r => setTimeout(r, 40)); } return false; },
  skill: n => __t.q('button[data-skill]').find(b => b.textContent.includes(n)),
  // .click() on a target or a card means "use it": the first press looks, the second chooses
  target: id => (e => { if (e) { const c = HTMLElement.prototype.click; e.click = () => { c.call(e); c.call(e); }; } return e; })(document.querySelector('button[data-target="' + id + '"]')),
  legal: () => __t.q('button[data-target]:not(:disabled)').map(b => +b.getAttribute('data-target')),
  log: () => __t.q('#log li').map(li => li.textContent),
  names: sel => __t.q(sel + ' .slot').map(s => { const n = s.querySelector('.nm'); return n ? n.textContent.replace('▶ ', '') : '-'; }),
  tile: id => document.querySelector('[data-tile="' + id + '"]'),
  slot: n => document.querySelector('[data-slot="' + n + '"]'),
  one: s => document.querySelector(s),
  sheet: () => document.getElementById('sheet').hidden ? null : document.getElementById('sheet').innerText,
  eq: () => (document.getElementById('eqcount') || {}).textContent,
  on: id => __t.tile(id).getAttribute('aria-pressed') === 'true',
  dlog: () => __t.log().join('\n'),
  type: (sel, v) => { const i = document.querySelector(sel); i.value = v; i.dispatchEvent(new Event('input', { bubbles: true })); },
  views: () => __t.log().filter(l => l.includes('< view')),
  opt: id => (e => { if (e) { const c = HTMLElement.prototype.click; e.click = () => { c.call(e); c.call(e); }; } return e; })(document.querySelector('[data-opt="' + id + '"]')),
  opts: () => __t.q('#opts [data-opt]').map(b => b.getAttribute('data-opt')),
  picks: id => [...__t.opt(id).querySelectorAll('.picks .sb')].map(x => x.innerText.replace(/\s+/g, ' ').trim()),
  mineOpt: () => __t.q('#opts .opt.mine').map(b => b.getAttribute('data-opt')),
  dice: () => { const d = document.getElementById('dice'); return d ? { stage: d.getAttribute('data-stage'), round: +d.getAttribute('data-round'),
    values: __t.q('#dice .die').map(x => x.getAttribute('data-seat') + ':' + x.querySelector('b').textContent), status: document.getElementById('dstatus').textContent } : null; },
  // every die on the page: what it shows and how it lies (data-pose appears once it is at rest or lies unthrown)
  dies: (box) => __t.q((box || '#dice') + ' .die').map(x => { const c = x.querySelector('canvas.diec'), r = x.getBoundingClientRect(); return { seat: +x.getAttribute('data-seat'), key: x.getAttribute('data-key'),
    value: +x.getAttribute('data-value'), cls: x.className.replace(/\bs\d\b/, '').trim().replace(/\s+/g, ' '), u: c ? +c.getAttribute('data-u') : null, pose: c ? c.getAttribute('data-pose') : null,
    box: [Math.round(r.left), Math.round(r.top), Math.round(r.width), Math.round(r.height)] }; }),
  // true when the picture has something drawn at the middle of that die's canvas: [red, green, blue, alpha] there
  dieInk: (x) => { const c = x.querySelector('canvas.diec'); return [...c.getContext('2d').getImageData(c.width >> 1, c.height >> 1, 1, 1).data]; },
  aboveTabs: sel => { const e = document.querySelector(sel); return !!e && e.getBoundingClientRect().bottom <= document.getElementById('dock').getBoundingClientRect().top + 0.5; },
  press: (sel, type) => document.querySelector(sel).dispatchEvent(new PointerEvent(type, { bubbles: true })),
  metrics: () => {
    const w = window.innerWidth, de = document.documentElement;
    const vis = e => e.offsetParent !== null;
    return {
      scroll: de.scrollWidth > de.clientWidth,
      wide: __t.q('main *').filter(vis).filter(e => e.getBoundingClientRect().right > w + 0.5 || e.getBoundingClientRect().left < -0.5).map(e => e.tagName + '.' + e.className).slice(0, 5),
      small: __t.q('button').filter(b => !b.closest('#dock')).filter(vis).map(b => [(b.id || b.textContent.trim()).slice(0, 24), Math.round(b.getBoundingClientRect().height * 10) / 10]).filter(x => x[1] < 44),
      buttons: __t.q('button').filter(vis).length
    };
  }
};
"""

results = []
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")   # Windows consoles default to a narrow code page
except Exception:
    pass


def check(name, ok, detail=""):
    results.append(bool(ok))
    print(("PASS  " if ok else "FAIL  ") + name + ("" if ok or detail == "" else "   -> " + str(detail)[:300]), flush=True)
    return ok


def free_port():
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
    s.close()
    return port


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--shots", default=os.path.join(tempfile.gettempdir(), "opencode", "dd2"))
    ap.add_argument("--browser", default="")
    a = ap.parse_args()
    browser = a.browser or next((b for b in BROWSERS if os.path.exists(b)), None)
    if not browser:
        print("no Chrome, Chromium or Edge found")
        return 2
    os.makedirs(a.shots, exist_ok=True)
    count, failures = sealed.self_check()
    check("Python sealed channel matches the shared crypto vectors (%d checks)" % count, failures == [], failures)
    check("sealed.js inside the page is byte-identical to src/Plugin/Web/page-parts/sealed.js", sync_sealed.check() == "", sync_sealed.check())
    check("the page is exactly what build_page.py makes from src/Plugin/Web/page-parts", build_page.check() == "", build_page.check())
    port, port2, dport = free_port(), free_port(), free_port()
    base = "http://%s:%d" % (PAGE_HOST, port)                 # where the browser loads the page from
    ctl_at = ["http://127.0.0.1:%d" % port]                   # where this script reaches the mock's control address
    common = ["--hold", "--start", "lobby", "--approve-ms", "900", "--hello-deadline", "2"]
    mock = subprocess.Popen([sys.executable, os.path.join(HERE, "mock_server.py"), "--port", str(port), "--key", KEY] + common,
                            stdout=subprocess.DEVNULL)
    mock2 = subprocess.Popen([sys.executable, os.path.join(HERE, "mock_server.py"), "--port", str(port2), "--wire", "legacy", "--token", TOKEN]
                             + common, stdout=subprocess.DEVNULL)
    profile = throwaway.profile("dd2ss-page-check-")
    proc = subprocess.Popen([browser, "--headless=new", "--disable-gpu", "--no-first-run", "--no-sandbox", "--hide-scrollbars",
                             "--disable-background-timer-throttling", "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding",
                             "--host-resolver-rules=MAP %s 127.0.0.1, MAP dd2pc.local 127.0.0.1" % PAGE_HOST,   # dd2pc.local: a home address (page_checks_lan.py)
                             "--disable-features=WebRtcHideLocalIpsWithMdns",   # screen share: the two tabs find each other by plain address
                             "--remote-debugging-port=%d" % dport, "--user-data-dir=" + profile, "about:blank"],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def ctl(**kw):
        return json.loads(urllib.request.urlopen(ctl_at[0] + "/ctl?" + urllib.parse.urlencode(kw), timeout=5).read())

    def log():
        return json.loads(urllib.request.urlopen(ctl_at[0] + "/ctl/log", timeout=5).read())

    try:
        target = None
        for _ in range(150):
            try:
                tabs = json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % dport, timeout=2).read())
                target = next(t for t in tabs if t.get("type") == "page")
                ctl()
                break
            except Exception:
                time.sleep(0.2)
        if not target:
            print("browser or mock did not start")
            return 2
        cdp = Cdp(target["webSocketDebuggerUrl"])
        cdp.call("Page.enable")
        cdp.call("Runtime.enable")
        cdp.call("Page.addScriptToEvaluateOnNewDocument", source=EARLY)
        try:
            cdp.call("Emulation.setFocusEmulationEnabled", enabled=True)   # headless Edge on Windows otherwise reports the page as hidden
        except Exception:
            pass
        csp_seen = []

        def csp_ok(label):
            """No Content-Security-Policy violation on the current origin since it was first opened."""
            found = cdp.js("sessionStorage.getItem('test.csp') || ''")
            csp_seen.append(found)
            check(label + ": no Content-Security-Policy violations", found == "", found)

        def viewport(w, h, mobile):
            cdp.call("Emulation.setDeviceMetricsOverride", width=w, height=h, deviceScaleFactor=2 if mobile else 1, mobile=mobile)
            cdp.call("Emulation.setTouchEmulationEnabled", enabled=mobile)

        def go(url):
            cdp.call("Page.navigate", url=url)
            time.sleep(0.8)
            cdp.js(HELPERS)

        def until(expr, ms=4000):
            return cdp.js("__t.until(() => (%s), %d)" % (expr, ms))

        def key(k, code, vk, modifiers=0):
            for kind in ("rawKeyDown", "keyUp"):
                cdp.call("Input.dispatchKeyEvent", type=kind, key=k, code=code, windowsVirtualKeyCode=vk, modifiers=modifiers)
            time.sleep(0.15)

        timings = []

        def wait_acts(n, ms=4000):
            end = time.time() + ms / 1000.0
            while time.time() < end and len(log()["acts"]) < n:
                time.sleep(0.05)
            return log()["acts"]

        def shot(name):
            path = os.path.join(a.shots, name)
            with open(path, "wb") as f:
                f.write(base64.b64decode(cdp.call("Page.captureScreenshot", format="png")["data"]))
            return path

        def my_turn(hero=271, name="Vann"):
            ctl(mode="ok", delay=0, clear=1, goto="hero:%d" % hero)
            return until("__t.scr() === 'turn' && document.getElementById('head').innerText.includes(%s) && !document.getElementById('state')" % json.dumps(name))

        def metrics(label):
            m = cdp.js("__t.metrics()")
            check(label + ": no horizontal scrolling at 360x640", not m["scroll"] and not m["wide"], m)
            check(label + ": every button at least 44 px tall (%d buttons)" % m["buttons"], not m["small"] and m["buttons"] > 0, m["small"])

        # ================= the checks, one file per feature (page_checks_*.py), in this order =================
        # They share this browser and these mocks; t carries the helpers above, and screenshot paths on to the summary.
        import types, page_checks_play, page_checks_players, page_checks_screens, page_checks_manage, page_checks_decisions, page_checks_comfort, page_checks_extras, page_checks_typed_code, page_checks_sealed, page_checks_host_claim, page_checks_lan, page_checks_words
        page_checks_words.run(check)
        t = types.SimpleNamespace(CSP=CSP, HELPERS=HELPERS, KEY=KEY, base=base, cdp=cdp, check=check, csp_ok=csp_ok, ctl=ctl, ctl_at=ctl_at,
                                  go=go, key=key, log=log, metrics=metrics, my_turn=my_turn, shot=shot, timings=timings, until=until, viewport=viewport, wait_acts=wait_acts)
        page_checks_play.run(t)
        page_checks_players.run(t)
        page_checks_screens.run(t)
        page_checks_manage.run(t)
        page_checks_decisions.run(t)
        page_checks_comfort.run(t)
        page_checks_extras.run(t)
        page_checks_typed_code.run(t)
        page_checks_sealed.run(t)
        page_checks_host_claim.run(t)
        page_checks_extras.run_drive(t)
        bag_shot, code_shot, comfort_shot, desk_heroes_shot, desk_shot, dibs_shot, door_shot, gloss_shot, heroes_shot, icon_shot, moment_shot, phone_shot, ping_shot, sell_shot, shots_dec, upnext_shot, wish_shot = \
            t.bag_shot, t.code_shot, t.comfort_shot, t.desk_heroes_shot, t.desk_shot, t.dibs_shot, t.door_shot, t.gloss_shot, t.heroes_shot, t.icon_shot, t.moment_shot, t.phone_shot, t.ping_shot, t.sell_shot, t.shots_dec, t.upnext_shot, t.wish_shot

        # ---------- bye ----------
        ctl(clear=1)
        ctl(bye="This seat was opened on another device.")
        check("bye -> closed screen with the host's message",
              until("__t.scr() === 'bye'") and "opened on another device" in cdp.js("__t.text()"), cdp.js("__t.text()"))
        time.sleep(4.0)
        lg = log()
        check("bye -> no automatic reconnect", lg["conns"] == 0 and len(lg["hellos"]) == 0, lg)
        cdp.js("document.getElementById('again').click()")
        check("'Connect again' button reconnects on request", until("__t.scr() === 'turn'", 5000), cdp.js("__t.scr()"))

        errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
        check("no script errors in the page's debug log", not errors, errors)

        check("nothing failed to open on the host side during the whole run", log()["sealed_errors"] == [], log()["sealed_errors"])
        csp_ok("end of main run")

        # ---------- no access code ----------
        cdp.js("localStorage.clear(); sessionStorage.clear()")
        go(base + "/")
        check("no link -> asks for the code or the full link, no connection", cdp.js("__t.scr()") == "code" and "Type the code from the host's screen." in cdp.js("__t.text()")
              and "Or open the full link from the host, or scan the code on their screen." in cdp.js("__t.text()"), cdp.js("__t.text()"))
        cdp.call("Page.navigate", url=base + "/#k=tooShort")
        time.sleep(1.0)
        cdp.js(HELPERS)
        check("cut-off link -> says so, offers the code field, does not connect", cdp.js("__t.scr()") == "code" and "incomplete" in cdp.js("__t.text()"), cdp.js("__t.text()"))

        # ================= the same-Wi-Fi page and Chrome's local network permission (page_checks_lan.py) =================
        page_checks_lan.run(t)

        # ================= screen share: Watch box, watch link page (share_checks.py, mock_share.py) =================
        import share_checks, types
        shots_share = share_checks.run(types.SimpleNamespace(cdp=cdp, Cdp=Cdp, ctl=ctl, log=log, check=check, go=go, until=until, shot=shot,
                                                             viewport=viewport, base=base, port=port, dport=dport))

        # ================= secure context (http://127.0.0.1 counts as one): wake lock =================
        sec = "http://127.0.0.1:%d" % port
        ctl(clear=1, goto="lobby")
        go(sec + "/#k=" + ctl()["key"])
        cdp.js("document.getElementById('name').value = 'Ash'; document.getElementById('join').click()")
        check("secure-context run: joins", until("__t.scr() === 'lobby'", 8000) and cdp.js("window.isSecureContext === true")
              and "secure context: yes" in cdp.js("__t.dlog()"), cdp.js("__t.scr()"))
        check("in the game: the screen is kept on at once, so the phone does not drop out", until("window.__wl === 1", 4000), cdp.js("window.__wl"))
        ctl(goto="hero:271")
        check("my turn on a secure page: screen wake lock requested once", until("__t.scr() === 'turn' && window.__wl === 1", 5000), cdp.js("window.__wl"))
        ctl(goto="partner")
        time.sleep(1)
        check("turn over: the screen stays on", cdp.js("window.__wlReleased") == 0 and cdp.js("window.__wl") == 1,
              [cdp.js("window.__wl"), cdp.js("window.__wlReleased")])
        cdp.js("window.__wlLost(); document.dispatchEvent(new Event('visibilitychange')); 1")
        check("the phone let the screen go dark while away: back on screen, the wake lock is asked for again", until("window.__wl === 2", 3000), cdp.js("window.__wl"))
        cdp.js("document.dispatchEvent(new Event('resume')); 1")
        check("an installed app the phone froze and resumed checks the line at once", until("__t.dlog().includes('app resumed')", 2000))
        # Installable app (relay/README.md): only on the relay's /g/<room>/ address. On the mod's own page: nothing of it.
        check("app: on the mod's own page no manifest, no service worker, no install or start-screen button",
              cdp.js("!document.querySelector('link[rel=manifest]') && !document.getElementById('ioshint')"
                     " && document.getElementById('installBtn').hidden && document.getElementById('startBtn').hidden")
              and cdp.js("navigator.serviceWorker.getRegistrations().then(r => r.length)") == 0)
        src = open(os.path.join(HERE, "..", "..", "src", "Plugin", "Web", "page", "index.html"), encoding="utf-8").read()
        check("haptics: every vibration goes through the Vibration setting (one call to navigator.vibrate)", src.count("navigator.vibrate(") == 1)
        csp_ok("secure-context run")

        # ================= legacy link (?t=) against a host that does not seal =================
        ctl_at[0] = "http://127.0.0.1:%d" % port2
        base2 = "http://%s:%d" % (PAGE_HOST, port2)
        go(base2 + "/?t=" + TOKEN)
        check("legacy: asks for a name, code removed from the address bar", cdp.js("__t.scr()") == "name" and cdp.js("location.href") == base2 + "/")
        cdp.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        check("legacy: pending -> lobby", until("__t.scr() === 'lobby'", 8000), cdp.js("__t.scr()"))
        h = log()["hellos"]
        check("legacy: plain hello without connection id or anything else", len(h) == 1 and h[0]["wire"] == "legacy" and "peer_ok" not in h[0] and h[0]["extra"] == [], h)
        check("legacy: no lock in the footer, debug log says so",
              cdp.js("document.getElementById('lock').hidden") and "legacy link (not sealed)" in cdp.js("__t.dlog()"))
        ctl(clear=1, goto="hero:271")
        until("__t.scr() === 'turn'", 5000)
        cdp.js("__t.skill('Wicked Slice').click()")
        cdp.js("__t.target(279).click()")
        acts = wait_acts(1)
        check("legacy: order goes through", until("__t.text().includes('Done. Watch the Shared Screen')") and len(acts) == 1 and acts[0]["target"] == 279, acts)
        ctl(goto="hero:274")
        cdp.call("Page.reload")
        time.sleep(0.8)
        cdp.js(HELPERS)
        check("legacy: refresh returns to the game with the stored code", until("__t.scr() === 'turn'", 6000) and log()["hellos"][-1]["known"])
        ctl(drop=1)
        check("legacy: reconnects after a drop", until("__t.scr() === 'reconnecting'", 3000) and until("__t.scr() === 'turn'", 9000))
        errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
        check("legacy: no script errors", not errors, errors)
        csp_ok("legacy run")

        print("\nview timings (headless browser on this PC):\n  " + "\n  ".join(timings).replace("after -1.0 ms", "not measured (this headless browser drew no frames)"))
        print("\nscreenshots:\n  " + "\n  ".join([phone_shot, desk_shot, icon_shot, heroes_shot, bag_shot, desk_heroes_shot, comfort_shot, upnext_shot, gloss_shot, moment_shot, door_shot, ping_shot, dibs_shot, wish_shot, sell_shot, code_shot, t.host_claim_shot, t.host_stale_shot, t.lan_tip_shot, t.lan_blocked_shot] + shots_dec + shots_share))
    finally:
        proc.terminate()
        mock.terminate()
        mock2.terminate()
    print("\nRESULT: %d passed, %d failed" % (results.count(True), results.count(False)))
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
