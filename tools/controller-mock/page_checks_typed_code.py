"""Page checks for typed code (task dd2-62, docs/typed-code.md): joining by typing the host's short code, on the relay's
room page and on the game's own home page.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import json, time, sync_sealed


def run(t):
    KEY, check, base, cdp, csp_ok = t.KEY, t.check, t.base, t.cdp, t.csp_ok
    ctl, go, log, metrics, shot, until = t.ctl, t.go, t.log, t.metrics, t.shot, t.until
    # ================= typed code (task dd2-62, docs/typed-code.md): join by typing the host's short code =================
    room_page = base + "/g/mockroomabcdefgh/"
    forget_key = "['dd2ss.k'].forEach(k => { localStorage.removeItem(k); sessionStorage.removeItem(k); })"
    codes = lambda: log().get("codes", [])
    settled = "['connecting', 'reconnecting', 'pending', 'waiting', 'name', 'code', 'nocode'].indexOf(__t.scr()) < 0"
    code_msg = "(document.getElementById('codeMsg') || {}).textContent"
    def type_code(text):
        cdp.js("(i => { i.value = %s; i.dispatchEvent(new Event('input')); document.getElementById('codeGo').click(); })(document.getElementById('code'))" % json.dumps(text))
    msgs = cdp.js("Dd2Code.messages")
    check("typed code: typedcode.js is in the page as its own script, right after sealed.js, and identical to its source",
          sync_sealed.check() == "" and cdp.js("typeof Dd2Code.join === 'function' && document.scripts.length === 3"), sync_sealed.check())
    ctl(clear=1, code="off")
    cdp.js(forget_key)
    go(room_page)
    check("typed code: a room page with no key asks for the code from the host's screen",
          until("__t.scr() === 'code'") and "Type the code from the host's screen." in cdp.js("__t.text()")
          and cdp.js("(i => i.getAttribute('autocapitalize') === 'characters' && i.getAttribute('autocomplete') === 'off')(document.getElementById('code'))"),
          cdp.js("__t.text()"))
    type_code("K7MP")
    check("typed code: a short code says what a code looks like, and nothing is sent",
          until(code_msg + " === %s" % json.dumps(msgs["format"])) and codes() == [], cdp.js(code_msg))
    type_code("k7mp 3qxd")
    check("typed code: no live code -> 'That code has run out', one try only, no retry by itself",
          until(code_msg + " === %s" % json.dumps(msgs["expired"]), 6000) and (time.sleep(1.5) or len(codes()) == 1)
          and codes()[0]["first"] == "K7MP", [cdp.js(code_msg), codes()])
    ctl(clear=1, code="K7MP3QXE")
    type_code("K7MP-3QXD")
    check("typed code: a wrong code -> 'That code did not work', the game counted one wrong try, no retry",
          until(code_msg + " === %s" % json.dumps(msgs["wrong"]), 6000) and (time.sleep(1.5) or len(codes()) == 1) and codes()[0].get("ok") is not True
          and cdp.js("__t.scr()") == "code", [cdp.js(code_msg), codes()])
    metrics("typed code: wrong code")
    code_shot = shot("controller-phone-typed-code.png")
    type_code("k7mp-3qxe")
    check("typed code: the right code joins: the game's link key is stored exactly as from #k= and the page connects",
          until(settled, 8000) and cdp.js("localStorage.getItem('dd2ss.k')") == KEY and cdp.js("sessionStorage.getItem('dd2ss.k')") == KEY
          and codes()[-1].get("ok") is True, [cdp.js("__t.scr()"), codes()])
    check("typed code: neither the code nor the key is in the debug log", not any(x in cdp.js("__t.dlog()") for x in ("K7MP", "3QXE", "3qxe", KEY)))
    ctl(clear=1)
    cdp.js(forget_key)
    go(room_page + "#c=K7MP3QXE")
    check("typed code: '#c=' from the relay's front page joins by itself and leaves the address bar",
          until(settled, 8000) and cdp.js("location.href") == room_page and cdp.js("localStorage.getItem('dd2ss.k')") == KEY
          and len(codes()) == 1, [cdp.js("location.href"), codes()])
    # A full relay room (review 2026-12-11): the relay turns a good link away with 503 "full", which read as a dead link.
    until("['lobby', 'turn', 'wait', 'place'].indexOf(__t.scr()) >= 0", 8000)
    ctl(clear=1, refuse="full")
    ctl(drop=1)
    check("relay room full: 'The game is full right now. Try again in a moment.', not 'This link is no longer valid', and the link is kept",
          until("__t.scr() === 'full'", 20000) and "The game is full right now." in cdp.js("__t.text()") and "Try again in a moment." in cdp.js("__t.text()")
          and "no longer valid" not in cdp.js("__t.text()") and cdp.js("localStorage.getItem('dd2ss.k')") == KEY, [cdp.js("__t.scr()"), cdp.js("__t.text()"), log()["refused"]])
    metrics("full room screen")
    ctl(refuse="off")
    cdp.js("document.getElementById('again').click()")
    check("relay room full: 'Try again' gets in once there is room", until("['lobby', 'turn', 'wait', 'place'].indexOf(__t.scr()) >= 0", 8000), cdp.js("__t.scr()"))
    # Newer relays (2026-12-11) say it outright: the line opens and closes with code 4503.
    ctl(clear=1, refuse="4503")
    ctl(drop=1)
    check("relay close code 4503: 'The game is full right now.' at the first answer, the link is kept",
          until("__t.scr() === 'full'", 8000) and "The game is full right now." in cdp.js("__t.text()") and "no longer valid" not in cdp.js("__t.text()")
          and cdp.js("localStorage.getItem('dd2ss.k')") == KEY, [cdp.js("__t.scr()"), cdp.js("__t.text()"), log()["refused"]])
    n4503 = log()["refused"].count("4503")
    check("relay close code 4503: the page keeps asking by itself and never calls the link dead",
          until("false", 5000) is not None and log()["refused"].count("4503") > n4503 and cdp.js("__t.scr()") == "full"
          and cdp.js("localStorage.getItem('dd2ss.k')") == KEY, [n4503, log()["refused"], cdp.js("__t.scr()")])
    ctl(refuse="off")
    check("relay close code 4503: gets in by itself once there is room (nothing pressed)", until("['lobby', 'turn', 'wait', 'place'].indexOf(__t.scr()) >= 0", 40000), cdp.js("__t.scr()"))
    # the same answer to a typed code: said under the field, asked again by itself, the code not used up
    ctl(clear=1, refuse="4503", code="K7MP3QXE")
    cdp.js(forget_key)
    go(room_page + "#c=K7MP3QXE")
    check("typed code + 4503: 'The game is full right now. Try again in a moment.' under the field",
          until(code_msg + " === %s" % json.dumps(msgs["full"]), 8000) and msgs["full"] == "The game is full right now. Try again in a moment."
          and cdp.js("!!document.getElementById('code')"), [cdp.js(code_msg), log()["refused"]])
    ctl(refuse="off")
    check("typed code + 4503: asks again by itself and joins once there is room", until(settled, 12000) and cdp.js("localStorage.getItem('dd2ss.k')") == KEY, [cdp.js("__t.scr()"), log()["refused"]])
    ctl(clear=1, code="off")
    cdp.js(forget_key)
    go(room_page + "#c=K7MP3QXE")
    check("typed code: '#c=' with a dead code shows why and offers the field again, without retrying",
          until(code_msg + " === %s" % json.dumps(msgs["expired"]), 6000) and cdp.js("!!document.getElementById('code')")
          and (time.sleep(1.5) or len(codes()) == 1), [cdp.js(code_msg), codes()])
    # ---- the home page (/, the game's own address): same field, run against the game's /ws in room 'home' ----
    ctl(clear=1, code="off")
    cdp.js(forget_key)
    go(base + "/")
    check("typed code at home: the home page with no key asks for the code from the host's screen",
          until("__t.scr() === 'code'") and "Type the code from the host's screen." in cdp.js("__t.text()")
          and cdp.js("(i => i.getAttribute('autocapitalize') === 'characters' && i.getAttribute('autocomplete') === 'off')(document.getElementById('code'))"),
          cdp.js("__t.text()"))
    type_code("K7MP3QX")
    check("typed code at home: a short code says what a code looks like, nothing is sent",
          until(code_msg + " === %s" % json.dumps(msgs["format"])) and codes() == [], cdp.js(code_msg))
    type_code("K7MP-3QXD")
    check("typed code at home: no code here -> 'That code has run out', asked at the game's own /ws, room 'home', once",
          until(code_msg + " === %s" % json.dumps(msgs["expired"]), 6000) and (time.sleep(1.5) or len(codes()) == 1)
          and codes()[0].get("room") == "home", [cdp.js(code_msg), codes()])
    ctl(clear=1, code="K7MP3QXE")
    type_code("K7MP-3QXD")
    check("typed code at home: a wrong code -> 'That code did not work', no retry by itself",
          until(code_msg + " === %s" % json.dumps(msgs["wrong"]), 6000) and (time.sleep(1.5) or len(codes()) == 1)
          and cdp.js("__t.scr()") == "code", [cdp.js(code_msg), codes()])
    type_code("k7mp 3qxe")
    check("typed code at home: the right code joins with the game's link key, as from #k=",
          until(settled, 8000) and cdp.js("localStorage.getItem('dd2ss.k')") == KEY and codes()[-1].get("ok") is True
          and codes()[-1].get("room") == "home", [cdp.js("__t.scr()"), codes()])
    ctl(clear=1)
    cdp.js(forget_key)
    go(base + "/#c=K7MP3QXE")
    check("typed code at home: '#c=' works the same way and leaves the address bar",
          until(settled, 8000) and cdp.js("location.href") == base + "/" and cdp.js("localStorage.getItem('dd2ss.k')") == KEY
          and len(codes()) == 1 and codes()[0].get("room") == "home", [cdp.js("location.href"), codes()])
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("typed code: no script errors", not errors, errors)
    csp_ok("typed code")
    ctl(code="off")
    go(base + "/#k=" + KEY)                         # back as before: a fresh link asks for the name again
    if until("__t.scr() === 'name'", 3000):
        cdp.js("document.getElementById('join').click()")
    check("typed code: back on the normal link afterwards", until(settled, 8000), cdp.js("__t.scr()"))
    ctl(goto="fight")
    # for the checks after this file and the summary at the end of check_page.py
    t.code_shot = code_shot
