"""The player screen (script/players.js) and choosing a new hero at the Inn (script/loot-cards-inn.js, recruitRoom)."""
import json


def run(t):
    cdp, ctl, until, check, log, metrics = t.cdp, t.ctl, t.until, t.check, t.log, t.metrics
    click = lambda sel: cdp.js("(b => { if (!b) return false; b.click(); return true; })(document.querySelector(%s))" % json.dumps(sel))
    has = lambda sel: "!!document.querySelector(%s)" % json.dumps(sel)
    sheet = lambda text: "document.getElementById('sheet').textContent.includes(%s)" % json.dumps(text)
    last = lambda: (log()["heromoves"] or [{}])[-1]

    ctl(takeover=0, youhost=0, seat3=1, goto="hero:271")
    until("__t.scr() === 'turn'")
    t.viewport(360, 640, True)
    until("!document.getElementById('crewBtn').hidden")
    foot = cdp.js("[...document.querySelectorAll('.foot button')].filter(b => !b.hidden).map(b => { const r = b.getBoundingClientRect(); return [b.id, Math.round(r.left), Math.round(r.right)]; })")
    check("players: the person fits the bottom bar of a 360 px phone with everything else", all(l >= 0 and r <= 360 for _, l, r in foot) and next((r - l for i, l, r in foot if i == "logbar"), 99) >= 60, foot)
    click("#crewBtn")
    check("players: the screen shows the four heroes in game order, front on the right, each with their player",
          until(has("#crewheroes")) and cdp.js("[...document.querySelectorAll('[data-crew]')].map(b => +b.getAttribute('data-crew'))") == [276, 274, 271, 269]
          and cdp.js("document.querySelector('#crewheroes').textContent.includes('You') && document.querySelector('#crewheroes').textContent.includes('Host')"), cdp.js("document.getElementById('sheet').textContent"))
    check("players: everyone is listed with online or away, and my own delay", cdp.js("[1, 2, 3].every(n => document.querySelector('#seatsBox [data-seat=\"' + n + '\"]').textContent.includes('Online'))")
          and until("/Online, \\d+ ms/.test(document.querySelector('#seatsBox [data-seat=\"2\"]').textContent)", 6000), cdp.js("document.getElementById('seatsBox').textContent"))
    metrics("the player screen")
    cdp.js("new Promise(r => setTimeout(r, 400))")
    t.shot("controller-phone-players.png")

    # Passing my own hero on.
    click('[data-crew="274"]')
    check("players: my hero can go to anyone at the table", until(has('[data-give="1"]')) and cdp.js(has('[data-give="3"]')) and not cdp.js(has("#crewask")), cdp.js("document.getElementById('crewdo').textContent"))
    click('[data-give="3"]')
    check("players: passing Odile to Dana sends one move, and Dana plays her", until(sheet("Odile is with Dana now.")) and last() == {"type": "hero", "verb": "move", "hero": 274, "seat": 3}, last())
    check("players: I am offered to ask for her back", until("(b => !!b && b.textContent === 'Ask for Odile back')(document.getElementById('crewask'))"), cdp.js("(document.getElementById('crewdo') || {}).textContent"))
    click("#crewask")
    check("players: asked, and it can be taken back", until(has("#crewback")) and last() == {"type": "hero", "verb": "ask", "hero": 274}, last())
    click("#crewback")
    check("players: taken back", until(has("#crewask")) and last()["verb"] == "withdraw", last())
    ctl(heroto="274:2", note=".")

    # A hero who is acting goes over later, and that can be stopped.
    click('[data-crew="271"]')
    until(has('[data-give="1"]'))
    click('[data-give="1"]')
    check("players: Vann, who is acting, goes over after that", until("!!document.getElementById('crewkeep') && document.getElementById('crewdo').textContent.includes('Vann goes to Host after this action.') && document.getElementById('crewheroes').textContent.includes('then Host')"), cdp.js("document.getElementById('sheet').textContent"))
    click("#crewkeep")
    check("players: or stays after all", until("!" + has("#crewkeep")) and last() == {"type": "hero", "verb": "move", "hero": 271, "seat": 2}, last())
    ctl(hostmove="271:1", note=".")
    check("players: a change the host ordered says so, and I cannot stop it", until(sheet("The host decided that.")) and not cdp.js(has("#crewkeep")), cdp.js("document.getElementById('sheet').textContent"))
    ctl(hostmove="271:0", note=".")
    click('[data-crew="269"]')
    check("players: someone else's hero can only be asked for", until("(b => !!b && b.textContent === 'Ask Host for Garrick')(document.getElementById('crewask'))") and not cdp.js(has("[data-give]")), cdp.js("document.getElementById('crewdo').textContent"))
    click("#sheetClose")

    # Someone asks for mine: a card on the game screen, and a number on the person.
    ctl(heroask="274:3", note=".")
    check("players: in a fight Dana's question is a line and a number on the person; nothing on the fight screen moves", until("document.getElementById('pings').textContent.includes('Dana asks for Odile. Tap Party below to answer')")
          and cdp.js("!document.querySelector('[data-ask]') && document.querySelector('#crewBtn .lbadge').textContent === '1'"), cdp.js("document.getElementById('pings').textContent"))
    t.shot("controller-phone-hero-ask.png")
    click("#crewBtn")
    check("players: the question is at the top of the player screen", until(has("#sheet [data-ask]")) and cdp.js(sheet("Dana asks for Odile")))
    cdp.js("document.querySelector('[data-ask] button:not(.primary)').click()")
    check("players: No keeps her and closes the card", until("!" + has("[data-ask]")) and last()["verb"] == "answer" and last()["yes"] is False, last())
    click("#sheetClose")
    ctl(goto="lobby")
    ctl(heroask="274:3", note=".")
    check("players: outside a fight the question is on the screen itself", until(has("#screen [data-ask]")))
    metrics("someone asks for my hero")
    cdp.js("document.querySelector('[data-ask] button.primary').click()")
    check("players: Hand over gives her away", until("!" + has("[data-ask]")) and last()["yes"] is True and until("document.getElementById('pings').textContent.includes('Dana plays Odile now')"), cdp.js("document.getElementById('pings').textContent"))
    ctl(heroto="274:2", note=".")
    check("players: a hero that comes to me is said once", until("document.getElementById('pings').textContent.includes('You play Odile now')"), cdp.js("document.getElementById('pings').textContent"))

    # The host's phone moves anyone's hero.
    ctl(youhost=1, note=".")
    click("#crewBtn")
    until(has("#crewheroes"))
    click('[data-crew="276"]')
    check("players: the host moves a hero that is not theirs, without asking", until(has('[data-give="2"]')) and not cdp.js(has("#crewask")), cdp.js("document.getElementById('crewdo').textContent"))
    click('[data-give="2"]')
    check("players: and it happens at once", until(sheet("Sister Maud is with")) and last() == {"type": "hero", "verb": "move", "hero": 276, "seat": 2}, last())
    click("#sheetClose")
    ctl(heroto="276:1", youhost=0, seat3=0, note=".")

    # ---------- the Inn: a new hero for an empty place ----------
    ctl(place="inn")
    base = {"type": "inn", "open": True, "place": "inn", "roll": False, "money": [], "cart": {"stamp": 1, "need": 1, "of": 1, "votes": []}, "heroes": [], "offers": [], "points": {"shares": []},
            "armor": 1, "armorMax": 2, "wheels": 1, "wheelsMax": 2, "rest": [], "joining": 0,
            "recruits": [{"id": 50, "name": "Junia", "cls": "Vestal"}, {"id": 51, "name": "Baldwin", "cls": "Leper"}]}
    cdp.js("document.getElementById('tab-battle').click()")
    ctl(tell=json.dumps(dict(base, pickers=[1])))
    check("new hero: someone else's place says who chooses, and everyone can look", until("(b => !!b && b.textContent.includes('Host chooses for a lost hero') && b.querySelector('button').textContent === 'See who can join')(document.getElementById('emptyplace'))"), cdp.js("document.getElementById('screen').textContent.slice(0, 200)"))
    click("#gorecruit")
    until(has("#recruits"))
    click('[data-recruit="51"]')
    check("new hero: for someone else's place I can suggest, not take", until(has("#dosuggest")) and not cdp.js(has("#dorecruit")), cdp.js("document.getElementById('screen').textContent.slice(0, 300)"))
    click("#dosuggest")
    until("true", 300)
    check("new hero: the suggestion is sent", log()["other"][-1].get("verb") == "suggest" and log()["other"][-1].get("hero") == 51, log()["other"][-1])
    # Two places nobody saw being lost: open to everyone, and shown wherever heroes are shown.
    ctl(tell=json.dumps(dict(base, pickers=[0, 0])))
    cdp.js("document.getElementById('tab-battle').click()")
    check("new hero: two open places are for anyone", until("(b => !!b && b.textContent.includes('2 places in the party are empty') && b.textContent.includes('Anyone can choose') && b.querySelector('button.primary'))(document.getElementById('emptyplace'))"), cdp.js("document.getElementById('screen').textContent.slice(0, 200)"))
    metrics("the Inn with two empty places")
    t.shot("controller-phone-empty-inn.png")
    cdp.js("document.getElementById('tab-heroes').click()")
    check("new hero: the Heroes tab shows the empty places next to the heroes", until("document.querySelectorAll('#hsel [data-empty]').length === 2 && !!document.getElementById('emptyplace')"), cdp.js("(document.getElementById('hsel') || {}).textContent"))
    metrics("Heroes with two empty places")
    t.shot("controller-phone-empty-heroes.png")
    click("#hsel [data-empty]")
    check("new hero: tapping one opens the list of free heroes", until(has("#recruits")))
    ctl(youhost=1, note=".")
    ctl(tell=json.dumps(dict(base, pickers=[1])))
    click('[data-recruit="51"]')
    check("new hero: the host says who plays them", until(has("#whoplays")) and cdp.js("document.getElementById('dorecruit').textContent") == "Take Baldwin for Host", cdp.js("(document.getElementById('dorecruit') || {}).textContent"))
    ctl(youhost=0, note=".")
    cdp.js("document.getElementById('tab-battle').click()")
    ctl(tell=json.dumps(dict(base, pickers=[2])))
    check("new hero: my place has a button", until(has("#gorecruit")))
    click("#gorecruit")
    check("new hero: the room lists the heroes who are free", until(has("#recruits")) and cdp.js("[...document.querySelectorAll('[data-recruit]')].map(b => b.textContent.trim())") == ["VVestal", "LLeper"], cdp.js("(document.getElementById('recruits') || {}).textContent"))
    before = len(log()["other"])
    click('[data-recruit="50"]')
    until(has("#dorecruit"))
    ctl(tell=json.dumps({"type": "heroinfo", "id": 50, "hpMax": 30, "slots": 5, "quote": "", "quirks": [{"name": "Hard Noggin", "good": True, "desc": "+10% stun resist"}],
                         "skills": [{"id": "mace_bash", "name": "Mace Bash", "on": True, "desc": ""}, {"id": "dazzle", "name": "Dazzling Light", "on": False, "desc": ""}], "paths": [{"id": "w", "name": "Wanderer", "on": True, "lines": []}]}))
    tip = "document.getElementById('tip').textContent"
    check("new hero: their path, equipped skills and quirks can be read first", until("%s.includes('Wanderer') && %s.includes('Mace Bash') && !%s.includes('Dazzling') && %s.includes('Hard Noggin')" % (tip, tip, tip, tip)), cdp.js(tip))
    metrics("choosing a new hero")
    t.shot("controller-phone-new-hero.png")
    click("#dorecruit")
    until("true", 300)
    sent = [m for m in log()["other"][before:] if m.get("type") == "inn"]
    check("new hero: Take Junia sends one request", [m["verb"] for m in sent] == ["about", "recruit"] and sent[-1]["hero"] == 50, sent)
    ctl(tell=json.dumps(dict(base, pickers=[2], joining=50)))
    check("new hero: while Junia joins nobody else can be taken", until("document.getElementById('dorecruit').disabled && document.getElementById('screen').textContent.includes('Junia is joining')"))
    ctl(tell=json.dumps(dict(base, pickers=[], recruits=[])))
    check("new hero: then the party is complete", until(has("#partyfull")))
    ctl(tell=json.dumps({"type": "inn", "open": False}), place="off")
    until("__t.scr() === 'lobby'")                        # the next file remembers which screen it started on
