"""Page checks for joining, my turn, refusals, the resend rule, pass, not my turn, reconnect, desktop and keyboard,
takeover, and the host's phone (Play for Them, Remove).

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import json, time, urllib.request


def run(t):
    CSP, HELPERS, KEY, check, base, cdp, ctl, ctl_at = t.CSP, t.HELPERS, t.KEY, t.check, t.base, t.cdp, t.ctl, t.ctl_at
    go, key, log, metrics, my_turn, shot, until, viewport = t.go, t.key, t.log, t.metrics, t.my_turn, t.shot, t.until, t.viewport
    # ---------- joining ----------
    viewport(360, 640, True)
    with urllib.request.urlopen(ctl_at[0] + "/", timeout=5) as r:
        check("the mock serves the page with the real server's Content-Security-Policy header", r.headers.get("Content-Security-Policy") == CSP,
              r.headers.get("Content-Security-Policy"))
    go(base + "/#k=" + KEY)
    check("first open asks for a name", cdp.js("__t.scr()") == "name", cdp.js("__t.scr()"))
    check("nothing sent before the name is given", len(log()["hellos"]) == 0)
    check("link key removed from the address bar and stored", cdp.js("location.href") == base + "/"
          and cdp.js("localStorage.getItem('dd2ss.k')") == KEY and cdp.js("sessionStorage.getItem('dd2ss.k')") == KEY, cdp.js("location.href"))
    check("this origin is not a secure context (like a phone on the home network): no crypto.subtle",
          cdp.js("window.isSecureContext === false && typeof crypto.subtle === 'undefined'"))
    metrics("name screen")
    check("title screen: the logo, a Play button, no footer", until("(i => i && i.complete && i.naturalWidth > 0)(document.querySelector('.logo'))")
          and cdp.js("document.getElementById('join').textContent") == "Play" and cdp.js("getComputedStyle(document.getElementById('dock')).display") == "none")
    shot("controller-phone-title.png")
    cdp.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
    check("pending screen asks the host to accept 'Quinn'",
          until("__t.scr() === 'pending'", 3000) and "Waiting for the host to let Quinn in…" in cdp.js("__t.text()"), cdp.js("__t.text()"))
    shot("controller-phone-pending.png")
    check("approved -> lobby", until("__t.scr() === 'lobby'", 5000), cdp.js("__t.scr()"))
    txt = cdp.js("__t.text()")
    check("lobby says to look at the Shared Screen and shows the seat", "Look at the Shared Screen" in txt and "seat 2" in txt, txt)
    check("lobby shows my two heroes with hp and stress",
          cdp.js("__t.q('.card').length") == 2 and "Vann" in txt and "HP 35/35" in txt and "Stress 3" in txt, txt)
    check("lobby lists the other seat with its state", "Seat 1 · Host: connected" in txt, txt)
    h = log()["hellos"]
    check("exactly one hello, with the name", len(h) == 1 and h[0]["name"] == "Quinn" and h[0]["token"] == "", h)
    check("v3: the hello was sealed and carried the host's connection id; nothing failed to open",
          h[0]["wire"] == "v3" and h[0].get("peer_ok") is True and h[0]["extra"] == [] and log()["sealed_errors"] == [], h)
    check("footer shows 'Private link' (and not 'Secure page' on plain http)",
          cdp.js("!document.getElementById('lock').hidden && document.getElementById('lockText').textContent") == "Private link")
    dl = cdp.js("__t.dlog()")
    check("debug log records the mode and the secure-context state", "private link (v3, sealed)" in dl and "secure context: no" in dl, dl)
    metrics("lobby")
    check("in the game: no logo, the footer is back", cdp.js("!document.querySelector('.logo') && getComputedStyle(document.getElementById('dock')).display !== 'none'"))

    # ---------- my turn ----------
    check("fight starts -> my turn screen", my_turn())
    head = cdp.js("document.getElementById('head').innerText")
    check("header: YOUR TURN, hero name and class", "YOUR TURN" in head and "Vann" in head and "(Highwayman)" in head, head)
    check("live region announces the turn", cdp.js("document.getElementById('live').textContent") == "Your turn: Vann")
    check("four skill buttons, move is tagged", cdp.js("__t.q('button[data-skill]').length") == 4
          and "MOVE" in cdp.js("__t.skill('Move').innerText").upper())
    metrics("my turn, skill list")
    # New players do not know a skill needs a hold (play test 2026-12-11): one short note on the first turn, then a small caption.
    check("first fight turn: a short note says to press and hold, with a plain 'Got it'",
          cdp.js("(n => !!n && n.innerText.includes('Tap a skill to see what it does, then hold a target to use it.') && !document.getElementById('holdcap'))(document.getElementById('holdhint'))")
          and cdp.js("!!document.getElementById('holdok')") and not cdp.js("localStorage.getItem('dd2ss.holdhint')"), cdp.js("__t.text()")[:200])
    shot("controller-phone-hold-hint.png")
    cdp.js("document.getElementById('holdok').click()")
    check("'Got it' closes the note for good (this page load and this device); a small 'Hold to choose' stays",
          until("!document.getElementById('holdhint') && (document.getElementById('holdcap') || {}).textContent === 'Hold to choose'")
          and cdp.js("localStorage.getItem('dd2ss.holdhint')") == "1" and not cdp.js("sessionStorage.getItem('dd2ss.holdhint')"), cdp.js("__t.text()")[:200])
    v = ctl()["turn"]["v"]
    cdp.js("__t.skill('Wicked Slice').click()")
    check("my chosen skill: thick outline in my colour and a tick (a cue that needs no colour); no tick on the others",
          cdp.js("(() => { const b = __t.skill('Wicked Slice'), c = getComputedStyle(b); return b.classList.contains('sel') && /^s\\d$/.test(b.className.split(' ').find(x => /^s\\d$/.test(x)) || '') && !!b.querySelector('.tick') && parseFloat(c.borderTopWidth) >= 3 && __t.q('#skills .tick').length === 1; })()"), cdp.js("__t.one('#skills').innerHTML")[:300])
    check("skill picked -> only its legal targets are enabled", cdp.js("__t.legal()") == [279, 280], cdp.js("__t.legal()"))
    check("battlefield order: heroes rank 4..1, enemies rank 1..4",
          cdp.js("__t.names('#allies')") == ["Sister Maud", "Odile", "Vann", "Garrick"]
          and cdp.js("__t.names('#foes')") == ["Lost Soul", "Cultist Brawler", "Bone Archer", "-"],
          [cdp.js("__t.names('#allies')"), cdp.js("__t.names('#foes')")])
    check("phone: one line like the game: heroes on the left, enemies on the right", cdp.js(
        "(a => b => a.right <= b.left && a.top === b.top)(document.getElementById('allies').getBoundingClientRect())(document.getElementById('foes').getBoundingClientRect())"))
    metrics("my turn, target picker")
    phone_shot = shot("controller-phone-target-picker.png")

    ctl(delay=900)
    cdp.js("(() => { const b = __t.target(279); b.click(); b.click(); })()")   # double tap
    sending = cdp.js("document.getElementById('state') ? document.getElementById('state').textContent : ''")
    enabled = cdp.js("__t.q('#screen button:not(:disabled):not([data-order])').map(b => b.id || b.textContent)")
    check("while waiting: 'Sending…' and every control disabled", sending == "Sending…" and enabled == [], [sending, enabled])
    check("ok -> 'Done. Watch the Shared Screen'", until("__t.text().includes('Done. Watch the Shared Screen')", 4000), cdp.js("__t.text()"))
    done_fit = cdp.js("(e => e ? [e.id || e.className || e.tagName, e.scrollWidth, e.clientWidth] : null)([...document.querySelectorAll('#screen *')].find(e => !e.children.length && e.textContent.includes('Done. Watch the Shared Screen')))")
    check("... and the line fits where it is shown at 360 px (not cut off)", bool(done_fit) and done_fit[1] <= done_fit[2], done_fit)
    acts = log()["acts"]
    a0 = acts[0] if acts else {}
    check("double tap sent exactly one act", len(acts) == 1, acts)
    check("act carries hero, skill, target and turn v",
          a0.get("hero") == 271 and a0.get("skill") == "hwm_wicked_slice" and a0.get("target") == 279 and a0.get("v") == v
          and a0.get("kind") == "skill" and len(str(a0.get("id"))) == 32, [a0, v])
    check("after ok there are no skill or target buttons to press",
          cdp.js("__t.q('#screen button:not(:disabled):not([data-order]):not([data-off]):not([data-unit])').length") == 0, cdp.js("__t.scr()"))

    # ---------- refusals ----------
    my_turn()
    ctl(mode="stale")
    cdp.js("__t.skill('Pistol Shot').click()")
    cdp.js("__t.target(280).click()")
    check("stale -> message banner", until("document.getElementById('banner') && document.getElementById('banner').innerText.includes('Too late')"),
          cdp.js("__t.text()"))
    check("stale -> controls enabled again", cdp.js("__t.q('button[data-target]:not(:disabled), button[data-skill]:not(:disabled)').length") > 0)
    metrics("banner shown")
    cdp.js("document.getElementById('dismiss').click()")
    check("banner can be dismissed", cdp.js("!document.getElementById('banner')"))
    ctl(mode="failed")
    cdp.js("if (!__t.target(280)) __t.skill('Pistol Shot').click()")
    cdp.js("__t.target(280).click()")
    check("failed -> message banner", until("document.getElementById('banner') && document.getElementById('banner').innerText.includes('refused')"),
          cdp.js("__t.text()"))
    ctl(mode="ok", clear=1)
    cdp.js("if (!__t.target(280)) __t.skill('Pistol Shot').click()")
    cdp.js("__t.target(280).click()")
    check("recovery: the next order goes through", until("__t.text().includes('Done. Watch the Shared Screen')")
          and len(log()["acts"]) == 1 and cdp.js("!document.getElementById('banner')"), log()["acts"])

    # ---------- no answer -> resend the same id once ----------
    my_turn()
    ctl(mode="silent-once")
    cdp.js("__t.skill('Take Aim').click()")
    check("self-only skill shows one 'Use on self' button and no target buttons",
          cdp.js("!!document.getElementById('self') && __t.q('button[data-target]').length === 0"))
    cdp.js("__t.press('#self', 'pointerdown'); __t.press('#self', 'pointerup')")
    check("a short tap on 'Hold to use' sends nothing and says 'Keep holding…'", until("(document.getElementById('pickedHow') || {}).textContent === 'Keep holding…'", 2000) and len(log()["acts"]) == 0,
          [cdp.js("(document.getElementById('pickedHow') || {}).textContent"), log()["acts"]])
    cdp.js("document.getElementById('self').click()")
    time.sleep(1.5)
    check("no answer yet: still 'Sending…', one act so far", "Sending…" in cdp.js("__t.text()") and len(log()["acts"]) == 1)
    check("resend is answered -> done", until("__t.text().includes('Done. Watch the Shared Screen')", 6000), cdp.js("__t.text()"))
    acts = log()["acts"]
    gap = acts[1]["at"] - acts[0]["at"] if len(acts) > 1 else -1
    check("same id resent once after about 3 s (%.1f s)" % gap, len(acts) == 2 and acts[0]["id"] == acts[1]["id"]
          and acts[1]["target"] == 271 and 2.5 < gap < 4.5, acts)
    my_turn()
    ctl(mode="silent")
    cdp.js("__t.skill('Take Aim').click(); document.getElementById('self').click()")
    check("never answered -> gives up with a message and re-enables",
          until("document.getElementById('banner') && document.getElementById('banner').innerText.includes('No answer')", 9000)
          and cdp.js("__t.q('#screen button[data-skill]:not(:disabled), #self:not(:disabled)').length") > 0, cdp.js("__t.text()"))
    acts = log()["acts"]
    check("never answered -> exactly two sends, same id", len(acts) == 2 and acts[0]["id"] == acts[1]["id"], acts)

    # ---------- pass ----------
    check("second hero's turn", my_turn(274, "Odile"))
    check("item skill is tagged", "ITEM" in cdp.js("__t.skill('Healing Salve').innerText").upper())
    cdp.js("document.getElementById('pass').click()")
    check("first tap on pass only arms it", "Tap again to pass" in cdp.js("document.getElementById('pass').innerText") and len(log()["acts"]) == 0)
    time.sleep(0.45)
    cdp.js("document.getElementById('pass').click()")
    check("second tap passes", until("__t.text().includes('Done. Watch the Shared Screen')"))
    acts = log()["acts"]
    check("pass act is correct", len(acts) == 1 and acts[0]["kind"] == "pass" and acts[0]["hero"] == 274 and "skill" not in acts[0], acts)
    my_turn(274, "Odile")
    cdp.js("document.getElementById('pass').click()")
    check("pass arming expires after 3 s", until("document.getElementById('pass').innerText.includes('Pass turn')", 4500) and len(log()["acts"]) == 0)

    # Play test 2026-12-24: a player tapped Pass turn twice and nothing happened. A quick second tap was dropped without a word,
    # and a tap was lost when the screen was redrawn under the finger.
    my_turn(274, "Odile")
    cdp.js("(b => { b.click(); setTimeout(() => document.getElementById('pass').click(), 130); })(document.getElementById('pass'))")
    check("a quick double tap passes", until("__t.text().includes('Done. Watch the Shared Screen')") and [a["kind"] for a in log()["acts"]] == ["pass"], log()["acts"])
    my_turn(274, "Odile")
    cdp.js("(b => { b.click(); document.getElementById('pass').click(); })(document.getElementById('pass'))")
    time.sleep(0.4)
    check("one tap that bounces does not pass", len(log()["acts"]) == 0 and "Tap again to pass" in cdp.js("document.getElementById('pass').innerText"), log()["acts"])

    def finger(kind, el):
        x, y = cdp.js("(b => [b.left + b.width / 2, b.top + b.height / 2])(document.getElementById('%s').getBoundingClientRect())" % el)
        cdp.call("Input.dispatchMouseEvent", type=kind, x=x, y=y, button="left", clickCount=1)

    def tap_through_redraw(el):
        cdp.js("window.__down = document.getElementById('%s')" % el)
        finger("mousePressed", el)
        ctl(note="The wind picks up.")   # the host sends the same turn again: the page wants to redraw
        time.sleep(0.25)
        finger("mouseReleased", el)
        time.sleep(0.2)
    ctl(goto="partner")                 # another hero's turn: the first tap is forgotten
    until("__t.scr() === 'wait'")
    my_turn(274, "Odile")
    v0 = cdp.js("document.getElementById('pass').innerText")
    tap_through_redraw("pass")
    armed = cdp.js("document.getElementById('pass').innerText")
    check("a tap on Pass turn counts even when the screen changes under the finger", "Tap again to pass" in armed or len(log()["acts"]) == 1, [v0, armed, log()["acts"]])
    my_turn(274, "Odile")
    finger("mousePressed", "pass")
    time.sleep(0.8)
    finger("mouseReleased", "pass")
    check("holding Pass turn passes, like holding a skill", until("__t.text().includes('Done. Watch the Shared Screen')") and [a["kind"] for a in log()["acts"]] == ["pass"], log()["acts"])

    # The same turn opened again by the host (new v, no order in between): neither a first tap nor a hold is lost.
    ctl(goto="partner")
    until("__t.scr() === 'wait'")
    my_turn(274, "Odile")
    cdp.js("document.getElementById('pass').click()")
    v1 = ctl()["turn"]["v"]
    v2 = ctl(goto="hero:274")["turn"]["v"]
    time.sleep(0.3)
    cdp.js("document.getElementById('pass').click()")
    check("the turn opens again between the two taps: the second one passes", v2 != v1 and until("__t.text().includes('Done. Watch the Shared Screen')")
          and [a["kind"] for a in log()["acts"]] == ["pass"], [v1, v2, log()["acts"]])
    my_turn(274, "Odile")
    finger("mousePressed", "pass")
    ctl(goto="hero:274")
    time.sleep(0.8)
    finger("mouseReleased", "pass")
    check("the turn opens again during a hold: it still passes", until("__t.text().includes('Done. Watch the Shared Screen')") and [a["kind"] for a in log()["acts"]] == ["pass"], log()["acts"])
    my_turn(274, "Odile")
    cdp.js("window.__p = document.getElementById('pass')")
    finger("mousePressed", "pass")
    ctl(goto="hero:271")
    time.sleep(0.8)
    x = log()["acts"]
    cdp.js("window.dispatchEvent(new PointerEvent('pointerup', { bubbles: true }))")
    cdp.call("Input.dispatchMouseEvent", type="mouseReleased", x=5, y=5, button="left", clickCount=1)
    check("the turn goes to my other hero during a hold: nobody passes, and the page draws on", x == [] and log()["acts"] == []
          and until("document.getElementById('head').innerText.includes('Vann')"), [x, log()["acts"]])

    # ---------- not my turn ----------
    ctl(goto="partner")
    check("partner turn: calm line, no skill or target buttons",
          until("__t.scr() === 'wait' && __t.text().includes('Host is choosing for Garrick')")
          and cdp.js("__t.q('button[data-skill], button[data-target], #pass:not(:disabled)').length") == 0, cdp.js("__t.text()"))
    check("partner turn: my hero cards, turn order with mine marked, notices",
          cdp.js("__t.q('#allies .mine').length") == 2 and cdp.js("__t.q('#order li.mine').length") == 2
          and "(you)" in cdp.js("document.getElementById('order').innerText") and cdp.js("__t.q('#notices li').length") >= 1)
    check("live region is quiet when it is not my turn", cdp.js("document.getElementById('live').textContent") == "")
    metrics("partner turn")
    cdp.js("__t.one('#field [data-unit=\"274\"]').click()")
    check("looking at another hero shows their combat item too", until("__t.one('#skills').getAttribute('data-who') === '274'") and cdp.js("__t.q('#skills [data-off=combat_healing_salve]').length") == 1 and cdp.js("__t.one('#skills').children.length") == 7, cdp.js("__t.text()")[:200])
    cdp.js("__t.one('#field [data-unit=\"274\"]').click()")
    tile = cdp.js("__t.q('#skills [data-off]:not(.off)').map(b => b.getAttribute('data-off'))")
    check("Auto-Focus: the acting hero's picture and attacks show", len(tile) >= 1 and cdp.js("__t.one('#unit').innerText.includes('Garrick') && __t.one('#skills').children.length === 7"), tile)
    foe = cdp.js("+__t.one('#foes [data-unit]').getAttribute('data-unit')")
    ctl(tell=json.dumps({"type": "at", "marks": [{"seat": 1, "name": "skill:" + tile[0]}], "rooms": [], "picked": ""}))
    check("... a partner's skill carries their number on a badge and a bar in their colour, and no tick (not mine)",
          until("(b => !!b && b.getAttribute('data-ptn') === '1' && /seat1/.test(b.style.getPropertyValue('--pc')) && !b.querySelector('.tick') && getComputedStyle(b, '::before').content !== 'none' && getComputedStyle(b, '::after').content.includes('1'))(__t.one('#skills .skill.follow'))"),
          cdp.js("__t.one('#skills').innerHTML")[:300])
    check("... what they point at is picked out, with who it can reach", until("!!__t.one('#skills .skill.follow') && !__t.one('#skills .skill.sel') && !!__t.one('#focusabout') && __t.q('#field .reach').length > 0"), cdp.js("__t.text()"))
    ctl(tell=json.dumps({"type": "at", "marks": [{"seat": 1, "name": "unit:%d" % foe}], "rooms": [], "picked": tile[0]}))
    check("... then their target", until("!!__t.one('#field .aim') && __t.one('#focusabout').innerText.includes(' on ')"), cdp.js("__t.text()"))
    shot("controller-phone-follow.png")
    if len(tile) > 1:   # reading another move while following: mine is the one picked out, theirs stays marked lighter
        cdp.js("__t.one('#skills [data-off=\"%s\"]').click()" % tile[1])
        check("... reading another of their moves while following: that one is picked out, theirs is only marked (one highlight)",
              until("JSON.stringify(__t.q('#skills .skill.sel').map(b => b.getAttribute('data-off'))) === %s" % json.dumps(json.dumps([tile[1]])).replace(" ", ""))
              and cdp.js("__t.q('#skills .skill.follow').map(b => b.getAttribute('data-off'))") == [tile[0]], cdp.js("__t.q('#skills .skill').map(b => b.className)"))
        # Reading is local (play test 2026-12-11): a partner highlighting another skill only moves their marker.
        read_before = cdp.js("(__t.one('#offabout') || {}).innerText || ''")
        others = cdp.js("__t.q('#skills [data-off]').map(b => b.getAttribute('data-off'))")
        third = next((x for x in others if x not in tile[:2]), tile[0])
        ctl(tell=json.dumps({"type": "at", "marks": [{"seat": 1, "name": "skill:" + third}], "rooms": [], "picked": ""}))
        time.sleep(0.9)
        check("partner picks another skill while I read mine: my card and my selection stay, only their marker moves",
              read_before.strip() != "" and cdp.js("(__t.one('#offabout') || {}).innerText || ''") == read_before
              and cdp.js("__t.q('#skills .skill.sel').map(b => b.getAttribute('data-off'))") == [tile[1]]
              and cdp.js("__t.q('#skills .skill.follow').map(b => b.getAttribute('data-off'))") == [third]
              and cdp.js("!!__t.one('#skills .skill.sel .tick') && !__t.one('#skills .skill.follow .tick')"), [read_before, cdp.js("__t.q('#skills .skill').map(b => b.className)")])
        cdp.js("__t.one('#skills [data-off=\"%s\"]').click()" % tile[1])
        tile[0] = third
        check("... and a second tap on it gives the highlight back to their pick", until("JSON.stringify(__t.q('#skills .skill.follow').map(b => b.getAttribute('data-off'))) === %s && !__t.one('#skills .skill.sel')" % json.dumps(json.dumps([tile[0]])).replace(" ", "")))
    cdp.js("__t.one('#menuBtn').click()")
    time.sleep(0.4)
    shot("controller-phone-settings.png")
    cdp.js("__t.one('#focusBtn').click()")
    check("Auto-Focus off: the plain waiting screen; the settings stay open", cdp.js("__t.one('#skills').getAttribute('data-who') === '271' && __t.q('#field .reach').length === 0 && !__t.one('#menu').hidden && __t.one('#focusBtn').getAttribute('aria-checked') === 'false' && localStorage.getItem('dd2ss.focus') === '0'"))
    cdp.js("__t.one('#focusBtn').click(); __t.one('#menuBtn').click()")
    check("... and on again", until("!!__t.one('#focusabout')"))
    place = "['#order', '.fstat', '#field', '#skills', '#info'].map(q => (b => [b.top, b.height].map(Math.round).join('+'))(__t.one(q).getBoundingClientRect())).join(' ')"
    seen = [cdp.js(place)]
    ctl(goto="enemy")
    until("__t.text().includes('Enemy turn')")
    seen.append(cdp.js(place))
    my_turn()
    seen.append(cdp.js(place))
    cdp.js("__t.skill('Wicked Slice').click()")
    until("!!__t.one('#about')")
    seen.append(cdp.js(place))
    check("the fight screen keeps its shape: partner, enemy, my turn, a picked skill", len(set(seen)) == 1, seen)
    check("only the info frame scrolls", cdp.js("document.documentElement.scrollHeight <= innerHeight && __t.one('#info').getBoundingClientRect().bottom <= __t.one('#dock').getBoundingClientRect().top"))
    shot("controller-phone-fight.png")
    ctl(goto="enemy")
    check("enemy turn line", until("__t.text().includes('Enemy turn')"), cdp.js("__t.text()"))
    hp_before = cdp.js("__t.one('#allies').innerText")
    for _ in range(6):
        ctl(goto="enemy")
        ctl(step=1)
    check("hero cards update live after enemy hits", until("__t.one('#allies').innerText !== %s" % json.dumps(hp_before)))

    # ---------- reconnect ----------
    my_turn(274, "Odile")
    ctl(drop=1)
    saw = until("__t.scr() === 'reconnecting'", 3000)
    t0 = time.time()
    back = until("__t.scr() === 'turn' && document.getElementById('head').innerText.includes('Odile')", 9000)
    check("server cut the line -> 'Reconnecting…' -> back on my turn (%.1f s)" % (time.time() - t0), saw and back, cdp.js("__t.scr()"))
    h = log()["hellos"]
    check("reconnect used the stored device token (no new approval)", len(h) == 1 and h[0]["known"] and h[0]["token"] != "", h)
    cdp.call("Page.reload")
    time.sleep(0.8)
    cdp.js(HELPERS)
    check("page refresh: straight back to my turn, no name prompt, no code in the address",
          until("__t.scr() === 'turn'", 6000) and log()["hellos"][-1]["known"] and "t=" not in cdp.js("location.href"), cdp.js("__t.scr()"))

    # ---------- desktop + keyboard ----------
    viewport(1280, 800, False)
    my_turn()
    key("2", "Digit2", 50)
    check("key 2 picks the second skill", cdp.js("(document.getElementById('pickedName') || {}).textContent") == "Pistol Shot")
    check("desktop: heroes on the left, enemies on the right, same line", cdp.js(
        "(() => { const a = document.getElementById('allies').getBoundingClientRect(), f = document.getElementById('foes').getBoundingClientRect();"
        " return a.right <= f.left && Math.abs(a.top - f.top) < 2 && a.left >= 0 && f.right <= innerWidth; })()"))
    check("desktop: shortcut hints visible", cdp.js("__t.q('.kh').some(k => k.offsetParent !== null)"))
    desk_shot = shot("controller-desktop-your-turn.png")
    key("Escape", "Escape", 27)
    check("Esc goes back to the skill list", cdp.js("__t.q('button[data-skill]').length") == 4)
    key("1", "Digit1", 49, modifiers=2)
    check("Ctrl+1 is left alone", cdp.js("__t.q('button[data-skill]').length") == 4)
    key("2", "Digit2", 50)
    key("1", "Digit1", 49)
    check("key 1 on an illegal enemy rank does nothing", len(log()["acts"]) == 0)
    key("2", "Digit2", 50)
    check("the first press on a target only looks", len(log()["acts"]) == 0)
    key("2", "Digit2", 50)
    acts = log()["acts"]
    check("keys 2 then 2: Pistol Shot on enemy rank 2", until("__t.text().includes('Done. Watch the Shared Screen')") and len(acts) == 1
          and acts[0]["skill"] == "hwm_pistol_shot" and acts[0]["target"] == 280, acts)
    my_turn()
    key("4", "Digit4", 52)
    key("q", "KeyQ", 81)
    key("q", "KeyQ", 81)
    acts = log()["acts"]
    check("keys 4 then Q: Move with ally rank 1", len(acts) == 1 and acts[0]["skill"] == "hwm_move" and acts[0]["target"] == 269, acts)
    my_turn()
    key("4", "Digit4", 52)
    key("$", "Digit4", 52, modifiers=8)
    key("$", "Digit4", 52, modifiers=8)
    acts = log()["acts"]
    check("keys 4 then Shift+4: Move with ally rank 4", len(acts) == 1 and acts[0]["target"] == 276, acts)
    my_turn(274, "Odile")
    key("p", "KeyP", 80)
    check("P once only arms pass", len(log()["acts"]) == 0 and "Tap again" in cdp.js("document.getElementById('pass').innerText"))
    key("p", "KeyP", 80)
    acts = log()["acts"]
    check("P P passes", len(acts) == 1 and acts[0]["kind"] == "pass", acts)

    # ---------- takeover, bad input, rename ----------
    # The host plays my hero ("Play for Them" on my seat): say so, instead of "Waiting for the game…" (review 2026-12-11).
    ctl(metaken=1, goto="hero:271")
    check("the host plays my hero for me: 'The host is playing Vann for you'", until("__t.scr() === 'wait' && document.getElementById('calm').innerText.includes('The host is playing Vann for you')", 4000),
          cdp.js("__t.text()")[:200])
    metrics("the host plays my hero")
    ctl(metaken=0)
    ctl(takeover=1, goto="partner")
    check("host takeover is labelled 'Acting for Host'", until("__t.scr() === 'turn' && !!document.getElementById('takeover')")
          and cdp.js("document.getElementById('takeover').textContent") == "Acting for Host", cdp.js("__t.text()"))
    # ---------- the host's phone: Play for Them and Remove (the player screen) ----------
    ctl(seat3=1)
    until("!document.getElementById('crewBtn').hidden")
    cdp.js("document.getElementById('crewBtn').click()")
    box = "document.getElementById('seatsBox')"
    row3 = "document.querySelector('#seatsBox [data-seat=\"3\"]')"
    seen = lambda: len(log()["hostseats"])
    check("host phone: the player screen lists Dana with Play for Them and Remove; the host seat and myself without",
          until("!!%s && !!%s && %s.textContent.includes('Play for Them') && %s.textContent.includes('Remove')" % (box, row3, row3, row3))
          and cdp.js("!document.querySelector('#seatsBox [data-seat=\"1\"] button') && !document.querySelector('#seatsBox [data-seat=\"2\"] button')"), cdp.js("%s.textContent" % box))
    cdp.js("document.querySelector('#seatsBox [data-k=\"pf3\"]').click()")
    check("Play for Them sends playFor on, then the row says 'You play for them' / Give Back and the host's sentence shows",
          until("%s.textContent.includes('Give Back') && %s.textContent.includes('you play for them') && document.getElementById('sheet').textContent.includes('You play for Dana now.')" % (row3, row3))
          and log()["hostseats"][-1] == {"type": "playFor", "seat": 3, "on": True}, log()["hostseats"])
    cdp.js("document.querySelector('#seatsBox [data-k=\"pf3\"]').click()")
    check("Give Back sends playFor off", until("%s.textContent.includes('Play for Them')" % row3) and log()["hostseats"][-1] == {"type": "playFor", "seat": 3, "on": False}, log()["hostseats"])
    n = seen()
    cdp.js("document.querySelector('#seatsBox [data-k=\"rm3\"]').click()")
    check("Remove asks first, in place, and sends nothing yet",
          until("%s.textContent.includes('Remove Dana?')" % box) and seen() == n and cdp.js("!!document.querySelector('#seatsBox [data-k=\"rmn3\"]')"), cdp.js("%s.textContent" % box))
    cdp.js("document.querySelector('#seatsBox [data-k=\"rmn3\"]').click()")
    check("Keep takes the question back", until("!%s.textContent.includes('Remove Dana?') && !!document.querySelector('#seatsBox [data-k=\"rm3\"]')" % box) and seen() == n)
    cdp.js("document.querySelector('#seatsBox [data-k=\"rm3\"]').click()")
    until("!!document.querySelector('#seatsBox [data-k=\"rmy3\"]')")
    cdp.js("document.querySelector('#seatsBox [data-k=\"rmy3\"]').click()")
    check("Remove, then Remove again: one remove is sent and Dana's row is gone",
          until("!%s && document.getElementById('sheet').textContent.includes('Dana was removed.')" % row3)
          and seen() == n + 1 and log()["hostseats"][-1] == {"type": "remove", "seat": 3}, log()["hostseats"])
    ctl(takeover=0, seat3=1)                               # seat3 makes the mock send a view; takeover alone does not
    check("a guest's phone lists everyone, with no Play for Them or Remove", until("!!%s && !document.querySelector('#seatsBox button')" % row3), cdp.js("%s.textContent" % box))
    cdp.js("document.getElementById('sheetClose').click()")
    ctl(seat3=0)
    # for the checks after this file and the summary at the end of check_page.py
    t.desk_shot = desk_shot
    t.n = n
    t.phone_shot = phone_shot
    t.place = place
