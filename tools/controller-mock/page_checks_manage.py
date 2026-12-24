"""Page checks for version 2: tabs, hero sheets, the shared bag, your turn while on another tab, an older server, desktop.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import time


def run(t):
    HELPERS, check, cdp, ctl, key = t.HELPERS, t.check, t.cdp, t.ctl, t.key
    log, metrics, my_turn, shot, until, viewport = t.log, t.metrics, t.my_turn, t.shot, t.until, t.viewport
    # ================= version 2: tabs, hero sheets, shared bag =================
    def wait_manages(n, ms=6000):
        end = time.time() + ms / 1000.0
        while time.time() < end and len(log()["manages"]) < n:
            time.sleep(0.05)
        return log()["manages"]

    def reload():
        cdp.call("Page.reload")
        time.sleep(0.8)
        cdp.js(HELPERS)

    viewport(360, 640, True)
    ctl(resetparty=1, goto="lobby", mmode="ok", mdelay=0, manage="auto", legacy=0, clear=1)
    check("tab bar appears in the game, Battle selected", until("__t.scr() === 'lobby' && !document.getElementById('tabs').hidden")
          and cdp.js("__t.one('#tab-battle').getAttribute('aria-current')") == "page")
    check("phone: tabs at the top, footer at the bottom of the screen",
          cdp.js("Math.abs(document.getElementById('tabs').getBoundingClientRect().top) < 1.5 && Math.abs(document.getElementById('dock').getBoundingClientRect().bottom - innerHeight) < 1.5"))
    cdp.js("__t.one('#tab-heroes').click()")
    check("tap Heroes tab", until("__t.scr() === 'heroes'") and cdp.js("__t.one('#tab-heroes').getAttribute('aria-current')") == "page")
    cdp.js("__t.one('#tab-bag').click()")
    check("tap Bag tab", until("__t.scr() === 'bag'"))
    reload()
    check("last tab is remembered across a reload", until("__t.scr() === 'bag'", 6000), cdp.js("__t.scr()"))
    key("h", "KeyH", 72)
    k1 = cdp.js("__t.scr()")
    key("g", "KeyG", 71)
    k2 = cdp.js("__t.scr()")
    key("b", "KeyB", 66)
    k3 = cdp.js("__t.scr()")
    check("keys H, G, B switch tabs", [k1, k2, k3] == ["heroes", "bag", "lobby"], [k1, k2, k3])

    # ---------- heroes tab ----------
    key("h", "KeyH", 72)
    check("heroes: four heroes, mine first and marked 'yours'",
          cdp.js("__t.q('#hsel .hpick .nm').map(n => n.textContent)") == ["Vann", "Odile", "Garrick", "Sister Maud"]
          and cdp.js("__t.q('#hsel .hpick').map(b => b.innerText.toLowerCase().includes('yours'))") == [True, True, False, False])
    hd = cdp.js("document.getElementById('herohead').innerText")
    check("sheet header: name, class, path, owner, hp, stress",
          all(x.lower() in hd.lower() for x in ("Vann", "Highwayman · Sharpshot", "Your hero", "HP 35/35", "Stress 0")), hd)
    check("skills: equipped count, check mark on equipped, mastered mark, lock",
          cdp.js("__t.eq()") == "4 / 5 equipped" and cdp.js("__t.on('hwm_wicked_slice') && __t.tile('hwm_wicked_slice').innerText.includes('✓')")
          and cdp.js("!__t.on('hwm_grapeshot') && !__t.tile('hwm_grapeshot').innerText.includes('✓')")
          and "★" in cdp.js("__t.tile('hwm_wicked_slice').innerText") and "locked" in cdp.js("__t.tile('hwm_double_tap').innerText").lower(),
          cdp.js("__t.tile('hwm_wicked_slice').innerText"))
    check("equipment slots, quirks and stats are listed",
          "Lucky Coin" in cdp.js("__t.slot('trinket0').innerText") and "Empty" in cdp.js("__t.slot('trinket1').innerText")
          and "Empty" in cdp.js("__t.slot('combat0').innerText") and "Hard Noggin" in cdp.js("__t.one('#quirks').innerText")
          and "Speed" in cdp.js("__t.one('#stats').innerText"))
    check("relationships: three others, with the game's word and score, a formed one framed",
          cdp.js("[...document.querySelectorAll('#bonds .bond')].map(b => b.querySelector('b').textContent + ' ' + b.querySelector('.num').textContent + (b.classList.contains('formed') ? '!' : '')).join('|')") == "Respectful 18 / 20!|Friendly 15 / 20|Unfriendly 6 / 20", cdp.js("(__t.one('#bonds') || {}).innerText"))
    cdp.js("document.querySelector('[data-bond=\"274\"]').click()")
    check("relationships: a tap opens the game's text with the chances", until("(__t.one('#sheetDesc') || {textContent: ''}).textContent.includes('38%')"), cdp.js("__t.text()"))
    metrics("relationship sheet")
    shot("controller-phone-bond.png")
    cdp.js("__t.one('#bondgo').click()")
    check("relationships: 'Show' goes to the other hero", until("__t.one('.hpick.on').getAttribute('data-hero') === '274' && document.querySelectorAll('#bonds .bond').length === 3"))
    cdp.js("__t.one('.hpick[data-hero=\"271\"]').click()")
    until("__t.one('.hpick.on').getAttribute('data-hero') === '271'")
    key("b", "KeyB", 66)
    key("r", "KeyR", 82)
    check("relationships: R opens them, as in the game", until("__t.scr() === 'heroes' && (r => r.top >= 0 && r.bottom <= innerHeight)(__t.one('#bondshead').getBoundingClientRect())"))
    cdp.js("window.scrollTo(0, 0)")
    metrics("heroes tab")
    heroes_shot = shot("controller-phone-heroes.png")

    st = ctl()["manage"]
    cdp.js("(() => { const b = __t.tile('hwm_grapeshot'); b.click(); b.click(); })()")   # double tap
    check("equip a skill into a free slot", until("__t.eq() === '5 / 5 equipped' && __t.on('hwm_grapeshot')"), cdp.js("__t.eq()"))
    mg = log()["manages"]
    m0 = mg[0] if mg else {}
    check("double tap sent exactly one manage, with id, manage.v, hero, verb, skill",
          len(mg) == 1 and m0.get("verb") == "equipSkill" and m0.get("hero") == 271 and m0.get("skill") == "hwm_grapeshot"
          and m0.get("v") == st["v"] and len(str(m0.get("id"))) == 32, [mg, st])

    ctl(clear=1, mdelay=800)
    cdp.js("__t.tile('hwm_tracking_shot').click()")
    check("slots full: tapping another skill starts 'pick a skill to replace' (nothing sent yet)",
          cdp.js("!!__t.one('#swap') && __t.one('#swap').innerText.includes('Tap an equipped skill to swap it for Tracking Shot')")
          and cdp.js("__t.tile('hwm_take_aim').classList.contains('rep') && __t.tile('hwm_tracking_shot').disabled") and len(log()["manages"]) == 0)
    metrics("heroes tab, swap mode")
    cdp.js("__t.tile('hwm_take_aim').click()")
    time.sleep(0.4)
    m1 = log()["manages"]
    check("swap: first message is the unequip; the equip waits for its result; controls are disabled meanwhile",
          len(m1) == 1 and m1[0]["verb"] == "unequipSkill" and m1[0]["skill"] == "hwm_take_aim"
          and cdp.js("__t.q('#screen button[data-act]:not(:disabled)').length") == 0, m1)
    m2 = wait_manages(2)
    check("swap: second message is the equip, sent only after the first result",
          len(m2) == 2 and m2[1]["verb"] == "equipSkill" and m2[1]["skill"] == "hwm_tracking_shot" and m2[1]["at"] - m2[0]["at"] >= 0.75
          and m2[1]["id"] != m2[0]["id"], m2)
    check("swap: the new view shows the result",
          until("__t.on('hwm_tracking_shot') && !__t.on('hwm_take_aim') && __t.eq() === '5 / 5 equipped' && !__t.one('#swap')"), cdp.js("__t.eq()"))
    ctl(clear=1, mdelay=0)
    time.sleep(0.3)
    cdp.js("__t.tile('hwm_double_tap').click()")
    time.sleep(0.2)
    check("locked skill cannot be toggled", cdp.js("__t.tile('hwm_double_tap').disabled") and len(log()["manages"]) == 0)

    cdp.js("__t.tile('hwm_wicked_slice').parentNode.querySelector('.info').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("info button opens the skill description in a bottom sheet", "Wicked Slice" in sh and "Melee." in sh, sh)
    metrics("skill sheet")
    key("Escape", "Escape", 27)
    check("Esc closes the sheet", cdp.js("__t.sheet()") is None)
    cdp.js("__t.tile('hwm_pistol_shot').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))")
    time.sleep(0.8)
    sh = cdp.js("__t.sheet()") or ""
    cdp.js("__t.tile('hwm_pistol_shot').dispatchEvent(new PointerEvent('pointerup', { bubbles: true })); __t.tile('hwm_pistol_shot').click()")
    check("long press opens the description and does not toggle the skill", "Pistol Shot" in sh and "Ranged." in sh and len(log()["manages"]) == 0, sh)
    cdp.js("__t.one('#sheetClose').click()")

    # equipment
    cdp.js("__t.slot('trinket1').click()")
    picks = cdp.js("__t.q('#picks [data-pick]').map(b => b.getAttribute('data-pick'))")
    check("empty trinket slot: picker lists only bag trinkets this hero can use", picks == ["trinket_sharpening_stone"], picks)
    st = ctl()["manage"]
    cdp.js("__t.one('[data-pick=\"trinket_sharpening_stone\"]').click()")
    check("equip from the slot picker", until("__t.slot('trinket1').innerText.includes('Sharpening Stone') && __t.sheet() === null"),
          cdp.js("__t.slot('trinket1').innerText"))
    mg = log()["manages"]
    check("equipItem carries the bag key, slot, hero and manage.v", len(mg) == 1 and mg[0]["verb"] == "equipItem"
          and mg[0]["item"] == "0:trinket_sharpening_stone" and mg[0]["slot"] == 1 and mg[0]["hero"] == 271 and mg[0]["v"] == st["v"], mg)
    check("item icon is shown in the slot", until("!!__t.slot('trinket1').querySelector('.ic.has img')"))
    ctl(clear=1)
    cdp.js("__t.slot('trinket1').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("filled slot: sheet with description and 'Return to bag'", "+10% damage" in sh and cdp.js("!!__t.one('#ret') && !__t.one('#ret').disabled"), sh)
    cdp.js("__t.one('#ret').click()")
    check("return to bag", until("__t.slot('trinket1').innerText.includes('Empty') && __t.sheet() === null"))
    mg = log()["manages"]
    check("unequipItem carries slot and what", len(mg) == 1 and mg[0]["verb"] == "unequipItem" and mg[0]["slot"] == 1 and mg[0]["what"] == "trinket", mg)
    cdp.js("__t.one('#quirks button').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("quirk description opens in the sheet", "Hard Noggin" in sh and "stun resistance" in sh, sh)
    cdp.js("__t.one('.veil').click()")
    check("tapping outside closes the sheet", cdp.js("__t.sheet()") is None)

    # server additions: items closed while skills stay open; an item the game will not let go of
    ctl(itemsopen=0, lockitem="trinket_lucky_coin")
    check("items closed, skills open: the reason is shown, skill tiles work, the empty slot does not",
          until("!!__t.one('#itemswhy') && __t.one('#itemswhy').innerText.includes('An encounter is on screen')")
          and cdp.js("!__t.tile('hwm_pistol_shot').disabled && __t.slot('trinket1').disabled && !__t.one('#why')"), cdp.js("__t.text()")[:200])
    cdp.js("__t.slot('trinket0').click()")
    check("items closed: an equipped item can be read, 'Return to bag' is disabled", "Lucky Coin" in (cdp.js("__t.sheet()") or "") and cdp.js("__t.one('#ret').disabled"))
    ctl(itemsopen=1)
    check("item the game will not release: says so, 'Return to bag' stays disabled",
          until("!!__t.one('#itemlocked') && __t.one('#ret').disabled && !__t.one('#sheet .why:not(#itemlocked)')"), cdp.js("__t.sheet()"))
    cdp.js("__t.one('#sheetClose').click()")
    ctl(lockitem="")
    until("!__t.one('#itemswhy')")

    # partner's hero
    cdp.js("__t.one('.hpick[data-hero=\"269\"]').click()")
    check("partner's hero: labelled, same layout, nothing to do but fill an empty slot",
          cdp.js("__t.one('#ownerlabel').textContent") == "Host's hero" and cdp.js("__t.q('#screen [data-act]').every(b => b.getAttribute('data-act') === 'slot')")
          and cdp.js("__t.tile('maa_crush').tagName") == "DIV" and cdp.js("__t.slot('trinket1').tagName") == "BUTTON"
          and cdp.js("__t.q('#tiles .info').length") == 3 and cdp.js("__t.eq()") == "2 / 5 equipped")
    check("skill tiles: the 'i' button is a 44 px target", cdp.js("__t.q('#tiles .info').every(b => (r => r.width >= 44 && r.height >= 44)(b.getBoundingClientRect()))"),
          cdp.js("__t.q('#tiles .info').map(b => [b.getBoundingClientRect().width, b.getBoundingClientRect().height])"))
    cdp.js("__t.slot('trinket0').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("partner's item can be read but not taken", "Iron Ring" in sh and cdp.js("__t.q('#sheet [data-act]').length") == 0, sh)
    cdp.js("__t.one('#sheetClose').click()")
    metrics("partner's hero")
    cdp.js("__t.one('.hpick[data-hero=\"271\"]').click()")

    # refusals and the resend rule
    ctl(clear=1, mmode="failed")
    cdp.js("__t.tile('hwm_wicked_slice').click()")
    check("failed -> the host's message is shown", until("!!__t.one('#mbanner') && __t.one('#mbanner').innerText.includes('the bag is full')"),
          cdp.js("__t.text()")[:200])
    check("failed -> the screen still shows the true state, controls work again",
          cdp.js("__t.on('hwm_wicked_slice') && __t.eq() === '5 / 5 equipped' && !__t.tile('hwm_wicked_slice').disabled"))
    metrics("heroes tab with message")
    cdp.js("__t.one('#mbanner button').click()")
    ctl(mmode="notYours")
    cdp.js("__t.tile('hwm_wicked_slice').click()")
    check("notYours -> message", until("!!__t.one('#mbanner') && __t.one('#mbanner').innerText.includes('another player')"))
    cdp.js("__t.one('#mbanner button').click()")
    ctl(clear=1, mmode="silent-once")
    cdp.js("__t.tile('hwm_wicked_slice').click()")
    time.sleep(1.2)
    check("no answer yet: the control shows it is busy, nothing else can be pressed, one message so far",
          "…" in cdp.js("__t.tile('hwm_wicked_slice').innerText") and cdp.js("__t.q('#screen button[data-act]:not(:disabled)').length") == 0
          and len(log()["manages"]) == 1)
    check("resend is answered and the change shows", until("__t.eq() === '4 / 5 equipped' && !__t.on('hwm_wicked_slice')", 7000), cdp.js("__t.eq()"))
    mg = log()["manages"]
    gap = mg[1]["at"] - mg[0]["at"] if len(mg) > 1 else -1
    check("manage: same id resent once after about 3 s (%.1f s)" % gap, len(mg) == 2 and mg[0]["id"] == mg[1]["id"] and 2.5 < gap < 4.5, mg)
    ctl(mmode="ok")
    time.sleep(0.3)
    cdp.js("__t.tile('hwm_wicked_slice').click()")
    until("__t.eq() === '5 / 5 equipped'")

    # ---------- bag tab ----------
    key("g", "KeyG", 71)
    cur = cdp.js("__t.one('#cur').innerText")
    check("bag: currencies with amounts", all(x in cur for x in ("34", "Relics", "120", "Baubles")), cur)
    check("bag: slot count and item list with kind tags and quantity",
          cdp.js("__t.one('#bagcount').textContent") == "5 / 12 slots"
          and cdp.js("__t.q('#items [data-item]').map(b => b.getAttribute('data-item'))") == ["trinket_rosary", "combat_laudanum", "inn_whiskey",
                                                                                               "stagecoach_wheel_spikes", "trinket_sharpening_stone"]
          and all(x in cdp.js("__t.one('#items').innerText") for x in ("combat item", "Inn item", "coach item", "trinket", "×2")),
          cdp.js("__t.one('#items').innerText"))
    metrics("bag tab")
    cdp.js("__t.one('[data-item=\"trinket_sharpening_stone\"]').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("bag item sheet: description and 'Give to…' with my heroes first, each with its slot",
          "+10% damage" in sh and cdp.js("__t.q('#equipon [data-on]').map(b => +b.getAttribute('data-on'))")[:2] == [271, 274]
          and "Trinket slot 2 (empty)" in cdp.js("__t.one('[data-on=\"271\"]').innerText")
          and "choose what to replace" in cdp.js("__t.one('[data-on=\"274\"]').innerText"), sh)
    metrics("bag item sheet")
    time.sleep(0.4)   # let the sheet finish sliding in
    bag_shot = shot("controller-phone-bag-item-sheet.png")
    ctl(clear=1)
    cdp.js("__t.one('[data-on=\"274\"]').click()")
    reps = cdp.js("__t.q('#sheet [data-act=\"replace\"]').map(b => b.innerText)")
    check("no free slot: the hero's current items are offered for replacement (nothing sent yet)",
          len(reps) == 2 and "Replace Bloodied Bandage" in reps[0] and "Replace Old Compass" in reps[1] and len(log()["manages"]) == 0, reps)
    metrics("bag item sheet, replace choice")
    cdp.js("__t.one('#sheet [data-rep=\"1\"]').click()")
    check("replace: sheet closes, the old item is back in the bag",
          until("__t.sheet() === null && !!__t.one('[data-item=\"trinket_old_compass\"]') && !__t.one('[data-item=\"trinket_sharpening_stone\"]')"))
    mg = log()["manages"]
    check("replace sends equipItem with the chosen slot", len(mg) == 1 and mg[0]["verb"] == "equipItem" and mg[0]["hero"] == 274
          and mg[0]["slot"] == 1 and mg[0]["item"] == "4:trinket_sharpening_stone", mg)
    ctl(clear=1)
    cdp.js("__t.one('[data-item=\"combat_laudanum\"]').click()")
    check("combat item: empty slot offered on Vann", "Combat item slot (empty)" in cdp.js("__t.one('[data-on=\"271\"]').innerText"))
    cdp.js("__t.one('[data-on=\"271\"]').click()")
    check("equip from the bag into an empty slot", until("__t.sheet() === null && !__t.one('[data-item=\"combat_laudanum\"]').innerText.includes('×')"))
    mg = log()["manages"]
    check("equip from bag: one equipItem for hero 271", len(mg) == 1 and mg[0]["verb"] == "equipItem" and mg[0]["hero"] == 271
          and mg[0]["item"] == "1:combat_laudanum", mg)
    cdp.js("__t.one('[data-item=\"trinket_rosary\"]').click()")
    check("item only the partner's hero can use is offered there",
          cdp.js("__t.q('#equipon [data-on]').map(b => +b.getAttribute('data-on'))") == [276], cdp.js("__t.sheet()"))
    cdp.js("__t.one('.veil').click()")
    cdp.js("__t.one('[data-item=\"inn_whiskey\"]').click()")
    check("inn item is view-only", "Used at the Inn." in (cdp.js("__t.sheet()") or "") and cdp.js("__t.q('#sheet [data-act]').length") == 0)
    cdp.js("__t.one('#sheetClose').click()")

    # partner acts while a sheet is open: keys shift, a notice arrives
    cdp.js("__t.one('[data-item=\"combat_laudanum\"]').click()")
    ctl(clear=1, partner=1)
    check("partner activity shows as a notice on the Bag tab", until("(__t.one('#notices') || {innerText: ''}).innerText.includes('Host equipped')"))
    check("open sheet survives the partner's change and still shows the same item",
          "Laudanum" in (cdp.js("__t.sheet()") or "") and cdp.js("!__t.one('[data-item=\"trinket_rosary\"]')"), cdp.js("__t.sheet()"))
    cdp.js("__t.one('[data-on=\"274\"]').click()")
    cdp.js("__t.one('#sheet [data-rep=\"0\"]').click()")
    mg = wait_manages(1, 3000)
    check("after the partner's change the request uses the item's NEW key", len(mg) == 1 and mg[0]["item"] == "0:combat_laudanum" and mg[0]["slot"] == 0, mg)
    check("... and the result shows", until("__t.sheet() === null && !!__t.one('[data-item=\"combat_healing_salve\"]')"))

    # ---------- your turn while on another tab; management closed in a fight ----------
    key("h", "KeyH", 72)
    ctl(clear=1, goto="hero:271")
    check("my turn while on Heroes: Play opens by itself", until("__t.scr() === 'turn'"), cdp.js("__t.scr()"))
    cdp.js("__t.one('#tab-heroes').click()")
    check("going back to Heroes on my turn: it stays, with a bar",
          until("!__t.one('#turnbar').hidden && __t.one('#turnbar').innerText.includes('Your turn: Vann')") and cdp.js("__t.scr()") == "heroes",
          cdp.js("__t.scr()"))
    check("... with a dot on the Battle tab and the spoken announcement",
          cdp.js("!__t.one('#tab-battle .tdot').hidden && __t.one('#tab-battle').getAttribute('aria-label') === 'Play: your turn' && __t.one('#tab-battle').innerText.trim().startsWith('Play')")
          and cdp.js("document.getElementById('live').textContent") == "Your turn: Vann")
    check("management closed: the reason is shown once and every action is disabled",
          cdp.js("__t.q('#why').length") == 1 and "In a fight" in cdp.js("__t.one('#why').innerText")
          and cdp.js("__t.q('#screen [data-act]').length") > 5 and cdp.js("__t.q('#screen [data-act]:not(:disabled)').length") == 0)
    cdp.js("__t.tile('hwm_pistol_shot').click()")
    cdp.js("__t.slot('combat0').click()")
    check("management closed: an equipped item can be read, 'Return to bag' is disabled, nothing is sent",
          "Laudanum" in (cdp.js("__t.sheet()") or "") and cdp.js("__t.one('#ret').disabled") and len(log()["manages"]) == 0, cdp.js("__t.sheet()"))
    cdp.js("__t.one('#sheetClose').click()")
    metrics("heroes tab in a fight, with the your-turn bar")
    cdp.js("__t.one('#turnbar').click()")
    check("tapping the bar jumps to Battle", until("__t.scr() === 'turn'") and cdp.js("__t.one('#turnbar').hidden"))
    cdp.js("__t.skill('Wicked Slice').click()")
    check("battle: picking a skill shows what it does", until("!!__t.one('#about')") and "Melee." in cdp.js("__t.one('#about').innerText"), cdp.js("__t.text()")[:300])
    key("Escape", "Escape", 27)
    metrics("battle tab with info buttons")

    # ---------- older server: no version 2 fields ----------
    ctl(legacy=1)
    key("h", "KeyH", 72)
    check("older server: Heroes tab says 'Not available yet'", until("__t.scr() === 'heroes' && !!__t.one('#na')")
          and "Not available yet" in cdp.js("__t.text()") and cdp.js("__t.q('#screen [data-act]').length") == 0, cdp.js("__t.text()"))
    key("g", "KeyG", 71)
    check("older server: Bag tab says 'Not available yet'", until("__t.scr() === 'bag' && !!__t.one('#na')"))
    key("b", "KeyB", 66)
    check("older server: Battle still works", until("__t.scr() === 'turn'") and cdp.js("__t.q('button[data-skill]').length") == 4
          and cdp.js("__t.q('#skills .info').length") == 0)
    ctl(legacy=0)

    # ---------- desktop ----------
    viewport(1280, 800, False)
    ctl(goto="lobby")
    key("h", "KeyH", 72)
    check("desktop: tab bar on top, skills in two columns", until("__t.scr() === 'heroes' && !!__t.tile('hwm_take_aim')") and cdp.js(
        "(() => { const t = document.getElementById('tabs').getBoundingClientRect(), s = document.getElementById('screen').getBoundingClientRect(),"
        " a = __t.q('#tiles .rowi')[0].getBoundingClientRect(), b = __t.q('#tiles .rowi')[1].getBoundingClientRect();"
        " return t.bottom <= s.top && Math.abs(a.top - b.top) < 2 && b.left > a.right - 1; })()"))
    desk_heroes_shot = shot("controller-desktop-heroes.png")
    viewport(360, 640, True)
    cdp.js("__t.one('#eqs').scrollIntoView({ block: 'center' })")
    shot("controller-phone-heroes-low.png")
    cdp.js("scrollTo(0, 0)")
    key("b", "KeyB", 66)
    check("back on Battle for the remaining checks", my_turn())
    # for the checks after this file and the summary at the end of check_page.py
    t.bag_shot = bag_shot
    t.desk_heroes_shot = desk_heroes_shot
    t.heroes_shot = heroes_shot
