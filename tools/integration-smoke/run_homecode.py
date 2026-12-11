#!/usr/bin/env python3
"""Typed codes at the game's own address (docs/typed-code.md, "Home network"): the page's own Dd2Code.join, in a real
browser on the home page, against the real web server and code desk of `WebHostHarness --serve-v3`. Nothing goes online.

    python3 tools/integration-smoke/run_homecode.py [--no-build]

Most runs call Dd2Code.join directly, with the options the page passes; the right code is typed into the page's own
field on the home page and joined with its Join button. Exit code 0 = every check passed.
"""
import sys as _sys, os as _os, shutil as _shutil, subprocess as _sp
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
if _sys.platform != "win32" and any(n.startswith("WSLInterop") for n in (_os.listdir("/proc/sys/fs/binfmt_misc") if _os.path.isdir("/proc/sys/fs/binfmt_misc") else [])) and "--stay" not in _sys.argv:
    for _name in ("python.exe", "/mnt/c/Python313/python.exe", "/mnt/c/Python312/python.exe", "/mnt/c/Python311/python.exe", "py.exe"):
        _exe = _shutil.which(_name) or (_name if _os.path.exists(_name) else None)
        if _exe:
            _me = _sp.run(["wslpath", "-w", _os.path.abspath(__file__)], capture_output=True, text=True).stdout.strip()
            _sys.exit(_sp.call([_exe, _me] + _sys.argv[1:]))
    _sys.argv.append("--stay")
import run_smoke as rs
import json, os, subprocess, sys, time

cp, check = rs.cp, rs.check
JOIN = """window.__j = null; Dd2Code.join(%s, function (e, k) { window.__j = { e: e, k: k && Dd2Sealed.b64uEncode(k) }; },
          { room: 'home', url: (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws' }); 0"""


def typed(br, text):
    br.js(JOIN % json.dumps(text))
    for _ in range(150):
        j = br.js("window.__j")
        if j:
            return j
        time.sleep(0.1)
    return {"e": "timeout"}


def main():
    exe = next((x for x in cp.BROWSERS if os.path.exists(x)), None)
    if not exe:
        print("no Chrome, Chromium or Edge found")
        return 2
    if "--no-build" not in sys.argv:
        b = subprocess.run([rs.DOTNET, "build", rs.PROJECT, "-nologo", "-v", "q"], capture_output=True, text=True)
        if not check("harness builds", b.returncode == 0, (b.stdout + b.stderr)[-600:]):
            return 1
    h = rs.Harness(cp.free_port(), "482915")
    br = None
    try:
        link = (h.wait_line("JOIN ") or "JOIN ")[5:].strip()
        check("harness started", bool(link and h.wait_line("READY", 20)), h.all()[-5:])
        base, key = link.split("#k=")
        br = rs.Browser(exe)
        br.go(base, 1.5)
        check("the home page carries Dd2Code", br.js("typeof Dd2Code === 'object' && typeof Dd2Code.join === 'function'"))
        check("the home page with no key shows the code field", br.js("!!document.getElementById('code') && !!document.getElementById('codeGo')"))
        check("no code yet: the page is told there is none", typed(br, "K7MP-3QXD").get("e") == "expired")
        h.say("homecode")
        code = (h.wait_line("HOMECODE ", 10) or "HOMECODE ")[9:].strip()
        check("the harness made a code without any relay", len(code) == 9 and code[4] == "-", code)
        wrong = code[:8] + ("2" if code[8] != "2" else "3")
        check("a wrong code is told so", typed(br, wrong).get("e") == "wrong")
        br.js("(i => { i.value = %s; i.dispatchEvent(new Event('input')); document.getElementById('codeGo').click(); })(document.getElementById('code')); 0"
              % json.dumps(code.lower().replace("-", " ")))
        got = None
        for _ in range(150):
            got = br.js("localStorage.getItem('dd2ss.k')")
            if got:
                break
            time.sleep(0.1)
        check("the right code typed into the home page's field hands it the link key, at the game's own address", got == key,
              [got, br.js("(document.getElementById('codeMsg') || {}).textContent")])
        check("the desk logged the join", bool(h.wait_line("CODELOG a guest typed the code", 5)), h.all("CODELOG"))
        for i in range(4):
            typed(br, wrong)
        check("the fifth wrong try kills it", typed(br, code).get("e") in ("expired", "used"), h.all("CODELOG")[-2:])
        check("no pump or event errors", not [x for x in h.all() if "pump error" in x or "event error" in x or "handler error" in x])
    finally:
        if br: br.close()
        h.stop()
    print("RESULT: %d passed, %d failed" % (cp.results.count(True), cp.results.count(False)))
    return 0 if all(cp.results) else 1


if __name__ == "__main__":
    sys.exit(main())
