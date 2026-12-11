#!/usr/bin/env python3
"""Drives the controller page in a real headless browser (Edge or Chrome) and checks it.

Standard library only. Run with the WINDOWS python so it can reach the harness on Windows localhost:

    1. WebHostHarness --serve --port 26963 --drop-after 8      (prints the address with ?t=...)
    2. python.exe browser_check.py "http://127.0.0.1:26963/?t=<token>"

Exit code 0 = every check passed. The browser uses a throwaway profile in the temp folder.
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import base64, json, os, socket, struct, subprocess, sys, tempfile, time, urllib.request

BROWSERS = [
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    "/usr/bin/chromium", "/usr/bin/google-chrome",
]
DEBUG_PORT = 9339


class Cdp:
    """Just enough WebSocket client to talk to the browser's debugging port."""

    def __init__(self, url):
        rest = url[len("ws://"):]
        hostport, path = rest.split("/", 1)
        host, port = hostport.split(":")
        self.s = socket.create_connection((host, int(port)), timeout=30)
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
        mask = os.urandom(4)
        n = len(payload)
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


PAGE_HELPERS = """
window.__t = {
  txt: id => document.getElementById(id).textContent,
  log: () => [...document.querySelectorAll('#log li')].map(li => li.textContent),
  until: async (fn, ms) => { const end = Date.now() + ms; while (Date.now() < end) { if (fn()) return true; await new Promise(r => setTimeout(r, 50)); } return false; },
  key: k => document.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true })),
  live: ms => window.__t.until(() => window.__t.txt('statusText') === 'Live', ms),
  taps: (v, ms) => window.__t.until(() => window.__t.txt('taps') === String(v), ms),
};
"""

results = []


def check(name, ok, detail=""):
    results.append(ok)
    print(("PASS  " if ok else "FAIL  ") + name + ("" if ok or not detail else "   -> " + str(detail)))


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    url = sys.argv[1]
    browser = next((b for b in BROWSERS if os.path.exists(b)), None)
    if not browser:
        print("no Edge or Chrome found")
        return 2
    profile = throwaway.profile("dd2ss-browser-check-")
    proc = subprocess.Popen([browser, "--headless=new", "--disable-gpu", "--no-first-run",
                             "--remote-debugging-port=%d" % DEBUG_PORT, "--user-data-dir=" + profile, "about:blank"],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        target = None
        for _ in range(100):
            try:
                tabs = json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % DEBUG_PORT, timeout=2).read())
                target = next(t for t in tabs if t.get("type") == "page")
                break
            except Exception:
                time.sleep(0.2)
        if not target:
            print("browser did not start")
            return 2
        cdp = Cdp(target["webSocketDebuggerUrl"])
        cdp.call("Page.enable")
        cdp.call("Runtime.enable")
        cdp.call("Page.navigate", url=url)
        time.sleep(1.0)
        cdp.js(PAGE_HELPERS)

        check("page goes Live", cdp.js("__t.live(6000)"), cdp.js("__t.txt('statusText')"))
        check("access code removed from the address bar", "t=" not in cdp.js("location.href"))
        check("round trip time shown", cdp.js("__t.until(() => /^\\d+$/.test(__t.txt('rtt')), 3000)"), cdp.js("__t.txt('rtt')"))
        check("host counter shown", cdp.js("__t.until(() => /^\\d+$/.test(__t.txt('counter')), 3000)"), cdp.js("__t.txt('counter')"))

        cdp.js("document.getElementById('tap').click()")
        check("TAP button counted once", cdp.js("__t.taps(1, 3000)"), cdp.js("__t.txt('taps')"))
        cdp.js("document.getElementById('again').click()")
        check("'Send same tap again' is not counted twice",
              cdp.js("__t.until(() => __t.txt('result').includes('NOT'), 3000)") and cdp.js("__t.txt('taps')") == "1", cdp.js("__t.txt('result')"))
        cdp.js("__t.key(' ')")
        check("Space key taps", cdp.js("__t.taps(2, 3000)"), cdp.js("__t.txt('taps')"))
        cdp.js("__t.key('Enter')")
        check("Enter key taps", cdp.js("__t.taps(3, 3000)"), cdp.js("__t.txt('taps')"))
        cdp.js("document.getElementById('result').textContent = ''; __t.key('r')")
        check("R key re-sends without double counting",
              cdp.js("__t.until(() => __t.txt('result').includes('NOT'), 3000)") and cdp.js("__t.txt('taps')") == "3", cdp.js("__t.txt('result')"))

        before = cdp.js("__t.txt('counter')")
        check("server push changes the counter within 12 s", cdp.js("__t.until(() => __t.txt('counter') !== %s, 12000)" % json.dumps(before)),
              before)

        # The harness (--drop-after) cuts the line once; the page must come back by itself on the same seat.
        dropped = cdp.js("__t.until(() => __t.log().some(l => l.includes('connection closed')), 20000)")
        check("line was cut by the server (needs --drop-after)", dropped)
        t0 = time.time()
        back = cdp.js("__t.until(() => __t.log().some(l => l.includes('welcome back, same seat')), 8000)") and cdp.js("__t.live(3000)")
        check("page reconnects by itself on the same seat", back, "%.1f s" % (time.time() - t0))
        cdp.js("document.getElementById('tap').click()")
        check("tap after reconnect continues the count (4)", cdp.js("__t.taps(4, 3000)"), cdp.js("__t.txt('taps')"))

        print("--- page event log before reload (newest first)")
        for line in cdp.js("__t.log()"):
            print("    " + line)

        cdp.call("Page.reload")
        time.sleep(1.0)
        cdp.js(PAGE_HELPERS)
        check("after a page refresh: Live again without the code in the address", cdp.js("__t.live(6000)"), cdp.js("__t.txt('statusSub')"))
        check("after a page refresh: same seat", cdp.js("__t.log().some(l => l.includes('welcome back, same seat'))"), cdp.js("__t.log()"))
        cdp.js("document.getElementById('tap').click()")
        check("after a page refresh: count continues (5)", cdp.js("__t.taps(5, 3000)"), cdp.js("__t.txt('taps')"))
    finally:
        proc.terminate()
    print("\nRESULT: %d passed, %d failed" % (results.count(True), results.count(False)))
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
