"""Page checks for the screen share (docs/screen-share.md), run by check_page.py against the mock (mock_share.py).

A second headless tab opens the host's share page with a test picture; the controller tab watches it over a real
WebRTC connection between the two tabs. Checks: the Watch button, the small and big Watch box, the fight screen not
moving, tap for sound, the host stopping and starting again, the host removing a watcher, the blocked-network
message, the watch link's page (no seat, the join code), the share page refusing to start by itself, and having no way to pick a window by hand.
"""
import json, os, re, time, urllib.request

BLOCKED = "Your network blocks direct video; use Discord or a call for now."
# Headless Chrome does not enter real full screen. This stand-in does what a browser does: a stack of full-screen
# elements (a new request goes on top, exit returns to the one below), "fullscreenchange" on each change, and full
# screen ends when its element is taken out of the page, even if it is put straight back.
FS_STUB = """(() => { if (window.__fsStub) return 1; window.__fsStub = true; const stack = [];
  const fire = () => document.dispatchEvent(new Event('fullscreenchange'));
  Object.defineProperty(document, 'fullscreenElement', { configurable: true, get: () => stack[stack.length - 1] || null });
  Element.prototype.requestFullscreen = function () { stack.push(this); fire(); return Promise.resolve(); };
  document.exitFullscreen = () => { stack.pop(); fire(); return Promise.resolve(); };
  new MutationObserver(rs => { for (const r of rs) for (const n of r.removedNodes)
    if (stack.some(e => e === n || (n.contains && n.contains(e)))) { stack.length = 0; fire(); return; } })
    .observe(document, { childList: true, subtree: true });
  return 1; })()"""


def run(t):
    cdp, ctl, log, check, go, until, shot = t.cdp, t.ctl, t.log, t.check, t.go, t.until, t.shot
    shots = []
    key, share_key = ctl()["key"], ctl()["sharekey"]
    local = "http://127.0.0.1:%d" % t.port                    # the share page only runs on this PC (a secure context)

    def new_tab(url):
        req = urllib.request.Request("http://127.0.0.1:%d/json/new?about:blank" % t.dport, method="PUT")   # a '#' would not survive here
        info = json.loads(urllib.request.urlopen(req, timeout=5).read())
        tab = t.Cdp(info["webSocketDebuggerUrl"])
        tab.call("Page.enable")
        tab.call("Runtime.enable")
        try:
            tab.call("Emulation.setFocusEmulationEnabled", enabled=True)
        except Exception:
            pass
        tab.call("Page.navigate", url=url)
        return info["id"], tab

    def close_tab(tid):
        try:
            urllib.request.urlopen(urllib.request.Request("http://127.0.0.1:%d/json/close/%s" % (t.dport, tid), method="PUT"), timeout=5).read()
        except Exception:
            pass

    def host_js(tab, expr, ms=8000):
        end = time.time() + ms / 1000.0
        while time.time() < end:
            try:
                if tab.js(expr):
                    return True
            except Exception:
                pass
            time.sleep(0.1)
        return False

    def real_click(sel, touch=False):                     # a real tap (a user gesture), not element.click()
        r = cdp.call("Runtime.evaluate", expression="document.querySelector(%s).click(); true" % json.dumps(sel), userGesture=True, returnByValue=True)
        time.sleep(0.3)
        return r.get("result", {}).get("value") is True

    # ---------- only the game, ever: the share page opened by hand has nothing to pick a window with ----------
    tid, host = new_tab(local + "/share#s=" + share_key)
    try:
        check("share page by hand (no &auto=1): no button to share, it says only F8 starts a share, and nothing is captured",
              host_js(host, "!document.getElementById('shareBtn') && /Only the game's F8 panel starts a screen share/.test(document.getElementById('msg').textContent)", 6000)
              and host.js("!window.shareDebug.stream && document.getElementById('testBtn').hidden"),
              host.js("document.getElementById('msg').textContent"))
    finally:
        close_tab(tid)
    time.sleep(0.5)

    # ---------- the share page without a click: the browser refuses, the page says what to do ----------
    tid, host = new_tab(local + "/share#s=" + share_key + "&auto=1")
    try:
        # (Without the mod's switches the browser refuses or waits for a share box. Either way nothing is shared, there
        # is no button to pick a window by hand, and the game is told within 10 s so F8 can say so.)
        end = time.time() + 13
        while time.time() < end and not log()["share"]["autofail"]:
            time.sleep(0.3)
        check("share page: opened with &auto=1 in a normal browser, it shares nothing, offers no picker, and tells the game",
              host_js(host, "!window.shareDebug.stream && !document.getElementById('shareBtn') && document.getElementById('badge').textContent === 'Not sharing'", 4000)
              and len(log()["share"]["autofail"]) >= 1,
              [host.js("document.getElementById('msg').textContent"), log()["share"]["autofail"]])
        check("share page: connects to the mod with its own key", host_js(host, "window.shareDebug.ready === true") and log()["share"]["share_hellos"] >= 1)
        check("share page: the key left the address bar", host.js("location.hash") == "", host.js("location.href"))

        # ---------- a player at the fight screen ----------
        t.viewport(360, 640, True)
        ctl(clear=1, goto="lobby", shareblock=0)
        go(t.base + "/#k=" + key)
        cdp.js("if (document.getElementById('name')) { document.getElementById('name').value = 'Ash'; document.getElementById('join').click(); }")
        until("__t.scr() === 'lobby'", 8000)
        ctl(goto="hero:271")
        until("__t.scr() === 'turn'", 6000)
        check("not sharing: no Watch button in the footer", cdp.js("document.getElementById('tvBtn').hidden") is True)

        host.call("Page.navigate", url=local + "/share?auto=pattern")     # the key is kept for this tab
        check("host shares (test picture): the share page says SHARING and sends its state",
              host_js(host, "!!window.shareDebug.stream && document.getElementById('badge').textContent.toUpperCase().includes('SHARING')", 10000),
              host.js("document.getElementById('badge').textContent"))
        end = time.time() + 4
        while time.time() < end and not any(x["on"] for x in log()["share"]["share_states"]):
            time.sleep(0.1)
        st = log()["share"]["share_states"]
        check("share page reports a test picture with sound, and no window name for it",
              bool(st) and st[-1]["on"] is True and st[-1]["audio"] is True and st[-1]["surface"] == "test" and st[-1]["src"] == "", st[-1:])
        check("sharing: the Watch button appears", until("!document.getElementById('tvBtn').hidden", 4000))
        layout = "JSON.stringify([...document.querySelectorAll('#screen, #dock, button[data-skill], button[data-target]')].map(e => { const b = e.getBoundingClientRect(); return [Math.round(b.left), Math.round(b.top), Math.round(b.width), Math.round(b.height)]; }))"
        before = cdp.js(layout)

        cdp.js("document.getElementById('tvBtn').click()")
        ok = until("document.querySelector('#tv video').videoWidth >= 640 && document.querySelector('#tv video').readyState >= 2", 15000)
        check("Watch: the host's picture arrives in the small box (test picture, direct WebRTC between the two tabs)", ok,
              [cdp.js("document.querySelector('#tv video').videoWidth"), cdp.js("document.querySelector('#tv .say').textContent"), log()["share"]])
        check("Watch: the picture has the game's sound track",
              cdp.js("(() => { const s = document.querySelector('#tv video').srcObject; return !!s && s.getAudioTracks().length === 1; })()"))
        check("Watch: the host's mod saw the guest connect", 'connected' in log()["share"]["peer_states"], log()["share"]["peer_states"])
        check("Watch: the fight screen did not move", cdp.js(layout) == before)
        check("Watch: the small box floats above the footer, inside the screen",
              cdp.js("(() => { const b = document.getElementById('tv').getBoundingClientRect(), d = document.getElementById('dock').getBoundingClientRect();"
                     " return b.bottom <= d.top + 1 && b.left >= 0 && b.right <= innerWidth && b.width < innerWidth * 0.6; })()"))
        check("fit: the small box (phone, 2x) reports its size and the host sends it no more than 360p",
              host_js(host, "[...window.shareDebug.peers.values()].some(p => p.view && p.target === 360)", 6000)
              and until("document.querySelector('#tv video').videoHeight === 360", 10000),
              [host.js("JSON.stringify([...window.shareDebug.peers.values()].map(p => [p.view, p.target]))"), cdp.js("document.querySelector('#tv video').videoHeight")])
        need_tap = cdp.js("!document.getElementById('tvTap').hidden")
        if need_tap:
            real_click("#tvTap")
            check("sound: the browser wanted a tap; 'Tap for sound' turns it on", until("!document.querySelector('#tv video').muted && document.getElementById('tvTap').hidden", 3000),
                  cdp.js("JSON.stringify({muted: document.querySelector('#tv video').muted, tap: document.getElementById('tvTap').hidden, at: document.elementFromPoint(...(b => [b.left + b.width / 2, b.top + b.height / 2])(document.getElementById('tvTap').getBoundingClientRect())).id, act: navigator.userActivation && navigator.userActivation.hasBeenActive, log: __t.log().filter(l => l.includes('screen share'))})"))
        else:
            check("sound: plays at once (this browser allowed it), no extra tap shown", cdp.js("!document.querySelector('#tv video').muted"))
        shots.append(shot("share-watch-small.png"))
        # A phone held upright (matchMedia stands in for one): Bigger also says "turn sideways", once, as a toast.
        cdp.js("window.__mm = window.matchMedia; window.matchMedia = q => /portrait/.test(q) ? { matches: true, addEventListener() {} } : __mm.call(window, q); 1")
        cdp.js("document.getElementById('tvSize').click()")
        check("Bigger on an upright phone: a 'turn sideways' toast, once", until("document.getElementById('pings').textContent.includes('Turn your phone sideways for the big view.')", 2000))
        cdp.js("window.matchMedia = __mm; 1")
        check("Bigger: the picture fills the screen with Smaller, Full screen, Mute and Stop",
              until("document.getElementById('tv').classList.contains('big')", 2000) and
              cdp.js("(() => { const b = document.getElementById('tv').getBoundingClientRect(); return b.width === innerWidth && b.height === innerHeight; })()")
              and cdp.js("['tvSize', 'tvFull', 'tvMute', 'tvStop'].every(i => document.getElementById(i).offsetParent !== null)"))
        CTL = "document.querySelector('#tvbox .ctl')"
        check("Bigger on an upright phone: the buttons lie over the picture's box (no bar under it), in one row, without the volume slider",
              cdp.js("(() => { const c = %s.getBoundingClientRect(), p = document.querySelector('#tvbox .pic').getBoundingClientRect(), b = document.getElementById('tvbox').getBoundingClientRect();"
                     " const tops = new Set([...%s.querySelectorAll('button')].filter(x => x.offsetParent).map(x => Math.round(x.getBoundingClientRect().top)));"
                     " return getComputedStyle(%s).position === 'absolute' && Math.abs(p.bottom - b.bottom) <= 1 && Math.abs(c.bottom - p.bottom) <= 1 && c.top >= p.top && tops.size === 1"
                     " && getComputedStyle(document.getElementById('tvVol')).display === 'none' && [...%s.querySelectorAll('button')].every(x => x.getBoundingClientRect().right <= innerWidth); })()" % (CTL, CTL, CTL, CTL)),
              cdp.js("JSON.stringify([%s.getBoundingClientRect(), [...%s.querySelectorAll('button')].map(x => [x.id, Math.round(x.getBoundingClientRect().top), Math.round(x.getBoundingClientRect().right)])])" % (CTL, CTL)))
        check("Bigger: the buttons fade out 3 s after the last touch, and a touch on the picture brings them back",
              until("document.getElementById('tvbox').classList.contains('idle') && getComputedStyle(%s).opacity === '0' && getComputedStyle(%s).pointerEvents === 'none'" % (CTL, CTL), 6000)
              and cdp.js("document.querySelector('#tv video').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch' })); !document.getElementById('tvbox').classList.contains('idle') && getComputedStyle(%s).pointerEvents !== 'none'" % CTL),
              cdp.js("document.getElementById('tvbox').className"))
        check("Bigger: a second tap on the picture puts the buttons away at once",
              cdp.js("(v => { v.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, pointerType: 'touch' })); const a = document.getElementById('tvbox').classList.contains('idle');"
                     " v.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch' })); v.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, pointerType: 'touch' }));"
                     " const b = document.getElementById('tvbox').classList.contains('idle'); v.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch' })); return !a && b; })(document.querySelector('#tv video'))"))
        check("fit: Bigger reports the bigger picture and the host sends more (540p for a 720-wide phone picture)",
              host_js(host, "[...window.shareDebug.peers.values()].some(p => p.view && p.target === 540)", 6000)
              and until("document.querySelector('#tv video').videoHeight === 540", 10000),
              [host.js("JSON.stringify([...window.shareDebug.peers.values()].map(p => [p.view, p.target]))"), cdp.js("document.querySelector('#tv video').videoHeight")])
        cdp.js("document.getElementById('tvMute').click()")
        check("Mute works and is kept", cdp.js("document.querySelector('#tv video').muted && JSON.parse(localStorage.getItem('dd2ss.watch')).muted === true"))
        cdp.js("document.getElementById('tvMute').click()")
        t.viewport(640, 360, True)
        check("Bigger on a phone held sideways: still one row, with a short volume slider (not a line across the screen)",
              until("(v => v.offsetParent !== null && v.getBoundingClientRect().width >= 60 && v.getBoundingClientRect().width <= 130)(document.getElementById('tvVol'))", 2000)
              and cdp.js("new Set([...%s.children].filter(x => x.offsetParent).map(x => Math.round(x.getBoundingClientRect().top + x.getBoundingClientRect().height / 2))).size === 1" % CTL),
              cdp.js("JSON.stringify([...%s.children].map(x => [x.id, Math.round(x.getBoundingClientRect().top), Math.round(x.getBoundingClientRect().width)]))" % CTL))
        cdp.js("document.querySelector('#tv video').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch' })); 1")
        time.sleep(0.4)
        shots.append(shot("share-watch-big-sideways.png"))
        t.viewport(360, 640, True)
        cdp.js("document.querySelector('#tv video').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch' })); 1")
        time.sleep(0.4)
        shots.append(shot("share-watch-big.png"))
        cdp.js("document.getElementById('tvSize').click()")
        check("Smaller: back to the corner, the fight screen unchanged", until("!document.getElementById('tv').classList.contains('big')", 2000) and cdp.js(layout) == before)

        # ---------- the small box: any corner, by its button or by dragging the picture; remembered ----------
        corner = "JSON.parse(localStorage.getItem('dd2ss.watch')).corner + ' ' + document.getElementById('tv').className"
        cdp.js("document.getElementById('tvSide').click()")
        first = cdp.js(corner)
        cdp.js("document.getElementById('tvSide').click()")
        second = cdp.js(corner)
        top_ok = cdp.js("(() => { const b = document.getElementById('tv').getBoundingClientRect(), t = document.getElementById('tabs').getBoundingClientRect(); return b.top >= t.bottom - 1 && b.left >= 0; })()")
        check("corner button: bottom left, then top left (below the tabs), remembered", first == "bl left" and second == "tl left top" and top_ok, [first, second, top_ok])
        r = cdp.js("(b => [b.left + b.width / 2, b.top + b.height / 3])(document.querySelector('#tv .pic').getBoundingClientRect())")
        cdp.call("Input.dispatchMouseEvent", type="mousePressed", x=r[0], y=r[1], button="left", clickCount=1)
        for k in range(1, 9):
            cdp.call("Input.dispatchMouseEvent", type="mouseMoved", x=r[0] + k * 30, y=r[1] + k * 50, button="left")
        cdp.call("Input.dispatchMouseEvent", type="mouseReleased", x=r[0] + 240, y=r[1] + 400, button="left", clickCount=1)
        time.sleep(0.3)
        dragged = cdp.js(corner)
        check("drag: the picture dragged towards the bottom right snaps to that corner and is remembered",
              dragged.startswith("br ") and "left" not in dragged and "top" not in dragged and cdp.js("document.getElementById('tv').style.transform") == "", dragged)
        check("drag: the fight screen did not move", cdp.js(layout) == before)

        # ---------- the host stops, starts again ----------
        host.js("document.getElementById('stopBtn').click()")
        check("host stops: the guest's picture stops and says so", until("!document.querySelector('#tv video').srcObject", 4000) and
              until("document.body.innerText.includes('The host stopped sharing.')", 3000), cdp.js("document.querySelector('#tv .say').textContent"))
        host.js("document.getElementById('testBtn').click()")
        check("host shares again: a player still watching gets the picture back by itself",
              until("document.querySelector('#tv video').readyState >= 2 && document.querySelector('#tv video').videoWidth >= 640", 15000))

        # ---------- the host removes the watcher ----------
        ctl(sharekick="all")
        check("host removes the watcher: the box closes, the picture stops, and it does not come back by itself",
              until("document.getElementById('tv').hidden && !document.querySelector('#tv video').srcObject", 4000)
              and (time.sleep(1.5) or cdp.js("document.getElementById('tv').hidden")) and log()["watching"] == 0, log()["watching"])
        cdp.js("document.getElementById('tvBtn').click()")
        until("document.querySelector('#tv video').readyState >= 2", 15000)
        # The controller in its own full screen (as on phones): the picture's Full screen goes on top of it and comes back
        # to it; Stop leaves it alone.
        cdp.call("Runtime.evaluate", expression="document.documentElement.requestFullscreen().catch(() => {}); 1", userGesture=True)
        root_fs = until("document.fullscreenElement === document.documentElement", 3000)
        stub = not root_fs
        if stub:
            cdp.js(FS_STUB)
            cdp.js("document.documentElement.requestFullscreen(); 1")
            root_fs = until("document.fullscreenElement === document.documentElement", 1000)
        cdp.js("document.getElementById('tvSize').click()")
        cdp.call("Runtime.evaluate", expression="document.getElementById('tvFull').click()", userGesture=True)
        over = until("document.fullscreenElement === document.getElementById('tv')", 3000)
        cdp.call("Runtime.evaluate", expression="document.getElementById('tvFull').click()", userGesture=True)
        back = until("document.fullscreenElement === document.documentElement", 3000)
        cdp.js("document.getElementById('tvStop').click()")
        check("Stop: one tap ends the guest's video and tells the host", until("document.getElementById('tv').hidden", 2000)
              and log()["watching"] == 0 and log()["share"]["watch_asks"][-1] is False)
        check("controller in full screen%s: the picture's Full screen goes on top and comes back; Stop keeps the controller's full screen" % (" (stand-in)" if stub else ""),
              root_fs and over and back and cdp.js("document.fullscreenElement === document.documentElement"),
              [root_fs, over, back, cdp.js("document.fullscreenElement && document.fullscreenElement.tagName")])
        cdp.js("document.fullscreenElement && document.exitFullscreen(); 1")
        time.sleep(0.4)

        # ---------- a network that blocks direct connections ----------
        ctl(shareblock=1)
        cdp.js("document.getElementById('tvBtn').click()")
        check("blocked network: after 20 s the guest is told to use Discord or a call, and the box closes",
              until("document.getElementById('pings').innerText.includes(%s) && document.getElementById('tv').hidden" % json.dumps(BLOCKED), 26000),
              cdp.js("document.getElementById('pings').innerText"))
        ctl(shareblock=0)
        check("Watch layer: no new Content-Security-Policy violations", cdp.js("sessionStorage.getItem('test.csp') || ''") == "")

        # ---------- the watch link: watch first, then join as a player ----------
        t.viewport(1280, 800, False)
        ctl(clear=1)
        go(t.base + "/#k=" + key + "&w=1")
        cdp.js("if (document.getElementById('name')) { document.getElementById('name').value = 'Sam'; document.getElementById('join').click(); }")
        check("watch link: after the host lets them in, the page shows the game", until("__t.scr() === 'watch'", 8000)
              and until("document.querySelector('#watchpage video').readyState >= 2 && document.querySelector('#watchpage video').videoWidth >= 640", 15000),
              [cdp.js("__t.scr()"), cdp.js("__t.text()")[:200]])
        check("watch link: the key left the address bar, no game tabs, no seat", cdp.js("location.hash") == "" and
              cdp.js("document.getElementById('tabs').hidden || getComputedStyle(document.getElementById('tabs')).display === 'none'"))
        check("watch link: its own device token, separate from a player's",
              bool(cdp.js("localStorage.getItem('dd2ss.wtoken')")) and cdp.js("localStorage.getItem('dd2ss.wtoken') !== localStorage.getItem('dd2ss.token')"))
        check("watch link: shows the player join code and link (the normal #k= link: the host's Accept still applies)",
              until("!!document.getElementById('joinqr')", 4000) and
              cdp.js("document.getElementById('joinlink').textContent") == t.base + "/#k=" + key
              and share_key not in cdp.js("document.body.innerHTML"), cdp.js("(document.getElementById('joinlink') || {}).textContent"))
        need_tap = cdp.js("!document.getElementById('tvTap').hidden")
        if need_tap:
            real_click("#tvTap", touch=False)
        check("watch link: sound plays (after a tap where the browser needs one)", until("!document.querySelector('#watchpage video').muted", 3000), need_tap)
        check("watch link: the Stats line is off at first, Stats shows what arrives (resolution, fps, bitrate)",
              cdp.js("document.getElementById('tvStats').hidden") is True and real_click("#tvStatsBtn") and
              until("/\\d+×\\d+ · \\d+ fps · [\\d.]+ Mbit\\/s/.test(document.getElementById('tvStats').textContent)", 4000),
              cdp.js("document.getElementById('tvStats').textContent"))
        check("watch link: the Stats switch is not remembered (it is off again on the next visit)", cdp.js("!('stats' in JSON.parse(localStorage.getItem('dd2ss.watch') || '{}'))"))
        T = "document.getElementById('tvStats').textContent"
        check("watch link: Stats shows decoder, dropped frames, packet loss, jitter, round trip, delay and the browser family",
              until("/Decoder: .*frames dropped: \\d+/.test(%s) && /Packet loss: .* jitter: .* round trip: /.test(%s) && /Browser: (chrome|edge|firefox|safari|other)/.test(%s)" % (T, T, T), 6000),
              cdp.js(T))
        check("watch link: Stats says 'updated N s ago' and does not refresh every 2 s (every 10 s)",
              until("/updated \\d+ s ago/.test(%s)" % T, 3000) and
              (time.sleep(4.2) or cdp.js("(m => m ? +m[1] : -1)(/updated (\\d+) s ago/.exec(%s))" % T) >= 3), cdp.js(T))
        check("watch link: the readout does refresh about every 10 s (the age starts again)",
              until("(m => m && +m[1] <= 2)(/updated (\\d+) s ago/.exec(%s))" % T, 12000), cdp.js(T))
        cdp.js("window.__clip = null; Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: t => { window.__clip = t; return Promise.resolve(); } } }); 1")
        cdp.js("document.getElementById('tvStatsCopy').click()")
        check("watch link: Copy puts the readout on the clipboard as plain text, with no address or key",
              until("typeof window.__clip === 'string' && window.__clip.includes('Packet loss:')", 3000)
              and not re.search(r"https?://|\d+\.\d+\.\d+\.\d+|" + re.escape(key) + "|" + re.escape(share_key), cdp.js("window.__clip"))
              and until("document.getElementById('tvStatsCopy').textContent === 'Copied'", 2000), cdp.js("window.__clip"))
        cdp.js("window.__clip = null; Object.defineProperty(navigator, 'clipboard', { configurable: true, value: undefined }); document.execCommand = c => { if (c === 'copy') window.__clip = document.activeElement.value; return true; }; document.getElementById('tvStatsCopy').click(); 1")
        check("watch link: Copy also works on a plain http page (no clipboard API)", until("typeof window.__clip === 'string' && window.__clip.includes('Decoder:')", 3000), cdp.js("window.__clip"))
        cdp.call("Runtime.evaluate", expression="document.getElementById('tvFull').click()", userGesture=True)
        if not until("document.fullscreenElement === document.getElementById('tvbox')", 3000):
            cdp.js(FS_STUB)
            cdp.js("document.getElementById('tvFull').click(); 1")
        FB = "document.getElementById('tvFull')"
        in_fs = until("%s.textContent === 'Exit full screen' && %s.getAttribute('aria-label') === 'Exit full screen'" % (FB, FB), 3000)
        cdp.js("document.exitFullscreen(); 1")              # as Esc does: the browser leaves full screen by itself
        out_fs = until("%s.textContent === 'Full screen' && %s.getAttribute('aria-label') === 'Full screen'" % (FB, FB), 3000)
        check("watch link: in full screen the button says 'Exit full screen' (and its label); after Esc it says 'Full screen' again", in_fs and out_fs, [in_fs, out_fs, cdp.js(FB + ".textContent")])
        check("watch link on a wide screen: the picture is wider than the old 560 px column",
              cdp.js("document.querySelector('#watchpage video').clientWidth > 600"), cdp.js("document.querySelector('#watchpage video').clientWidth"))

        check("fit: the watch page on a 1280×800 laptop shows a 960-wide picture, so Normal sends 540p, not 720p",
              host_js(host, "[...window.shareDebug.peers.values()].some(p => p.view && p.target === 540)", 6000)
              and until("document.querySelector('#watchpage video').videoHeight === 540", 10000),
              [host.js("JSON.stringify([...window.shareDebug.peers.values()].map(p => [p.view, p.target]))"), cdp.js("document.querySelector('#watchpage video').videoHeight")])

        hide = "Object.defineProperty(document, 'visibilityState', { get: () => %s, configurable: true }); document.dispatchEvent(new Event('visibilitychange')); true"
        cdp.js(hide % "'hidden'")
        check("hidden tab: the host pauses this watcher's video (the encoding is switched off) and says so",
              host_js(host, "[...window.shareDebug.peers.values()].some(p => p.paused && p.pc.getSenders().some(s => s.track && s.track.kind === 'video' && s.getParameters().encodings[0].active === false))", 5000)
              and host_js(host, "document.getElementById('watchers').textContent.includes('Picture paused')", 4000),
              host.js("document.getElementById('watchers').textContent"))
        cdp.js(hide % "'visible'")
        check("visible again: the video is switched back on",
              host_js(host, "[...window.shareDebug.peers.values()].every(p => !p.paused && p.pc.getSenders().some(s => s.track && s.track.kind === 'video' && s.getParameters().encodings[0].active !== false))", 5000))

        # ---------- Sharp: steps down instead of holding 1080p at 15 fps; the game-log lines; the watcher's own report ----------
        host.call("Runtime.evaluate", expression="(s => { s.value = 'sharp'; s.dispatchEvent(new Event('change')); })(document.getElementById('quality'))", userGesture=True)
        check("Sharp (1080p): when short, the picture steps down and the frame rate is kept (maintain-framerate); 4K below keeps the resolution",
              host_js(host, "[...window.shareDebug.peers.values()].length > 0 && [...window.shareDebug.peers.values()].every(p => p.pc.getSenders().some(s => s.track && s.track.kind === 'video' && s.getParameters().degradationPreference === 'maintain-framerate'))", 6000),
              host.js("[...window.shareDebug.peers.values()].map(p => p.pc.getSenders().map(s => s.track && s.getParameters().degradationPreference))"))
        host.js("[...window.shareDebug.peers.values()].forEach(p => { p.lastReason = 'cpu'; p.snapAt = 0; }); 1")   # the next sample sees the limit change
        end = time.time() + 22
        while time.time() < end and not (any(x["k"] == "change" for x in log()["share"]["slog"]) and any(x["k"] == "watch" for x in log()["share"]["slog"])):
            time.sleep(0.5)
        slog = log()["share"]["slog"]
        env = [x for x in slog if x["k"] == "env"]
        check("game log: one start line says the browser, cores, the capture size and the hardware-encoder probe at 4K and 1080p",
              bool(env) and all(f in env[-1]["line"] for f in ("browser=", "cores=", "capture=", "hwenc4k30=", "hwenc1080p60=", "gpu=")), env[-1:] )
        wl = [x for x in slog if x["k"] == "watch"]
        check("game log: a compact line per watcher: sent size, fps, encoder fps, capture fps, rate, limit reason, encoder, loss, and the watcher's own report",
              bool(wl) and all(f in wl[-1]["line"] for f in ("sent=", "fps=", "enc=", "src=", "kbps=", "aob_kbps=", "qlr=", "impl=", "hwenc=", "rtt_ms=", "loss_pct=", "| watcher: fps=", "ua=")), wl[-1:])
        check("game log: the watcher's page reports its decoder and browser (ua= chrome/edge/firefox, codec h264)",
              bool(wl) and re.search(r"watcher: fps=\d+ dropped=\d+ codec=h264 decoder=[a-z?]+.* ua=(chrome|edge|firefox) mobile=0", wl[-1]["line"]) is not None, wl[-1:])
        check("game log: at most about one compact line per watcher per 10 s (no spam)", len(wl) <= 4, len(wl))
        ch = [x for x in log()["share"]["slog"] if x["k"] == "change"]
        check("game log: a full snapshot when the limit changes (reason, durations, counters, capture)",
              bool(ch) and all(f in ch[-1]["line"] for f in ("limit cpu->none", "qld_s=", "qlrc=", "nack=", "pli=", "keyframes=", "capture=", "buf+dec_ms=")), ch[-1:])
        check("game log: no address or key in any line", not any(re.search(r"\d+\.\d+\.\d+\.\d+|" + re.escape(share_key), x["line"]) for x in log()["share"]["slog"]))
        soft = host.js("[...window.shareDebug.peers.values()].some(p => p.st && p.st.hw === false && p.st.h >= 1080)")
        check("software encoder at 1080p: the share page and F8 say so in plain words (skipped where the browser does not say)",
              (not soft) or (host_js(host, "document.getElementById('warn').textContent.includes('This PC is encoding in software; sharing may be choppy. Lower the quality or close other programs.')", 6000)
                             and any("encoding in software" in (x.get("warn") or "") for x in log()["share"]["stats"])),
              [soft, host.js("document.getElementById('warn').textContent")])

        # ---------- 4K and Auto (the test picture follows the quality: 3840×2160), on a 4K screen ----------
        cdp.call("Emulation.setDeviceMetricsOverride", width=1920, height=1080, deviceScaleFactor=2, mobile=False)
        check("share page: seven qualities: Light, Normal, Sharp, 1080p 60, 4K, 4K 60, Auto",
              host.js("[...document.querySelectorAll('#quality option')].map(o => o.value).join()") == "light,normal,sharp,sharp60,uhd,uhd60,auto")
        host_js(host, "window.shareDebug.hw.known === true", 5000)
        host.call("Runtime.evaluate", expression="(s => { s.value = 'uhd'; s.dispatchEvent(new Event('change')); })(document.getElementById('quality'))", userGesture=True)
        check("4K: the test picture is 3840×2160, the track marked 'motion', the resolution kept when short",
              host_js(host, "(v => v && v.getSettings().width === 3840 && v.contentHint === 'motion')(window.shareDebug.stream.getVideoTracks()[0])", 6000) and
              host_js(host, "[...window.shareDebug.peers.values()].every(p => p.pc.getSenders().some(s => s.track && s.track.kind === 'video' && s.getParameters().degradationPreference === 'maintain-resolution'))", 3000),
              host.js("(v => v.getSettings().width + ' ' + v.contentHint)(window.shareDebug.stream.getVideoTracks()[0])"))
        ok = until("document.querySelector('#watchpage video').videoWidth === 3840", 30000)
        check("4K: the watch page receives 3840×2160", ok, [cdp.js("document.querySelector('#watchpage video').videoWidth"), cdp.js("document.getElementById('tvStats').textContent")])
        time.sleep(4)
        check("4K: the share page shows the watcher's real resolution, fps, bitrate and what limits it",
              host_js(host, "/3840×2160 · \\d+ fps · [\\d.]+ Mbit\\/s.*(nothing holds it back|limited)/.test(document.getElementById('watchers').textContent)", 6000),
              host.js("document.getElementById('watchers').textContent"))
        check("4K: the upload line counts one 4K copy per guest", "1 guest (1 × 16.0" in host.js("document.getElementById('upload').textContent")
              or "1 guest (1 × 10.0" in host.js("document.getElementById('upload').textContent") or "1 guest (1 × 8.0" in host.js("document.getElementById('upload').textContent"),
              host.js("document.getElementById('upload').textContent"))
        check("4K: the watch page's Stats line counts the bitrate that arrives (above 0)",
              until("(m => m && +m[1] > 0)(/([\\d.]+) Mbit\\/s/.exec(document.getElementById('tvStats').textContent))", 5000),
              [cdp.js("document.getElementById('tvStats').textContent") for _ in range(3) if time.sleep(1.2) is None])
        log4k = [host.js("document.getElementById('watchers').textContent"), cdp.js("document.getElementById('tvStats').textContent"), host.js("document.getElementById('warn').textContent")]
        print("    4K measured (mock, headless): %s" % log4k)
        host.call("Runtime.evaluate", expression="(s => { s.value = 'auto'; s.dispatchEvent(new Event('change')); })(document.getElementById('quality'))", userGesture=True)
        check("Auto: starts no higher than 1080p (3840×2160 source sent at 1920×1080)",
              until("document.querySelector('#watchpage video').videoWidth === 1920", 20000) and
              host_js(host, "[...window.shareDebug.peers.values()].every(p => p.level === 1080 || p.level === 1440 || p.level === 2160)", 2000),
              cdp.js("document.querySelector('#watchpage video').videoWidth"))
        host.call("Runtime.evaluate", expression="(s => { s.value = 'normal'; s.dispatchEvent(new Event('change')); })(document.getElementById('quality'))", userGesture=True)
        check("back to Normal: 1280×720, the track marked 'motion'",
              until("document.querySelector('#watchpage video').videoWidth === 1280", 20000) and
              host_js(host, "window.shareDebug.stream.getVideoTracks()[0].contentHint === 'motion'", 3000))
        cdp.js("document.getElementById('tvStatsBtn').click()")
        t.viewport(1280, 800, False)
        CTL = "document.querySelector('#watchpage .ctl')"
        cdp.js("document.getElementById('tvbox').dispatchEvent(new PointerEvent('pointermove', { bubbles: true, pointerType: 'mouse' })); 1")
        check("watch link: Stats off, the box is the picture alone: the buttons lie over its bottom edge, the volume is a short slider",
              cdp.js("(() => { const b = document.getElementById('tvbox').getBoundingClientRect(), p = document.querySelector('#watchpage .pic').getBoundingClientRect(), c = %s.getBoundingClientRect(), v = document.getElementById('tvVol').getBoundingClientRect();"
                     " return document.getElementById('tvStats').hidden && Math.abs(b.height - p.height) <= 5 && c.bottom <= p.bottom + 1 && c.top > p.top + p.height / 2 && v.width <= 130 && v.width >= 60"
                     " && !document.getElementById('tvbox').classList.contains('idle'); })()" % CTL) and until("getComputedStyle(%s).opacity === '1'" % CTL, 2000),
              cdp.js("JSON.stringify([document.getElementById('tvbox').getBoundingClientRect().height, document.querySelector('#watchpage .pic').getBoundingClientRect().height, document.getElementById('tvVol').getBoundingClientRect().width, document.getElementById('tvbox').className])"))
        shots.append(shot("share-watch-page-buttons.png"))
        check("watch link: the buttons fade out 3 s after the last mouse move and come back with the next one",
              until("document.getElementById('tvbox').classList.contains('idle') && getComputedStyle(%s).opacity === '0' && getComputedStyle(%s).pointerEvents === 'none'" % (CTL, CTL), 8000)
              and cdp.js("document.getElementById('tvbox').dispatchEvent(new PointerEvent('pointermove', { bubbles: true, pointerType: 'mouse' })); !document.getElementById('tvbox').classList.contains('idle')")
              and until("getComputedStyle(%s).opacity === '1'" % CTL, 10000),   # headless Edge may draw only one frame a second here, and the fade needs a few
              cdp.js("(v => JSON.stringify([document.getElementById('tvbox').className, getComputedStyle(%s).opacity, v.paused, v.readyState, !!v.srcObject]))(document.querySelector('#watchpage video'))" % CTL))
        check("watch link: the buttons stay while the mouse rests on them",
              cdp.js("%s.dispatchEvent(new PointerEvent('pointerenter', { pointerType: 'mouse' })); 1" % CTL) == 1 and (time.sleep(4.2) or cdp.js("!document.getElementById('tvbox').classList.contains('idle')"))
              and cdp.js("%s.dispatchEvent(new PointerEvent('pointerleave', { pointerType: 'mouse' })); 1" % CTL) == 1
              and until("document.getElementById('tvbox').classList.contains('idle')", 8000), cdp.js("document.getElementById('tvbox').className"))
        shots.append(shot("share-watch-page.png"))
        t.viewport(360, 640, True)
        check("watch link on a phone: fits the screen", not cdp.js("__t.metrics()")["scroll"], cdp.js("__t.metrics()"))
        shots.append(shot("share-watch-page-phone.png"))
        host.js("document.getElementById('stopBtn').click()")
        check("watch link: the host stops, the page says so and keeps waiting", until("document.body.innerText.includes('The host stopped sharing.')", 4000))
        host.js("document.getElementById('testBtn').click()")
        check("watch link: the host shares again, the picture comes back", until("document.querySelector('#watchpage video').readyState >= 2 && document.querySelector('#watchpage video').videoWidth >= 640", 15000))
        # ---------- two phones: B starting to watch must not knock A out of full screen (2026-12-11) ----------
        # A (this tab, the watch link) puts the picture in full screen; a watcher stand-in notes if the picture's box ever
        # leaves the page (that ends full screen and pauses the video) or the video pauses. Then B joins as a player
        # in a second tab and taps Watch: the hub tells every phone the new watcher count.
        cdp.js("window.__fsLog = []; (b => { new MutationObserver(rs => { for (const r of rs) for (const n of r.removedNodes) if (n === b || (n.contains && n.contains(b))) __fsLog.push('box left the page'); }).observe(document.body, { childList: true, subtree: true });"
               " document.querySelector('#watchpage video').addEventListener('pause', () => __fsLog.push('video paused'));"
               " document.addEventListener('fullscreenchange', () => __fsLog.push('fullscreen ' + (document.fullscreenElement ? document.fullscreenElement.id || document.fullscreenElement.tagName : 'off'))); })(document.getElementById('tvbox')); 1")
        cdp.call("Runtime.evaluate", expression="document.getElementById('tvFull').click()", userGesture=True)
        real_fs = until("document.fullscreenElement === document.getElementById('tvbox')", 3000)
        if not real_fs:
            cdp.js(FS_STUB)
            cdp.js("__fsLog.length = 0; document.getElementById('tvFull').click(); 1")
        watchers_before = log()["watching"]
        tid_b, b = new_tab(t.base + "/#k=" + key)
        try:
            host_js(b, "!!document.getElementById('name') || !document.getElementById('tvBtn').hidden", 8000)   # a saved player rejoins by itself
            b.js("if (document.getElementById('name')) { document.getElementById('name').value = 'Bo'; document.getElementById('join').click(); } 1")
            b_seated = host_js(b, "!document.getElementById('tvBtn').hidden", 10000)
            b.call("Runtime.evaluate", expression="document.getElementById('tvBtn').click()", userGesture=True)
            b_watching = host_js(b, "document.querySelector('#tv video').readyState >= 2", 15000)
            end = time.time() + 6
            while time.time() < end and log()["watching"] <= watchers_before:
                time.sleep(0.2)
            time.sleep(1.5)
            fs_log = cdp.js("__fsLog")
            fs_log = [x for x in fs_log if x != "fullscreen tvbox"]                    # the stand-in's own entry
            check("two phones%s: B taps Watch while A watches in full screen -> A stays in full screen, its picture never leaves the page or pauses" % ("" if real_fs else " (full-screen stand-in)"),
                  b_seated and b_watching and log()["watching"] > watchers_before and not fs_log
                  and cdp.js("document.fullscreenElement === document.getElementById('tvbox')"),
                  [real_fs, b_seated, b_watching, watchers_before, log()["watching"], fs_log,
                   b.js("(document.querySelector('[data-screen]') || {}).getAttribute && document.getElementById('screen').getAttribute('data-screen') + ' | ' + document.body.innerText.slice(0, 160)")])
            b.call("Runtime.evaluate", expression="document.getElementById('tvStop').click()", userGesture=True)
            time.sleep(0.8)
            check("two phones: B stops watching -> A still in full screen and playing",
                  not [x for x in cdp.js("__fsLog") if x != "fullscreen tvbox"] and cdp.js("document.fullscreenElement === document.getElementById('tvbox')")
                  and cdp.js("!document.querySelector('#watchpage video').paused"), cdp.js("__fsLog"))
            # ---------- a dropped line ends neither the picture nor its full screen (play test 2026-12-23) ----------
            cdp.js("window.__pics = [document.querySelector('#watchpage video').srcObject]; __fsLog.length = 0; 1")
            resumed = ctl()["resumed"]
            ctl(drop=2)
            until("__t.text().includes('Connection lost') || !document.getElementById('watchpage')", 3000)
            lost_words = cdp.js("(document.getElementById('watchhead') || {}).textContent")
            back = until("(document.getElementById('watchhead') || {textContent: ''}).textContent.startsWith('Watching as')", 10000)
            time.sleep(1.5)
            check("a dropped line: the watcher stays in full screen on the same running picture, and the host keeps sending it",
                  back and ctl()["resumed"] == resumed + 1 and not [x for x in cdp.js("__fsLog") if x != "fullscreen tvbox"]
                  and cdp.js("document.fullscreenElement === document.getElementById('tvbox') && document.querySelector('#watchpage video').srcObject === __pics[0] && !document.querySelector('#watchpage video').paused"),
                  [lost_words, back, resumed, ctl()["resumed"], cdp.js("__fsLog"), cdp.js("__t.scr()")])
            t0 = cdp.js("document.querySelector('#watchpage video').currentTime")
            time.sleep(8)                                        # past the time the mock keeps a lost watch
            check("a dropped line: the picture still runs after the host's waiting time is over", cdp.js("document.querySelector('#watchpage video').currentTime") > t0 + 4
                  and cdp.js("document.querySelector('#watchpage video').srcObject === __pics[0]"), t0)
        finally:
            close_tab(tid_b)
        try:
            cdp.js("document.fullscreenElement && document.exitFullscreen(); 1")
        except Exception:
            pass
        time.sleep(0.5)
        check("watch link: no Content-Security-Policy violations", cdp.js("sessionStorage.getItem('test.csp') || ''") == "")
        errors = [l for l in cdp.js("__t.log()") if "error" in l.lower()]
        check("screen share: no script errors in the page's debug log", not errors, errors)
    finally:
        try:
            host.js("window.onbeforeunload = null")
        except Exception:
            pass
        close_tab(tid)
        cdp.js("sessionStorage.removeItem('dd2ss.w')")
    return shots
