"""Page checks for version 3: the sealed channel, view timing, waiting for the host and link handling.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import re, time


def run(t):
    HELPERS, KEY, check, base, cdp, csp_ok, ctl = t.HELPERS, t.KEY, t.check, t.base, t.cdp, t.csp_ok, t.ctl
    key, log, metrics, my_turn, shot, timings, until = t.key, t.log, t.metrics, t.my_turn, t.shot, t.timings, t.until
    # ================= version 3: sealed channel, waiting for the host, link handling =================
    def secrets_absent(label, *secrets):
        dl = cdp.js("__t.dlog()")
        stored = cdp.js("JSON.stringify([localStorage, sessionStorage])")
        token = cdp.js("localStorage.getItem('dd2ss.token')") or "no-token"
        leaked = [x for x in list(secrets) + [KEY, token] if x and x in dl]
        check(label + ": no key or device token in the debug log", not leaked, leaked)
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

    # the way in is the link, then the host: a device the host no longer knows waits to be let in again
    ctl(forget=1, clear=1)
    ctl(drop=1)
    check("a device the host no longer knows -> 'Waiting for the host to let ... in', and nothing of the game meanwhile",
          until("__t.scr() === 'pending' && __t.text().includes('Waiting for the host to let')", 8000)
          and cdp.js("!document.getElementById('tiles') && !document.getElementById('head')"), cdp.js("__t.text()"))
    m = cdp.js("__t.metrics()")
    check("waiting for the host screen: no horizontal scrolling at 360x640", not m["scroll"] and not m["wide"], m)
    check("... the host lets it in -> back in the game", until("__t.scr() === 'turn'", 6000), cdp.js("__t.scr()"))
    h = log()["hellos"]
    check("... with one hello on one connection, carrying only what a hello may carry", len(h) == 1 and not h[0]["known"] and h[0].get("peer_ok") is True
          and h[0]["extra"] == [] and len(log()["his"]) == 1, h)
    secrets_absent("after waiting for the host")

    # a brand new device in this tab: name first, then straight to waiting for the host
    ctl(forget=1, clear=1)
    cdp.js("localStorage.setItem('dd2ss.token', '')")
    cdp.call("Page.reload")
    time.sleep(0.8)
    cdp.js(HELPERS)
    check("new device: name first, and no hello before it is given", until("__t.scr() === 'name'", 4000) and len(log()["hellos"]) == 0, [cdp.js("__t.scr()"), log()["hellos"]])
    cdp.js("document.getElementById('join').click()")
    check("new device: one hello with no token -> waiting for the host -> in the game once let in",
          until("__t.scr() === 'pending'", 5000) and until("__t.scr() === 'turn'", 8000) and len(log()["hellos"]) == 1
          and log()["hellos"][0]["token"] == "" and log()["hellos"][0]["extra"] == [], [cdp.js("__t.scr()"), log()["hellos"]])
    check("... and no input box was put in its way", cdp.js("document.querySelectorAll('#app input').length") == 0, cdp.js("__t.scr()"))

    # host not reachable is NOT an invalid link: keep trying
    ctl(clear=1, refuse="deaf")
    ctl(drop=1)
    until("__t.scr() === 'reconnecting'", 3000)
    time.sleep(6.0)
    check("host not answering at all -> keeps reconnecting, does not claim the link is invalid", cdp.js("__t.scr()") == "reconnecting", cdp.js("__t.scr()"))
    ctl(refuse="off")
    check("... and recovers when the host is back", until("__t.scr() === 'turn'", 12000), cdp.js("__t.scr()"))

    # ---- the host presses New Link (CoopHub.RotateKey): a new key at the same address, seats and devices kept ----
    def open_link(url):
        cdp.call("Page.navigate", url=url)
        time.sleep(1.2)
        cdp.js(HELPERS)
    seen = lambda: [(x["token"], x["known"], x["role"]) for x in log()["hellos"]]
    NEW_LINK = "The host made a new link. Ask the host for it."
    room_page = base + "/g/mockroomabcdefgh/"
    old_token = cdp.js("localStorage.getItem('dd2ss.token')")
    check("the device token is kept together with the address it was given at", bool(old_token) and cdp.js("localStorage.getItem('dd2ss.token.at')") == "/",
          cdp.js("localStorage.getItem('dd2ss.token.at')"))
    ctl(clear=1, newlink=1)
    key2 = ctl()["key"]
    check("New Link: the phone is told 'The host made a new link. Ask the host for it.' and stops", until("__t.scr() === 'bye' && __t.text().includes(%r)" % NEW_LINK, 6000), cdp.js("__t.text()"))
    time.sleep(1.5)
    check("... it does not try the old link again by itself, and its device token is still there",
          log()["hellos"] == [] and log()["refused"] == [] and cdp.js("localStorage.getItem('dd2ss.token')") == old_token, [log()["hellos"], log()["refused"]])
    open_link(base + "/#k=" + key2)
    check("New Link, the new link opened at the same address: one hello with the old device token, back in the seat, no name asked and no waiting for the host",
          until("__t.scr() === 'turn'", 8000) and seen() == [(old_token, True, "")] and cdp.js("localStorage.getItem('dd2ss.token')") == old_token
          and cdp.js("localStorage.getItem('dd2ss.k')") == key2 and cdp.js("location.href") == base + "/", [cdp.js("__t.scr()"), seen(), cdp.js("location.href")])
    secrets_absent("after a new link", key2)

    # a watcher follows the same rule with its own token (dd2ss.wtoken)
    ctl(clear=1)
    open_link(base + "/#k=" + key2 + "&w=1")
    cdp.js("if (document.getElementById('join')) document.getElementById('join').click()")
    check("watch link: let in by the host once, with a token of its own kept with its address",
          until("__t.scr() === 'watch'", 8000) and seen() == [("", False, "watch")] and cdp.js("localStorage.getItem('dd2ss.wtoken.at')") == "/"
          and cdp.js("localStorage.getItem('dd2ss.wtoken')") not in ("", None, old_token), [cdp.js("__t.scr()"), seen()])
    w_token = cdp.js("localStorage.getItem('dd2ss.wtoken')")
    ctl(clear=1, newlink=1)
    key3 = ctl()["key"]
    check("New Link: the watcher is told the same and stops", until("__t.scr() === 'bye' && __t.text().includes(%r)" % NEW_LINK, 6000), cdp.js("__t.text()"))
    open_link(base + "/#k=" + key3 + "&w=1")
    check("New Link, the new watch link at the same address: one hello with the watcher's own token, watching again without a new Accept",
          until("__t.scr() === 'watch'", 8000) and seen() == [(w_token, True, "watch")] and cdp.js("localStorage.getItem('dd2ss.token')") == old_token, [cdp.js("__t.scr()"), seen()])

    # the same through a typed code (docs/typed-code.md): the code turns into the new key, at the same address
    ctl(clear=1, newlink=1, code="K7MP3QXE")
    key_c = ctl()["key"]
    open_link(base + "/#c=K7MP3QXE")
    check("New Link, then the host's typed code at the same address: the new key is taken, one hello with the old device token, back in the seat",
          until("__t.scr() === 'turn'", 10000) and seen() == [(old_token, True, "")] and cdp.js("localStorage.getItem('dd2ss.k')") == key_c
          and cdp.js("location.href") == base + "/", [cdp.js("__t.scr()"), seen(), cdp.js("location.href")])
    ctl(code="off")

    # another address (another room on the same relay) is another game: the token is not taken there
    ctl(clear=1, newlink=1)
    key4 = ctl()["key"]
    open_link(room_page + "#k=" + key4 + "&w=1")       # its watch link first: the key is then already known when the controller link comes
    open_link(room_page + "#k=" + key4)
    check("a link for another game address: starts as a new device (name first, nothing sent), the old device token is dropped and never sent there",
          until("__t.scr() === 'name'", 5000) and log()["hellos"] == [] and cdp.js("localStorage.getItem('dd2ss.token')") == "" and cdp.js("location.href") == room_page,
          [cdp.js("__t.scr()"), seen(), cdp.js("location.href")])
    cdp.js("document.getElementById('join').click()")
    check("... it waits for the host there like any new device, then is in, with the new token noted for that address",
          until("__t.scr() === 'pending'", 5000) and until("__t.scr() === 'turn'", 8000) and seen() == [("", False, "")]
          and cdp.js("localStorage.getItem('dd2ss.token.at')") == "/g/mockroomabcdefgh/" and cdp.js("localStorage.getItem('dd2ss.token')") not in ("", None, old_token), [cdp.js("__t.scr()"), seen()])
    other_token = cdp.js("localStorage.getItem('dd2ss.token')")
    ctl(clear=1, newlink=1, code="K7MP3QXE")
    open_link(base + "/#c=K7MP3QXE")                   # the page loads with the other address's token in hand, then the code brings the key
    check("... and a typed code back at the first address: the token from the other address is not sent either, a new device again",
          until("__t.scr() === 'turn'", 12000) and seen() == [("", False, "")] and cdp.js("localStorage.getItem('dd2ss.token.at')") == "/"
          and cdp.js("localStorage.getItem('dd2ss.token')") not in ("", None, old_token, other_token), [cdp.js("__t.scr()"), seen()])
    ctl(code="off")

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
    # Same address, so the page offers its old token (it cannot tell a new launch from New Link); the host no longer
    # knows it, so this is a new device that waits for the host.
    check("a new game at the same address: key replaced, fragment removed, the old token means nothing to the host -> waits for the host as a new device",
          until("__t.dlog().includes('< welcome pending')", 6000) and cdp.js("localStorage.getItem('dd2ss.k')") == new_key   # the mock host lets it in after 0.9 s, so the log is asked, not the screen
          and bool(old_token) and [(x["token"], x["known"]) for x in log()["hellos"]] == [(old_token, False)] and cdp.js("location.href") == base + "/",
          [cdp.js("__t.scr()"), cdp.js("location.href"), log()["hellos"]])
    check("... and is in once let in, with the new token the host gave it", until("__t.scr() === 'turn'", 8000)
          and cdp.js("localStorage.getItem('dd2ss.token')") not in ("", None, old_token), cdp.js("__t.scr()"))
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
