"""Page checks for the same-Wi-Fi link and Chrome's "local network" permission (2026-12-11: every guest phone asked).

The page on the PC's home address (http, a private address or a .local name; here dd2pc.local, mapped to the mock) says
"Chrome may ask to find devices on your local network: tap Allow." before joining. When the browser reports the
permission as refused, or the socket to the PC never opens twice in a row, it says what to do instead. The page on any
other address (the relay's https, the test host) shows none of it.
Part of check_page.py, which runs it with the same browser, mocks and helpers (t). check_page.py's EARLY script
stands in for the permission's state (sessionStorage test.lna: prompt or denied) and for a blocked socket (test.wsfail).
"""
import time

LAN_HOST = "dd2pc.local"
TIP = "Chrome may ask to find devices on your local network: tap Allow."
BLOCKED = "Chrome blocked the local network: tap the lock or settings icon next to the address and allow Local network access, or ask the host to turn on remote play."
LOST = "Is it running, and are you on the same Wi-Fi?"
# The Chrome wording is for Chrome only (review 2026-12-11), so each check says which browser it is.
CHROME_UA = "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36"
FIREFOX_UA = "Mozilla/5.0 (Android 14; Mobile; rv:133.0) Gecko/133.0 Firefox/133.0"


def log_empty(t):
    return len(t.log()["hellos"]) == 0


def run(t):
    HELPERS, base, cdp, check, ctl, shot, until = t.HELPERS, t.base, t.cdp, t.check, t.ctl, t.shot, t.until
    lan = base.replace("dd2ss.test", LAN_HOST)

    def fresh(url, flags=""):
        """A phone that never joined, opening the link; flags go into this origin's sessionStorage first."""
        cdp.call("Page.navigate", url=url + "/")
        time.sleep(0.6)
        cdp.js("localStorage.clear(); sessionStorage.clear(); " + flags + " 1")
        cdp.call("Page.navigate", url=url + "/#k=" + ctl()["key"])
        time.sleep(0.9)
        cdp.js(HELPERS)

    real_ua = cdp.js("navigator.userAgent")
    cdp.call("Emulation.setUserAgentOverride", userAgent=CHROME_UA)
    ctl(forget=1, clear=1, goto="lobby")
    fresh(base)
    check("local network: the page on another address shows no local-network tip", until("__t.scr() === 'name'", 5000)
          and not cdp.js("!!document.getElementById('lnaTip')"), cdp.js("__t.text()"))
    cdp.js("document.getElementById('join').click()")
    check("name screen: Play with no name says 'Type a name first' and goes nowhere",
          cdp.js("(m => !!m && !m.hidden && m.textContent)(document.getElementById('nameMsg'))") == "Type a name first" and cdp.js("__t.scr()") == "name" and log_empty(t),
          cdp.js("__t.text()"))
    cdp.js("__t.type('#name', 'Q')")
    check("name screen: ... and the line goes as soon as a name is typed", cdp.js("document.getElementById('nameMsg').hidden"))

    fresh(lan, "sessionStorage.setItem('test.lna', 'prompt');")
    check("local network: the same-Wi-Fi page says Chrome may ask, and to tap Allow", until("__t.scr() === 'name'", 5000)
          and cdp.js("(document.getElementById('lnaTip') || {}).textContent") == TIP, cdp.js("__t.text()"))
    t.lan_tip_shot = shot("controller-phone-lan-tip.png")
    cdp.js("__t.type('#name', 'Quinn'); document.getElementById('join').click()")
    check("local network: allowed -> joins as usual, no blocked message", until("__t.scr() === 'lobby'", 8000)
          and BLOCKED not in cdp.js("document.body.innerText"), cdp.js("__t.scr()"))

    fresh(lan, "sessionStorage.setItem('test.lna', 'denied');")
    check("local network: the browser says the permission was refused -> the name screen says what to do",
          until("(document.getElementById('lnaTip') || {}).textContent === %r" % BLOCKED, 4000)
          and cdp.js("document.getElementById('lnaTip').className") == "why", cdp.js("__t.text()"))

    ctl(forget=1, clear=1)
    fresh(lan, "sessionStorage.setItem('test.wsfail', '1');")
    cdp.js("__t.type('#name', 'Quinn'); document.getElementById('join').click()")
    check("local network: the socket to the PC never opens twice -> 'Can't reach the game' with what to do",
          until("__t.scr() === 'connecting' && (document.getElementById('lnaBlocked') || {}).textContent === %r" % BLOCKED, 9000)
          and "Can't reach the game" in cdp.js("__t.text()"), cdp.js("__t.text()"))
    t.lan_blocked_shot = shot("controller-phone-lan-blocked.png")
    check("local network: the debug log says why", until("__t.dlog().includes('the local network may be blocked')", 6000), cdp.js("__t.dlog()"))

    # A phone that was in the game and then loses it: Chrome's permission is not the reason, so Chrome is not blamed.
    ctl(forget=1, clear=1, goto="lobby")
    fresh(lan, "sessionStorage.setItem('test.lna', 'prompt');")
    cdp.js("__t.type('#name', 'Quinn'); document.getElementById('join').click()")
    until("__t.scr() === 'lobby'", 8000)
    cdp.js("window.WebSocket = function () { const s = { readyState: 0, send() {}, close() {} }; setTimeout(() => { s.readyState = 3; if (s.onclose) s.onclose({ code: 1006 }); }, 60); return s; }; 1")
    ctl(drop=1)
    check("local network: connected before, then the game cannot be reached -> 'Is it running, and are you on the same Wi-Fi?', no word of Chrome",
          until("__t.scr() === 'reconnecting' && (document.getElementById('lanLost') || {}).textContent === %r" % LOST, 12000)
          and "Can't reach the game" in cdp.js("__t.text()") and "Chrome" not in cdp.js("document.body.innerText"), cdp.js("__t.text()"))

    # Another browser never sees the Chrome wording.
    cdp.call("Emulation.setUserAgentOverride", userAgent=FIREFOX_UA)
    ctl(forget=1, clear=1)
    fresh(lan, "sessionStorage.setItem('test.lna', 'denied'); sessionStorage.setItem('test.wsfail', '1');")
    check("local network: not Chrome -> the name screen has no Chrome tip", until("__t.scr() === 'name'", 5000) and not cdp.js("!!document.getElementById('lnaTip')")
          and "Chrome" not in cdp.js("document.body.innerText"), cdp.js("__t.text()"))
    cdp.js("__t.type('#name', 'Quinn'); document.getElementById('join').click()")
    check("local network: not Chrome, the PC never answers -> 'Can't reach the game' / 'Is it running, and are you on the same Wi-Fi?'",
          until("__t.scr() === 'connecting' && (document.getElementById('lanLost') || {}).textContent === %r" % LOST, 9000)
          and "Can't reach the game" in cdp.js("__t.text()") and "Chrome" not in cdp.js("document.body.innerText"), cdp.js("__t.text()"))
    t.shot("controller-phone-lan-lost.png")
    cdp.call("Emulation.setUserAgentOverride", userAgent=real_ua)
    cdp.js("sessionStorage.clear(); localStorage.clear(); 1")
