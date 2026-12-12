"""Page checks for version 3: the sealed channel, view timing, the PIN and link handling.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import re, time


def run(t):
    HELPERS, KEY, check, base, cdp, csp_ok, ctl = t.HELPERS, t.KEY, t.check, t.base, t.cdp, t.csp_ok, t.ctl
    key, log, metrics, my_turn, shot, timings, until = t.key, t.log, t.metrics, t.my_turn, t.shot, t.timings, t.until
    # ================= version 3: sealed channel, PIN, link handling =================
    def secrets_absent(label, *secrets):
        dl = cdp.js("__t.dlog()")
        stored = cdp.js("JSON.stringify([localStorage, sessionStorage])")
        token = cdp.js("localStorage.getItem('dd2ss.token')") or "no-token"
        leaked = [x for x in list(secrets) + [KEY, token] if x and x in dl]
        check(label + ": no key, PIN or device token in the debug log", not leaked, leaked)
        return stored

    # a frame that does not open, mid-session
    my_turn()
    ctl(clear=1, badframe=1)
    check("garbage frame -> the page drops the connection and says why in the debug log",
          until("__t.dlog().includes('did not open (auth)')", 4000), cdp.js("__t.dlog()")[:300])
    check("... and comes back on a fresh channel in the same state",
          until("__t.scr() === 'turn' && document.getElementById('head').innerText.includes('Vann')", 8000), cdp.js("__t.scr()"))
    h = log()["hellos"]
    check("... the new connection did the full hi/hello exchange again", len(h) == 1 and h[0]["known"] and h[0].get("peer_ok") is True
          and log()["sealed_errors"] == [], [h, log()["sealed_errors"]])
    cdp.js("__t.skill('Wicked Slice').click()")
    cdp.js("__t.target(280).click()")
    check("... and orders work on it", until("__t.text().includes('Done. Watch the Shared Screen')") and len(log()["acts"]) == 1)

    # view timing, with a deliberately heavy view (about 60 KB)
    def last_view():
        line = cdp.js("__t.views()[0] || ''")
        m = re.search(r"· (\d+) KB · ([\d.]+) ms \(open ([\d.]+), parse ([\d.]+), draw ([\d.]+)\)(?:, on screen after ([\d.]+) ms)?", line)
        return (line, [float(x) if x else -1.0 for x in m.groups()]) if m else (line, None)

    ctl(goto="lobby")
    key("h", "KeyH", 72)
    until("__t.scr() === 'heroes'")
    ctl(bulk=1)
    check("heavy view is drawn (37 skill tiles)", until("__t.q('#tiles .rowi').length === 37", 6000), cdp.js("__t.q('#tiles .rowi').length"))
    time.sleep(0.6)
    line, big = last_view()
    check("view timing is reported in the debug log (size, total, open, parse, draw)", big is not None and big[0] >= 55, line)
    cdp.call("Emulation.setCPUThrottlingRate", rate=6)
    ctl(bulk=1)
    time.sleep(1.5)
    line6, slow = last_view()
    cdp.call("Emulation.setCPUThrottlingRate", rate=1)
    check("60 KB view: under 100 ms on this PC, under 400 ms with the CPU slowed 6x", big is not None and slow is not None
          and big[1] < 100 and slow[1] < 400 and big[5] < 250 and slow[5] < 1000, [line, line6])   # [5] is -1 when the browser drew no frame
    fmt = "%s ms (open %s, parse %s, build %s), on screen after %s ms"
    timings.append(("60 KB view, Heroes tab with 37 skills: " + fmt + "\n    same with the CPU slowed 6x: " + fmt)
                   % (tuple(big[1:]) + tuple(slow[1:])) if big and slow else "no timing")
    ctl(bulk=0)
    time.sleep(0.4)
    line, small = last_view()
    timings.append(("ordinary view (%d KB), Heroes tab: " + fmt) % tuple(small) if small else "no timing")
    check("no view was drawn more than once", not any("drawn" in l for l in cdp.js("__t.views()")), cdp.js("__t.views()"))
    key("b", "KeyB", 66)
    my_turn()

    # the host must prove it saw THIS connection
    ctl(clear=1, badecho=1)
    ctl(drop=1)
    check("welcome with the wrong echo -> 'Connection could not be verified.'",
          until("__t.scr() === 'unverified' && __t.text().includes('Connection could not be verified.')", 8000), cdp.js("__t.text()"))
    time.sleep(2.5)
    lg = log()
    check("... and no automatic retry", lg["conns"] == 0 and len(lg["hellos"]) == 1, lg["hellos"])
    ctl(badecho=0, clear=1)
    cdp.js("document.getElementById('again').click()")
    check("... 'Try again' reconnects", until("__t.scr() === 'turn'", 6000))
    ctl(clear=1, badsid=1)
    ctl(drop=1)
    check("hi with the wrong connection id -> never says hello, gives up after three tries",
          until("__t.scr() === 'unverified'", 12000) and len(log()["hellos"]) == 0 and len(log()["his"]) == 3, [cdp.js("__t.scr()"), log()["his"]])
    ctl(badsid=0, clear=1)
    cdp.js("document.getElementById('again').click()")
    until("__t.scr() === 'turn'", 6000)

    # PIN asked by the host after a hello (this device has an old token the host no longer knows)
    ctl(pin="482915", forget=1, clear=1)
    ctl(drop=1)
    check("status 'pin' -> PIN screen with the hint and the host's message",
          until("__t.scr() === 'pin'", 8000) and "The host can see the PIN on their screen." in cdp.js("__t.text()")
          and "Enter the 6-digit PIN shown" in cdp.js("__t.text()") and "5 tries left" in cdp.js("__t.text()"), cdp.js("__t.text()"))
    attrs = cdp.js("(i => [i.getAttribute('inputmode'), i.getAttribute('autocomplete'), document.activeElement === i,"
                   " Math.round(i.getBoundingClientRect().height) >= 48])(document.getElementById('pin'))")
    check("PIN field: numeric keypad, one-time-code autofill, focused, large", attrs == ["numeric", "one-time-code", True, True], attrs)
    metrics("PIN screen")
    pin_shot = shot("controller-phone-pin.png")
    cdp.js("__t.type('#pin', '48291')")
    time.sleep(0.4)
    check("five digits do not submit", len(log()["hellos"]) == 1 and cdp.js("document.getElementById('pinGo').disabled"))
    cdp.js("__t.type('#pin', '111111')")
    check("sixth digit submits by itself; wrong PIN -> message with tries left, field cleared",
          until("!!document.getElementById('pinMsg') && document.getElementById('pinMsg').innerText.includes('Wrong PIN. 4 tries left.') && !document.getElementById('pinMsg').innerText.includes('left. 4')")
          and cdp.js("document.getElementById('pin').value === '' && !document.getElementById('pin').disabled"), cdp.js("__t.text()"))
    h = log()["hellos"]
    check("the PIN went in a second hello on the SAME connection", len(h) == 2 and h[0]["pin"] is None and h[1]["pin"] == "111111"
          and h[0]["conn"] == h[1]["conn"] and len(log()["his"]) == 1, h)
    pin_wrong_shot = shot("controller-phone-pin-wrong.png")
    cdp.js("document.getElementById('pin').focus()")
    cdp.call("Input.insertText", text="482 915")          # what a paste or a keyboard suggestion delivers
    check("pasted '482 915' is cleaned up and accepted -> waiting for the host -> back in the game",
          until("__t.scr() === 'pending' || __t.scr() === 'turn'", 4000) and until("__t.scr() === 'turn'", 6000), cdp.js("__t.scr()"))
    h = log()["hellos"]
    check("the right PIN was sent, still on the same connection", len(h) == 3 and h[2]["pin"] == "482915" and h[2]["conn"] == h[0]["conn"], h)
    stored = secrets_absent("after the PIN flow", "482915", "111111")
    check("the PIN is not kept in storage", "482915" not in stored and "111111" not in stored)

    # PIN asked up front: a device with no token, host says hi with pin:true
    ctl(forget=1, clear=1)
    cdp.js("localStorage.setItem('dd2ss.token', '')")
    cdp.call("Page.reload")
    time.sleep(0.8)
    cdp.js(HELPERS)
    check("new device: name first", until("__t.scr() === 'name'", 4000), cdp.js("__t.scr()"))
    cdp.js("document.getElementById('join').click()")
    check("hi says a PIN is in use -> PIN asked before any hello", until("__t.scr() === 'pin'", 5000) and len(log()["hellos"]) == 0, log()["hellos"])
    time.sleep(3.2)                                        # longer than the host's hello deadline (2 s in this run)
    lg = log()
    check("waiting on the PIN screen: no hello, no reconnect loop while the host's hello deadline passes",
          cdp.js("__t.scr()") == "pin" and len(lg["hellos"]) == 0 and len(lg["his"]) == 1 and lg["conns"] == 0, [lg["his"], lg["conns"]])
    cdp.js("__t.type('#pin', '482915')")
    check("PIN typed -> joins", until("__t.scr() === 'turn'", 8000), cdp.js("__t.scr()"))
    h = log()["hellos"]
    check("the first and only hello already carried the PIN (no wasted round trip)", len(h) == 1 and h[0]["pin"] == "482915" and h[0].get("peer_ok"), h)

    # joins paused after too many wrong PINs
    ctl(pausejoins=1, forget=1, clear=1)
    ctl(drop=1)
    check("joins paused -> the host's wait message with a plain 'Try again' button",
          until("__t.scr() === 'rejected' && __t.text().includes('can join again in')", 8000)
          and cdp.js("document.getElementById('again').textContent") == "Try again", cdp.js("__t.text()"))
    ctl(pausejoins=0, clear=1)
    cdp.js("document.getElementById('again').click()")
    check("... 'Try again' joins once the pause is over (PIN remembered for this page load)", until("__t.scr() === 'turn'", 8000)
          and log()["hellos"][0]["pin"] == "482915", log()["hellos"])
    ctl(pin="off")

    # host not reachable is NOT an invalid link: keep trying
    ctl(clear=1, refuse="deaf")
    ctl(drop=1)
    until("__t.scr() === 'reconnecting'", 3000)
    time.sleep(6.0)
    check("host not answering at all -> keeps reconnecting, does not claim the link is invalid", cdp.js("__t.scr()") == "reconnecting", cdp.js("__t.scr()"))
    ctl(refuse="off")
    check("... and recovers when the host is back", until("__t.scr() === 'turn'", 12000), cdp.js("__t.scr()"))

    # the host turns this link away (new game launch = new key)
    old_token = cdp.js("localStorage.getItem('dd2ss.token')")
    ctl(clear=1, newkey=1)
    new_key = ctl()["key"]
    check("link refused three times -> 'This link is no longer valid. Ask the host for a new one.'",
          until("__t.scr() === 'badlink'", 20000) and "This link is no longer valid." in cdp.js("__t.text()")
          and "Ask the host for a new one." in cdp.js("__t.text()"), cdp.js("__t.text()"))
    check("... and the refused key is dropped from storage", cdp.js("localStorage.getItem('dd2ss.k') + '|' + sessionStorage.getItem('dd2ss.k')") == "|")
    n1 = len(log()["refused"])
    time.sleep(3.0)
    check("... after exactly three refusals, and then it stops trying", n1 == 3 and len(log()["refused"]) == 3, log()["refused"])
    metrics("invalid link screen")
    cdp.call("Page.navigate", url=base + "/#k=" + new_key)   # the new link, opened in the same tab
    time.sleep(1.2)
    cdp.js(HELPERS)
    check("new link: key replaced, old device token cleared, fragment removed",
          until("__t.scr() === 'name'", 5000) and cdp.js("localStorage.getItem('dd2ss.k')") == new_key
          and cdp.js("localStorage.getItem('dd2ss.token')") == "" and old_token and cdp.js("location.href") == base + "/",
          [cdp.js("__t.scr()"), cdp.js("location.href")])
    cdp.js("document.getElementById('join').click()")
    check("new link: joins as a new device", until("__t.scr() === 'turn'", 8000) and log()["hellos"][-1]["token"] == "", log()["hellos"])
    ctl(clear=1, refuse="1008")
    ctl(drop=1)
    check("closed with code 1008 before 'hi', three times -> same 'no longer valid' screen",
          until("__t.scr() === 'badlink'", 20000) and log()["refused"] == ["1008"] * 3, log()["refused"])
    ctl(refuse="off")
    cdp.js("document.getElementById('again').click()")
    check("... 'Try again' works once the host accepts the link again, and the key is kept again", until("__t.scr() === 'turn'", 8000)
          and cdp.js("localStorage.getItem('dd2ss.k')") == new_key)
    secrets_absent("after the link changes", new_key)
    check("wake lock is never requested on a page that is not a secure context", cdp.js("window.__wl") == 0, cdp.js("window.__wl"))
    csp_ok("main run (v3, http)")
    # for the checks after this file and the summary at the end of check_page.py
    t.pin_shot = pin_shot
    t.pin_wrong_shot = pin_wrong_shot
