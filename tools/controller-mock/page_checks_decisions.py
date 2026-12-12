"""Page checks for group decisions: votes, the dice, ready checks, place cards, retreat, reduced motion.

Part of check_page.py, which runs it in this place of its order with the same browser, mocks and helpers (t).
"""
import json, time


def run(t):
    check, cdp, csp_ok, ctl, key = t.check, t.cdp, t.csp_ok, t.ctl, t.key
    log, metrics, my_turn, shot, until, viewport = t.log, t.metrics, t.my_turn, t.shot, t.until, t.viewport
    # ================= group decisions: votes, dice, ready checks, place cards =================
    def decisions():
        return log()["decisions"]

    def wait_decisions(n, ms=5000):
        end = time.time() + ms / 1000.0
        while time.time() < end and len(decisions()) < n:
            time.sleep(0.05)
        return decisions()

    def open_decision(kind, **more):
        ctl(clear=1, dmode="ok", ddelay=0, **dict(more, decide=kind))
        ok = until("__t.scr() === 'decision' && document.getElementById('dhead').getAttribute('data-decision') === %s" % json.dumps(ctl()["decision"]["id"]), 5000)
        return ok and ctl()["decision"]

    def back_to(screen, ms=5000):
        return until("__t.scr() === %s" % json.dumps(screen), ms)

    viewport(360, 640, True)
    ctl(goto="lobby", decide="off", place="off", hostaway=0, hostplayed=0, seat3=0, linger=6000, rollms=700, dpartner="none")
    key("b", "KeyB", 66)
    back_to("lobby")

    # ---------- vote: a fork in the road ----------
    d = open_decision("fork")
    check("decision takes over the Play tab: title, subtitle, a card per option", bool(d) and cdp.js("document.getElementById('dtitle').textContent") == "Which road?"
          and "The coach waits at the fork." in cdp.js("__t.text()") and cdp.js("__t.opts()") == ["0", "1", "2"] and cdp.js("!!document.querySelector('#dhead .medal svg')"))
    tags = cdp.js("__t.q('#opts .tag').map(t => t.textContent)")
    check("tags carry a glyph for their tone (never colour alone)", "+ Hospital ahead" in tags and "! Wheel damage" in tags and "· Unscouted" in tags, tags)
    check("option icon from /icon/ui/ loads; an option without one shows its number",
          until("!!__t.opt('0').querySelector('.ic.has img')") and cdp.js("__t.opt('0').querySelector('img').getAttribute('src')") == "/icon/ui/road_rough.png"
          and cdp.js("(w => !w.querySelector('img') && w.textContent === '2')(__t.opt('1').querySelector('.ic'))"))
    check("nobody has picked: 'Tap to look, hold to choose. Also waiting for Host'; announced to screen readers",
          " ".join(cdp.js("document.getElementById('waitline').innerText").split()) == "Tap to look, hold to choose. Also waiting for 1 Host" and cdp.js("document.getElementById('live2').textContent") == "Decision: Which road?",
          [cdp.js("document.getElementById('waitline').innerText"), cdp.js("document.getElementById('live2').textContent")])
    check("Play tab is labelled 'Play' and marked while a decision is open", cdp.js("__t.one('#tab-battle').getAttribute('aria-label')") == "Play: a decision is waiting"
          and cdp.js("!__t.one('#tab-battle .tdot').hidden"))
    metrics("fork vote")
    check("360x640: three option cards and the waiting line are all visible above the tab bar without scrolling",
          cdp.js("scrollY === 0 && __t.aboveTabs('#waitline')"),
          cdp.js("[document.getElementById('waitline').getBoundingClientRect().bottom, document.getElementById('tabs').getBoundingClientRect().top, document.documentElement.scrollHeight]"))
    shots_dec = [shot("decision-fork-before.png")]

    ctl(seat3=1, hostpick="0")
    check("another player's pick shows live on that card", until("__t.picks('0').join() === '1 Host'") and cdp.js("__t.mineOpt()") == [], cdp.js("__t.picks('0')"))
    check("waiting line names who is still to pick", " ".join(cdp.js("document.getElementById('waitline').innerText").split()) == "Tap to look, hold to choose. Also waiting for 3 Dana", cdp.js("document.getElementById('waitline').innerText"))
    cdp.js("(() => { const b = __t.opt('2'); b.click(); b.click(); })()")
    check("tap a card: my pick shows at once in my seat colour with a tick", cdp.js("__t.mineOpt()") == ["2"] and cdp.js("__t.opt('2').classList.contains('s2')")
          and cdp.js("__t.opt('2').getAttribute('aria-pressed')") == "true" and cdp.js("__t.picks('2')") == ["2 ✓ You"], cdp.js("__t.picks('2')"))
    v = wait_decisions(1)
    v0 = v[0] if v else {}
    check("one vote message for a double tap: id, v, decision, option", len(v) == 1 and v0.get("type") == "vote" and v0.get("decision") == d["id"] and v0.get("v") == d["v"]
          and v0.get("option") == "2" and len(str(v0.get("id"))) == 32, [v, d["id"], d["v"]])
    check("picks differ and one player is still out: stays open, waiting for Dana",
          until("document.getElementById('waitline').innerText.replace(/\\s+/g, ' ').includes('Waiting for 3 Dana')") and cdp.js("document.getElementById('dhead').getAttribute('data-state')") == "open",
          cdp.js("document.getElementById('waitline').innerText"))
    metrics("fork vote with picks")
    shots_dec.append(shot("decision-fork-picks-differ.png"))

    ctl(clear=1)
    cdp.js("__t.opt('1').click()")
    check("change of mind: the other card becomes mine", until("__t.mineOpt().join() === '1' && __t.picks('2').length === 0") and wait_decisions(1)[0]["option"] == "1", decisions())
    ctl(clear=1, ddelay=700)
    cdp.js("__t.opt('0').click(); __t.opt('2').click(); __t.opt('0').click(); __t.opt('2').click()")
    check("quick changes while a vote is unanswered: the newest wish shows", cdp.js("__t.mineOpt()") == ["2"])
    time.sleep(2.2)
    v = decisions()
    check("... and only the first and the latest are sent, one at a time", [x["option"] for x in v] == ["0", "2"] and v[1]["at"] - v[0]["at"] >= 0.65
          and cdp.js("__t.mineOpt()") == ["2"], v)
    ctl(clear=1, ddelay=0)
    key("1", "Digit1", 49)
    key("1", "Digit1", 49)
    check("number key picks an option", until("__t.mineOpt().join() === '0'") and wait_decisions(1)[0]["option"] == "0", decisions())
    key("3", "Digit3", 51)
    key("3", "Digit3", 51)
    until("__t.mineOpt().join() === '2'")

    # ---------- the dice ----------
    ctl(clear=1, dice="7:7,14:9", rollms=700)
    ctl(seat3=0)                                           # Dana leaves: everyone present has picked, and they differ
    check("picks differ -> a Roll button, nothing rolls by itself", until("!!__t.one('#rolldice')", 4000) and not cdp.js("!!__t.dice()"))
    metrics("roll button")
    shots_dec.append(shot("decision-roll.png"))
    cdp.js("__t.one('#rolldice').click()")
    check("picks differ -> the dice come out; only the disputed options stay", until("!!__t.dice() && __t.dice().stage === 'tumble'", 4000)
          and cdp.js("__t.opts()") == ["0", "2"] and cdp.js("__t.q('#dice .die').map(x => x.className.match(/s\\d/)[0])") == ["s2", "s1"], cdp.js("__t.dice()"))
    f1 = cdp.js("__t.dice().values.join()")
    time.sleep(0.2)
    f2 = cdp.js("__t.dice().values.join()")
    check("dice tumble: animated, numbers flicker", cdp.js("getComputedStyle(__t.one('#dice .die')).animationName") == "tumble" and f1 != f2, [f1, f2])
    shots_dec.append(shot("decision-dice-rolling.png"))
    # Play test 2026-12-10: after a tie the phones' prompt closed and the Shared Screen re-rolled by itself.
    check("first round is a tie: both show 7, and the tied players get 'Roll again' on the phone", until("__t.dice().stage === 'tie' && !!__t.one('#rolldice')", 6000)
          and cdp.js("__t.dice().values") == ["2:7", "1:7"] and cdp.js("__t.dice().status") == "Tie! Roll again"
          and cdp.js("__t.one('#rolldice').textContent") == "Roll again", cdp.js("[__t.dice(), (__t.one('#reroll') || {}).innerText]"))
    shots_dec.append(shot("decision-dice-tie.png"))
    time.sleep(1.6)
    check("after a tie nothing rolls by itself: the dice wait for the press", cdp.js("__t.dice().stage") == "tie" and cdp.js("__t.dice().round") == 0, cdp.js("__t.dice()"))
    cdp.js("__t.one('#rolldice').click()")
    check("second round lands on the host's values: highest wins", until("__t.dice().stage === 'done'", 8000) and cdp.js("__t.dice().round") == 1
          and cdp.js("__t.dice().values") == ["2:9", "1:14"] and cdp.js("__t.dice().status") == "Host wins the roll: Left road", cdp.js("__t.dice()"))
    check("winning card lights up, the other dims; winning die is marked", cdp.js("__t.opt('0').classList.contains('win') && __t.opt('2').classList.contains('lose')")
          and cdp.js("__t.one('#dice .die.s1').classList.contains('win') && __t.one('#dice .die.s2').classList.contains('lose')")
          and "★" in cdp.js("__t.q('#dice .dieslot')[1].innerText"))
    check("the roll is announced in one sentence", cdp.js("document.getElementById('live2').textContent") == "After a tie: You rolled 9, Host rolled 14. Left road wins.",
          cdp.js("document.getElementById('live2').textContent"))
    metrics("dice result")
    time.sleep(0.4)   # let the dice finish landing
    shots_dec.append(shot("decision-dice-result.png"))
    for _ in range(4):
        ctl(hostaway=0)                                    # more views of the same resolved decision
    time.sleep(0.5)
    check("the roll plays once: later views of the same decision do not restart it", cdp.js("__t.dice().stage") == "done" and cdp.js("__t.q('#dice .die.tumble').length") == 0)
    check("landed dice sit still and upright", cdp.js("__t.q('#dice .die').map(x => getComputedStyle(x).transform + '/' + getComputedStyle(x).animationName)") == ["none/none", "none/none"],
          cdp.js("__t.q('#dice .die').map(x => getComputedStyle(x).transform + '/' + getComputedStyle(x).animationName)"))
    gone = back_to("lobby", 4000)
    time.sleep(1.0)
    check("the dice result stays a few seconds, then the game view returns",
          gone and cdp.js("__t.scr()") == "lobby")

    # ---------- agreed / single / host ----------
    d = open_decision("fork2")
    ctl(hostpick="1")
    cdp.js("__t.opt('1').click()")
    check("both pick the same: 'Agreed' plate, the card lights up", until("!!__t.one('#plate') && __t.one('#plate').innerText.replace(/\\s+/g, ' ').toLowerCase() === 'agreed right road'")
          and cdp.js("__t.opt('1').classList.contains('win') && !__t.dice()"), cdp.js("(__t.one('#plate') || {innerText: ''}).innerText"))
    check("... announced", cdp.js("document.getElementById('live2').textContent") == "Agreed: Right road.")
    check("... then back to the game view", back_to("lobby", 4500))
    # Ashmata, 2026-12-11: a vote waits for an away player until they are back or the host presses Play for Them or Remove.
    wl0 = "document.getElementById('waitline').innerText.replace(/\\s+/g, ' ').trim()"
    d = open_decision("fork2", hostaway=1)
    check("an away player holds the vote: named with '(phone asleep?)', and the line under it says what ends the wait",
          cdp.js(wl0) == "Tap to look, hold to choose. Also waiting for 1 Host (phone asleep?)"
          and cdp.js("(__t.one('#waitaway') || {textContent: ''}).textContent") == "The vote waits until they are back, or until the host presses Play for Them or Remove in the F8 panel.",
          [cdp.js(wl0), cdp.js("(__t.one('#waitaway') || {textContent: ''}).textContent")])
    cdp.js("__t.opt('0').click()")
    check("... my pick alone settles nothing, however long: still open, 'Waiting for Host (phone asleep?)'",
          until(wl0 + " === 'Waiting for 1 Host (phone asleep?)'", 4000) and not until("!!__t.one('#plate')", 2500)
          and cdp.js("document.getElementById('dhead').getAttribute('data-state')") == "open", cdp.js(wl0))
    ctl(youhost=1)
    check("... on the host's own phone the line says 'you'",
          until("(__t.one('#waitaway') || {textContent: ''}).textContent === 'The vote waits until they are back, or until you press Play for Them or Remove.'", 4000), cdp.js("(__t.one('#waitaway') || {textContent: ''}).textContent"))
    ctl(youhost=0)
    ctl(hostplayed=1)
    check("the away player is played for: my pick settles it at once ('You chose')",
          until("!!__t.one('#plate') && __t.one('#plate').innerText.replace(/\\s+/g, ' ').toLowerCase() === 'you chose left road'", 4000), cdp.js("(__t.one('#plate') || {innerText: ''}).innerText"))
    back_to("lobby", 4500)
    ctl(hostaway=0, hostplayed=0)
    d = open_decision("fork2")
    ctl(hostdecide="1")
    check("host decides: 'Host decided' plate", until("!!__t.one('#plate') && __t.one('#plate').innerText.replace(/\\s+/g, ' ').toLowerCase() === 'host decided right road'", 4000),
          cdp.js("(__t.one('#plate') || {innerText: ''}).innerText"))
    back_to("lobby", 4500)

    # ---------- review 2026-12-11: who is waited for, why it was called off, dice that stuck ----------
    wl = "document.getElementById('waitline').innerText.replace(/\\s+/g, ' ').trim()"
    plate = "(__t.one('#plate') || {innerText: ''}).innerText.replace(/\\s+/g, ' ').trim()"
    d = open_decision("fork2", hostquiet=1)
    check("a phone gone quiet is still waited for and named: 'Also waiting for Host (phone asleep?)', never 'Everyone else has picked'",
          cdp.js(wl) == "Tap to look, hold to choose. Also waiting for 1 Host (phone asleep?)", cdp.js(wl))
    cdp.js("__t.opt('0').click()")
    check("... after my pick: 'Waiting for Host (phone asleep?)', not 'Settling…', and the vote stays open",
          until(wl + " === 'Waiting for 1 Host (phone asleep?)'", 4000) and cdp.js("document.getElementById('dhead').getAttribute('data-state')") == "open", cdp.js(wl))
    metrics("vote waiting for a quiet phone")
    shots_dec.append(shot("decision-waiting-quiet-phone.png"))
    ctl(calloff="The coach moved on before everyone had picked.")
    check("a vote called off: the plate gives the host's reason",
          until("!!__t.one('#plate')", 4000) and cdp.js(plate) == "Decision called off The coach moved on before everyone had picked."
          and cdp.js("document.getElementById('live2').textContent") == "Decision called off. The coach moved on before everyone had picked.", [cdp.js(plate), cdp.js("document.getElementById('live2').textContent")])
    back_to("lobby", 4500)
    d = open_decision("rest", hostquiet=1)
    check("a ready check that waits for a quiet phone says so in its row ('waiting (phone asleep?)'), not 'away (not waited for)'",
          cdp.js("__t.one('#srows [data-seat=\"1\"]').innerText.replace(/\\s+/g, ' ').trim()") == "1 Host waiting (phone asleep?)", cdp.js("__t.one('#srows [data-seat=\"1\"]').innerText"))
    cdp.js("(() => { __t.one('#ready').click(); __t.one('#ready').click(); })()")
    check("... and once I am ready: 'You're ready. Waiting for Host (phone asleep?).'",
          until("(__t.one('#imready') || {}).textContent === \"You're ready. Waiting for Host (phone asleep?).\"", 4000), cdp.js("(__t.one('#imready') || {}).textContent"))
    ctl(calloff="The Inn closed for the night.")
    check("a ready check called off by the game: 'Called off' with the reason, not 'Someone said no'",
          until("!!__t.one('#plate')", 4000) and cdp.js(plate) == "Called off Carrying on The Inn closed for the night.", cdp.js(plate))
    back_to("lobby", 4500)
    ctl(hostquiet=0)
    d = open_decision("fork2")
    ctl(gamerefused="the road is blocked.")
    check("agreed, but the game refused the choice: the plate says that and why, never 'Agreed'",
          until("!!__t.one('#plate')", 4000) and cdp.js(plate) == "The game refused this choice Left road the road is blocked. The host decides on the Shared Screen."
          and "Agreed" not in cdp.js("document.getElementById('live2').textContent"), [cdp.js(plate), cdp.js("document.getElementById('live2').textContent")])
    metrics("refused choice")
    back_to("lobby", 4500)
    # Rolling…: the press is seen at once, and a second press is not taken.
    d = open_decision("fork2", dice="7:7,14:9", rollms=500)
    ctl(hostpick="0")
    cdp.js("__t.opt('1').click()")
    until("!!__t.one('#rolldice')", 4000)
    # A line that is not open: the page's send() says no before anything is sealed.
    cdp.js("window.__rs = Object.getOwnPropertyDescriptor(WebSocket.prototype, 'readyState'); Object.defineProperty(WebSocket.prototype, 'readyState', { configurable: true, get() { return 3; } }); __t.one('#rolldice').click(); 1")
    check("Roll with a dead line: 'Not connected' under the button, which can be pressed again",
          cdp.js("(document.getElementById('rollfail') || {}).textContent") == "Not connected. Try again in a moment." and cdp.js("!__t.one('#rolldice').disabled && __t.one('#rolldice').textContent === 'Roll the dice'"),
          cdp.js("__t.one('#rollcard').innerText"))
    cdp.js("Object.defineProperty(WebSocket.prototype, 'readyState', window.__rs); 1")
    ctl(clear=1)
    now = cdp.js("(() => { __t.one('#rolldice').click(); const b = __t.one('#rolldice'); b.click(); return [b.disabled, b.textContent, !!document.getElementById('rollfail')]; })()")
    time.sleep(0.3)
    rolls = [m for m in log()["other"] if m.get("type") == "roll"]
    check("Roll the dice: 'Rolling…' at once, disabled, and a double press sends one roll", now == [True, "Rolling…", False] and len(rolls) == 1, [now, rolls])
    # A tie that waits for a press, and the decision leaves the views (the phone missed its last seconds): the dice go too.
    check("... the tie lands and waits for 'Roll again'", until("!!__t.dice() && __t.dice().stage === 'tie' && !!__t.one('#rolldice') && !__t.one('#rolldice').disabled", 6000), cdp.js("__t.dice()"))
    ctl(decide="off")
    check("dice waiting for a press do not stick: when the decision is gone from the view, the Play tab returns", back_to("lobby", 2500), [cdp.js("__t.scr()"), cdp.js("__t.dice()")])
    d = open_decision("fork2", dice="7:7,14:9", rollms=500)
    ctl(hostpick="0")
    cdp.js("__t.opt('1').click()")
    until("!!__t.one('#rolldice')", 4000)
    cdp.js("__t.one('#rolldice').click()")
    until("!!__t.dice() && __t.dice().stage === 'tie' && !!__t.one('#rolldice')", 6000)
    ctl(drop=1)
    check("... and after a reconnect the dice are rebuilt from the new view (the tie lies there, 'Roll again' works)",
          until("__t.scr() === 'decision' && !!__t.dice() && __t.dice().stage === 'tie' && !!__t.one('#rolldice')", 12000), [cdp.js("__t.scr()"), cdp.js("__t.dice()")])
    cdp.js("__t.one('#rolldice').click()")
    check("... through to the result", until("!!__t.dice() && __t.dice().stage === 'done'", 8000) and back_to("lobby", 6000), cdp.js("__t.dice()"))
    # Ashmata, 2026-12-11: an away player's die is thrown by the host only, on the first throw as after a tie. My press
    # throws the dice of the players who are here; the host's phone gets "Roll for <name>"; a guest's phone only waits.
    held = "(document.getElementById('diceheld') || {textContent: ''}).textContent"
    ctl(clear=1, hostquiet=1, tiedonly="1")
    d = open_decision("fork2", dice="7:7,14:9", rollms=500)
    ctl(hostpick="0")
    cdp.js("__t.opt('1').click()")
    check("first throw, the other player's phone is asleep: the roll card names them and says who can throw their die",
          until("!!__t.one('#rolldice') && !!__t.one('#rollheld')", 4000)
          and cdp.js("__t.one('#rollheld').innerText.replace(/\\s+/g, ' ').trim()") == "The dice also wait for 1 Host (phone asleep?) ."
          and cdp.js(held) == "The dice wait until they are back, or until the host presses Roll for them on the Shared Screen.",
          [cdp.js("(__t.one('#rollheld') || {}).innerText"), cdp.js(held)])
    cdp.js("__t.one('#rolldice').click()")
    check("... my press throws my die only: it lands with its number, the other die still lies there as '?', no result",
          until("!!__t.dice() && __t.dice().stage === 'part'", 6000) and cdp.js("__t.dice().values") == ["2:7", "1:?"]
          and cdp.js("document.getElementById('dhead').getAttribute('data-state')") == "roll", cdp.js("__t.dice()"))
    check("... I am a guest: no Roll button, 'Waiting for Host (phone asleep?) to roll.' and the host-acts sentence",
          cdp.js("!__t.one('#rolldice')") and cdp.js("(t => /^Waiting for .*Host.*\\(phone asleep\\?\\).* to roll\\.$/.test(t))((__t.one('#rerollwait') || {}).textContent || '')")
          and cdp.js(held) == "The dice wait until they are back, or until the host presses Roll for them on the Shared Screen."
          and cdp.js("__t.dice().status") == "The dice wait for Host (phone asleep?)", [cdp.js("(__t.one('#reroll') || {}).innerText"), cdp.js("__t.dice()")])
    metrics("dice waiting for an away player")
    shots_dec.append(shot("decision-dice-wait-away.png"))
    time.sleep(1.5)
    check("... and it stays that way: nothing rolls by itself", cdp.js("__t.dice().stage") == "part" and cdp.js("__t.dice().values") == ["2:7", "1:?"], cdp.js("__t.dice()"))
    ctl(youhost=1)
    check("... the same on the host's phone: a 'Roll for Host' button, and the sentence says 'you'",
          until("!!__t.one('#rolldice') && __t.one('#rolldice').textContent === 'Roll for Host'", 4000)
          and cdp.js(held) == "The dice wait until they are back, or until you press Roll for them.", [cdp.js("(__t.one('#reroll') || {}).innerText"), cdp.js(held)])
    shots_dec.append(shot("decision-dice-roll-for.png"))
    n_roll = len([m for m in log()["other"] if m.get("type") == "roll"])
    cdp.js("__t.one('#rolldice').click()")
    check("... pressing it throws that die: the round is complete, a tie, and the tied away player needs 'Roll for Host' again",
          until("!!__t.dice() && __t.dice().stage === 'tie' && !!__t.one('#rolldice') && __t.one('#rolldice').textContent === 'Roll for Host'", 8000)
          and cdp.js("__t.dice().values") == ["2:7", "1:7"] and cdp.js("(t => /^Waiting for .*Host.*\\(phone asleep\\?\\).* to roll again\\.$/.test(t))((__t.one('#rerollwait') || {}).textContent || '')"),
          [cdp.js("__t.dice()"), cdp.js("(__t.one('#reroll') || {}).innerText")])
    cdp.js("__t.one('#rolldice').click()")
    check("... and that throws the next round", until("!!__t.dice() && __t.dice().stage === 'done'", 8000)
          and [m for m in log()["other"] if m.get("type") == "roll"][n_roll:] == [{"type": "roll", "decision": d["id"]}] * 2, [cdp.js("__t.dice()"), log()["other"][-2:]])
    ctl(youhost=0, hostquiet=0, tiedonly="off")
    back_to("lobby", 6000)
    # The away player comes back before the host rolls: their die is no longer held; a reload shows the thrown dice lying there.
    ctl(clear=1, hostquiet=1)
    d = open_decision("fork2", dice="3:14", rollms=500)
    ctl(hostpick="0")
    cdp.js("__t.opt('1').click()")
    until("!!__t.one('#rolldice')", 4000)
    cdp.js("__t.one('#rolldice').click()")
    until("!!__t.dice() && __t.dice().stage === 'part'", 6000)
    ctl(drop=1)
    check("dice waiting for an away player survive a reconnect: my die lies there with its number, theirs as '?'",
          until("__t.scr() === 'decision' && !!__t.dice() && __t.dice().stage === 'part'", 12000) and cdp.js("__t.dice().values") == ["2:14", "1:?"], [cdp.js("__t.scr()"), cdp.js("__t.dice()")])
    ctl(hostquiet=0)
    check("the away player is back: no more 'phone asleep?' and no host-acts sentence, just 'Waiting for Host to roll.'",
          until("!document.getElementById('diceheld') && (t => /^Waiting for .*Host to roll\\.$/.test(t.replace(/\\s+/g, ' ')))((__t.one('#rerollwait') || {}).textContent || '')", 4000),
          cdp.js("(__t.one('#reroll') || {}).innerText"))
    ctl(hostroll=1)
    check("... they throw their own die and the roll settles", until("!!__t.dice() && __t.dice().stage === 'done'", 8000) and cdp.js("__t.dice().values") == ["2:14", "1:3"], cdp.js("__t.dice()"))
    ctl(youhost=0, hostquiet=0, tiedonly="off")
    back_to("lobby", 6000)
    ctl(dice="")
    # "Keep holding" belongs to the circle it was said on.
    d = open_decision("embark")
    cdp.js("__t.press('#ready', 'pointerdown')")
    time.sleep(0.2)
    cdp.js("__t.press('#ready', 'pointerup')")
    kept = until("document.getElementById('holdhint').textContent.includes('Keep holding')", 2000)
    d = open_decision("rest")
    check("'Keep holding until the ring is full' does not carry over to the next ready circle", kept and "Keep holding" not in cdp.js("document.getElementById('holdhint').textContent"),
          cdp.js("document.getElementById('holdhint').textContent"))
    ctl(decide="off")
    back_to("lobby")

    # ---------- node vote with proposing heroes, region vote, odd input ----------
    d = open_decision("node")
    props = cdp.js("__t.q('#opts .prop').map(x => [...x.childNodes].filter(n => !(n.classList && n.classList.contains('ic'))).map(n => n.textContent).join(' ').toLowerCase())")
    check("node vote: each card shows the hero who suggests it (portrait or initial); mine are marked 'yours'",
          props == ["vann suggests yours", "garrick suggests", "odile suggests yours"] and until("!!__t.opt('0').querySelector('.ic.face.has img')") and cdp.js("__t.opt('2').querySelector('.ic.face').textContent") == "O", props)
    metrics("node vote")
    check("node vote fits above the tab bar or can be scrolled clear of it", cdp.js("__t.aboveTabs('#waitline') || document.documentElement.scrollHeight > innerHeight"))
    shots_dec.append(shot("decision-node-proposers.png"))
    d = open_decision("region")
    check("region vote: three regions with modifier and goal", cdp.js("__t.opts()") == ["0", "1", "2"] and "Modifier: scorched roads" in cdp.js("__t.opt('0').innerText")
          and "Goal: win 2 road battles" in cdp.js("__t.opt('1').innerText"))
    metrics("region vote")
    check("taller vote: the page scrolls and the last line can clear the tab bar",
          cdp.js("(() => { scrollTo(0, 1e6); const ok = __t.aboveTabs('#waitline'); scrollTo(0, 0); return ok; })()"))
    shots_dec.append(shot("decision-region.png"))
    d = open_decision("empty")
    check("a decision with no options and an unknown moment: 'Waiting for the host…', nothing breaks",
          "Waiting for the host…" in cdp.js("__t.text()") and cdp.js("!!document.querySelector('#dhead .medal svg')"), cdp.js("__t.text()"))

    # ---------- refusals and the resend rule ----------
    d = open_decision("fork2")
    ctl(dmode="stale")
    cdp.js("__t.opt('0').click()")
    check("stale: the host's message shows and my pick is taken back", until("!!__t.one('#dbanner') && __t.one('#dbanner').innerText.includes('already settled')")
          and cdp.js("__t.mineOpt()") == [], cdp.js("__t.text()")[:160])
    metrics("vote with message")
    ctl(dmode="failed")
    cdp.js("__t.opt('0').click()")
    check("failed: message shown", until("!!__t.one('#dbanner') && __t.one('#dbanner').innerText.includes('refused')"))
    cdp.js("__t.one('#dbanner button').click()")
    ctl(clear=1, dmode="silent-once")
    cdp.js("__t.opt('1').click()")
    v = wait_decisions(2, 6000)
    gap = v[1]["at"] - v[0]["at"] if len(v) > 1 else -1
    check("no answer: the same vote id is sent once more after about 3 s (%.1f s), then it counts" % gap,
          len(v) == 2 and v[0]["id"] == v[1]["id"] and 2.5 < gap < 4.5 and until("__t.picks('1').join() === '2 ✓ You'"), v)
    ctl(dmode="ok")
    cdp.js("__t.opt('0').click()")
    until("__t.mineOpt().join() === '0'")
    old_id = d["id"]
    d = open_decision("node")
    check("a new decision replaces the old one: local picks are reset", d["id"] != old_id and cdp.js("__t.mineOpt()") == [] and cdp.js("document.getElementById('dtitle').textContent") == "What do we do here?")

    # ---------- bars on the other tabs ----------
    key("h", "KeyH", 72)
    check("on another tab: 'Decision waiting: <title>' bar", until("__t.scr() === 'heroes' && !__t.one('#decbar').hidden")
          and cdp.js("__t.one('#decbar').innerText") == "Decision waiting: What do we do here?" and cdp.js("__t.one('#turnbar').hidden"))
    ctl(goto="hero:271")
    check("my turn and a decision at once: both bars, decision first, not overlapping",
          until("!__t.one('#turnbar').hidden && !__t.one('#decbar').hidden") and cdp.js(
              "__t.one('#decbar').getBoundingClientRect().bottom <= __t.one('#turnbar').getBoundingClientRect().top && __t.one('#turnbar').innerText.includes('Your turn: Vann')"))
    metrics("Heroes tab with both bars")
    cdp.js("__t.one('#decbar').click()")
    check("tapping the decision bar jumps to it; the decision outranks my turn on the Play tab", until("__t.scr() === 'decision'") and cdp.js("__t.one('#bars').hidden"))
    ctl(goto="lobby", decide="off")
    back_to("lobby")

    # ---------- place card and ready checks ----------
    ctl(place="inn", clear=1)
    check("place card: title, what the party is doing, my heroes, the circle", back_to("place") and "At the Inn" in cdp.js("__t.text()")
          and "Host is browsing the provisioner." in cdp.js("__t.text()") and cdp.js("__t.q('.card').length") == 2
          and cdp.js("__t.one('#ready .hl').innerText") == "Set out", cdp.js("__t.text()")[:200])
    metrics("inn place card")
    shots_dec.append(shot("place-inn.png"))
    cdp.js("(() => { __t.one('#ready').click(); __t.one('#ready').click(); })()")
    v = wait_decisions(1)
    check("pressing it sends one propose", len(v) == 1 and v[0]["type"] == "propose" and v[0]["kind"] == "rest" and "decision" not in v[0], v)
    check("the ready check opens with me already ready: 'You're ready', Undo, badges with tick and waiting ring",
          until("__t.scr() === 'decision' && !!__t.one('#imready')") and cdp.js("document.getElementById('dtitle').textContent") == "Rest for the night?"
          and cdp.js("!!__t.one('#undo')") and "ready" in cdp.js("__t.one('#srows [data-seat=\"2\"]').innerText") and "waiting" in cdp.js("__t.one('#srows [data-seat=\"1\"]').innerText")
          and cdp.js("!!__t.one('#srows [data-seat=\"1\"] .ring')"), cdp.js("__t.text()"))
    metrics("ready check")
    shots_dec.append(shot("decision-ready-rest.png"))
    d = ctl()["decision"]
    ctl(clear=1)
    cdp.js("__t.one('#undo').click()")
    v = wait_decisions(1)
    check("Undo sends ready:false and the big button comes back, labelled by the host", len(v) == 1 and v[0]["type"] == "ready" and v[0]["ready"] is False and v[0]["decision"] == d["id"]
          and v[0]["v"] == d["v"] and until("!!__t.one('#ready') && __t.one('#ready .hl').innerText === 'Rest'"), v)
    ctl(clear=1)
    cdp.js("(() => { __t.one('#ready').click(); __t.one('#ready').click(); })()")
    check("pressing it sends ready:true", wait_decisions(1)[0]["ready"] is True and until("!!__t.one('#imready')"), decisions())
    ctl(hostready=1)
    check("everyone ready: confirmation, then back to the place card", until("!!__t.one('#plate') && __t.one('#plate').innerText.toLowerCase().includes('everyone is ready')", 4000)
          and back_to("place", 4500), cdp.js("__t.scr()"))
    d = open_decision("done", hostaway=1)
    check("away player in a ready check: greyed, 'away (not waited for)'", "away (not waited for)" in cdp.js("__t.one('#srows [data-seat=\"1\"]').innerText")
          and cdp.js("__t.one('#srows [data-seat=\"1\"]').classList.contains('away')") and cdp.js("__t.one('#ready .hl').innerText") == "Done here")
    cdp.js("(() => { __t.one('#ready').click(); __t.one('#ready').click(); })()")
    check("ready; with nobody else present that settles it", until("!!__t.one('#plate')", 4000), cdp.js("__t.text()")[:120])
    back_to("place", 4500)
    ctl(hostaway=0)

    # press and hold
    d = open_decision("embark")
    check("irreversible ready check: a round press-and-hold button", cdp.js("__t.one('#ready').getAttribute('data-hold')") == "1" and "press and hold" in cdp.js("__t.one('#ready').innerText").lower())
    metrics("embark hold")
    cdp.js("__t.press('#ready', 'pointerdown')")
    time.sleep(0.3)
    cdp.js("__t.press('#ready', 'pointerup')")
    time.sleep(0.9)
    check("released early: nothing sent, a hint to keep holding", len(decisions()) == 0 and "Keep holding" in cdp.js("document.getElementById('holdhint').textContent")
          and cdp.js("!__t.one('#ready').classList.contains('holding')"), decisions())
    cdp.js("__t.press('#ready', 'pointerdown')")
    cdp.js("window.__ring = []; (function f() { const n = __t.one('#ready .prg'); if (n) { __ring.push(Math.round(parseFloat(getComputedStyle(n).strokeDashoffset))); requestAnimationFrame(f); } })()")   # asks for frames: an idle headless browser draws none
    filling = cdp.js("__t.one('#ready .prg').getAnimations().map(x => x.transitionProperty + ' ' + x.effect.getTiming().duration).join()")   # the running transition itself: frames are rare in a headless browser
    time.sleep(0.45)
    mid = cdp.js("[__t.one('#ready').classList.contains('holding'), parseFloat(getComputedStyle(__t.one('#ready .prg')).strokeDashoffset)]")
    shots_dec.append(shot("decision-embark-holding.png"))
    ring = cdp.js("__ring")
    check("while held: the ring is filling", mid[0] and filling.startswith("stroke-dashoffset"), [mid, ring[:20], filling])
    v = wait_decisions(1, 3000)
    check("held to the end: ready sent once, without releasing", len(v) == 1 and v[0]["ready"] is True and until("!!__t.one('#imready')"), v)
    ctl(clear=1)
    time.sleep(0.6)   # right after a hold, a tap does not undo
    cdp.js("__t.one('#undo').click()")
    until("!!__t.one('#ready') && !__t.one('#ready').disabled")   # the Undo has been answered
    ctl(clear=1)
    cdp.js("__t.one('#ready').focus()")
    cdp.call("Input.dispatchKeyEvent", type="rawKeyDown", key=" ", code="Space", windowsVirtualKeyCode=32)
    time.sleep(0.25)
    cdp.call("Input.dispatchKeyEvent", type="keyUp", key=" ", code="Space", windowsVirtualKeyCode=32)
    time.sleep(0.8)
    short = len(decisions())
    cdp.call("Input.dispatchKeyEvent", type="rawKeyDown", key=" ", code="Space", windowsVirtualKeyCode=32)
    v = wait_decisions(1, 3000)
    cdp.call("Input.dispatchKeyEvent", type="keyUp", key=" ", code="Space", windowsVirtualKeyCode=32)
    check("keyboard: a short Space does nothing, holding Space confirms", short == 0 and len(v) == 1 and v[0]["ready"] is True, [short, v])
    time.sleep(0.6)   # right after a hold, a tap does not undo
    cdp.js("__t.one('#undo').click()")
    until("!!__t.one('#ready') && !__t.one('#ready').disabled")   # the Undo has been answered
    ctl(clear=1)
    cdp.js("__t.one('#ready').click()")
    armed = "activate again" in cdp.js("__t.one('#ready').innerText").lower() and len(decisions()) == 0
    cdp.js("__t.one('#ready').click()")
    check("assistive activation (a click with no press): asks twice instead of holding", armed and len(wait_decisions(1, 3000)) == 1, decisions())
    ctl(hostready=1)
    back_to("place", 5000)

    # retreat: proposed from the fight, can be declined
    ctl(goto="hero:271", clear=1)
    check("in a fight: a quiet 'Suggest retreat' beside Pass", back_to("turn") and cdp.js(
        "!!__t.one('#retreat') && __t.one('#retreat').getBoundingClientRect().left >= __t.one('#pass').getBoundingClientRect().right && __t.one('#retreat').classList.contains('quiet')"))
    metrics("my turn with Suggest retreat")
    cdp.js("__t.one('#retreat').click()")
    armed = "Tap again to suggest retreat" in cdp.js("__t.one('#retreat').innerText") and len(decisions()) == 0
    time.sleep(0.45)
    cdp.js("__t.one('#retreat').click()")
    v = wait_decisions(1)
    check("two taps propose a retreat", armed and len(v) == 1 and v[0]["type"] == "propose" and v[0]["kind"] == "retreat", v)
    check("retreat check: takes over even on my turn; 'No, keep going' is offered", until("__t.scr() === 'decision' && !!__t.one('#decline')")
          and cdp.js("document.getElementById('dtitle').textContent") == "Retreat from this fight?" and cdp.js("__t.one('#decline').innerText") == "No, keep going")
    metrics("retreat check")
    ctl(hostdecline=1)
    check("someone declines: '<Name> said no' for a moment, then back to the fight",
          until("!!__t.one('#plate') && __t.one('#plate').innerText.toLowerCase().includes('host said no')", 4000) and back_to("turn", 4500), cdp.js("__t.scr()"))
    d = open_decision("retreat")
    ctl(clear=1)
    cdp.js("__t.one('#decline').click()")
    v = wait_decisions(1)
    check("my 'No, keep going' sends decline and shows 'You said no'", len(v) == 1 and v[0]["type"] == "decline" and v[0]["decision"] == d["id"]
          and until("!!__t.one('#plate') && __t.one('#plate').innerText.toLowerCase().includes('you said no')", 4000), v)
    back_to("turn", 4500)

    # reduced motion
    ctl(goto="lobby", place="off")
    cdp.call("Emulation.setEmulatedMedia", features=[{"name": "prefers-reduced-motion", "value": "reduce"}])
    d = open_decision("fork2", dice="3:18", rollms=500)
    ctl(hostpick="0")
    cdp.js("__t.opt('1').click()")
    until("!!__t.one('#rolldice')", 4000)
    cdp.js("__t.one('#rolldice').click()")
    calm = until("!!__t.dice()", 4000) and cdp.js("getComputedStyle(__t.one('#dice .die')).animationName") == "none"
    check("reduced motion: no tumble, the values are simply revealed and announced", calm and until("__t.dice().stage === 'done'", 4000)
          and cdp.js("__t.dice().values") == ["2:18", "1:3"] and cdp.js("__t.dice().status") == "You win the roll: Right road"
          and cdp.js("document.getElementById('live2').textContent") == "You rolled 18, Host rolled 3. Right road wins.", cdp.js("__t.dice()"))
    cdp.call("Emulation.setEmulatedMedia", features=[])
    back_to("lobby", 4500)
    ctl(decide="off", place="off", dice="", hostaway=0, seat3=0)
    errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
    check("group decisions: no script errors", not errors, errors)
    csp_ok("group decisions")
    check("back on Battle for the remaining checks", my_turn())
    # for the checks after this file and the summary at the end of check_page.py
    t.shots_dec = shots_dec
