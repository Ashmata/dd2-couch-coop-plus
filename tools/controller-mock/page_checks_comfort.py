"""Page checks for Ideas for later (2026-12-09): comfort settings, up next, glossary, hero moments.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import time


def run(t):
    HELPERS, check, cdp, csp_ok, ctl = t.HELPERS, t.check, t.cdp, t.csp_ok, t.ctl
    key, metrics, my_turn, shot, until = t.key, t.metrics, t.my_turn, t.shot, t.until
    # ================= Ideas for later (2026-12-09): comfort settings, up next, glossary, hero moments =================
    def menu_open(on=True):
        if cdp.js("!document.getElementById('menu').hidden") != on:
            cdp.js("document.getElementById('menuBtn').click()")

    def comfort_reset():
        cdp.js("localStorage.removeItem('dd2ss.comfort')")
        cdp.call("Page.reload")
        time.sleep(0.8)
        cdp.js(HELPERS)

    # ---- comfort settings ----
    my_turn()
    # a short phone (360 x 584): the info frame must end above the footer, never slide under it
    under_js = "(r => [Math.round(r('info').bottom), Math.round(r('dock').top)])(id => document.getElementById(id).getBoundingClientRect())"
    for tall in (568, 584, 600, 620):
        t.viewport(360, tall, True)
        time.sleep(0.25)
        edge = cdp.js(under_js)
        check("fight on a %d px tall phone: the info frame ends above the footer (or the page scrolls)" % tall,
              edge[0] <= edge[1] or cdp.js("getComputedStyle(document.body).position") != "fixed", edge)
    t.viewport(360, 640, True)
    time.sleep(0.25)
    menu_open()
    # Settings buttons: with every one showing (F8 menu, Full screen, Install app, Join another game, Debug) no label takes three lines
    acts_js = ("(() => { const ids = ['panelBtn', 'fullBtn', 'installBtn', 'startBtn', 'debugBtn'], was = ids.map(i => document.getElementById(i).hidden);"
               " ids.forEach(i => document.getElementById(i).hidden = false);"
               " const bad = ids.map(i => document.getElementById(i)).filter(b => { const r = document.createRange(); r.selectNodeContents(b);"
               " return new Set([...r.getClientRects()].map(q => Math.round(q.top))).size > 2 || b.scrollWidth > b.clientWidth + 1 || b.getBoundingClientRect().right > innerWidth; }).map(b => b.textContent);"
               " ids.forEach((i, n) => document.getElementById(i).hidden = was[n]); return bad; })()")
    check("Settings at 360 px: all five buttons fit, none on three lines or off the edge", cdp.js(acts_js) == [], cdp.js(acts_js))
    sw = cdp.js("__t.q('#comfortBox [role=switch]').map(b => b.id + '=' + b.getAttribute('aria-checked'))")
    check("comfort: Settings has text size and the switches (left hand, contrast, less motion, vibration), all off but vibration",
          sw[:4] == ["cf-left=false", "cf-contrast=false", "cf-motion=false", "cf-haptics=true"]
          and cdp.js("__t.q('#comfortBox .seg button').map(b => b.textContent + '=' + b.getAttribute('aria-pressed')).join()") == "Normal=true,Large=false,Larger=false", sw)
    # text size: each option written in its own size, nothing spilling out of its box, and the whole page follows it
    sizes_js = "__t.q('#comfortBox .seg button').map(b => getComputedStyle(b).fontSize)"
    spill_js = "__t.q('#comfortBox .seg button, #comfortBox .seg > span, #comfortBox .sw span').filter(e => e.scrollWidth > e.clientWidth + 1).map(e => e.id || e.textContent)"
    grow_js = ("['#logbar span', '#skills .nm', '#unit .uhead b', '#unit h3', '#cf-left small', '#pass'].map(s => (e => e ? parseFloat(getComputedStyle(e).fontSize) : 0)(document.querySelector(s)))")
    check("text size: each option previews its own size (Normal 15 px, Large 17.25 px, Larger 19.5 px)", cdp.js(sizes_js) == ["15px", "17.25px", "19.5px"], cdp.js(sizes_js))
    check("text size: at Normal no option or label spills out of its box", cdp.js(spill_js) == [], cdp.js(spill_js))
    normal_sizes = cdp.js(grow_js)
    cdp.call("Emulation.setEmulatedMedia", features=[{"name": "prefers-reduced-motion", "value": "reduce"}])
    check("comfort: the phone asking for less motion turns it on by itself (switch on, says why)",
          until("document.documentElement.classList.contains('calm')") and cdp.js("document.getElementById('cf-motion').getAttribute('aria-checked')") == "true"
          and "Your phone asks" in cdp.js("document.getElementById('cf-motion').innerText"))
    cdp.call("Emulation.setEmulatedMedia", features=[{"name": "prefers-reduced-motion", "value": "no-preference"}])
    check("comfort: ... and off again when the phone stops asking", until("!document.documentElement.classList.contains('calm')"))
    cdp.js("document.getElementById('cf-motion').click()")
    check("comfort: 'Less motion' by hand: no animations anywhere (the glowing turn order stands still)",
          cdp.js("document.documentElement.classList.contains('calm') && __t.q('#order .now, .order .now').every(e => getComputedStyle(e).animationName === 'none')")
          and cdp.js("document.getElementById('cf-motion').getAttribute('aria-checked')") == "true")
    cdp.js("document.getElementById('cf-haptics').click()")
    cdp.js("window.__buzz = 0; navigator.vibrate = () => { window.__buzz++; return true; }")
    ctl(goto="partner")
    my_turn()
    check("comfort: Vibration off -> no buzz when my turn comes", cdp.js("window.__buzz") == 0, cdp.js("window.__buzz"))
    menu_open()
    cdp.js("document.getElementById('cf-left').click(); document.getElementById('cf-contrast').click(); document.getElementById('cf-size2').click()")
    check("comfort: left-handed: the Settings button sits left of the connection line, Pass left of the turn header",
          cdp.js("(r => r('menuBtn').left < r('logbar').left || r('menuBtn').left < r('dot').left)(id => document.getElementById(id).getBoundingClientRect())")
          and cdp.js("document.getElementById('pass').getBoundingClientRect().left < document.getElementById('head').getBoundingClientRect().left"))
    check("comfort: high contrast: black background, bright text",
          cdp.js("getComputedStyle(document.body).backgroundColor") == "rgb(0, 0, 0)" and cdp.js("getComputedStyle(document.body).color") == "rgb(255, 255, 255)",
          cdp.js("getComputedStyle(document.body).backgroundColor"))
    check("comfort: 'Larger' text: 130% everywhere (body text 20.8 px)", cdp.js("getComputedStyle(document.body).fontSize") == "20.8px", cdp.js("getComputedStyle(document.body).fontSize"))
    larger_sizes = cdp.js(grow_js)
    check("text size: Larger really grows the page (footer line, skill names, info card, its headings, Settings notes, Pass): every one bigger",
          all(n > 0 and l > n * 1.2 for n, l in zip(normal_sizes, larger_sizes)), [normal_sizes, larger_sizes])
    check("text size: at Larger the options keep their own sizes and nothing spills out of its box",
          cdp.js(sizes_js) == ["15px", "17.25px", "19.5px"] and cdp.js(spill_js) == [], [cdp.js(sizes_js), cdp.js(spill_js)])
    cdp.js("document.getElementById('menu').scrollTop = document.getElementById('comfortBox').offsetTop - 40")
    shot("controller-phone-text-size-larger.png")
    check("Settings at Larger text: the five buttons still fit", cdp.js(acts_js) == [], cdp.js(acts_js))
    menu_open(False)
    armed_js = "(b => { b.textContent = 'Tap again to suggest retreat'; return [b.scrollWidth, b.clientWidth, b.scrollHeight, b.clientHeight]; })(document.getElementById('retreat'))"
    armed = cdp.js(armed_js)
    check("text size Larger: 'Tap again to suggest retreat' stays inside its button", armed[0] <= armed[1] + 1 and armed[2] <= armed[3] + 1, armed)
    cdp.js("document.getElementById('retreat').textContent = 'Suggest retreat'")
    metrics("comfort: my turn with larger text, left-handed, high contrast")
    comfort_shot = shot("controller-phone-comfort.png")
    cdp.call("Page.reload")
    time.sleep(0.8)
    cdp.js(HELPERS)
    until("__t.scr() === 'turn'", 6000)
    kept = cdp.js("JSON.parse(localStorage.getItem('dd2ss.comfort'))")
    check("comfort: kept on this phone across a reload", cdp.js("['lefty', 'hc', 'calm', 'tsize'].every(c => document.documentElement.classList.contains(c))")
          and {k: kept.get(k) for k in ("left", "size", "contrast", "motion", "haptics")} == {"left": True, "size": 2, "contrast": True, "motion": "less", "haptics": False}, kept)
    comfort_reset()
    check("comfort: back to normal for the rest of the run", until("__t.scr() === 'turn'", 6000)
          and cdp.js("document.documentElement.className.trim() === '' && document.documentElement.style.fontSize === ''"), cdp.js("document.documentElement.className"))

    # ---- "Up next" (turn order 271 Vann, 279, 269 Garrick (host), 274 Odile, 280, 276, 281; mine: 271 and 274) ----
    stub_buzz = "window.__buzz = []; navigator.vibrate = p => { window.__buzz.push(p); return true; }; 1"
    cdp.js(stub_buzz)
    ctl(goto="partner")
    check("up next: the host's hero acts and mine is next -> a calm notice atop the info frame, my tile marked, said aloud, one short buzz",
          until("!document.getElementById('upnext').hidden") and "Odile acts after this turn" in cdp.js("document.getElementById('upnext').innerText")
          and cdp.js("!!document.querySelector('#info > #upnext') && !!document.querySelector('#order li.next button[data-order=\"274\"]')")
          and cdp.js("document.getElementById('live2').textContent") == "Up next: Odile." and cdp.js("window.__buzz") == [30],
          [cdp.js("document.getElementById('upnext').innerText"), cdp.js("window.__buzz")])
    metrics("up next on the waiting screen")
    upnext_shot = shot("controller-phone-up-next.png")
    key("h", "KeyH", 72)
    check("up next: also on the Heroes tab, in the bar on top", until("__t.scr() === 'heroes' && !document.getElementById('upnext').hidden && !document.getElementById('bars').hidden")
          and cdp.js("document.getElementById('upnext').parentNode.id") == "bars")
    key("b", "KeyB", 66)
    ctl(mode="ok")   # a fresh view of the same turn
    time.sleep(0.5)
    check("up next: no second buzz for the same notice", cdp.js("window.__buzz") == [30], cdp.js("window.__buzz"))
    ctl(goto="enemy")
    check("up next: an enemy acts and the host's hero is next -> no notice", until("document.getElementById('upnext').hidden"))
    my_turn(274, "Odile")
    check("up next: gone on my own turn", cdp.js("document.getElementById('upnext').hidden"))
    menu_open()
    cdp.js("document.getElementById('cf-motion').click()")
    menu_open(False)
    cdp.js(stub_buzz)
    ctl(goto="partner")
    check("up next: with less motion the notice still shows but there is no buzz",
          until("!document.getElementById('upnext').hidden") and cdp.js("window.__buzz") == [], cdp.js("window.__buzz"))
    menu_open()
    cdp.js("document.getElementById('cf-upNext').click()")
    menu_open(False)
    check("up next: the switch in Settings turns it off", until("document.getElementById('upnext').hidden"))
    comfort_reset()
    until("__t.scr() === 'wait'", 6000)

    # ---- glossary: the game's words from the unit answer, then the mod's plain note ----
    ctl(goto="enemy")
    ctl(mark="279:Block:good:2")
    ctl(mark="279:Gloom:bad:1")
    until("__t.q('#foes .mk').length >= 2")
    cdp.js("document.querySelector('button[data-order=\"279\"]').click()")
    check("glossary: a character's effects and resistances can be tapped (an unknown mark with no words cannot)",
          until("__t.q('#info li[data-gloss]').length === 1") and cdp.js("__t.q('#info [data-gloss]').map(x => x.getAttribute('data-gloss')).filter(x => /resist$/.test(x)).length") == 8
          and cdp.js("__t.q('#info li').some(x => x.textContent === 'Gloom' && !x.hasAttribute('data-gloss'))"), cdp.js("__t.q('#info li').map(x => x.textContent)"))
    sizes = cdp.js("[__t.q('#info li[data-gloss]').map(x => x.getBoundingClientRect().height), __t.q('#info .ustats [data-gloss]').map(x => x.getBoundingClientRect().height)]")
    check("glossary: the lines and stat cells that can be tapped are at least 36 px tall", min(sizes[0]) >= 36 and min(sizes[1]) >= 36, sizes)
    cdp.js("__t.q('#info li[data-gloss]')[0].click()")
    sh = cdp.js("__t.sheet()") or ""
    check("glossary: tapping 'Block x2' shows the game's own words first, then a plain note marked as the mod's",
          "Block x2" in sh and cdp.js("document.getElementById('glossGame').textContent") == "Receive 50% less damage from the next attack."
          and "halved" in cdp.js("document.getElementById('glossNote').textContent") and "not the game\u2019s own text" in sh, sh)
    metrics("glossary sheet")
    gloss_shot = shot("controller-phone-glossary.png")
    key("Escape", "Escape", 27)
    check("glossary: Escape closes it", until("!__t.sheet()"))
    cdp.js("__t.q('#info [data-gloss]').find(x => x.getAttribute('data-gloss') === 'Stun resist').focus()")
    key("Enter", "Enter", 13)
    sh = cdp.js("__t.sheet()") or ""
    check("glossary: keyboard: Enter on 'Stun resist' opens the mod's note (no game words for resistances)",
          "Stun resist" in sh and "Stun or Daze" in sh and not cdp.js("!!document.getElementById('glossGame')"), sh)
    key("Escape", "Escape", 27)
    until("!__t.sheet()")
    key("h", "KeyH", 72)
    until("__t.scr() === 'heroes'")
    rows = cdp.js("__t.q('#stats li[data-gloss]').map(x => x.getAttribute('data-gloss'))")
    check("glossary: the Heroes tab's stat rows open the same notes", len(rows) >= 3 and any(r.endswith("resist") for r in rows), rows)
    cdp.js("__t.q('#stats li[data-gloss]').find(x => /resist$/.test(x.getAttribute('data-gloss'))).click()")
    check("... with the plain note", until("(__t.sheet() || '').includes('In plain words')"), cdp.js("__t.sheet()"))
    key("Escape", "Escape", 27)
    key("b", "KeyB", 66)
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("glossary: no script errors", not errors, errors)

    # ---- icon legend: a footer button in a fight; what the marks on screen mean right now ----
    until("__t.scr() === 'wait'")
    place = t.place   # the fight frames' places, from page_checks_play.py
    check("legend: in a fight the footer has a 'What the icons mean' button like the others (50 px wide, labelled Icons, no taller than the footer)",
          cdp.js("(b => !b.hidden && b.getAttribute('aria-label') === 'What the icons mean' && b.closest('.foot') && Math.round(b.getBoundingClientRect().width) === 50 && b.textContent.indexOf('Icons') >= 0 && b.getBoundingClientRect().height <= b.closest('.foot').getBoundingClientRect().height)(document.getElementById('legendBtn'))"))
    check("legend: effects this phone has never opened the key for show as a number on the button, with a glow, and the first fight says where to tap",
          until("(b => !b.hidden && Number(b.textContent) > 0)(document.querySelector('#legendBtn .lbadge'))") and cdp.js("document.getElementById('legendBtn').classList.contains('fresh')")
          and cdp.js("!!document.getElementById('legendtip') || localStorage.getItem('dd2ss.legendtip') === '1'"), cdp.js("document.getElementById('legendBtn').outerHTML.slice(-160)"))
    before = cdp.js(place)
    cdp.js("document.getElementById('legendBtn').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("legend: it opens a sheet with the tokens on the field now: Block with the game's words first, Gloom (no words) as a plain mark",
          "What the icons mean" in sh and cdp.js("(li => li && li.querySelector('.lgame') && li.querySelector('.lgame').textContent)(document.querySelector('#legendTokens li[data-legend=\"st:block\"]'))") == "Receive 50% less damage from the next attack."
          and cdp.js("!!document.querySelector('#legendTokens li[data-legend=\"st:gloom\"]')"), sh)
    check("legend: notes that are the mod's own say so; the phone's own marks (turn glow, suggestion, player colours) are listed as the mod's",
          "Couch Co-op+’s own marks, not the game’s" in sh and cdp.js("__t.q('#legendMarks li').map(x => x.getAttribute('data-legend'))")[:3] == ["acting", "mine", "hp"]
          and cdp.js("__t.q('#legendMarks li[data-legend^=\"seat\"]').length") >= 2, sh)
    check("legend: the skill marks are explained: mine (thick outline and a tick), a partner's (bar and number on top)",
          cdp.js("(q => ['picked', 'looking'].every(k => q('#legendMarks li[data-legend=\"' + k + '\"]')))(s => document.querySelector(s) && document.querySelector(s).innerText.length > 20)") is True
          and "tick" in sh.lower() and "number" in sh.lower(), sh)
    check("legend: it also lists what the moves of the hero whose turn it is could add, with the move and who gets it",
          until("document.querySelectorAll('#legendCould li').length === 3") and cdp.js("document.querySelector('#legendCould li[data-legend=\"mv:blind\"]').textContent.includes('Flashbang (the target), Smoke (the enemies)')")
          and cdp.js("document.querySelector('#legendCould li[data-legend=\"mv:bleed\"]').textContent.includes('lose health')"), cdp.js("(document.getElementById('legendCould') || {}).textContent"))
    cdp.js("document.querySelector('#couldwho button:not(.on)').click()")
    check("legend: another hero's moves are one tap away", until("(b => !!b && b.classList.contains('on'))(document.querySelectorAll('#couldwho button')[0]) || document.querySelectorAll('#couldwho .on').length === 1")
          and until("/could add/.test(document.getElementById('couldhead').textContent) && !!document.getElementById('legendCould')"), cdp.js("document.getElementById('couldhead').textContent"))
    metrics("legend sheet")
    # A redraw used to throw the reader back to the top, three times a second once the turn moved on.
    cdp.js("document.querySelector('#sheet .panel').scrollTop = 120")
    at = cdp.js("document.querySelector('#sheet .panel').scrollTop")
    ctl(metaken=0)   # sends everyone a fresh view
    time.sleep(1.2)
    check("sheet: game updates while reading keep the place in the list", at > 0 and cdp.js("document.querySelector('#sheet .panel').scrollTop") == at, [at, cdp.js("document.querySelector('#sheet .panel').scrollTop")])
    shot("controller-phone-legend.png")
    key("Escape", "Escape", 27)
    check("legend: Escape closes it, and the fight layout did not move", until("!__t.sheet()") and cdp.js(place) == before, [before, cdp.js(place)])
    check("legend: opening the key clears the number, so only new effects light it again", until("document.querySelector('#legendBtn .lbadge').hidden"))
    ctl(at="1:unit:279;3:unit:279")
    check("pointers: what partners point at glows softly from the top in their colours (one bar each along the top edge, no box ring round it)",
          until("(n => !!n && n.getAttribute('data-rings') === '1 3' && /inset/.test(n.style.boxShadow) && !/0px 0px 0px/.test(n.style.boxShadow))(document.querySelector('button[data-unit=\"279\"]'))"),
          cdp.js("(n => n && [n.getAttribute('data-rings'), n.style.boxShadow])(document.querySelector('button[data-unit=\"279\"]'))"))
    # Play test 2026-12-10: Player 1's highlight did not work like Player 2's. Each alone: the same glow, in their own colour.
    glow = "(n => n && [n.getAttribute('data-rings'), n.style.boxShadow])(document.querySelector('button[data-unit=\"279\"]'))"
    ctl(at="1:unit:279")
    one = until("(n => !!n && n.getAttribute('data-rings') === '1')(document.querySelector('button[data-unit=\"279\"]'))") and cdp.js(glow)
    ctl(at="2:unit:279")
    two = until("(n => !!n && n.getAttribute('data-rings') === '2')(document.querySelector('button[data-unit=\"279\"]'))") and cdp.js(glow)
    check("pointers: Player 1's mark alone glows exactly like Player 2's, only the colour differs",
          bool(one) and bool(two) and one[1].replace("--seat1", "--seat2") == two[1] and "--seat1" in one[1], [one, two])
    ctl(at="off")
    ctl(goto="lobby")
    check("legend: no button outside a fight", until("document.getElementById('legendBtn').hidden"))
    # ---- special thanks: from Settings at any time (the join pop-up is once per joining, never in a fight) ----
    cdp.js("document.getElementById('menuBtn').click()")
    check("thanks: Settings has a Special thanks button", until("!document.getElementById('thanksBtn').hidden"))
    cdp.js("document.getElementById('thanksBtn').click()")
    sh = cdp.js("__t.sheet()") or ""
    check("thanks: the card thanks the four people with their roles, adds one soft tip line that never hints at future work, and links to Ko-fi in a new tab",
          all(w in sh for w in ["Maxamillion", "Clay G.", "Cosmo M.", "Wynnie", "Supporting staff and playtest", "Dev ops", "never needed"])
          and not any(w in sh.lower() for w in ["keep it going", "keeps it going", "future", "updates"])
          and cdp.js("(a => !!a && a.href === 'https://ko-fi.com/ashmatonia' && a.target === '_blank' && /noopener/.test(a.rel))(document.getElementById('thanksTip'))"), sh)
    metrics("thanks sheet")
    key("Escape", "Escape", 27)
    check("thanks: Escape closes it", until("!__t.sheet()"))
    # The automatic card: once per game, only in a quiet moment, and it steps aside when the game moves on (audit 2026-12-22).
    def rejoin():
        cdp.call("Page.reload"); time.sleep(0.8); cdp.js(HELPERS)
        return until("__t.scr() === 'lobby'", 8000)
    thanks_up = "(__t.sheet() || '').includes('Special thanks')"
    cdp.js("localStorage.removeItem('dd2ss.thanked'); 1")
    ctl(goto="enemy")
    rejoin_ok = (cdp.call("Page.reload"), time.sleep(0.8), cdp.js(HELPERS), until("__t.scr() === 'wait'", 8000))[3]
    time.sleep(3.4)
    check("thanks: joining in the middle of a fight shows no card", rejoin_ok and not cdp.js(thanks_up), cdp.js("__t.sheet()"))
    ctl(goto="lobby")
    ctl(decide="fork")
    until("__t.scr() === 'decision'", 4000)
    time.sleep(3.4)
    check("thanks: no card over a vote", cdp.js("__t.scr()") == "decision" and not cdp.js(thanks_up), [cdp.js("__t.scr()"), cdp.js("__t.sheet()")])
    ctl(decide="off", goto="lobby")
    check("thanks: in a quiet moment the card comes up by itself", until("__t.scr() === 'lobby'", 4000) and until(thanks_up, 6000), cdp.js("__t.sheet()"))
    ctl(goto="enemy")
    check("thanks: a fight starting closes the automatic card", until("__t.scr() === 'wait' && !__t.sheet()", 6000), cdp.js("__t.sheet()"))
    ctl(goto="lobby")
    until("__t.scr() === 'lobby'", 4000)
    time.sleep(3.4)
    check("thanks: it does not come back later in the same game", not cdp.js("__t.sheet()"), cdp.js("__t.sheet()"))
    ok = rejoin()
    time.sleep(3.4)
    check("thanks: not again after a reload in the same game", ok and not cdp.js("__t.sheet()"), cdp.js("__t.sheet()"))
    ctl(goto="enemy")
    until("__t.scr() === 'wait'")

    # ---- my hero's moments: crits, Death's Door, meltdowns (mine: 271 Vann, 274 Odile; 269 Garrick is the host's) ----
    moment = "(m => m.hidden ? '' : m.className + ':' + m.innerText.replace(/\\s+/g, ' '))(document.getElementById('moment'))"
    ctl(goto="partner")
    cdp.js(stub_buzz)
    ctl(note="Vann used Wicked Slice: Lost Soul 9 damage (crit)")
    check("moments: my hero lands a crit -> gold flash 'Critical hit! Vann', a buzz, one line for screen readers",
          until("(%s).startsWith('good go:Critical hit! Vann')" % moment) and cdp.js("window.__buzz") == [[40, 40, 90]]
          and cdp.js("document.getElementById('live2').textContent") == "Critical hit! Vann.", [cdp.js(moment), cdp.js("window.__buzz")])
    moment_shot = shot("controller-phone-moment-crit.png")
    check("moments: the flash goes away by itself", until("document.getElementById('moment').hidden", 3000))
    ctl(note="Garrick used Crush: Cultist Brawler 12 damage (crit)")
    time.sleep(0.6)
    check("moments: the host's hero's crit does nothing on my phone", cdp.js(moment) == "" and len(cdp.js("window.__buzz")) == 1, cdp.js(moment))
    ctl(note="Lost Soul used Rend: Vann 6 damage (crit)")
    check("moments: a crit on my hero -> 'Critical hit taken'", until("(%s).startsWith('bad go:Critical hit taken Vann')" % moment), cdp.js(moment))
    ctl(door="271:1")
    check("moments: my hero at Death's Door -> a heartbeat buzz, a flash and a pulsing red edge while it lasts",
          until("(%s).includes(\"Death’s Door\")" % moment) and cdp.js("document.body.classList.contains('doorbeat')")
          and cdp.js("window.__buzz")[-1] == [70, 110, 70, 400, 70, 110, 70], [cdp.js(moment), cdp.js("window.__buzz")])
    metrics("moments: Death's Door")
    door_shot = shot("controller-phone-moment-door.png")
    ctl(stress="274:10")
    check("moments: my hero's stress reaches 10 -> 'Meltdown!'", until("(%s).includes('Meltdown! Odile')" % moment) and cdp.js("window.__buzz")[-1] == [200, 100, 200],
          [cdp.js(moment), cdp.js("window.__buzz")])
    n_buzz = len(cdp.js("window.__buzz"))
    ctl(note="Odile has a Meltdown!")
    time.sleep(0.6)
    check("moments: the host's 'Odile has a Meltdown!' line right after does not alert twice", len(cdp.js("window.__buzz")) == n_buzz, cdp.js("window.__buzz"))
    until("document.getElementById('moment').hidden", 3000)
    ctl(note="Vann has a Meltdown!")
    check("moments: the host's meltdown line alone (stress never seen at 10) -> 'Meltdown!'", until("(%s).includes('Meltdown! Vann')" % moment), cdp.js(moment))
    cdp.call("Page.reload")
    time.sleep(0.8)
    cdp.js(HELPERS)
    until("__t.scr() === 'wait'", 6000)
    time.sleep(0.4)
    check("moments: after a reload nothing old fires again, but the heartbeat edge is back", cdp.js(moment) == ""
          and cdp.js("document.body.classList.contains('doorbeat')"), cdp.js(moment))
    ctl(door="271:0")
    check("moments: off Death's Door -> the edge stops", until("!document.body.classList.contains('doorbeat')"))
    menu_open()
    cdp.js("document.getElementById('cf-motion').click()")
    menu_open(False)
    cdp.js(stub_buzz)
    ctl(door="271:1")
    ctl(note="Vann used Wicked Slice: Lost Soul 8 damage (crit)")
    time.sleep(0.6)
    check("moments: less motion -> no flash, no pulse, no buzz; screen readers still hear it",
          cdp.js(moment) == "" and not cdp.js("document.body.classList.contains('doorbeat')") and cdp.js("window.__buzz") == []
          and cdp.js("document.getElementById('live2').textContent") == "Critical hit! Vann.", [cdp.js(moment), cdp.js("window.__buzz")])
    menu_open()
    cdp.js("document.getElementById('cf-motion').click(); document.getElementById('cf-moments').click()")
    menu_open(False)
    ctl(note="Vann used Wicked Slice: Lost Soul 7 damage (crit)")
    time.sleep(0.6)
    check("moments: the 'Hero moments' switch turns them all off", cdp.js(moment) == "" and cdp.js("window.__buzz") == []
          and not cdp.js("document.body.classList.contains('doorbeat')"), [cdp.js(moment), cdp.js("window.__buzz")])
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("moments: no script errors", not errors, errors)
    comfort_reset()
    csp_ok("Ideas for later")
    ctl(goto="fight")
    # for the checks after this file and the summary at the end of check_page.py
    t.comfort_shot = comfort_shot
    t.door_shot = door_shot
    t.gloss_shot = gloss_shot
    t.moment_shot = moment_shot
    t.upnext_shot = upnext_shot
