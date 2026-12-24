"""Page checks for table extras (docs/protocol-addons.md): pings, dibs, wishlist, selling from the shared bag.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import json, time


def run(t):
    check, cdp, csp_ok, ctl, key, log = t.check, t.cdp, t.csp_ok, t.ctl, t.key, t.log
    metrics, my_turn, place, shot, until, wait_acts = t.metrics, t.my_turn, t.place, t.shot, t.until, t.wait_acts
    # ================= table extras (docs/protocol-addons.md): pings, dibs, wishlist =================
    def extras(kind=None):
        return [x for x in log()["extras"] if kind is None or x.get("type") == kind]

    def wait_extras(n, kind=None, ms=3000):
        end = time.time() + ms / 1000.0
        while time.time() < end and len(extras(kind)) < n:
            time.sleep(0.05)
        return extras(kind)

    toasts = "__t.q('#pings p').map(p => p.className + ':' + p.textContent)"
    # ---- pings and suggestions ----
    ctl(extrasreset=1, clear=1, goto="partner")
    until("__t.scr() === 'wait'")
    time.sleep(0.3)
    before = cdp.js(place)
    check("pings: a 'quick reactions' button in the footer during a fight", cdp.js("!document.getElementById('reactBtn').hidden"))
    cdp.js("document.getElementById('reactBtn').click()")
    check("pings: it rolls up six reactions", cdp.js("__t.q('#reacts [data-react]').map(b => b.getAttribute('data-react'))") == ["nice", "careful", "wait", "go", "help", "thanks"])
    cdp.js("document.querySelector('[data-react=careful]').click()")
    ex = wait_extras(1, "signal")
    check("pings: 'Careful!' sends one react signal to everyone and closes the panel", len(ex) == 1 and ex[0]["kind"] == "react" and ex[0]["react"] == "careful"
          and "to" not in ex[0] and cdp.js("document.getElementById('reactPanel').hidden"), ex)
    cdp.js("document.querySelector('button[data-order=\"280\"]').click()")
    until("!!document.getElementById('suggestTarget')")
    check("pings: an enemy's card offers 'Suggest Cultist Brawler to Host' while the host chooses", cdp.js("document.getElementById('suggestTarget').textContent") == "Suggest Cultist Brawler to Host")
    cdp.js("document.getElementById('suggestTarget').click()")
    ex = wait_extras(2, "signal")
    check("pings: ... sends a target suggestion to the host's seat, for the acting hero", ex[-1].get("kind") == "target" and ex[-1].get("target") == 280
          and ex[-1].get("to") == 1 and ex[-1].get("hero") == 269, ex[-1])
    cdp.js("document.querySelector('button[data-order=\"269\"]').click()")
    until("!!__t.one('#skills button[data-off]')")
    cdp.js("__t.one('#skills button[data-off]').click()")
    until("!!document.getElementById('suggestSkill')")
    cdp.js("document.getElementById('suggestSkill').click()")
    ex = wait_extras(3, "signal")
    check("pings: reading one of the host hero's moves offers 'Suggest to Host', which sends that skill", ex[-1].get("kind") == "skill" and ex[-1].get("to") == 1
          and ex[-1].get("hero") == 269 and ex[-1].get("skill"), ex[-1])
    cdp.js("document.getElementById('suggestSkill').click()")
    check("pings: the fourth within five seconds -> the host's 'Easy there' shows, nothing else happens",
          until("(%s).some(x => x.startsWith('no:Easy there'))" % toasts), cdp.js(toasts))
    check("pings: toasts, buttons and the panel never move the fight screen", cdp.js(place) == before, [before, cdp.js(place)])
    cdp.js("document.querySelector('button[data-order=\"269\"]').click()")   # close the card
    ctl(tell=json.dumps({"type": "signal", "id": 9, "from": 1, "fromName": "Host", "to": 2, "kind": "skill", "hero": 271, "skill": "hwm_pistol_shot", "target": 281,
                         "text": "Host suggests Vann uses Pistol Shot on Bone Archer"}))
    check("pings: an incoming suggestion for me shows as a toast", until("(%s).some(x => x.startsWith('to:Host suggests Vann'))" % toasts), cdp.js(toasts))
    my_turn()
    check("pings: on Vann's turn the suggested skill and target are outlined",
          until("!!document.querySelector('button.sugg[data-skill=\"hwm_pistol_shot\"]') && !!document.querySelector('.sugg[data-unit=\"281\"]')"),
          cdp.js("__t.q('.sugg').map(x => x.outerHTML.slice(0, 80))"))
    metrics("pings: my turn with a suggestion")
    ping_shot = shot("controller-phone-pings.png")
    cdp.js("__t.skill('Pistol Shot').click()")
    cdp.js("__t.target(281).click()")
    check("pings: once that hero's order is in, the suggestion's outline is gone (it does not wait a minute)",
          until("__t.text().includes('Done. Watch the Shared Screen')", 4000) and until("__t.q('.sugg').length === 0", 2000), cdp.js("__t.q('.sugg').map(x => x.outerHTML.slice(0, 80))"))
    my_turn()
    check("pings: ... and it is not back on that hero's next turn", cdp.js("__t.q('.sugg').length") == 0)
    ctl(tell=json.dumps({"type": "signal", "id": 10, "from": 1, "fromName": "Host", "to": 2, "kind": "skill", "hero": 271, "skill": "hwm_pistol_shot", "target": 281,
                         "text": "Host suggests Vann uses Pistol Shot on Bone Archer"}))   # suggested again, for the checks below
    until("!!document.querySelector('button.sugg[data-skill=\"hwm_pistol_shot\"]')")
    # The four things that roll up out of the footer close the same way: a tap anywhere outside it.
    shut = []
    for btn_id, panel in (("menuBtn", "menu"), ("reactBtn", "reactPanel"), ("logbar", "noticePanel")):
        cdp.js("document.getElementById('%s').click()" % btn_id)
        opened = cdp.js("!document.getElementById('%s').hidden" % panel)
        cdp.js("document.getElementById('screen').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))")
        shut.append([panel, opened, cdp.js("document.getElementById('%s').hidden" % panel)])
    cdp.js("document.getElementById('menuBtn').click(); document.getElementById('debugBtn').click()")
    opened = cdp.js("!document.getElementById('debugPanel').hidden")
    cdp.js("document.getElementById('screen').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))")
    shut.append(["debugPanel", opened, cdp.js("document.getElementById('debugPanel').hidden")])
    check("footer: Settings, quick reactions, the log and the debug list all close on a tap outside the footer", all(o and c for _, o, c in shut), shut)
    foot = cdp.js("__t.q('#dock .foot button').filter(b => b.offsetParent !== null).map(b => [b.id, Math.round(b.getBoundingClientRect().height)])")
    check("footer: its buttons are at least 46 px tall, and the page ends clear of it", len(foot) >= 2 and all(h >= 46 for _, h in foot)
          and cdp.js("parseFloat(getComputedStyle(document.body).paddingBottom) >= document.getElementById('dock').getBoundingClientRect().height"), foot)

    # ---- switching skills (play test 2026-12-10: a picked skill stayed picked and taps on other skills did nothing) ----
    sel = "__t.q('#skills .skill.sel').map(b => b.getAttribute('data-skill'))"
    def press(sk, *kinds):
        cdp.js(";".join("__t.press('button[data-skill=\"%s\"]', '%s')" % (sk, k) for k in kinds))
    def tap(sk):
        press(sk, "pointerdown", "pointerup")
    acts0 = len(log()["acts"])
    tap("hwm_pistol_shot")
    check("switching skills: a tap picks the suggested skill", until("JSON.stringify(%s) === '[\"hwm_pistol_shot\"]'" % sel), cdp.js(sel))
    tap("hwm_wicked_slice")
    check("switching skills: a tap on another skill moves the pick there; the suggestion keeps only its dashed outline",
          until("JSON.stringify(%s) === '[\"hwm_wicked_slice\"]'" % sel) and cdp.js("(b => b.classList.contains('sugg') && !b.classList.contains('sel'))(document.querySelector('button[data-skill=\"hwm_pistol_shot\"]'))"),
          cdp.js(sel))
    tap("hwm_wicked_slice")
    check("switching skills: a tap on the picked skill puts it down again", until("JSON.stringify(%s) === '[]' && !document.getElementById('pickedName')" % sel), cdp.js(sel))
    press("hwm_take_aim", "pointerdown", "pointercancel")
    tap("hwm_wicked_slice")
    check("switching skills: after a press the phone cancelled (a scroll), the next tap still picks", until("JSON.stringify(%s) === '[\"hwm_wicked_slice\"]'" % sel), cdp.js(sel))
    press("hwm_take_aim", "pointerdown", "pointerleave")
    tap("hwm_pistol_shot")
    check("switching skills: after a press that slid off its button, the next tap still picks", until("JSON.stringify(%s) === '[\"hwm_pistol_shot\"]'" % sel), cdp.js(sel))
    press("hwm_take_aim", "pointerdown")
    cdp.js("document.body.dispatchEvent(new PointerEvent('pointerup', { bubbles: true }))")   # the lift lands elsewhere
    tap("hwm_wicked_slice")
    check("switching skills: after a press whose lift never reached its button (the stuck case), the next tap picks at once",
          until("JSON.stringify(%s) === '[\"hwm_wicked_slice\"]'" % sel, 400), cdp.js(sel))
    press("hwm_take_aim", "pointerdown")                       # a finger left resting on one skill while another is tapped
    tap("hwm_pistol_shot")
    time.sleep(0.8)
    check("switching skills: a press left behind is dropped, never chosen half a second later; nothing was sent",
          cdp.js(sel) == ["hwm_pistol_shot"] and len(log()["acts"]) == acts0 and not cdp.js("!!document.querySelector('#skills .pressing')"), [cdp.js(sel), log()["acts"][acts0:]])
    tap("hwm_pistol_shot")
    until("JSON.stringify(%s) === '[]'" % sel)
    ctl(tell=json.dumps({"type": "signal", "id": 10, "from": 1, "fromName": "Host", "to": 0, "kind": "react", "react": "nice", "text": "Host: Nice!"}))
    check("pings: a reaction shows calmly as a toast and leaves by itself", until("(%s).includes(':Host: Nice!')" % toasts) and until("!(%s).some(x => x.includes('Nice'))" % toasts, 6000))
    # ---- missed pings after a reconnect (docs/protocol-addons.md): quieter, never twice, signalSeen in hello ----
    before = cdp.js(place)
    ctl(tell=json.dumps({"type": "signal", "id": 10, "from": 1, "fromName": "Host", "to": 0, "kind": "react", "react": "nice", "text": "Host: Nice!", "missed": True, "ago": 3}))
    ctl(tell=json.dumps({"type": "signal", "id": 11, "from": 1, "fromName": "Host", "to": 2, "kind": "react", "react": "careful", "text": "Host: Careful!", "missed": True, "ago": 12}))
    check("missed pings: a missed one shows as a quieter toast with how long ago", until("(%s).includes('missed:Host: Careful! \u00b7 12 s ago')" % toasts), cdp.js(toasts))
    check("missed pings: one already shown is skipped", not any("Nice" in x for x in cdp.js(toasts)), cdp.js(toasts))
    check("missed pings: the quiet toast has no animation and a calm edge",
          cdp.js("(() => { const p = __t.q('#pings p.missed')[0], s = p && getComputedStyle(p); return !!s && s.animationName === 'none' && s.borderLeftWidth === '5px'; })()"))
    check("missed pings: the fight screen does not move", cdp.js(place) == before, [before, cdp.js(place)])
    n_hello = len(log()["hellos"])
    ctl(drop=1)
    end = time.time() + 8
    while time.time() < end and len(log()["hellos"]) <= n_hello:
        time.sleep(0.1)
    check("missed pings: after a reconnect the hello says the newest ping shown (signalSeen 11)",
          len(log()["hellos"]) > n_hello and log()["hellos"][-1].get("signalSeen") == 11, log()["hellos"][-1:])
    until("__t.scr() === 'turn' || __t.scr() === 'wait'", 8000)
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("pings: no script errors", not errors, errors)

    # ---- dibs on loot ----
    ctl(goto="lobby", resetparty=1, extrasreset=1, clear=1)
    key("g", "KeyG", 71)
    until("__t.scr() === 'bag'")
    ctl(hostdibs="0:trinket_sharpening_stone")
    check("dibs: the host's dibs shows on the bag tile with its seat number",
          until("(b => b && b.textContent === '1')(document.querySelector('[data-item=\"trinket_sharpening_stone\"] .dib'))"))
    cdp.js("document.querySelector('[data-item=\"trinket_sharpening_stone\"]').click()")
    check("dibs: the item's sheet says who called it and that dibs block nothing", until("(document.getElementById('dibswho') || {}).textContent === 'Called by Host. Dibs never block anyone.'"),
          cdp.js("__t.sheet()"))
    cdp.js("document.getElementById('dibsBtn').click()")
    ex = wait_extras(1, "dibs")
    check("dibs: 'Call dibs' sends dibs on with the bag key; the sheet then lists Host first, then you",
          ex and ex[0]["item"] == "0:trinket_sharpening_stone" and ex[0]["on"] is True
          and until("document.getElementById('dibswho').textContent.startsWith('Called by Host (first), you')") and cdp.js("document.getElementById('dibsBtn').textContent") == "Release my dibs", ex)
    check("dibs: never blocks: giving the item to a hero is still open", cdp.js("__t.q('#equipon button:not(:disabled)').length") > 0)
    metrics("dibs: item sheet")
    dibs_shot = shot("controller-phone-dibs.png")
    cdp.js("document.getElementById('dibsBtn').click()")
    ex = wait_extras(2, "dibs")
    check("dibs: 'Release my dibs' sends dibs off", len(ex) == 2 and ex[1]["on"] is False and until("document.getElementById('dibsBtn').textContent === 'Call dibs'"), ex)

    # ---- wishlist ----
    cdp.js("document.getElementById('wishBtn').click()")
    ex = wait_extras(1, "wish")
    check("wishlist: a trinket's sheet adds it to my wishlist (item id and name)", ex and ex[0]["item"] == "trinket_sharpening_stone" and ex[0]["name"] == "Sharpening Stone"
          and ex[0]["on"] is True and until("document.getElementById('wishBtn').getAttribute('aria-pressed') === 'true'"), ex)
    key("Escape", "Escape", 27)
    ctl(hostwish="trinket_lucky_charm:Lucky Charm")
    check("wishlist: the Bag tab lists everyone's wishlist", until("(w => !!w && w.innerText.includes('Host') && w.innerText.includes('Lucky Charm') && w.innerText.includes('You'))(document.getElementById('wishlists'))"),
          cdp.js("(document.getElementById('wishlists') || {}).innerText"))
    cdp.js("document.querySelector('[data-unwish=\"trinket_sharpening_stone\"]').click()")
    ex = wait_extras(2, "wish")
    check("wishlist: x removes one of mine", ex[-1]["on"] is False and ex[-1]["item"] == "trinket_sharpening_stone" and until("!document.querySelector('[data-unwish]')"), ex)
    shop = {"type": "inn", "open": True, "place": "shop", "money": [{"id": "relics", "name": "Relics", "have": 50, "cart": 0}], "cart": {"stamp": 1, "need": 1, "of": 1, "votes": []}, "heroes": [],
            "offers": [{"id": "o1", "kind": "item", "sort": "trinket", "name": "Lucky Charm", "desc": "+5% crit.", "qty": 1, "cost": 10, "cur": "relics", "icon": "/icon/item/trinket_lucky_charm.png", "n": 0},
                       {"id": "o2", "kind": "item", "sort": "combat", "name": "Bandage", "desc": "Heals.", "qty": 2, "cost": 3, "cur": "relics", "n": 0},
                       {"id": "o3", "kind": "item", "sort": "trinket", "name": "Odd Bauble", "desc": "No picture yet.", "qty": 1, "cost": 9, "cur": "relics", "itemId": "trinket_bauble", "n": 0},
                       # a pet as GameInnApi lists it: the game gives pets no buy cost, so they are free (InnFeed.Free)
                       {"id": "o4", "kind": "coach", "sort": "pet", "name": "Faithful Hound", "desc": "Pet.", "qty": 1, "cost": 0, "cur": "free", "itemId": "pet_dog", "n": 0}]}
    ctl(hostwish="trinket_bauble:Bauble (old name)")
    ctl(tell=json.dumps(shop))
    check("wishlist: in the shop, an offer on the host's wishlist carries a star and the seat", until("__t.scr() === 'shop'")
          and until("(b => !!b && b.textContent === '\\u26051')(document.querySelector('[data-sale=\"o1\"] .wish'))") and not cdp.js("!!document.querySelector('[data-sale=\"o2\"] .wish')"))
    check("pets: a pet in the shop shows on the phone, priced 'Free', and the Pets filter is there",
          until("(t => !!t && t.querySelector('.cost').textContent === 'Free')(document.querySelector('[data-sale=\"o4\"]'))")
          and cdp.js("(b => !!b && !b.disabled)(document.querySelector('[data-k=\"sopet\"]'))"),
          cdp.js("(t => t && t.innerText)(document.querySelector('[data-sale=\"o4\"]'))"))
    cdp.js("document.querySelector('[data-sale=\"o1\"]').click()")
    check("wishlist: its card says 'Host wants this' and offers my wishlist", until("(document.getElementById('wishwho') || {}).textContent === '\\u2605 Host wants this'")
          and cdp.js("!!document.getElementById('wishBtn')"))
    metrics("wishlist: shop card")
    wish_shot = shot("controller-phone-wishlist-shop.png")
    cdp.js("document.getElementById('wishBtn').click()")
    ex = wait_extras(3, "wish")
    check("wishlist: from the shop it sends the item id read from the offer's picture", ex[-1]["item"] == "trinket_lucky_charm" and ex[-1]["on"] is True, ex[-1])
    check("wishlist: an offer without a picture is matched by the host's itemId", cdp.js("!!document.querySelector('[data-sale=\"o3\"] .wish')"))
    cdp.js("document.querySelector('[data-sale=\"o2\"]').click()")
    check("wishlist: not offered for things that are not trinkets", until("!!document.getElementById('tip') && document.getElementById('tip').innerText.includes('Bandage')")
          and not cdp.js("!!document.getElementById('wishBtn')"))

    # ---- descriptions line by line, with the pictures named (play test 2026-12-23: the Speed Bag's lone crescent looked like missing text) ----
    shop["offers"] = [
        {"id": "b1", "kind": "coach", "sort": "coach", "name": "Speed Bag", "desc": "[Party]\nRound Start: 5% [token_dodge]\n[!]BLOCKED BY: Slow Reflexes, Clumsy", "qty": 1, "cost": 9, "cur": "relics", "n": 0},
        {"id": "b2", "kind": "item", "sort": "trinket", "name": "Old Ring", "desc": "On hit: [token_block] (20%), [token_blind], [token_dodge+], [token_dodge+]\n+1 [token_block] Block", "qty": 1, "cost": 9, "cur": "relics", "n": 0}]
    ctl(tell=json.dumps(shop))
    lines = "__t.q('#tip .ln').map(n => n.textContent.trim())"
    until("!!document.querySelector('[data-sale=\"b1\"]')")
    cdp.js("document.querySelector('[data-sale=\"b1\"]').click()")
    check("item text: the game's own lines, the lone picture named, [Party] is text and the mark is not shown",
          until(lines + ".length === 3") and cdp.js(lines) == ["[Party]", "Round Start: 5%  Dodge", "BLOCKED BY: Slow Reflexes, Clumsy"], cdp.js(lines))
    check("item text: 'BLOCKED BY' has its own colour",
          cdp.js("(q => getComputedStyle(q[2]).color !== getComputedStyle(q[0]).color && q[2].classList.contains('blocked') && !q[0].classList.contains('blocked'))(__t.q('#tip .ln'))"))
    metrics("item text: Speed Bag card")
    shot("controller-phone-item-lines.png")
    cdp.js("document.querySelector('[data-sale=\"b2\"]').click()")
    check("item text: a line with several pictures stays short; a name the game already wrote is not written twice",
          until(lines + ".length === 2 && " + lines + "[1].endsWith('Block')") and cdp.js(lines + "[1]").count("Block") == 1 and "Dodge" not in cdp.js("__t.q('#tip .ln')[0].innerText"), cdp.js(lines))
    check("item text: a line with pictures is a full finger high", cdp.js("__t.q('#tip .ln.pics').every(n => n.getBoundingClientRect().height >= 44)"))
    cdp.js("__t.q('#tip .ln')[0].click()")
    names = "__t.q('#picnames li b').map(n => n.textContent)"
    check("item text: tapping the line lists each picture once, by name", until("!!document.getElementById('picnames')") and cdp.js(names) == ["Block", "Blind", "Dodge+"], cdp.js(names))
    time.sleep(0.5)   # the list has slid in
    metrics("item text: what the icons mean")
    shot("controller-phone-item-pictures.png")
    key("Escape", "Escape", 27)
    check("item text: closing the list leaves the shop card open", until("!document.getElementById('picnames')") and cdp.js("(document.getElementById('tip') || {innerText: ''}).innerText.includes('Old Ring')"))
    ctl(tell=json.dumps({"type": "inn", "open": False}))

    # ---- the odd mastery point at the Inn: Roll from the phone (play test 2026-12-10: only the Shared Screen could roll) ----
    ctl(place="inn")
    inn_roll = {"type": "inn", "open": True, "place": "inn", "roll": True, "money": [], "cart": {"stamp": 1, "need": 1, "of": 1, "votes": []}, "heroes": [], "offers": [],
                "points": {"shares": [{"seat": 1, "n": 1}, {"seat": 2, "n": 1}, {"seat": 3, "n": 1}, {"seat": 4, "n": 1}]}, "armor": 1, "armorMax": 2, "wheels": 1, "wheelsMax": 2, "rest": []}
    cdp.js("document.getElementById('tab-battle').click()")
    ctl(tell=json.dumps(inn_roll))
    check("inn dice: the Roll card shows on the Inn's first page, where everyone arrives", until("__t.scr() === 'place' && !!document.getElementById('rolldice')", 4000),
          cdp.js("[__t.scr(), !!document.getElementById('rolldice')]"))
    # Four players: four dice stand in one row on a 360 px phone, a little smaller than two or three do.
    t.viewport(360, 640, True)
    dice = cdp.js("__t.q('#rollcard .dieslot').map(x => { const r = x.getBoundingClientRect(); return [Math.round(r.left), Math.round(r.right), Math.round(r.top)]; })")
    check("inn dice: four dice fit a 360 px phone in one row, each a numbered die lying unthrown", len(dice) == 4 and all(l >= 0 and r <= 360 for l, r, _ in dice) and len({top for _, _, top in dice}) == 1
          and [x["cls"] for x in cdp.js("__t.dies('#rollcard')")] == ["die lying"] * 4 and [x["pose"] for x in cdp.js("__t.dies('#rollcard')")] == [cdp.js("dd2dice.lying('inn|%d')" % n) for n in (1, 2, 3, 4)], dice)
    metrics("inn roll card with four dice")
    t.shot("controller-phone-four-dice.png")
    before = len(log()["other"])
    now = cdp.js("(() => { document.getElementById('rolldice').click(); const b = document.getElementById('rolldice'); b.click(); return [b.disabled, b.textContent]; })()")
    time.sleep(0.4)
    sent = [m for m in log()["other"][before:] if m.get("type") == "roll"]
    check("inn dice: Roll on the phone sends one roll for the Inn (no decision id), and says 'Rolling…' meanwhile", len(sent) == 1 and not sent[0].get("decision") and now == [True, "Rolling…"], [sent, now])
    check("inn dice: if nothing comes of it, the button can be pressed again after 3 s",
          until("(b => !!b && !b.disabled && b.textContent === 'Roll the dice')(document.getElementById('rolldice'))", 4500), cdp.js("(document.getElementById('rolldice') || {}).textContent"))
    ctl(tell=json.dumps(dict(inn_roll, roll=False)))
    check("inn dice: the card goes once the dice are thrown", until("!document.getElementById('rolldice')", 3000))
    ctl(tell=json.dumps({"type": "inn", "open": False}), place="off")

    # ---- the map (MapFeed): stop pictures and the coach (play test 2026-12-10: no pictures, no coach in a town) ----
    stops = [{"id": "b1r0n0", "row": 0, "x": -20, "y": 9550, "state": "visited", "kind": "gate", "name": "Gate", "icon": "/icon/ui/node_gate.png"},
             {"id": "b1r1n0", "row": 1, "x": -940, "y": 10950, "state": "current", "kind": "storyassist", "name": "Town", "icon": "/icon/ui/node_storyassist.png"},
             {"id": "b1r1n1", "row": 1, "x": 780, "y": 10870, "state": "reachable", "kind": "watchtower", "name": "Watchtower", "icon": "/icon/ui/node_watchtower.png"},
             {"id": "b1r2n0", "row": 2, "x": -70, "y": 12440, "state": "reachable", "kind": "unknown", "name": ""}]
    ctl(tell=json.dumps({"type": "map", "region": "City", "distance": "2 stops to the end", "goals": [], "nodes": stops,
                         "roads": [{"from": "b1r0n0", "to": "b1r1n0", "kind": "safe", "taken": True}, {"from": "b1r0n0", "to": "b1r1n1", "kind": "unknown"},
                                   {"from": "b1r1n0", "to": "b1r2n0", "kind": "unknown"}]}))
    cdp.js("document.getElementById('tab-map').click()")
    check("map: every revealed stop shows its picture (two-word types too), an unscouted one its '?'",
          until("__t.scr() === 'map' && ['b1r0n0', 'b1r1n0', 'b1r1n1'].every(id => (n => !!n && !!n.querySelector('.ic.has img'))(document.querySelector('[data-stop=\"' + id + '\"]')))", 5000)
          and cdp.js("(n => n && n.textContent)(document.querySelector('[data-stop=\"b1r2n0\"] .ic'))") == "?",
          cdp.js("__t.q('#map .stop').map(n => n.getAttribute('data-stop') + ':' + (n.querySelector('.ic') || {}).className)"))
    coach_in_box = ("(() => { const c = document.getElementById('coach'), b = document.getElementById('map'); if (!c || !b) return false; const r = c.getBoundingClientRect(), m = b.getBoundingClientRect();"
                    " return r.width > 0 && r.right > m.left && r.left < m.right && r.bottom > m.top && r.top < m.bottom; })()")
    check("map: the coach is on the map, at the stop the party is in", until(coach_in_box, 3000), cdp.js("(c => c && c.style.transform)(document.getElementById('coach'))"))
    ctl(tell=json.dumps({"type": "pos", "x": 0, "y": 0}))       # a town the minimap cannot place: (0, 0), far off this map
    time.sleep(0.6)
    check("map: a coach position far off the map is ignored; the coach stays on the current stop", cdp.js(coach_in_box),
          cdp.js("(c => c && c.style.transform)(document.getElementById('coach'))"))
    ctl(tell=json.dumps({"type": "pos", "x": 300, "y": 11500}))
    time.sleep(0.6)
    check("map: a real position still moves the coach", cdp.js(coach_in_box))
    # Review 2026-12-11: every resize (the address bar sliding away) threw the zoom and the place away.
    world_h = "parseFloat(document.querySelector('#map .world').style.height)"
    h0 = cdp.js(world_h)
    cdp.js("document.querySelector('[data-k=\"zin\"]').click()")
    h1 = cdp.js(world_h)
    cdp.js("(b => { const r = b.getBoundingClientRect(), ev = (t, y) => b.dispatchEvent(new PointerEvent(t, { bubbles: true, pointerId: 7, clientX: r.left + 100, clientY: y })); ev('pointerdown', r.top + 80); ev('pointermove', r.top + 120); ev('pointermove', r.top + 160); window.dispatchEvent(new PointerEvent('pointerup', { pointerId: 7 })); })(document.getElementById('map'))")
    at = "document.querySelector('#map .world').style.transform"
    find = "!document.getElementById('findcoach').hidden"
    moved = until(find, 2000)
    t.viewport(360, 584, True)                                # the same width, another height
    time.sleep(0.4)
    check("map: a resize that keeps the width keeps the zoom and the place looked at ('Find the coach' still offered)",
          h1 > h0 and moved and cdp.js(world_h) == h1 and cdp.js(find), [h0, h1, cdp.js(world_h), moved, cdp.js(find), cdp.js(at)])
    t.viewport(412, 640, True)                                # the phone was turned or the window made wider
    time.sleep(0.4)
    check("map: a new width starts over at the coach", cdp.js(world_h) == h0 and not cdp.js(find), [h0, cdp.js(world_h), cdp.js(find)])
    t.viewport(360, 640, True)
    time.sleep(0.3)
    sizes = cdp.js("__t.q('#map .stop').map(b => Math.round(b.getBoundingClientRect().width))")
    check("map: stops never shrink under 36 px across", sizes and min(sizes) >= 36, sizes)
    ctl(tell=json.dumps({"type": "map", "region": "Odd", "distance": "", "goals": [], "nodes": [dict(s, row=s["row"] + 1) for s in stops], "roads": []}))
    check("map: a map with no stop in row 0 still draws (no 'Start' label, no error)",
          until("__t.q('#map .stop').length === 4 && __t.q('#map .mend').length === 1", 3000) and not [l for l in cdp.js("__t.log()") if "error" in l.lower()],
          [cdp.js("__t.q('#map .mend').map(x => x.textContent)"), [l for l in cdp.js("__t.log()") if "error" in l.lower()]])
    check("map: a stop's card says 'Roads here: …'", cdp.js("(() => { document.querySelector('[data-stop=\"b1r2n0\"]').click(); return document.getElementById('stopinfo').innerText; })()").find("Roads here: ") >= 0,
          cdp.js("(document.getElementById('stopinfo') || {}).innerText"))
    cdp.js("document.getElementById('tab-battle').click()")
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("dibs and wishlist: no script errors", not errors, errors)

    # ---- two stacks of the same thing in the bag: each tile keeps its own picture (review 2026-12-11) ----
    ctl(goto="lobby", resetparty=1, extrasreset=1, clear=1, dupstack="combat_laudanum")
    key("Escape", "Escape", 27)
    key("g", "KeyG", 71)
    twins = "__t.q('#items [data-item=\"combat_laudanum\"]').map(b => [b.getAttribute('data-k'), b.querySelectorAll('.ic').length, (b.querySelector('.qty') || {}).textContent])"
    check("bag: two stacks of one item are two tiles, each with its own picture, key and count",
          until("__t.scr() === 'bag' && __t.q('#items [data-item=\"combat_laudanum\"]').length === 2")
          and cdp.js(twins) == [["bcombat_laudanum", 1, "×2"], ["bcombat_laudanum#2", 1, "×3"]], cdp.js(twins))
    cdp.js("__t.q('#items [data-item=\"combat_laudanum\"]')[1].focus()")
    ctl(note="a redraw")
    time.sleep(0.4)
    check("bag: ... and a redraw keeps the focus on the stack it was on", cdp.js("document.activeElement.getAttribute('data-k')") == "bcombat_laudanum#2", cdp.js("document.activeElement.getAttribute('data-k')"))

    # ================= selling from the shared bag (Hub/Selling.cs) =================
    ctl(goto="lobby", resetparty=1, extrasreset=1, clear=1, selling="inn")
    key("Escape", "Escape", 27)
    key("g", "KeyG", 71)
    until("__t.scr() === 'bag'")
    check("selling: the Bag tab says the Inn buys, and a price tag sits on each item it buys",
          until("(document.getElementById('sellline') || {}).textContent === 'The Inn buys items from the bag. Tap one to see its price.'")
          and until("(t => t && t.textContent === '12')(document.querySelector('[data-item=\"trinket_sharpening_stone\"] .sale'))")
          and cdp.js("!document.querySelector('[data-item=\"stagecoach_wheel_spikes\"] .sale')"), cdp.js("(document.getElementById('sellline') || {}).textContent"))
    cdp.js("document.querySelector('[data-item=\"trinket_sharpening_stone\"]').click()")
    check("selling: the money's picture sits beside 'Sells for'", until("!!document.querySelector('#saleprice .ic.has img')", 4000)
          and cdp.js("(r => r.width >= 16 && r.width <= 32)(document.querySelector('#saleprice .ic').getBoundingClientRect())"), cdp.js("(document.getElementById('saleprice') || {}).innerHTML"))
    check("selling: the item's card shows its price and a Sell button",
          until("((document.getElementById('saleprice') || {}).textContent || '').includes('Sells for 12 Relics')") and cdp.js("document.getElementById('sellBtn').textContent") == "Sell it for 12 Relics",
          cdp.js("(document.getElementById('sellbox') || {}).innerText"))
    n_ex = len(extras("sell"))
    cdp.js("document.getElementById('sellBtn').click()")
    check("selling: the first tap only arms it ('Tap again'), nothing is sent",
          until("document.getElementById('sellBtn').textContent === 'Tap again to sell it for 12 Relics'") and (time.sleep(0.4) or len(extras("sell")) == n_ex))
    metrics("selling: armed")
    sell_shot = shot("controller-phone-selling.png")
    cdp.js("document.getElementById('sellBtn').click()")
    ex = wait_extras(n_ex + 1, "sell")
    check("selling: the second tap sends one sell with the bag key, the stack size and the price it showed",
          len(ex) == n_ex + 1 and ex[-1]["key"] == "0:trinket_sharpening_stone" and ex[-1]["qty"] == 1 and ex[-1]["price"] == 12, ex[-1:])
    check("selling: the sale is confirmed and the item leaves the bag", until("(%s).some(x => x === 'ok:Quinn sold Sharpening Stone for 12 Relics')" % toasts)
          and until("!document.querySelector('[data-item=\"trinket_sharpening_stone\"]')"), cdp.js(toasts))
    key("Escape", "Escape", 27)
    cdp.js("document.querySelector('[data-item=\"combat_laudanum\"]').click()")
    check("selling: a stack sells whole, and the card says so", until("(document.getElementById('sellBtn') || {}).textContent === 'Sell all 2 for 8 Relics'")
          and "the whole stack of 2" in cdp.js("document.getElementById('saleprice').textContent"))
    key("Escape", "Escape", 27)
    cdp.js("document.querySelector('[data-item=\"stagecoach_wheel_spikes\"]').click()")
    check("selling: an item nobody buys says so, with no button", until("(document.getElementById('nosale') || {}).textContent === 'Nobody here buys this.'") and cdp.js("!document.getElementById('sellBtn')"))
    key("Escape", "Escape", 27)
    ctl(selling="hostonly")
    cdp.js("document.querySelector('[data-item=\"combat_laudanum\"]').click()")
    check("selling: host-only spending -> prices still shown, no button, and why", until("(document.getElementById('sellwhy') || {}).textContent === 'Only the host sells while spending is host-only'")
          and cdp.js("!document.getElementById('sellBtn')"))
    key("Escape", "Escape", 27)
    ctl(selling="stuck")
    check("selling: a read that failed shows 'The Shared Screen needs a click', no prices, no buttons",
          until("(document.getElementById('sellline') || {}).textContent.startsWith('The Shared Screen needs a click')") and cdp.js("!document.querySelector('.gi .sale')"))
    cdp.js("document.querySelector('[data-item=\"combat_laudanum\"]').click()")
    check("selling: ... and the item's card says the same instead of a Sell button", until("(document.getElementById('sellbox') || {}).textContent.startsWith('The Shared Screen needs a click')")
          and cdp.js("!document.getElementById('sellBtn')"))
    key("Escape", "Escape", 27)
    ctl(selling="off")
    check("selling: closed -> no line, no tags, no sell box", until("!document.getElementById('sellline')") and cdp.js("!document.querySelector('.gi .sale')"))
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("selling: no script errors", not errors, errors)

    # ================= "Drop from bag" (2026-12-24; Hub/Dropping.cs) =================
    ctl(goto="lobby", resetparty=1, extrasreset=1, clear=1)
    key("g", "KeyG", 71)
    until("__t.scr() === 'bag'")
    check("drop: an empty list shows only how it works", until("!!document.getElementById('drophint')") and cdp.js("!document.getElementById('dropbox')"))
    n_ex = len(extras("drop"))
    cdp.js("document.querySelector('[data-item=\"combat_laudanum\"]').click()")
    check("drop: an item's card offers to add the whole stack", until("(document.getElementById('dropadd') || {}).textContent === 'Add to \"Drop from bag\" \u00b7 \u00d72'"), cdp.js("(document.getElementById('dropadd') || {}).textContent"))
    cdp.js("document.getElementById('dropadd').click()")
    ex = wait_extras(n_ex + 1, "drop")
    check("drop: it sends the item and how many", ex[-1].get("verb") == "add" and ex[-1].get("item") == "combat_laudanum" and ex[-1].get("n") == 2, ex[-1:])
    check("drop: the card then says it is in the list and can take it out", until("(document.getElementById('indrop') || {}).textContent.includes('2 of')"))
    key("Escape", "Escape", 27)
    check("drop: the Bag tab shows the list and marks the item, nothing is gone yet", until("!!document.querySelector('[data-drop=\"combat_laudanum\"]') && !!document.querySelector('[data-item=\"combat_laudanum\"] .droptag')"))
    ctl(dropsay=json.dumps({"verb": "add", "item": "trinket_sharpening_stone"}))
    check("drop: another player adds something, and the row says who", until("(document.querySelector('[data-drop=\"trinket_sharpening_stone\"]') || {textContent: ''}).textContent.includes('added this')"))
    metrics("drop: the list")
    shot("controller-phone-drop.png")
    cdp.js("document.querySelector('[data-keep=\"combat_laudanum\"]').click()")
    check("drop: minus takes one out", until("document.querySelector('[data-drop=\"combat_laudanum\"] .count b').textContent === '1'"))
    cdp.js("document.getElementById('dropgo').click()")
    check("drop: my vote alone drops nothing", until("(document.getElementById('dropvotes') || {}).textContent === 'You want to drop this. Waiting for the others.'") and cdp.js("!!document.querySelector('[data-item=\"trinket_sharpening_stone\"]')"), cdp.js("(document.getElementById('dropvotes') || {}).textContent"))
    ctl(dropsay=json.dumps({"verb": "take", "item": "combat_laudanum"}))
    check("drop: a changed list starts the vote again", until("!document.getElementById('dropvotes') && !!document.getElementById('dropgo')"))
    cdp.js("document.querySelector('[data-tab=\"heroes\"]').click()")
    until("__t.scr() === 'heroes'")
    check("drop: no card on other tabs while nobody has voted", cdp.js("!document.getElementById('dropcard')"))
    stamp = ctl()["dropstamp"]
    ctl(dropsay=json.dumps({"verb": "vote", "list": stamp}))
    check("drop: another player's vote comes to whatever tab is open", until("(document.querySelector('#dropcard') || {textContent: ''}).textContent.includes('Sharpening Stone')") and cdp.js("document.getElementById('dropgo').textContent.includes('1/2')"), cdp.js("(document.querySelector('#dropcard') || {}).textContent"))
    metrics("drop: the vote card")
    shot("controller-phone-drop-vote.png")
    cdp.js("document.getElementById('dropgo').click()")
    check("drop: with enough votes the item is gone and the card too", until("!document.getElementById('dropcard')"))
    cdp.js("document.querySelector('[data-tab=\"bag\"]').click()")
    check("drop: ... from the Bag tab as well", until("__t.scr() === 'bag' && !document.querySelector('[data-item=\"trinket_sharpening_stone\"]') && !document.getElementById('dropbox')"))
    cdp.js("document.querySelector('[data-item=\"stagecoach_wheel_spikes\"]').click()")
    check("drop: something the game needs says so, with no button", until("(document.getElementById('dropkept') || {}).textContent === 'This is the last trophy, and the coach needs one.'") and cdp.js("!document.getElementById('dropadd')"))
    key("Escape", "Escape", 27)
    ctl(dropwhy="Not during an encounter")
    cdp.js("document.querySelector('[data-item=\"combat_laudanum\"]').click()")
    check("drop: while it is not possible the button says why", until("(e => e && e.disabled && e.textContent === 'Drop from bag: not during an encounter')(document.getElementById('dropadd'))"))
    key("Escape", "Escape", 27)
    ctl(dropwhy="", resetparty=1)
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("drop: no script errors", not errors, errors)

    # ---- plan ahead was taken out (2026-12-10): reading a waiting hero's move offers no plan ----
    ctl(goto="fight", extrasreset=1, clear=1)
    ctl(goto="partner")
    key("b", "KeyB", 66)
    until("__t.scr() === 'wait'")
    cdp.js("document.querySelector('button[data-order=\"271\"]').click()")
    until("!!document.querySelector('#skills button[data-off=\"hwm_wicked_slice\"]')")
    cdp.js("document.querySelector('#skills button[data-off=\"hwm_wicked_slice\"]').click()")
    check("no plan ahead: my waiting hero's move card reads as before, with no 'Plan for' button and no plan box",
          until("!!document.getElementById('offabout')") and cdp.js("!document.getElementById('planSkill') && !document.querySelector('.plan, #planready, [data-plan]')"),
          cdp.js("(document.getElementById('offabout') || {}).innerText"))
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("table extras: no script errors", not errors, errors)
    csp_ok("table extras")
    ctl(goto="fight", extrasreset=1)
    # for the checks after this file and the summary at the end of check_page.py
    t.dibs_shot = dibs_shot
    t.ping_shot = ping_shot
    t.sell_shot = sell_shot
    t.wish_shot = wish_shot


def run_drive(t):
    """Run near the end (after the host-claim checks): it leaves the Drive tab's picture running, which slows later timing checks."""
    check, cdp, ctl, until = t.check, t.cdp, t.ctl, t.until
    # ---------- after a road fight: results, loot, then the reins (play test, 2026-12-13) ----------
    # The coach is still parked at the fight's stop (place 'node') until someone drives, so the driver gets Drive.
    def fight_to_road(who, host):
        ctl(goto="fight", place="off", youhost=1 if host else 0, clear=1)
        ctl(tell=json.dumps({"type": "pcnote", "may": not host, "front": True, "panel": False}))
        until("__t.scr() === 'turn' || __t.scr() === 'wait'", 6000)
        ctl(tell=json.dumps({"type": "screens", "cards": [{"kind": "tutorial", "key": "tutorial:900", "title": "Victory", "text": "", "lines": [], "may": True, "button": "Continue"}]}))
        until("__t.scr() === 'screen'")
        ctl(tell=json.dumps({"type": "screens", "cards": []}))
        ctl(tell=json.dumps({"type": "loot", "open": True, "title": "Loot", "text": "", "gains": [], "items": [{"key": "0:gold", "name": "Gold", "desc": "", "qty": 20}]}))
        seen_loot = until("__t.scr() === 'loot'")
        if host:
            left = lambda: [m for m in t.log()["other"] if m.get("type") == "loot" and m.get("verb") == "leave"]
            word = "document.getElementById('lootleave').textContent"
            n0 = len(left())
            cdp.js("document.getElementById('lootleave').click(); document.getElementById('lootleave').click()")
            time.sleep(0.3)
            check("loot: a bounced double tap on Leave the rest leaves nothing", len(left()) == n0 and cdp.js(word) == "Sure? Tap again to leave it", cdp.js(word))
            check("loot: Leave the rest is not armed for ever", until(word + " === 'Leave the rest'", 5000), cdp.js(word))
            cdp.js("document.getElementById('lootleave').click()")
            time.sleep(0.4)
            cdp.js("document.getElementById('lootleave').click()")
            time.sleep(0.3)
            check("loot: two separate taps leave it", len(left()) == n0 + 1, left())
        ctl(combat=0, place="node")
        ctl(tell=json.dumps({"type": "loot", "open": False}))
        check(who + ": fight, results, loot, then the Drive tab opens by itself at the stop", seen_loot and until("__t.scr() === 'pc'", 4000), cdp.js("__t.scr()"))
        ctl(place="road")
        check(who + ": ... and stays on Drive once the coach rolls", until("__t.scr() === 'pc'"), cdp.js("__t.scr()"))
    def stop_to_road(who, host, with_loot):
        ctl(goto="lobby", place="node", youhost=1 if host else 0, clear=1)
        ctl(combat=0)
        ctl(tell=json.dumps({"type": "pcnote", "may": not host, "front": True, "panel": False}))
        ctl(decide="node")
        seen = until("__t.scr() === 'decision'", 6000)
        ctl(decide="off")
        if with_loot:
            ctl(tell=json.dumps({"type": "loot", "open": True, "title": "Loot", "text": "", "gains": [], "items": [{"key": "0:gold", "name": "Gold", "desc": "", "qty": 5}]}))
            seen = seen and until("__t.scr() === 'loot'")
            ctl(tell=json.dumps({"type": "loot", "open": False}))
        check(who + ": a stop without a fight" + (", with loot" if with_loot else "") + ", then the Drive tab opens by itself",
              seen and until("__t.scr() === 'pc'", 4000), cdp.js("__t.scr()"))
    fight_to_road("host's phone", True)
    fight_to_road("guest allowed to drive", False)
    for host, who in ((True, "host's phone"), (False, "guest allowed to drive")):
        stop_to_road(who, host, True)
        stop_to_road(who, host, False)
        # The bag is too full to drive: the game opens it, the phones follow. Fine again: back to the reins (play test, 2026-12-23).
        ctl(goto="lobby", place="node", youhost=1 if host else 0, clear=1)
        ctl(combat=0)
        ctl(tell=json.dumps({"type": "pcnote", "may": not host, "front": True, "panel": False}))
        ctl(decide="node")
        seen = until("__t.scr() === 'decision'", 6000)
        ctl(bagover=2)
        ctl(decide="off")
        check(who + ": a bag too full to drive opens the Bag tab and says so", seen and until("__t.scr() === 'bag' && !!document.getElementById('bagover')", 6000), cdp.js("__t.scr()"))
        cdp.js("document.querySelector('[data-tab=\"pc\"]').click()")
        check(who + ": ... and the Drive tab says why the coach stands still", until("__t.scr() === 'pc' && /2 stacks too many/.test((document.getElementById('bagover') || {}).textContent)"), cdp.js("__t.text()"))
        cdp.js("document.querySelector('[data-tab=\"bag\"]').click()")
        until("__t.scr() === 'bag'")
        ctl(bagover=0)
        check(who + ": once the bag is fine, Drive comes back by itself", until("__t.scr() === 'pc' && !document.getElementById('bagover')", 8000), cdp.js("__t.scr()"))
        # ... and nobody has to know that: a button on the Bag tab says so at once, also after the bag window has closed.
        for may in ((True,) if host else (True, False)):
            ctl(bagover="")
            ctl(tell=json.dumps({"type": "pcnote", "may": may and not host, "front": True, "panel": False}))
            cdp.js("document.querySelector('[data-tab=\"bag\"]').click()")
            ctl(bagover=2)
            no = until("__t.scr() === 'bag' && !!document.getElementById('bagover') && !document.getElementById('bagroom')", 6000)
            cdp.js("document.getElementById('items').click()")
            ctl(bagover=0)
            word = "Drive" if may else "Map"
            check(who + ": room again: the Bag tab says so at once, with a " + word + " button", no and until("(document.getElementById('bagon') || {}).textContent === '%s' && !document.getElementById('bagover')" % word, 2500), cdp.js("__t.text()"))
            if may: t.shot("bag-room-again.png")
            ctl(bagover="")
            time.sleep(0.4)
            cdp.js("(document.getElementById('bagon') || document.body).click()")
            check(who + ": ... it outlives the bag window and opens the " + word + " tab", until("__t.scr() === '%s'" % ("pc" if may else "map"), 1500), cdp.js("__t.scr()"))
            cdp.js("document.querySelector('[data-tab=\"bag\"]').click()")
            check(who + ": ... and is gone when the Bag tab is opened again", until("__t.scr() === 'bag'") and not cdp.js("!!document.getElementById('bagroom')"))
    ctl(goto="fight", place="off", youhost=0, combat=1, clear=1)
    ctl(tell=json.dumps({"type": "pcnote", "may": False, "front": True, "panel": False}))
    cdp.js("document.querySelector('[data-tab=\"battle\"]') && document.querySelector('[data-tab=\"battle\"]').click()")
    until("__t.scr() === 'turn' || __t.scr() === 'wait'", 6000)
