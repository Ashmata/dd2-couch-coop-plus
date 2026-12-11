"""Page checks for the HOST CONTROLLER QR (docs/host-panel-flow.md): #k=KEY&h=CODE.

The phone skips the name and the PIN, sends the code once inside the sealed hello, says "Confirm on the PC", keeps the
code out of the address bar, storage and debug log. A code that is no longer live: a normal join with a plain reason.
Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import time

CODE, OLD = "HostCodeHostCodeHost_1", "HostCodeHostCodeHost_2"


def run(t):
    HELPERS, KEY, base, cdp, check, ctl, log, shot, until = t.HELPERS, t.KEY, t.base, t.cdp, t.check, t.ctl, t.log, t.shot, t.until

    def fresh(code):
        """A phone that never joined this game, opening the host code link (with the key the game uses now)."""
        key = cdp.js("localStorage.getItem('dd2ss.k') || sessionStorage.getItem('dd2ss.k')") or KEY
        cdp.js("localStorage.setItem('dd2ss.token', ''); localStorage.setItem('dd2ss.name', '')")
        cdp.call("Page.navigate", url=base + "/#k=" + key + "&h=" + code)
        time.sleep(0.8)
        cdp.js(HELPERS)

    ctl(forget=1, clear=1, pin="482915", hostclaim=CODE)
    fresh(CODE)
    check("host code: no name screen, no PIN screen, 'Confirm on the PC' while the PC confirms",
          until("__t.scr() === 'pending' && __t.text().includes('Confirm on the PC')", 6000), cdp.js("__t.text()"))
    h = log()["hellos"]
    check("host code: one sealed hello carried it, with no PIN and a device hint", len(h) == 1 and h[0]["claim"] == CODE and h[0]["pin"] is None
          and h[0].get("peer_ok") is True and isinstance(h[0]["device"], str), h)
    t.host_claim_shot = shot("controller-phone-host-confirm.png")
    stored = cdp.js("JSON.stringify([localStorage, sessionStorage])")
    check("host code: not in the address bar, storage or debug log", "#" not in cdp.js("location.href") and CODE not in stored
          and CODE not in cdp.js("__t.dlog()"), [cdp.js("location.href"), CODE in stored])
    ctl(approve=1)
    check("host code: confirmed on the PC -> in the game, with the host's name kept for next time",
          until("__t.scr() !== 'pending' && __t.scr() !== 'connecting'", 5000) and cdp.js("!!localStorage.getItem('dd2ss.name')"), cdp.js("__t.scr()"))
    ctl(drop=1)
    time.sleep(1.5)
    check("host code: sent once only (a reconnect uses the device token)", all(not x["claim"] for x in log()["hellos"][1:]) and len(log()["hellos"]) >= 2, log()["hellos"])

    # a code that is no longer live (used, expired, or the panel closed it): the normal join, with the reason
    ctl(forget=1, clear=1, hostclaim="off")
    fresh(OLD)
    check("old host code: asks the name like any new phone", until("__t.scr() === 'name'", 6000), cdp.js("__t.scr()"))
    cdp.js("__t.type('#name', 'Ash')") if cdp.js("!!document.getElementById('name')") else None
    cdp.js("document.getElementById('join').click()")
    check("old host code: then the PIN, with a plain reason", until("__t.scr() === 'pin'", 5000)
          and "expired or was already used" in cdp.js("__t.text()"), cdp.js("__t.text()"))
    t.host_stale_shot = shot("controller-phone-host-stale.png")
    cdp.js("__t.type('#pin', '482915')")
    check("old host code: right PIN -> waiting for the host as a player", until("__t.scr() === 'pending' || __t.scr() !== 'pin'", 5000)
          and not any(x["claim"] for x in log()["hellos"][1:]), log()["hellos"])
    ctl(pin="off", approve=1)
    until("__t.scr() !== 'pending'", 4000)
