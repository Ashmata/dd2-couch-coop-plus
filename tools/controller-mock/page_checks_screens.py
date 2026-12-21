"""Page checks for screen cards (run end, tutorials, memories, hero death, "needs a click"), icons, corpses and fallen
heroes, and the host forgetting or refusing this device.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import json, time


def run(t):
    HELPERS, check, cdp, ctl, key, log = t.HELPERS, t.check, t.cdp, t.ctl, t.key, t.log
    metrics, my_turn, n, shot, until, viewport = t.metrics, t.my_turn, t.n, t.shot, t.until, t.viewport
    # ---------- screen cards: run end, tutorials, memories, hero death, "needs a click" (Coop/Screens/ScreenFeed.cs) ----------
    def cards(*cs):
        ctl(tell=json.dumps({"type": "screens", "cards": list(cs)}))

    def sent_screens():
        return [m for m in log()["other"] if m.get("type") == "screen"]

    def tap_sends(js, ms=3000):
        """Runs the click; True once the page has sent one more screen message than before."""
        n = len(sent_screens())
        cdp.js(js)
        end = time.time() + ms / 1000.0
        while time.time() < end and len(sent_screens()) <= n:
            time.sleep(0.05)
        return len(sent_screens()) == n + 1

    was = cdp.js("__t.scr()")
    cards({"kind": "tutorial", "key": "tutorial:100", "title": "The Stagecoach", "text": "", "lines": ["The Stagecoach is your carriage.", "Press “Move” once."], "may": True, "button": "Got it"})
    check("tutorial card takes over with the game's words and 'Got it'",
          until("__t.scr() === 'screen' && document.getElementById('scard').getAttribute('data-kind') === 'tutorial' && __t.text().includes('Press “Move” once.')")
          and cdp.js("document.getElementById('sgo').textContent") == "Got it", cdp.js("__t.text()"))
    shot("screen-tutorial.png")
    check("'Got it' sends continue for that screen once, and the button waits for the answer",
          tap_sends("document.getElementById('sgo').click()") and until("document.getElementById('sgo').disabled")
          and sent_screens()[-1] == {"type": "screen", "key": "tutorial:100", "verb": "continue", "option": ""}, sent_screens()[-1:])
    ctl(tell=json.dumps({"type": "screennote", "ok": False, "text": "The game is asking something on the Shared Screen"}))
    check("a refusal is shown and the button works again", until("!!document.getElementById('snote') && document.getElementById('snote').textContent.includes('asking something') && !document.getElementById('sgo').disabled"),
          cdp.js("__t.text()"))

    cards({"kind": "runEnd", "key": "runEnd:1", "title": "The party has fallen", "text": "The results are on the Shared Screen.", "lines": ["Score: 120"], "ready": [], "waiting": [1, 2], "may": True, "button": "Ready"})
    check("run end: everyone's names are waited for and Ready is offered",
          until("__t.scr() === 'screen' && document.getElementById('scard').getAttribute('data-kind') === 'runEnd' && document.getElementById('swait').textContent === 'Waiting for Host, you'")
          and cdp.js("document.querySelector('#ready .hl').textContent") == "Ready" and "Score: 120" in cdp.js("__t.text()"), cdp.js("__t.text()"))
    shot("screen-run-end.png")
    # Ashmata, 2026-12-11: the run-end Ready is the hold circle, like every other ready-up.
    check("run end: Ready is the round press-and-hold circle", cdp.js("(b => b.classList.contains('holdbtn') && b.getAttribute('data-hold') === '1' && b.innerText.toLowerCase().includes('press and hold'))(document.getElementById('ready'))"))
    n = len(sent_screens())
    cdp.js("__t.press('#ready', 'pointerdown')")
    time.sleep(0.25)
    cdp.js("__t.press('#ready', 'pointerup')")
    time.sleep(0.3)
    check("run end: a short tap sends nothing and says to keep holding", len(sent_screens()) == n and "Keep holding" in cdp.js("document.getElementById('swait').textContent"),
          [sent_screens()[n:], cdp.js("document.getElementById('swait').textContent")])
    cdp.js("__t.press('#ready', 'pointerdown')")
    check("Ready, held until the ring is full, sends ready once", (lambda: (time.sleep(1.3), len(sent_screens()) == n + 1)[1])() and sent_screens()[-1] == {"type": "screen", "key": "runEnd:1", "verb": "ready", "option": ""}, sent_screens()[n:])
    cdp.js("__t.press('#ready', 'pointerup')")
    cards({"kind": "runEnd", "key": "runEnd:1", "title": "The party has fallen", "text": "", "lines": [], "ready": [2], "waiting": [1], "may": True, "button": "Ready"})
    check("once ready: 'Waiting for Host' and the circle reads 'Ready · tap to undo'", until("document.getElementById('swait').textContent === 'Waiting for Host' && !!document.getElementById('undo') && document.getElementById('undo').innerText.toLowerCase().includes('tap to undo')"),
          cdp.js("__t.text()"))
    metrics("run end, ready")
    time.sleep(0.6)   # right after a hold, a tap does not undo
    check("a tap on the circle takes it back (sends unready)", tap_sends("document.getElementById('undo').click()") and sent_screens()[-1]["verb"] == "unready", sent_screens()[-1:])

    mem = {"kind": "memory", "key": "memory:271", "title": "Choose a memory for Vann", "text": "The memory goes with this hero.", "lines": [], "hero": 271, "heroName": "Vann",
           "chooser": 1, "chooserName": "Host", "may": False, "options": [{"id": "0:mem_a", "name": "Old Wound", "desc": "+5 HP"}, {"id": "1:mem_b", "name": "Lost Love", "desc": "-stress"}]}
    cards(mem)
    check("memory for someone else's hero: options shown but not pressable, and who chooses",
          until("__t.scr() === 'screen' && document.querySelectorAll('#sopts button').length === 2 && [...document.querySelectorAll('#sopts button')].every(b => b.disabled)")
          and cdp.js("document.getElementById('swho').textContent") == "Host chooses this memory.", cdp.js("__t.text()"))
    cards(dict(mem, may=True, chooser=2, chooserName=""))
    until("!document.querySelector('#sopts button').disabled")
    shot("screen-memory.png")
    check("my hero's memory: a tap sends that choice", tap_sends("document.querySelector('#sopts [data-opt=\"1:mem_b\"]').click()") and sent_screens()[-1] == {"type": "screen", "key": "memory:271", "verb": "choose", "option": "1:mem_b"}, sent_screens()[-1:])

    cards({"kind": "stuck", "key": "stuck:read-error", "title": "The Shared Screen needs a click", "text": "Something on the Shared Screen is waiting for a click that the phones cannot read. Continue presses it.", "lines": [], "may": True, "button": "Continue"})
    check("fallback: 'The Shared Screen needs a click' with Continue", until("__t.scr() === 'screen' && __t.text().includes('The Shared Screen needs a click') && document.getElementById('sgo').textContent === 'Continue'"),
          cdp.js("__t.text()"))
    shot("screen-needs-a-click.png")
    check("... and Continue sends continue", tap_sends("document.getElementById('sgo').click()") and sent_screens()[-1] == {"type": "screen", "key": "stuck:read-error", "verb": "continue", "option": ""}, sent_screens()[-1:])

    cards({"kind": "heroDeath", "key": "death:271", "title": "Vann has died", "text": "Your hero Vann the Man-at-Arms did not survive.", "hero": 271, "may": True, "button": "OK"})
    check("hero death: no takeover, the card sits on top of what was showing", until("__t.scr() === %s && !!document.querySelector('[data-death=\"271\"]')" % json.dumps(was))
          and "Vann has died" in cdp.js("__t.text()"), [cdp.js("__t.scr()"), was])
    shot("screen-hero-death.png")
    check("OK sends ok for that death", tap_sends("document.querySelector('[data-death=\"271\"] button').click()") and sent_screens()[-1] == {"type": "screen", "key": "death:271", "verb": "ok", "option": ""}, sent_screens()[-1:])
    cards()
    check("no cards: back to the game, nothing left over", until("__t.scr() === %s && !document.querySelector('[data-death]')" % json.dumps(was)), cdp.js("__t.scr()"))
    my_turn()
    ctl(garbage=1)
    time.sleep(0.4)
    dl = " | ".join(cdp.js("__t.log()"))
    check("malformed views and unknown messages are ignored, last good view stays",
          cdp.js("__t.scr()") == "turn" and cdp.js("__t.q('button[data-skill]').length") == 4 and "bad view ignored" in dl and "unknown message" in dl, dl)
    cdp.js("document.getElementById('rename').click()")
    check("rename opens the name form prefilled", cdp.js("__t.scr() === 'name' && document.getElementById('name').value === 'Quinn'"))
    cdp.js("document.getElementById('name').value = '<b id=x>Quinn</b>'; document.getElementById('join').click()")
    check("rename is sent and shown as plain text (no markup injection)",
          until("document.getElementById('who').textContent.includes('<b id=x>Quinn</b>')") and log()["renames"] == ["<b id=x>Quinn</b>"]
          and cdp.js("!document.getElementById('x') && __t.scr() === 'turn'"), log()["renames"])

    # ---------- icons ----------
    viewport(360, 640, True)
    ctl(lateicons=0, goto="fight")
    my_turn()
    cdp.call("Page.reload")          # fresh page: its "do not retry a failed picture" memory starts empty
    time.sleep(0.8)
    cdp.js(HELPERS)
    until("__t.scr() === 'turn'", 6000)
    ic = "(n => { const b = __t.skill(n), w = b.querySelector('.ic'), i = b.querySelector('img'), r = w.getBoundingClientRect();" \
         " return { img: !!i, loaded: !!i && i.complete && i.naturalWidth > 0, has: w.classList.contains('has'), w: Math.round(r.width), h: Math.round(r.height)," \
         " src: i ? i.getAttribute('src') : '', bh: Math.round(b.getBoundingClientRect().height) }; })"
    check("skill icon is shown, name still visible as text",
          until(ic + "('Wicked Slice').loaded && " + ic + "('Wicked Slice').has") and "Wicked Slice" in cdp.js("__t.skill('Wicked Slice').innerText")
          and cdp.js(ic + "('Wicked Slice').src") == "/icon/skill/hwm_wicked_slice.png", cdp.js(ic + "('Wicked Slice')"))
    img_attrs = cdp.js("(i => [i.alt, i.decoding, i.loading, getComputedStyle(i).objectFit])(__t.skill('Wicked Slice').querySelector('img'))")
    check("icon attributes: empty alt, async decoding, eager loading, contain", img_attrs == ["", "async", "eager", "contain"], img_attrs)
    a_, b_ = cdp.js(ic + "('Wicked Slice')"), cdp.js(ic + "('Move')")
    check("skill without an icon gets a placeholder of the same size",
          not b_["img"] and not b_["has"] and (a_["w"], a_["h"]) == (b_["w"], b_["h"]) and a_["w"] >= 40 and a_["bh"] == b_["bh"], [a_, b_])
    check("icon that answers 404 falls back to the placeholder", until("!" + ic + "('Take Aim').img && !" + ic + "('Take Aim').has"),
          cdp.js(ic + "('Take Aim')"))
    before = cdp.js(ic + "('Pistol Shot')")
    top_before = cdp.js("document.getElementById('pass').getBoundingClientRect().top")
    cdp.js("__t.skill('Wicked Slice').querySelector('img').__mark = 1")
    ctl(lateicons=1)
    check("icon that arrives in a later view appears", not before["img"] and until(ic + "('Pistol Shot').loaded && " + ic + "('Pistol Shot').has"),
          [before, cdp.js(ic + "('Pistol Shot')")])
    check("... without moving the layout", cdp.js("document.getElementById('pass').getBoundingClientRect().top") == top_before)
    check("unchanged icon keeps the same <img> element across views (no flicker)",
          cdp.js("__t.skill('Wicked Slice').querySelector('img').__mark === 1"))
    ctl(goto="hero:271")
    time.sleep(0.5)
    reqs = log()["icons"]
    check("failed icon is not requested again; each icon fetched at most once",
          reqs.count("/icon/skill/hwm_take_aim.png") == 1 and len(reqs) == len(set(reqs)) and not cdp.js("__t.skill('Take Aim').querySelector('img')"), reqs)
    metrics("skill list with icons")
    icon_shot = shot("controller-phone-icons.png")
    cdp.js("__t.skill('Wicked Slice').click()")
    un = "(id => { const s = document.querySelector('[data-target=\"' + id + '\"]'), w = s.querySelector('.ic'), i = s.querySelector('img');" \
         " return { loaded: !!i && i.complete && i.naturalWidth > 0, has: w.classList.contains('has'), letter: w.textContent, w: Math.round(w.getBoundingClientRect().width) }; })"
    check("target slots: portraits where the server has them", until(un + "(279).has && " + un + "(271).has && " + un + "(269).has"),
          [cdp.js(un + "(279)"), cdp.js(un + "(271)")])
    s274, s280, s276 = cdp.js(un + "(274)"), cdp.js(un + "(280)"), cdp.js(un + "(276)")
    check("target slots: first-letter placeholder when there is no portrait, a 404, or a disallowed address",
          [s274["loaded"], s274["letter"]] == [False, "O"] and s274["w"] >= 34 and [s280["loaded"], s280["letter"]] == [False, "C"]
          and until("!" + un + "(276).has && !" + un + "(276).loaded") and s276["letter"] == "S", [s274, s280, s276])
    srcs = cdp.js("__t.q('img').map(i => i.getAttribute('src'))")
    check("only /icon/... addresses are ever loaded", srcs and all(s.startswith("/icon/") for s in srcs)
          and not any("invalid" in r for r in log()["icons"]), srcs)
    metrics("target picker with icons")
    shot("controller-phone-icons-targets.png")
    ctl(goto="partner")
    check("hero cards: portrait for one hero, letter placeholder for the other",
          until("__t.scr() === 'wait' && !!document.querySelector('#allies [data-unit=\"271\"] .ic.has img')")
          and cdp.js("(w => !w.querySelector('img') && w.textContent === 'O')(document.querySelector('#allies [data-unit=\"274\"] .ic'))"))
    metrics("hero cards with icons")

    # ---------- corpses and fallen heroes ----------
    ctl(goto="fight")
    ctl(corpse=279, kill=276)
    my_turn()
    st = ctl()
    cdp.js("__t.skill('Wicked Slice').click()")
    check("a corpse shows its health", "4/6" in cdp.js("__t.target(279).innerText"), cdp.js("__t.target(279).innerText"))
    check("a corpse that is a legal target is a targetable slot", cdp.js("__t.legal()") == [279, 280]
          and "Corpse" in cdp.js("__t.target(279).innerText"), [cdp.js("__t.legal()"), cdp.js("__t.names('#foes')")])
    key("1", "Digit1", 49)
    key("1", "Digit1", 49)
    acts = log()["acts"]
    check("corpse can be targeted (key 1); act.v is turn.v (the mock's top-level view v is a different number)",
          len(acts) == 1 and acts[0]["target"] == 279 and acts[0]["v"] == st["turn"]["v"], [acts, st])
    my_turn(274, "Odile")
    check("a corpse that is not targetable is not shown", cdp.js("__t.names('#foes')") == ["-", "Cultist Brawler", "Bone Archer", "-"],
          cdp.js("__t.names('#foes')"))
    cdp.js("__t.skill('Move').click()")
    check("a dead hero is shown greyed out, marked Dead, and cannot be targeted",
          cdp.js("(() => { const b = __t.target(276); return !!b && b.disabled && b.classList.contains('dead') && b.innerText.includes('Dead'); })()")
          and cdp.js("__t.legal()") == [271, 269] and "Sister Maud" not in cdp.js("document.getElementById('order').innerText"), cdp.js("__t.legal()"))
    ctl(goto="fight")
    my_turn()

    # ---------- host forgot this device (new game launch) / host refused ----------
    old = cdp.js("localStorage.getItem('dd2ss.token')")
    ctl(forget=1, clear=1)
    ctl(drop=1)
    check("unknown device token -> pending again",
          until("__t.scr() === 'pending'", 6000), [cdp.js("__t.log()"), log()["hellos"]])
    check("... then seated again, and the stored token was replaced by the new one",
          until("__t.scr() === 'turn'", 5000) and cdp.js("localStorage.getItem('dd2ss.token')") not in ("", None, old)
          and log()["hellos"][0]["token"] == old)
    ctl(forget=1, reject=1, clear=1)
    ctl(drop=1)
    check("refused by the host -> rejected screen with the server's message",
          until("__t.scr() === 'rejected' && __t.text().includes('The host refused this device.')", 6000), cdp.js("__t.text()"))
    time.sleep(2.5)
    check("rejected -> no automatic retry", len(log()["hellos"]) == 1 and log()["conns"] == 0, log()["hellos"])
    ctl(reject=0, clear=1)
    cdp.js("document.getElementById('again').click()")
    check("'Try again' clears the stored device token and asks afresh", until("__t.scr() === 'turn'", 6000)
          and log()["hellos"][0]["token"] == "" and cdp.js("localStorage.getItem('dd2ss.token')") not in ("", None), log()["hellos"])
    # The host's Accept can find the request gone (rules of 2026-12-11): nobody said no, so the page says that and offers to ask again.
    ctl(forget=1, reject=1, rejectmsg="That device is no longer waiting.", clear=1)
    ctl(drop=1)
    check("'That device is no longer waiting.' after an Accept: shown in full, not as 'Not this time', with 'Ask again'",
          until("__t.scr() === 'rejected'", 6000) and "That device is no longer waiting. Ask again and the host can let you in." in cdp.js("__t.text()")
          and "You are not in yet" in cdp.js("__t.text()") and "Not this time" not in cdp.js("__t.text()")
          and cdp.js("document.getElementById('again').textContent") == "Ask again", cdp.js("__t.text()"))
    metrics("no longer waiting screen")
    ctl(reject=0, rejectmsg="", clear=1)
    cdp.js("document.getElementById('again').click()")
    check("... 'Ask again' asks afresh and gets in", until("__t.scr() === 'turn'", 6000) and log()["hellos"][0]["token"] == "", log()["hellos"])

    # for the checks after this file and the summary at the end of check_page.py
    t.icon_shot = icon_shot
