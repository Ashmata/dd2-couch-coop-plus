"""The relay end to end on this PC: a real browser joins a scripted game through it. Nothing goes online.

    python relay/test_relay.py <folder with wrangler installed (npm install)> [--shots DIR]
"""
import hashlib, json, os, shutil, socket, struct, subprocess, sys, time, urllib.error, urllib.request
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "tools", "integration-smoke"))
import run_smoke as rs

check, cp = rs.check, rs.cp
run_dir = os.path.abspath(sys.argv[1])
shots = sys.argv[sys.argv.index("--shots") + 1] if "--shots" in sys.argv else None


def get(url, **headers):
    try:
        with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=15) as r:
            return r.status, dict(r.headers), r.read()
    except urllib.error.HTTPError as e:
        return e.code, dict(e.headers), e.read()


def knock(port, path, *headers):
    """First line of the answer to a raw WebSocket request."""
    s = socket.create_connection(("127.0.0.1", port), 10)
    s.sendall(("GET %s HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==\r\n%s\r\n"
               % (path, port, "".join(h + "\r\n" for h in headers))).encode())
    line = s.recv(200).split(b"\r\n")[0].decode()
    s.close()
    return line


def start_relay(port, *extra):
    log = open(os.path.join(run_dir, "relay.log"), "w")
    js = os.path.join(run_dir, "node_modules", "wrangler", "bin", "wrangler.js")
    p = subprocess.Popen(["node", js, "dev", "--ip", "127.0.0.1", "--port", str(port)] + list(extra), cwd=run_dir, stdin=subprocess.DEVNULL, stdout=log, stderr=log,
                         env=dict(os.environ, CI="1", WRANGLER_SEND_METRICS="false"))
    for _ in range(120):
        try:
            if get("http://127.0.0.1:%d/health" % port)[0] == 200:
                return p
        except OSError:
            time.sleep(0.5)
    stop_relay(p)
    raise SystemExit("the relay did not start; see relay.log")


def stop_relay(p):
    subprocess.run(["taskkill", "/F", "/T", "/PID", str(p.pid)], capture_output=True) if os.name == "nt" else p.kill()


def png_size(body):
    return struct.unpack(">II", body[16:24]) if body[:8] == b"\x89PNG\r\n\x1a\n" else None


def app_checks(base, path, a):
    """The installable app (relay/README.md, "Installable app"): its files, and what the controller page does with them."""
    code, head, body = get(base + "/app.webmanifest")
    man = json.loads(body) if code == 200 else {}
    check("app: the name card says Couch Co-op+, opens standalone on the start screen, in the page's colours",
          head.get("Content-Type", "").startswith("application/manifest+json") and man.get("name") == "Couch Co-op+" and man.get("display") == "standalone"
          and man.get("start_url") == "/" and man.get("scope") == "/" and man.get("theme_color") == man.get("background_color") == "#0d0b0a", [code, head.get("Content-Type"), man])
    sizes = []
    for i in man.get("icons", []) + [{"src": "/app/apple-touch-icon.png", "sizes": "180x180"}, {"src": "/app/favicon-48.png", "sizes": "48x48"}]:
        c, h, b = get(base + i["src"])
        sizes.append(c == 200 and h.get("Content-Type") == "image/png" and "%dx%d" % (png_size(b) or (0, 0)) == i["sizes"])
    check("app: every icon is a PNG of its stated size, including a maskable one", all(sizes) and len(sizes) == 5
          and any(i.get("purpose") == "maskable" for i in man.get("icons", [])), sizes)
    check("app: only the listed icons are handed out", [get(base + p)[0] for p in ("/app/index.json", "/app/", "/app/../index.json")] == [404] * 3)
    code, head, body = get(base + "/sw.js")
    check("app: the service worker is plain script, always checked for a new version, keeps only its offline page",
          code == 200 and head.get("Content-Type", "").startswith("text/javascript") and head.get("Cache-Control") == "no-cache"
          and b"mode !== 'navigate'" in body and body.count(b"caches.open(") == 1 and b".put(" not in body, [code, head])
    code, head, body = get(base + "/offline")
    check("app: the offline page is there, with a locked-down script", code == 200 and b"No connection" in body and "sha256-" in head.get("Content-Security-Policy", ""))
    check("app: the room page lets its service worker start, nothing more", "worker-src 'self'" in get(base + path)[1].get("Content-Security-Policy", ""))
    check("app: the controller page links the name card and starts the service worker",
          a.until("!!document.querySelector('link[rel=manifest]')", 3000)
          and a.js("Promise.race([navigator.serviceWorker.ready.then(r => !!r.active), new Promise(r => setTimeout(() => r(false), 5000))])"))
    check("app: the store holds the offline page and nothing else (no controller page, no keys)",
          a.js("caches.keys().then(ks => Promise.all(ks.map(k => caches.open(k).then(c => c.keys()).then(rs => k + ':' + rs.map(r => new URL(r.url).pathname).join(',')))))") == ["dd2-offline-1:/offline"],
          a.js("caches.keys()"))
    room = json.loads(a.js("localStorage.getItem('dd2ss.room')") or "{}")
    check("app: the controller page remembers this game for 'Rejoin last game'", room.get("p") == path and room.get("k") == a.js("localStorage.getItem('dd2ss.k')"), room)
    check("app: 'is this game still on?' says yes for this link, no for another or an empty room",
          [get(base + path + "here?kid=" + room.get("kid", ""))[0], get(base + path + "here?kid=AAAAAAAAAAA")[0], get(base + path + "here")[0],
           get(base + "/g/aaaaaaaaaaaaaaaa/here?kid=" + room.get("kid", ""))[0]] == [204, 410, 410, 410])
    return room


def start_screen(base, path, a, c, link):
    """The start screen (the installed app opens on it): rejoin, a game that ended, offline. Browser c is a second device."""
    room = a.js("localStorage.getItem('dd2ss.room')")
    c.cdp.call("Page.addScriptToEvaluateOnNewDocument", source="window.__csp = []; addEventListener('securitypolicyviolation', e => __csp.push(e.violatedDirective + ' ' + e.blockedURI))")
    c.go(base + "/", 1.5)
    check("start screen: Scan, Type a code and the app's name card; no Rejoin on a device that never joined",
          c.js("!!document.getElementById('scanBtn') && !!document.getElementById('code') && document.getElementById('rejoin').hidden && !!document.querySelector('link[rel=manifest]')"))
    c.js("document.getElementById('scanBtn').click()")
    check("start screen: Scan without a code reader in this browser says to use the camera app",
          c.until("!document.getElementById('scanhint').hidden || !document.getElementById('video').hidden", 3000))
    c.js("document.getElementById('scanStop').click()")
    c.js("localStorage.setItem('dd2ss.room', %s); 1" % json.dumps(json.dumps(dict(json.loads(room), kid="AAAAAAAAAAA"))))
    c.go(base + "/", 1.5)
    check("start screen: a game that has ended (or a new link) says so instead of offering Rejoin",
          c.until("!document.getElementById('ended').hidden", 4000) and c.js("document.getElementById('rejoin').hidden"))
    c.js("localStorage.clear(); sessionStorage.clear(); localStorage.setItem('dd2ss.room', %s); 1" % json.dumps(room))
    c.go(base + "/", 1.5)
    check("start screen: the last game is still on, so Rejoin shows", c.until("!document.getElementById('rejoin').hidden", 4000))
    c.js("document.getElementById('rejoinBtn').click(); 1")
    time.sleep(2)
    c.js(cp.HELPERS)
    check("start screen: Rejoin opens the game's room with its key", c.js("location.pathname") == path and c.until("__t.scr() === 'name'", 4000)
          and c.js("localStorage.getItem('dd2ss.k')") == link.split("#k=")[1], [c.js("location.href"), c.js("__t.scr()")])
    check("start screen and room page: nothing was blocked", c.js("__csp.join(', ')") == "", c.js("__csp.join(', ')"))
    c.go(base + "/", 1.5)
    c.js("Promise.race([navigator.serviceWorker.ready, new Promise(r => setTimeout(r, 5000))]).then(() => 1)")


def main():
    subprocess.run([sys.executable, os.path.join(HERE, "build.py")], check=True)
    for name in ("src", "pages"):
        shutil.copytree(os.path.join(HERE, name), os.path.join(run_dir, name), dirs_exist_ok=True)
    shutil.copy(os.path.join(HERE, "wrangler.jsonc"), run_dir)
    subprocess.run([rs.DOTNET, "build", rs.PROJECT, "-v", "q", "--nologo"], check=True, stdout=subprocess.DEVNULL)
    exe = next(x for x in cp.BROWSERS if os.path.exists(x))
    port = cp.free_port()
    base = "http://127.0.0.1:%d" % port
    args = ("--relay", base + "/")
    relay, h, a, c = start_relay(port), None, None, None
    try:
        h = rs.Harness(cp.free_port(), args)
        link = (h.wait_line("RELAY ") or "RELAY ")[5:].strip()
        check("the mod opens the relay", bool(h.wait_line("RELAYLOG connected to the relay", 15)), h.all("RELAYLOG"))
        room = link.split("#")[0]
        path = room[len(base):]
        a = rs.Browser(exe)
        a.cdp.call("Page.addScriptToEvaluateOnNewDocument", source="window.__csp = []; addEventListener('securitypolicyviolation', e => __csp.push(e.violatedDirective + ' ' + e.blockedURI))")
        a.go(link, 2)
        check("the page opens at the game's own address, key hidden", a.js("__t.scr()") == "name" and a.js("location.href") == room, a.js("location.href"))
        a.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        check("joined through the relay once the host lets them in", a.until("__t.scr() === 'lobby'", 10000), a.js("__t.scr()"))
        check("the host sees an internet guest", bool(h.all("internet (relay)")), h.all("conn")[-4:])
        # The one dice picture left since the dice are drawn live (2026-12-11): the sheet of face numbers that dice.js loads
        # when a die is first drawn. Asked for directly here, since no dice are out in the lobby.
        code, head, body = get(room + "icon/dice/faces.png")
        with open(os.path.join(HERE, "..", "src", "Plugin", "Web", "page", "assets", "dice-faces.webp"), "rb") as f:
            check("pictures come through", code == 200 and body[8:12] == b"WEBP" and head.get("Content-Type") == "image/webp" and body == f.read(), [code, len(body)])
        check("a missing picture says so", get(room + "icon/ui/nope.png")[0] == 404)
        check("nothing on the page was blocked", a.js("__csp.join(', ')") == "", a.js("__csp.join(', ')"))
        app_checks(base, path, a)
        # The screen-share watch link (#k=...&w=1) is the same controller page in watch mode, so it carries the same
        # name card and home-screen icon under the same per-version page and script hashes (docs/screen-share.md).
        w = rs.Browser(exe)
        w.cdp.call("Page.addScriptToEvaluateOnNewDocument", source="window.__csp = []; addEventListener('securitypolicyviolation', e => __csp.push(e.violatedDirective + ' ' + e.blockedURI))")
        w.go(link + "&w=1", 2)
        check("watch link: the same page with the app's name card, home-screen icon and service worker",
              w.js("location.href") == room and w.until("!!document.querySelector('link[rel=manifest]')", 3000)
              and w.js("document.querySelector('link[rel=apple-touch-icon]').getAttribute('href')") == "/app/apple-touch-icon.png"
              and w.js("Promise.race([navigator.serviceWorker.ready.then(r => !!r.active), new Promise(r => setTimeout(() => r(false), 5000))])"),
              w.js("location.href"))
        check("watch link: in watch mode, and nothing on it was blocked", w.js("sessionStorage.getItem('dd2ss.w')") == "1" and w.js("__csp.join(', ')") == "",
              w.js("__csp.join(', ')"))
        w.close()
        a.reload()
        check("after a reload the same seat, not asked again", a.until("__t.scr() === 'lobby'", 10000) and "seat 2" in a.js("__t.text()"), a.js("__t.scr()"))
        h.say("fight")
        check("the fight shows on the phone", a.until("__t.scr() !== 'lobby'", 10000), a.js("__t.scr()"))
        if shots:
            a.shot(os.path.join(shots, "relay-fight.png"))

        # Typed codes (docs/typed-code.md): the real mod makes one, a browser types it on the front page and gets the link key.
        h.say("typedcode")
        typed = (h.wait_line("TYPEDCODE ", 15) or "TYPEDCODE none")[10:].strip()
        check("the mod gets a typed code from the relay", len(typed) == 9 and typed[4] == "-", typed)
        c = rs.Browser(exe)
        c.cdp.call("Page.navigate", url=base + "/")
        time.sleep(1.5)
        c.js("document.getElementById('code').value = %s; document.getElementById('f').requestSubmit(); 0" % json.dumps(typed.lower()))
        time.sleep(2)
        check("typing it on the front page leads to the game's room", c.js("location.pathname") == path, c.js("location.href"))
        typedjs = open(os.path.join(HERE, "..", "src", "Plugin", "Web", "page-parts", "typedcode.js"), encoding="utf-8").read()
        c.js(typedjs + "\n;window.Dd2Code = Dd2Code; 0")
        def typed_join(text):
            c.js("window.__j = null; Dd2Code.join(%s, function (e, k) { window.__j = { e: e, k: k && Dd2Sealed.b64uEncode(k) }; }); 0" % json.dumps(text))
            for _ in range(100):
                j = c.js("window.__j")
                if j:
                    return j
                time.sleep(0.2)
            return {"e": "timeout"}
        wrong = typed[:8] + ("2" if typed[8] != "2" else "3")
        check("a wrong code is told so", typed_join(wrong).get("e") == "wrong")
        got = typed_join(typed)
        check("the right code hands the browser the link key, through the real mod and relay", got.get("e") is None and got.get("k") == link.split("#k=")[1], got)
        check("the mod logged the typed-code join", bool(h.wait_line("RELAYLOG a guest typed the code", 5)), h.all("RELAYLOG"))
        start_screen(base, path, a, c, link)
        codes = subprocess.run(["node", os.path.join(HERE, "test_codes.mjs"), base, hashlib.sha256(open(os.path.join(HERE, "..", "src", "Plugin", "Web", "page", "index.html"), "rb").read()).hexdigest()[:16],
                                os.path.join(HERE, "..", "src", "Plugin", "Web", "page-parts")], capture_output=True, text=True, timeout=120)
        for line in codes.stdout.splitlines():
            check(line[3:], line.startswith("ok "), codes.stderr)
        check("typed codes through the relay were tested", codes.returncode == 0 and codes.stdout.count("ok ") == 15, codes.stdout + codes.stderr)

        kid = "/ws?kid=AAAAAAAAAAA"
        page = hashlib.sha256(open(os.path.join(HERE, "..", "src", "Plugin", "Web", "page", "index.html"), "rb").read()).hexdigest()[:16]
        host = "/host?n=1&kid=AAAAAAAAAAA&page=" + page
        auth = "Authorization: Bearer " + "A" * 43
        a.js("window.__pics = performance.getEntriesByType('resource').map(r => r.name).filter(u => u.includes('/icon/'))")
        check("every picture is asked for inside the room", a.js("__pics.length > 0 && __pics.every(u => u.includes('/g/'))"), a.js("__pics"))
        source = open(os.path.join(HERE, "..", "src", "Plugin", "Web", "page", "index.html"), encoding="utf-8").read()
        check("no screen uses a picture address as the host sent it", "icon: str(" not in source)
        check("another website cannot knock", "403" in knock(port, path + kid[1:], "Origin: https://evil.example"))
        check("no host line without a secret, or from a web page", "403" in knock(port, host) and "403" in knock(port, host, auth, "Origin: " + base))
        stall = subprocess.run(["node", os.path.join(HERE, "test_limits.mjs"), base, page], capture_output=True, text=True, timeout=60)
        for line in stall.stdout.splitlines():
            check(line[3:], line.startswith("ok "), stall.stderr)
        check("the limits were tested", stall.returncode == 0 and stall.stdout.count("ok ") == 7, stall.stdout + stall.stderr)
        old = "Origin: " + base
        check("someone else's secret leaves our guest alone", "101" in knock(port, host, auth) and a.js("__t.scr()") != "name" and len([l for l in h.all("RELAYLOG") if "typed" not in l]) == 1, h.all("RELAYLOG"))
        check("odd addresses are refused", [get(base + p)[0] for p in ("/pages/index.json", "/index.json", path + "health", path + "icon/../x.png", "/g/short/")] == [404] * 5)
        check("an empty room says the host is not here", get(base + "/g/aaaaaaaaaaaaaaaa/")[0] == 503)
        b = rs.Browser(exe)
        b.go(room + "#k=" + "B" * 42 + "A", 2)
        b.js("document.getElementById('name').value = 'Old'; document.getElementById('join').click()")
        check("a wrong key is told the link is no longer valid", b.until("__t.text().includes('no longer valid')", 25000), b.js("__t.text()"))
        b.close()

        stop_relay(relay)
        time.sleep(2)
        c.go(base + path, 1.5)   # Chrome's own "offline" switch does not reach a service worker, so the relay is really gone here
        check("offline: the app shows its own friendly page instead of the browser's error", "No connection" in (c.js("document.body && document.body.innerText") or ""), c.js("location.href"))
        c.close()
        c = None
        relay = start_relay(port)
        check("relay restarted: the mod and the guest come back by themselves", a.until("document.getElementById('ping').textContent.startsWith('Connected')", 45000) and len(h.all("RELAYLOG connected to the relay")) == 2, h.all("RELAYLOG"))
        kid = a.js("Dd2Sealed.keyId(Dd2Sealed.keyFromFragment('#k=' + localStorage.getItem('dd2ss.k')))")
        check("the current link is let in", "101" in knock(port, path + "ws?kid=" + kid, old))
        h.say("newlink")
        fresh = (h.wait_line("NEWKID ", 10) or "")[7:].strip()
        time.sleep(2.5)
        check("after a new link the relay turns the old one away itself", "403" in knock(port, path + "ws?kid=" + kid, old) and "101" in knock(port, path + "ws?kid=" + fresh, old), [kid, fresh])
        # The room comes from the relay secret, not the link key, so the new link has the same address and the phone keeps its seat token.
        link2 = room + "#k=" + (h.wait_line("NEWJOIN ", 10) or "#k=").split("#k=")[-1]
        token, asked = a.js("localStorage.getItem('dd2ss.token')"), len(h.all("auto-accept: "))
        a.go(link2, 2)
        check("the new link through the relay: the guest is back in seat 2 with its old device token, and the host is not asked again",
              a.until("document.getElementById('ping').textContent.startsWith('Connected') && document.getElementById('who').title === 'Seat 2'", 15000) and (time.sleep(2.5) or True)
              and a.js("localStorage.getItem('dd2ss.token')") == token and len(h.all("auto-accept: ")) == asked, [a.js("__t.scr()"), a.js("document.getElementById('who').title"), h.all("auto-accept: ")])
        h.stop()
        h = None
        time.sleep(2)
        check("host gone: the relay says so", get(room)[0] == 503)

        # Rooms that close by themselves, with an hour shortened to 3 seconds and a day to 9.
        stop_relay(relay)
        time.sleep(2)
        port = cp.free_port()
        relay = start_relay(port, "--var", "ROOM_IDLE_MS:3000", "--var", "ROOM_AGE_MS:9000")
        idle = subprocess.run(["node", os.path.join(HERE, "test_idle.mjs"), "http://127.0.0.1:%d" % port, page], capture_output=True, text=True, timeout=90)
        for line in idle.stdout.splitlines():
            check(line[3:], line.startswith("ok "), idle.stderr)
        check("rooms closing by themselves were tested", idle.returncode == 0 and idle.stdout.count("ok ") == 5, idle.stdout + idle.stderr)
        check("too many calls from one address are refused", any("429" in knock(port, host) for _ in range(70)))   # last: the count outlives a restart
    finally:
        if a: a.close()
        if c: c.close()
        if h: h.stop()
        stop_relay(relay)


main()
print("RESULT: %d passed, %d failed" % (cp.results.count(True), cp.results.count(False)))
sys.exit(0 if all(cp.results) else 1)
