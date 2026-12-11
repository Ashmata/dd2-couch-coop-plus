#!/usr/bin/env python3
"""Reconnects and play without the relay (dd2-63): the REAL page against the REAL server, outside the game.

    python3 tools/integration-smoke/run_reconnect.py [--relay-run DIR] [--no-build] [--only home|relay]

1. home:  the relay address points at a port where nobody answers. A phone on this PC's own address joins with the
          PIN and plays; its line is cut by the server, dies silently, and the page is reloaded. Each time it must come
          back to the same seat with its stored seat token (no PIN, no Accept, no second join request).
2. relay: a local relay (`wrangler dev`, the folder of relay/README.md; nothing goes online). One phone joins through
          the relay, one at home. Cut and silent lines come back to the same seats, through the relay and at home.
          Then the relay is switched off: the home phone keeps playing and still reconnects; the relay phone waits.
          The relay comes back: the relay phone returns to its seat by itself.

The relay folder needs wrangler installed (npm install). This script copies relay/src, relay/pages and wrangler.jsonc
into it, exactly as relay/test_relay.py does; it does not run relay/build.py, so relay/pages must already hold the
page of this build (the script checks). Default folder: %TEMP%\\dd2-relay-run. Exit code 0 = every check passed.
"""
import sys as _sys, os as _os, shutil as _shutil, subprocess as _sp
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
if _sys.platform != "win32" and any(n.startswith("WSLInterop") for n in (_os.listdir("/proc/sys/fs/binfmt_misc") if _os.path.isdir("/proc/sys/fs/binfmt_misc") else [])) and "--stay" not in _sys.argv:
    # The harness and the browser live on the Windows side: carry on with the Windows python, as run_smoke does.
    for _name in ("python.exe", "/mnt/c/Python313/python.exe", "/mnt/c/Python312/python.exe", "/mnt/c/Python311/python.exe", "py.exe"):
        _exe = _shutil.which(_name) or (_name if _os.path.exists(_name) else None)
        if _exe:
            _me = _sp.run(["wslpath", "-w", _os.path.abspath(__file__)], capture_output=True, text=True).stdout.strip()
            _sys.exit(_sp.call([_exe, _me] + _sys.argv[1:]))
    _sys.argv.append("--stay")   # no Windows python: try from here
import run_smoke as rs
import argparse, hashlib, os, shutil, subprocess, sys, tempfile, time, urllib.error, urllib.request

cp, check = rs.cp, rs.check
ROOT = rs.ROOT
PIN = "482915"
SEAT = "(w => w.title + ' · ' + w.textContent)(document.getElementById('who'))"
LIVE = "(__t.scr() !== 'reconnecting' && __t.scr() !== 'connecting')"


def page_id():
    with open(os.path.join(ROOT, "src", "Plugin", "Web", "page", "index.html"), "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()[:16]


def get(url):
    try:
        with urllib.request.urlopen(url, timeout=5) as r:
            return r.status
    except urllib.error.HTTPError as e:
        return e.code


def start_relay(run_dir, port):
    log = open(os.path.join(run_dir, "relay-reconnect.log"), "w")
    js = os.path.join(run_dir, "node_modules", "wrangler", "bin", "wrangler.js")
    p = subprocess.Popen(["node", js, "dev", "--ip", "127.0.0.1", "--port", str(port)], cwd=run_dir, stdin=subprocess.DEVNULL, stdout=log, stderr=log,
                         env=dict(os.environ, CI="1", WRANGLER_SEND_METRICS="false"))
    for _ in range(120):
        try:
            if get("http://127.0.0.1:%d/health" % port) == 200:
                return p
        except OSError:
            time.sleep(0.5)
    stop_relay(p)
    raise SystemExit("the relay did not start; see relay-reconnect.log in " + run_dir)


def stop_relay(p):
    if p is None:
        return
    if os.name == "nt":
        subprocess.run(["taskkill", "/F", "/T", "/PID", str(p.pid)], capture_output=True)
    else:
        p.kill()


def join(br, link, name, pin):
    br.go(link, 1.5)
    br.js("document.getElementById('name').value = %r; document.getElementById('join').click()" % name)
    if pin and br.until("__t.scr() === 'pin'", 8000):
        br.js("__t.type('#pin', '%s')" % pin)
    return br.until("__t.scr() === 'lobby'", 15000)


def on_seat(br, label, ms=15000):
    return br.until("%s && %s.includes(%r)" % (LIVE, SEAT, label), ms)


def silent_drop(br, label):
    """The page's line dies without a goodbye: nothing it sends gets out, so its pings go unanswered. Once the page
    gives up on the line (10 s without a pong) the frames are let go again and it has to find its seat by itself."""
    br.js("window.__holdFrames = true")
    gave_up = br.until("__t.scr() === 'reconnecting'", 20000)
    br.js("window.__releaseFrames()")
    return gave_up and on_seat(br, label, 20000)


def joins(h):
    return len(h.all("waiting for the host ("))


def run_home(exe):
    print("\n===== home network, relay unreachable =====", flush=True)
    T = "[home] "
    dead = cp.free_port()
    h = rs.Harness(cp.free_port(), PIN, ("--relay", "http://127.0.0.1:%d/" % dead))
    a = None
    try:
        link = (h.wait_line("JOIN ") or "JOIN ")[5:].strip()
        check(T + "harness started with a relay address nobody answers", bool(link and h.wait_line("READY", 20)), h.all()[-5:])
        check(T + "the relay line keeps trying in the background", bool(h.wait_line("RELAYLOG no line to the relay", 15)), h.all("RELAYLOG"))
        a = rs.Browser(exe)
        check(T + "a phone at home joins with the PIN while the relay is down", join(a, link, "Quinn", PIN) and "seat 2" in a.js("__t.text()"), a.js("__t.scr()"))
        h.say("fight")
        check(T + "the fight reaches the phone", a.until("__t.scr() === 'turn' || __t.scr() === 'wait'", 15000), a.js("__t.scr()"))

        h.say("drop")
        saw = a.until("__t.scr() === 'reconnecting'", 4000)
        check(T + "server cuts the line: back on seat 2 by itself", saw and on_seat(a, "Seat 2 · Quinn"), a.js("__t.scr()"))
        check(T + "line dies silently: back on seat 2 by itself", silent_drop(a, "Seat 2 · Quinn"), a.js("__t.scr()"))
        check(T + "... the dead line was retired, not kept as a second device",
              rs.cp_wait(lambda: bool(h.all("retired: seat 2")) or len(h.all("is seat 2")) >= 3, 5), h.all("seat 2")[-4:])
        a.reload()
        check(T + "page reloaded: same seat, no PIN asked", on_seat(a, "Seat 2 · Quinn") and a.js("__t.scr()") != "pin", a.js("__t.scr()"))
        check(T + "my turn still works after all that", a.until("__t.scr() === 'turn'", 20000), a.js("__t.text()")[:120])
        check(T + "only one join request ever (every return used the seat token)", joins(h) == 1, h.all("waiting for the host ("))
        check(T + "the relay never answered and nothing broke", not h.all("RELAYLOG connected") and not [l for l in h.all() if "pump error" in l or "event error" in l],
              h.all("RELAYLOG")[-3:])
    finally:
        if a: a.close()
        h.stop()


def run_relay(exe, run_dir):
    print("\n===== through a local relay, then without it =====", flush=True)
    T = "[relay] "
    pid = page_id()
    if not check(T + "relay/pages holds the page of this build (%s)" % pid, os.path.exists(os.path.join(ROOT, "relay", "pages", pid + ".html")),
                 "run python relay/build.py first (in the worktree that owns relay/)"):
        return
    if not check(T + "relay folder has wrangler installed", os.path.exists(os.path.join(run_dir, "node_modules", "wrangler")), run_dir):
        return
    for name in ("src", "pages"):
        shutil.copytree(os.path.join(ROOT, "relay", name), os.path.join(run_dir, name), dirs_exist_ok=True)
    shutil.copy(os.path.join(ROOT, "relay", "wrangler.jsonc"), run_dir)
    port = cp.free_port()
    base = "http://127.0.0.1:%d" % port
    relay = start_relay(run_dir, port)
    h = rs.Harness(cp.free_port(), PIN, ("--relay", base + "/"))
    r = l = None
    try:
        home = (h.wait_line("JOIN ") or "JOIN ")[5:].strip()
        far = (h.wait_line("RELAY ") or "RELAY ")[6:].strip()
        check(T + "the mod opens the relay", bool(h.wait_line("RELAYLOG connected to the relay", 20)), h.all("RELAYLOG"))
        r, l = rs.Browser(exe), rs.Browser(exe)
        check(T + "phone 1 joins through the relay", join(r, far, "Quinn", PIN) and "seat 2" in r.js("__t.text()"), r.js("__t.scr()"))
        check(T + "phone 2 joins at home", join(l, home, "Mallory", PIN) and "seat 3" in l.js("__t.text()"), l.js("__t.scr()"))
        check(T + "the host sees one internet guest and one at this PC", bool(h.all("internet (relay)")), h.all("is seat")[-3:])

        h.say("drop")
        check(T + "server cuts every line: the relay phone is back on seat 2", on_seat(r, "Seat 2 · Quinn", 20000), r.js("__t.scr()"))
        check(T + "... and the home phone on seat 3", on_seat(l, "Seat 3 · Mallory"), l.js("__t.scr()"))
        check(T + "relay phone's line dies silently: back on seat 2 through the relay", silent_drop(r, "Seat 2 · Quinn"), r.js("__t.scr()"))
        check(T + "... the hub says so", rs.cp_wait(lambda: any("Quinn, internet (relay)" in x for x in h.all("is seat 2")[1:]), 5), h.all("is seat 2")[-3:])
        r.reload()
        check(T + "relay phone reloaded: same seat, no PIN", on_seat(r, "Seat 2 · Quinn", 20000) and r.js("__t.scr()") != "pin", r.js("__t.scr()"))

        # The relay goes away in the middle of the game.
        stop_relay(relay)
        relay = None
        h.say("fight")
        check(T + "relay off: the home phone still gets the fight", l.until("__t.scr() === 'wait' || __t.scr() === 'turn'", 15000), l.js("__t.scr()"))
        steady = not rs.cp_wait(lambda: not l.js(LIVE), 12)
        check(T + "relay off: the home phone stays connected for 12 s (no reconnect loop)", steady and on_seat(l, "Seat 3 · Mallory", 1000), l.js("__t.scr()"))
        check(T + "relay off: the mod notices and keeps trying", bool(rs.cp_wait(lambda: h.all("RELAYLOG no line to the relay"), 40)), h.all("RELAYLOG")[-3:])
        check(T + "relay off: the relay phone waits instead of joining anew", r.until("__t.scr() === 'reconnecting' || __t.scr() === 'connecting'", 40000), r.js("__t.scr()"))
        h.say("drop")
        check(T + "relay off: the home phone's cut line still comes back to seat 3", on_seat(l, "Seat 3 · Mallory"), l.js("__t.scr()"))
        l.reload()
        check(T + "relay off: home phone reloaded, same seat, no PIN", on_seat(l, "Seat 3 · Mallory") and l.js("__t.scr()") != "pin", l.js("__t.scr()"))

        relay = start_relay(run_dir, port)
        check(T + "relay back: the mod reconnects by itself", rs.cp_wait(lambda: len(h.all("RELAYLOG connected to the relay")) >= 2, 45), h.all("RELAYLOG")[-3:])
        check(T + "relay back: the relay phone returns to seat 2 by itself", on_seat(r, "Seat 2 · Quinn", 45000), r.js("__t.scr()"))
        check(T + "two devices, two join requests: every return used the seat token", joins(h) == 2, h.all("waiting for the host ("))
        check(T + "no pump or event errors", not [x for x in h.all() if "pump error" in x or "event error" in x])
    finally:
        for br in (r, l):
            if br: br.close()
        h.stop()
        stop_relay(relay)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--relay-run", default=os.path.join(tempfile.gettempdir(), "dd2-relay-run"), help="folder with wrangler installed")
    ap.add_argument("--no-build", action="store_true")
    ap.add_argument("--only", choices=("home", "relay"), default="")
    ap.add_argument("--stay", action="store_true")
    a = ap.parse_args()
    exe = next((x for x in cp.BROWSERS if os.path.exists(x)), None)
    if not exe:
        print("no Chrome, Chromium or Edge found")
        return 2
    if not a.no_build:
        b = subprocess.run([rs.DOTNET, "build", rs.PROJECT, "-nologo", "-v", "q"], capture_output=True, text=True)
        if not check("harness builds", b.returncode == 0, (b.stdout + b.stderr)[-600:]):
            return 1
    if a.only in ("", "home"):
        run_home(exe)
    if a.only in ("", "relay"):
        run_relay(exe, os.path.abspath(a.relay_run))
    print("RESULT: %d passed, %d failed" % (cp.results.count(True), cp.results.count(False)))
    return 0 if all(cp.results) else 1


if __name__ == "__main__":
    sys.exit(main())
