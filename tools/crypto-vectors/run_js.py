#!/usr/bin/env python3
"""Runs sealed.js against vectors.json and the C#-made boxes in a real headless browser. Standard library only.

    python3 tools/crypto-vectors/run_js.py [--browser PATH] [--no-timing]

The page is a data: URL on purpose: that is NOT a secure context, so crypto.subtle is missing exactly as it is
on a controller page loaded over plain http. Writes generated/js-generated.json for the C# tests to open.
Exit code 0 = everything passed. (Node is not needed; this machine has none.)
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import argparse, base64, json, os, re, socket, struct, subprocess, sys, tempfile, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
SEALED = os.path.join(ROOT, "src", "Plugin", "Web", "page-parts", "sealed.js")
TYPED = os.path.join(ROOT, "src", "Plugin", "Web", "page-parts", "typedcode.js")
BROWSERS = [
    "/usr/bin/google-chrome", "/usr/bin/chromium", "/usr/bin/chromium-browser",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
]


class Cdp:
    """Just enough WebSocket client to talk to the browser's debugging port (same approach as controller-mock/check_page.py)."""

    def __init__(self, url):
        hostport, path = url[len("ws://"):].split("/", 1)
        host, port = hostport.split(":")
        self.s = socket.create_connection((host, int(port)), timeout=180)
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
        out = bytearray()
        while len(out) < count:
            chunk = self.s.recv(min(1 << 20, count - len(out)))
            if not chunk:
                raise RuntimeError("browser closed the debug connection")
            out += chunk
        return bytes(out)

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
        key = int.from_bytes(mask * (n // 4 + 1), "big") >> (8 * (4 * (n // 4 + 1) - n)) if n else 0
        masked = (int.from_bytes(payload, "big") ^ key).to_bytes(n, "big") if n else b""
        self.s.sendall(head + mask + masked)
        while True:
            msg = self._recv()
            if msg and msg.get("id") == self.n:
                if "error" in msg:
                    raise RuntimeError(str(msg["error"]))
                return msg["result"]

    def js(self, expression):
        r = self.call("Runtime.evaluate", expression=expression, awaitPromise=True, returnByValue=True)
        if "exceptionDetails" in r:
            raise RuntimeError("page script failed: " + json.dumps(r["exceptionDetails"])[:600])
        return r["result"].get("value")


def free_port():
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
    s.close()
    return port


def static_checks(src, name="Dd2Sealed"):
    """The snippet must stay pasteable into the page and usable without a secure context."""
    code = re.sub(r"/\*.*?\*/", "", src, flags=re.S)
    code = re.sub(r"//[^\n]*", "", code)
    code = re.sub(r"'(?:[^'\\\n]|\\.)*'", "''", code)
    bad = [(r"\bsubtle\b", "crypto.subtle"), (r"\beval\b|\bFunction\s*\(", "eval / Function"), (r"\bimport\b|\bexport\b|\brequire\s*\(", "import / export"),
           (r"=>", "arrow function"), (r"\b(let|const|class|async|await)\b", "ES2015+ keyword"), (r"`", "template string"),
           (r"\bwindow\b|\bdocument\b|\bglobalThis\b|\bself\b", "page globals")]
    found = [name for pat, name in bad if re.search(pat, code)]
    top = re.findall(r"^(?:var|function)\s+([A-Za-z_$][\w$]*)", code, flags=re.M)
    if top != [name]:
        found.append("top-level names %r (want only %s)" % (top, name))
    return found


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--browser", default="")
    ap.add_argument("--no-timing", action="store_true")
    a = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    browser = a.browser or next((b for b in BROWSERS if os.path.exists(b)), None)
    if not browser:
        print("no Chrome, Chromium or Edge found")
        return 2

    read = lambda p: open(p, encoding="utf-8").read()
    sealed, harness, vectors = read(SEALED), read(os.path.join(HERE, "harness.js")), read(os.path.join(HERE, "vectors.json"))
    cs_path = os.path.join(HERE, "generated", "cs-generated.json")
    cs = read(cs_path) if os.path.exists(cs_path) else "null"
    typed, harness_cpace, cpace_vectors = read(TYPED), read(os.path.join(HERE, "harness_cpace.js")), read(os.path.join(HERE, "cpace-vectors.json"))
    cs_cpace_path = os.path.join(HERE, "generated", "cs-cpace.json")
    cs_cpace = read(cs_cpace_path) if os.path.exists(cs_cpace_path) else "null"

    failed = 0
    problems = static_checks(sealed)
    print(("PASS  " if not problems else "FAIL  ") + "sealed.js static rules (one global, ES5 syntax, no subtle/eval/imports)" + ("" if not problems else "  -> " + "; ".join(problems)))
    failed += bool(problems)
    problems = static_checks(typed, "Dd2Code")
    print(("PASS  " if not problems else "FAIL  ") + "typedcode.js static rules (one global, ES5 syntax, no subtle/eval/imports)" + ("" if not problems else "  -> " + "; ".join(problems)))
    failed += bool(problems)

    dport = free_port()
    profile = throwaway.profile("dd2ss-crypto-check-")
    proc = subprocess.Popen([browser, "--headless=new", "--disable-gpu", "--no-first-run", "--no-sandbox",
                             "--remote-debugging-port=%d" % dport, "--user-data-dir=" + profile, "about:blank"],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        target = None
        for _ in range(100):
            try:
                tabs = json.load(urllib.request.urlopen("http://127.0.0.1:%d/json" % dport, timeout=2))
                target = next((t for t in tabs if t.get("type") == "page"), None)
                if target:
                    break
            except Exception:
                pass
            time.sleep(0.1)
        if not target:
            print("browser did not start")
            return 2
        cdp = Cdp(target["webSocketDebuggerUrl"])
        cdp.call("Page.enable")
        cdp.call("Page.navigate", url="data:text/html,<!doctype html><title>sealed.js check</title>")
        time.sleep(0.5)
        cdp.js(sealed + "\n;window.Dd2Sealed = Dd2Sealed; 0")
        cdp.js(harness + "\n;window.dd2RunVectors = dd2RunVectors; window.dd2Timing = dd2Timing; 0")
        report = json.loads(cdp.js("JSON.stringify(dd2RunVectors(%s, %s))" % (vectors, cs)))

        env = report["env"]
        version = re.search(r"(?:HeadlessChrome|Chrome|Edg)/[\d.]+", env["userAgent"])
        print("engine: %s   page: %s   isSecureContext=%s   crypto.subtle present=%s" % (
            version.group(0) if version else env["userAgent"], env["url"], env["isSecureContext"], env["hasSubtle"]))
        insecure = env["isSecureContext"] is False and env["hasSubtle"] is False
        print(("PASS  " if insecure else "FAIL  ") + "ran in a non-secure context (no crypto.subtle), like a plain-http page")
        failed += not insecure
        for group, c in report["groups"].items():
            print("%s%-22s %d passed, %d failed" % ("PASS  " if c["fail"] == 0 else "FAIL  ", group, c["pass"], c["fail"]))
        for f in report["failures"][:40]:
            print("      -> " + f)
        failed += report["fail"]

        os.makedirs(os.path.join(HERE, "generated"), exist_ok=True)
        with open(os.path.join(HERE, "generated", "js-generated.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(report["generated"], f)
            f.write("\n")
        print("wrote generated/js-generated.json (%d boxes, %d conversations) for the C# tests" % (
            len(report["generated"]["secretbox"]), len(report["generated"]["channels"])))

        # The typed code (typedcode.js): official CPace, RFC 9380 and SHA-512 vectors, then runs made by C#.
        cdp.js(typed + "\n;window.Dd2Code = Dd2Code; 0")
        cdp.js(harness_cpace + "\n;window.dd2RunCPace = dd2RunCPace; 0")
        rep = json.loads(cdp.js("JSON.stringify(dd2RunCPace(%s, %s))" % (cpace_vectors, cs_cpace)))
        for group, c in rep["groups"].items():
            print("%s%-22s %d passed, %d failed" % ("PASS  " if c["fail"] == 0 else "FAIL  ", group, c["pass"], c["fail"]))
        for f in rep["failures"][:40]:
            print("      -> " + f)
        failed += rep["fail"]
        report["pass"] += rep["pass"]
        print("one whole typed-code run (both ends) takes %.0f ms here" % rep["runMs"])
        with open(os.path.join(HERE, "generated", "js-cpace.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(rep["generated"], f)
            f.write("\n")
        print("wrote generated/js-cpace.json (%d elligator inputs, %d runs) for the C# tests" % (len(rep["generated"]["elligator2"]), len(rep["generated"]["runs"])))

        if not a.no_timing:
            for rate, label in ((1, "this PC, no throttling"), (6, "CPU throttled 6x (rough stand-in for a mid-range phone)")):
                cdp.call("Emulation.setCPUThrottlingRate", rate=rate)
                rows = json.loads(cdp.js("JSON.stringify(dd2Timing([1000, 20000, 60000, 262144], %d))" % (60 if rate == 1 else 25)))
                print("timing, %s: median ms per message (worst in brackets)" % label)
                for r in rows:
                    print("   %7d bytes   seal %7.3f (%.2f)   open %7.3f (%.2f)" % (r["bytes"], r["sealMs"], r["sealMaxMs"], r["openMs"], r["openMaxMs"]))
                    if r["bytes"] == 60000:
                        slow = r["sealMs"] >= 50 or r["openMs"] >= 50
                        failed += slow
                        print(("FAIL  " if slow else "PASS  ") + "60 KB seal and open each under 50 ms (%s)" % label)
            cdp.call("Emulation.setCPUThrottlingRate", rate=1)

        print("\nJS total: %d checks passed, %d failed" % (report["pass"], failed))
        return 1 if failed else 0
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except Exception:
            proc.kill()


if __name__ == "__main__":
    sys.exit(main())
