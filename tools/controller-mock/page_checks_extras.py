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
    ctl(tell=json.dumps({"type": "inn", "open": False}))
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("dibs and wishlist: no script errors", not errors, errors)

    # ================= selling from the shared bag (task dd2-67; Hub/Selling.cs) =================
    ctl(goto="lobby", resetparty=1, extrasreset=1, clear=1, selling="inn")
    key("Escape", "Escape", 27)
    key("g", "KeyG", 71)
    until("__t.scr() === 'bag'")
    check("selling: the Bag tab says the Inn buys, and a price tag sits on each item it buys",
          until("(document.getElementById('sellline') || {}).textContent === 'The Inn buys items from the bag. Tap one to see its price.'")
          and until("(t => t && t.textContent === '12')(document.querySelector('[data-item=\"trinket_sharpening_stone\"] .sale'))")
          and cdp.js("!document.querySelector('[data-item=\"stagecoach_wheel_spikes\"] .sale')"), cdp.js("(document.getElementById('sellline') || {}).textContent"))
    cdp.js("document.querySelector('[data-item=\"trinket_sharpening_stone\"]').click()")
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

    # ---- plan ahead was taken out (Ashmata, 2026-12-10): reading a waiting hero's move offers no plan ----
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
