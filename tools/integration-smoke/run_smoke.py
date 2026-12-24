#!/usr/bin/env python3
"""Integration smoke test: the REAL controller page against the REAL server (MiniServer + CoopHub + rules Session),
outside the game. The game itself is replaced by the scripted fight and party of `WebHostHarness --serve-v3`.

    python3 tools/integration-smoke/run_smoke.py [--shots DIR] [--no-build] [--only plain|gate|decisions|camp]

The runs: a whole game with a host who accepts (plain), the way in with nobody accepting and a new link (gate), group
decisions (the harness's scripted road: fork, encounter, the Inn, setting out, retreat) and the camp screens.
Exit code 0 = every check passed.

The harness is a Windows program (Windows dotnet.exe), so its server listens on the Windows side. When this script
is started from WSL it therefore re-starts itself with the Windows python.exe, which can reach 127.0.0.1 there and
drives Edge or Chrome. Standard library only.
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import argparse, json, os, shutil, subprocess, sys, tempfile, threading, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
WIN_PYTHONS = ["python.exe", "/mnt/c/Python313/python.exe", "/mnt/c/Python312/python.exe", "/mnt/c/Python311/python.exe", "py.exe"]


def hop_to_windows():
    """From WSL: run this same file with the Windows python. Returns its exit code, or None if there is no Windows python."""
    for name in WIN_PYTHONS:
        exe = shutil.which(name) or (name if os.path.exists(name) else None)
        if not exe:
            continue
        script = subprocess.run(["wslpath", "-w", os.path.abspath(__file__)], capture_output=True, text=True).stdout.strip()
        print("(started from WSL: continuing with %s so the browser can reach the Windows-side server)" % exe, flush=True)
        return subprocess.call([exe, script] + sys.argv[1:])
    return None


if sys.platform != "win32" and any(n.startswith("WSLInterop") for n in (os.listdir("/proc/sys/fs/binfmt_misc") if os.path.isdir("/proc/sys/fs/binfmt_misc") else [])) and "--stay" not in sys.argv:
    code = hop_to_windows()
    if code is not None:
        sys.exit(code)
    print("no Windows python found; trying from here (works only if WSL shares localhost with Windows)")

sys.path.insert(0, os.path.join(ROOT, "tools", "controller-mock"))
import check_page as cp          # the browser driver, page helpers and PASS/FAIL bookkeeping of the mock checks

check = cp.check
CSP = cp.CSP
DOTNET = shutil.which("dotnet") or shutil.which("dotnet.exe") or r"C:\Program Files\dotnet\dotnet.exe"
if not os.path.exists(DOTNET) and os.path.exists("/mnt/c/Program Files/dotnet/dotnet.exe"):
    DOTNET = "/mnt/c/Program Files/dotnet/dotnet.exe"
PROJECT = os.path.join(ROOT, "tools", "webhost-harness", "WebHostHarness.csproj")
DLL = os.path.join(ROOT, "tools", "webhost-harness", "bin", "Debug", "net7.0", "WebHostHarness.dll")


# Lets a check keep the page's outgoing frames back for a moment (window.__holdFrames = true) and let them go in
# their original order later (__releaseFrames()): how a tap that crosses a decision being settled is made on purpose.
HOLD_FRAMES = r"""
(() => {
  const send = WebSocket.prototype.send, held = [];
  window.__holdFrames = false;
  WebSocket.prototype.send = function (data) { if (window.__holdFrames) held.push([this, data]); else send.call(this, data); };
  window.__releaseFrames = () => { window.__holdFrames = false; const n = held.length; for (const [ws, data] of held.splice(0)) { try { send.call(ws, data); } catch (e) {} } return n; };
})();
"""


class Harness:
    """WebHostHarness --serve-v3 as a child process: its printed lines, and a way to type commands to it."""

    def __init__(self, port, extra=(), accept=True):
        args = [DOTNET, DLL, "--serve-v3", "--port", str(port), "--legacy-off", "--fight-after", "0", "--verbose"] + (["--auto-accept"] if accept else []) + list(extra)
        self.proc = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace")
        self.lines, self.lock = [], threading.Lock()
        threading.Thread(target=self._read, daemon=True).start()

    def _read(self):
        for line in self.proc.stdout:
            with self.lock:
                self.lines.append(line.rstrip("\r\n"))

    def all(self, containing=""):
        with self.lock:
            return [l for l in self.lines if containing in l]

    def wait_line(self, start, seconds=30):
        end = time.time() + seconds
        while time.time() < end:
            hit = [l for l in self.all() if l.startswith(start)]
            if hit:
                return hit[0]
            if self.proc.poll() is not None:
                break
            time.sleep(0.05)
        return None

    def say(self, command):
        self.proc.stdin.write(command + "\n")
        self.proc.stdin.flush()

    def stop(self):
        try:
            self.say("quit")
            self.proc.wait(timeout=3)
        except Exception:
            self.proc.kill()


class Browser:
    """One headless browser with its own throwaway profile = one device."""

    def __init__(self, exe):
        self.port = cp.free_port()
        self.proc = subprocess.Popen([exe, "--headless=new", "--disable-gpu", "--no-first-run", "--no-sandbox", "--hide-scrollbars",
                                      "--disable-background-timer-throttling", "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding",
                                      "--remote-debugging-port=%d" % self.port, "--user-data-dir=" + throwaway.profile("dd2ss-smoke-"), "about:blank"],
                                     stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        target = None
        for _ in range(150):
            try:
                tabs = json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % self.port, timeout=2).read())
                target = next(t for t in tabs if t.get("type") == "page")
                break
            except Exception:
                time.sleep(0.2)
        if not target:
            raise RuntimeError("browser did not start")
        self.cdp = cp.Cdp(target["webSocketDebuggerUrl"])
        self.cdp.call("Page.enable")
        self.cdp.call("Runtime.enable")
        self.cdp.call("Page.addScriptToEvaluateOnNewDocument", source=cp.EARLY)
        self.cdp.call("Page.addScriptToEvaluateOnNewDocument", source=HOLD_FRAMES)
        try:
            self.cdp.call("Emulation.setFocusEmulationEnabled", enabled=True)
        except Exception:
            pass
        self.cdp.call("Emulation.setDeviceMetricsOverride", width=360, height=640, deviceScaleFactor=2, mobile=True)
        self.cdp.call("Emulation.setTouchEmulationEnabled", enabled=True)

    def js(self, expr):
        return self.cdp.js(expr)

    def go(self, url, wait=1.0):
        self.cdp.call("Page.navigate", url=url)
        time.sleep(wait)
        self.cdp.js(cp.HELPERS)

    def reload(self):
        self.cdp.call("Page.reload")
        time.sleep(1.0)
        self.cdp.js(cp.HELPERS)

    def until(self, expr, ms=5000):
        return self.cdp.js("__t.until(() => (%s), %d)" % (expr, ms))

    def shot(self, path):
        import base64
        with open(path, "wb") as f:
            f.write(base64.b64decode(self.cdp.call("Page.captureScreenshot", format="png")["data"]))
        return path

    def metrics(self, label):
        m = self.js("__t.metrics()")
        check(label + ": no horizontal scrolling at 360x640, every button at least 44 px tall (%d buttons)" % m["buttons"],
              not m["scroll"] and not m["wide"] and not m["small"] and m["buttons"] > 0, m)

    def close(self):
        self.proc.terminate()


def run(tag, exe, shots):
    print("\n===== real page + real server, a host who accepts =====", flush=True)
    before = len(cp.results)
    T = "[%s] " % tag
    port = cp.free_port()
    h = Harness(port)
    a = b = c = None
    try:
        join = h.wait_line("JOIN ")
        ready = h.wait_line("READY", 20)
        if not check(T + "harness started and printed its JOIN line", bool(join and ready), h.all()[-5:]):
            return
        link = join[5:].strip()
        base = "http://127.0.0.1:%d" % port
        key = link.split("#k=")[-1]
        check(T + "exactly one JOIN line, link is <base>/#k=<43 characters>",
              len(h.all("JOIN ")) == 1 and link == base + "/#k=" + key and len(key) == 43, link[:40])
        with urllib.request.urlopen(base + "/", timeout=5) as r:
            body = r.read()
            check(T + "real server sends the page with the agreed Content-Security-Policy header", r.headers.get("Content-Security-Policy") == CSP,
                  r.headers.get("Content-Security-Policy"))
        with open(os.path.join(ROOT, "src", "Plugin", "Web", "page", "index.html"), "rb") as f:
            check(T + "the page served is the current src/Plugin/Web/page/index.html (harness build is fresh)", f.read() == body, "%d bytes served" % len(body))

        # ---------- joining ----------
        a = Browser(exe)
        a.go(link)
        check(T + "page loads, asks for a name, fragment removed, key stored",
              a.js("__t.scr()") == "name" and a.js("location.href") == base + "/" and a.js("localStorage.getItem('dd2ss.k')") == key, [a.js("__t.scr()"), a.js("location.href")])
        a.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        seen_pending = a.until("__t.scr() === 'pending' && __t.text().includes(\"Waiting for the host to let Quinn in…\")", 6000)
        check(T + "pending: 'Waiting for the host to let ... in'", seen_pending, a.js("__t.text()"))
        check(T + "auto-accept -> seated -> lobby", a.until("__t.scr() === 'lobby'", 8000), a.js("__t.scr()"))
        check(T + "lobby: seat 2, my two heroes with hp and stress from the real view",
              a.until("__t.q('.card').length === 2", 5000) and all(x in a.js("__t.text()") for x in ("seat 2", "Vann", "Odile", "HP 35/35", "HP 22/28", "Stress 3")),
              a.js("__t.text()"))
        check(T + "lobby lists the host seat", "Seat 1 · Host" in a.js("__t.text()"), a.js("__t.text()"))
        check(T + "footer: live, seat and name, 'Private link'",
              a.until("document.getElementById('conn').textContent.startsWith('Live')", 8000) and "Seat 2 · Quinn" in a.js("(w => w.title + ' · ' + w.textContent)(document.getElementById('who'))")
              and a.js("document.getElementById('lockText').textContent").startswith("Private link"), a.js("document.getElementById('conn').textContent"))
        a.metrics(T + "lobby")

        # ---------- heroes tab: sheets from the real hub ----------
        a.js("__t.one('#tab-heroes').click()")
        check(T + "Heroes tab: four heroes, mine first", a.until("__t.scr() === 'heroes'")
              and a.js("__t.q('#hsel .hpick .nm').map(n => n.textContent)") == ["Vann", "Odile", "Garrick", "Sister Maud"], a.js("__t.q('#hsel .hpick .nm').map(n => n.textContent)"))
        hd = a.js("document.getElementById('herohead').innerText").lower()
        check(T + "sheet from the real view: class, path, skills count, mastered, locked, equipment, quirks, stats",
              "highwayman · sharpshot" in hd and "your hero" in hd and a.js("__t.eq()") == "4 / 5 equipped"
              and "★" in a.js("__t.tile('hwm_wicked_slice').innerText") and a.js("__t.tile('hwm_double_tap').disabled")
              and "Lucky Coin" in a.js("__t.slot('trinket0').innerText") and "Empty" in a.js("__t.slot('trinket1').innerText")
              and "Hard Noggin" in a.js("__t.one('#quirks').innerText") and "Speed" in a.js("__t.one('#stats').innerText"), hd)
        check(T + "no icons from this server: placeholders keep the layout (no <img> anywhere)", a.js("__t.q('img').length") == 0 and a.js("__t.q('#tiles .ic.sk').length") == 7)
        a.metrics(T + "Heroes tab")
        a.shot(os.path.join(shots, "smoke-%s-heroes.png" % tag))

        a.js("(() => { const b = __t.tile('hwm_grapeshot'); b.click(); b.click(); })()")
        check(T + "equip a skill: real manage round trip -> 5 / 5", a.until("__t.eq() === '5 / 5 equipped' && __t.on('hwm_grapeshot')", 6000), a.js("__t.eq()"))
        time.sleep(0.5)
        done = [l for l in h.all("change (") if "hwm_grapeshot" in l]
        check(T + "double tap reached the game exactly once", len(done) == 1 and "done" in done[0], done)
        check(T + "the hub's notice shows on the tab", a.until("(__t.one('#notices') || {innerText: ''}).innerText.includes(\"Quinn switched Vann's skills: +Grapeshot Blast\")", 4000),
              a.js("(__t.one('#notices') || {innerText: ''}).innerText"))
        check(T + "no message banner after a successful change", a.js("!__t.one('#mbanner')"), a.js("(__t.one('#mbanner') || {innerText: ''}).innerText"))
        a.js("__t.tile('hwm_tracking_shot').click()")
        check(T + "slots full -> 'pick a skill to replace'", a.js("!!__t.one('#swap')"))
        a.js("__t.tile('hwm_take_aim').click()")
        check(T + "swap: unequip then equip through the real core", a.until("__t.on('hwm_tracking_shot') && !__t.on('hwm_take_aim') && __t.eq() === '5 / 5 equipped'", 8000), a.js("__t.eq()"))
        time.sleep(0.4)
        swaps = [l.split("change (")[1].split(")")[0] for l in h.all("change (") if "hwm_take_aim" in l or "hwm_tracking_shot" in l]
        check(T + "swap reached the game as two changes, in order", len(swaps) == 2 and swaps[0].startswith("UnequipSkill") and swaps[1].startswith("EquipSkill"), swaps)
        a.js("__t.tile('hwm_wicked_slice').parentNode.querySelector('.info').click()")
        check(T + "skill description from the real sheet opens", "Melee. Hits enemy ranks 1-2." in (a.js("__t.sheet()") or ""), a.js("__t.sheet()"))
        a.js("__t.one('#sheetClose').click()")
        a.js("__t.one('.hpick[data-hero=\"103\"]').click()")
        check(T + "the host's hero is read-only, except that an empty slot can be filled from the shared bag", a.js("__t.one('#ownerlabel').textContent") == "Host's hero" and a.js("__t.q('#screen [data-act]').every(b => b.getAttribute('data-act') === 'slot')"))
        a.js("__t.one('.hpick[data-hero=\"101\"]').click()")

        # ---------- bag ----------
        a.js("__t.one('#tab-bag').click()")
        a.until("__t.scr() === 'bag'")
        check(T + "Bag tab from the real view: currencies, slot count, items",
              all(x in a.js("__t.one('#cur').innerText") for x in ("34", "Relics", "120", "Baubles")) and a.js("__t.one('#bagcount').textContent") == "6 / 12 slots"
              and a.js("__t.q('#items [data-item]').map(b => b.getAttribute('data-item'))") == ["trinket_sharpening_stone", "trinket_rosary", "combat_laudanum", "inn_whiskey", "lute", "crate"],
              a.js("__t.one('#items').innerText"))
        a.metrics(T + "Bag tab")
        a.js("__t.one('[data-bagsort=combat]').click()")
        check(T + "the bag can be filtered", a.until("__t.q('#items [data-item]').length === 1 && !!__t.one('[data-item=\"combat_laudanum\"]')", 3000), a.js("__t.one('#items').innerText"))
        a.shot(os.path.join(shots, "smoke-%s-bagfilter.png" % tag))
        a.js("__t.one('[data-bagsort=\"\"]').click()")
        a.js("__t.one('[data-item=\"lute\"]').click()")
        check(T + "away from the Inn an Inn item in the bag only says where it is used (no button)", "Used at the Inn." in (a.js("__t.sheet()") or "") and not a.js("!!__t.one('#toroom')"), a.js("__t.sheet()"))
        a.js("__t.one('#sheetClose').click()")
        a.js("__t.one('[data-item=\"trinket_rosary\"]').click()")
        check(T + "item only the host's hero can use: offered there, with whose hero it is", a.js("__t.q('#equipon [data-on]').map(b => +b.getAttribute('data-on'))") == [104] and "Host" in (a.js("__t.sheet()") or ""), a.js("__t.sheet()"))
        a.js("__t.one('#sheetClose').click()")
        a.js("__t.one('[data-item=\"trinket_sharpening_stone\"]').click()")
        check(T + "trinket: offered on every hero, mine first; a full one says who has to make room", a.js("__t.q('#equipon [data-on]').map(b => +b.getAttribute('data-on'))") == [101, 102, 103, 104], a.js("__t.sheet()"))
        a.js("__t.one('[data-on=\"101\"]').click()")
        check(T + "equip a trinket from the bag onto my hero (real round trip)",
              a.until("__t.sheet() === null && !__t.one('[data-item=\"trinket_sharpening_stone\"]') && __t.one('#bagcount').textContent === '5 / 12 slots'", 8000),
              a.js("__t.one('#items').innerText"))
        a.js("__t.one('#tab-heroes').click()")
        check(T + "... and it shows in the hero's slot", a.until("__t.scr() === 'heroes' && __t.slot('trinket1').innerText.includes('Sharpening Stone')", 4000))
        a.js("__t.slot('trinket1').click()")
        a.js("__t.one('#ret').click()")
        check(T + "return it to the bag (real round trip)", a.until("__t.sheet() === null && __t.slot('trinket1').innerText.includes('Empty')", 8000), a.js("__t.slot('trinket1').innerText"))
        moves = [l.split("change (")[1] for l in h.all("change (") if "Item" in l]
        check(T + "the game saw one equip and one unequip, both done", len(moves) == 2 and moves[0].startswith("EquipItem hero 101 0:trinket_sharpening_stone slot 1) done")
              and moves[1].startswith("UnequipItem hero 101 trinket slot 1) done"), moves)
        a.js("__t.one('#tab-bag').click()")
        a.until("__t.scr() === 'bag'")
        a.js("__t.one('[data-item=\"combat_laudanum\"]').click()")
        a.js("__t.one('[data-on=\"102\"]').click()")
        reps = a.js("__t.q('#sheet [data-act=\"replace\"]').map(b => b.innerText)")
        check(T + "combat item on a hero whose slot is taken: replace offered", len(reps) == 1 and "Replace Healing Salve" in reps[0], reps)
        a.js("__t.one('#sheet [data-rep=\"0\"]').click()")
        check(T + "replace through the real core: the old item is back in the bag",
              a.until("__t.sheet() === null && !!__t.one('[data-item=\"combat_healing_salve\"]')", 8000), a.js("__t.one('#items').innerText"))
        check(T + "still no message banner", a.js("!__t.one('#mbanner')"), a.js("(__t.one('#mbanner') || {innerText: ''}).innerText"))

        # ---------- the fight starts while I am on another tab ----------
        a.js("__t.one('#tab-heroes').click()")
        a.until("__t.scr() === 'heroes'")
        h.say("fight")
        check(T + "fight starts while on Heroes: Play opens by itself", a.until("__t.scr() === 'turn'", 6000), a.js("__t.scr()"))
        a.js("__t.one('#tab-heroes').click()")
        check(T + "going back to Heroes on my turn: it stays, with a 'Your turn' bar",
              a.until("!__t.one('#turnbar').hidden && __t.one('#turnbar').innerText.includes('Your turn: Vann')", 6000) and a.js("__t.scr()") == "heroes", a.js("__t.scr()"))
        check(T + "management closed with the real reason, every action disabled",
              a.until("!!__t.one('#why') && __t.one('#why').innerText.includes('In a fight')", 4000) and a.js("__t.q('#screen [data-act]').length") > 5
              and a.js("__t.q('#screen [data-act]:not(:disabled)').length") == 0, a.js("(__t.one('#why') || {innerText: ''}).innerText"))
        a.js("__t.one('#turnbar').click()")
        check(T + "my hero's turn: header and the equipped skills from the real decision",
              a.until("__t.scr() === 'turn'") and "Vann" in a.js("document.getElementById('head').innerText") and "(Highwayman)" in a.js("document.getElementById('head').innerText")
              and a.js("__t.q('button[data-skill]').map(b => b.getAttribute('data-skill'))")
              == ["hwm_wicked_slice", "hwm_pistol_shot", "hwm_duelists_advance", "hwm_grapeshot", "hwm_tracking_shot", "move"],
              a.js("__t.q('button[data-skill]').map(b => b.getAttribute('data-skill'))"))
        check(T + "move is tagged, pass is offered",
              "MOVE" in a.js("__t.skill('Move').innerText").upper() and a.js("!!document.getElementById('pass')"))
        a.metrics(T + "my turn")
        a.js("__t.skill(\"Duelist's Advance\").click()")
        check(T + "self-target skill: one 'Use on self' button", a.js("!!document.getElementById('self') && __t.q('button[data-target]').length === 0"))
        a.js("document.getElementById('change').click()")
        a.js("__t.skill('Wicked Slice').click()")
        check(T + "targets: only the legal ones enabled; battlefield in screen order",
              a.js("__t.legal()") == [201, 202] and a.js("__t.names('#allies')") == ["Sister Maud", "Odile", "Vann", "Garrick"]
              and a.js("__t.names('#foes')") == ["Lost Soul", "Cultist Brawler", "Bone Archer"], [a.js("__t.legal()"), a.js("__t.names('#foes')")])
        a.js("document.querySelector('[data-order=\"201\"]').click()")
        check(T + "tapping a tile in the turn order shows that character's stats", a.until("!!__t.one('#unit') && __t.one('#unit').innerText.includes('Block x2')", 4000) and "Lost Soul" in a.js("__t.one('#unit').innerText"), a.js("__t.text()")[:300])
        a.shot(os.path.join(shots, "smoke-%s-unit.png" % tag))
        a.js("document.querySelector('[data-order=\"201\"]').click()")
        check(T + "a second tap closes them; the log and debug lists roll up from the footer", a.js("!__t.one('#unit')") and a.js("(() => { const s = () => [__t.one('#noticePanel').hidden, __t.one('#debugPanel').hidden].join(); const a = s(); __t.one('#logbar').click(); const b = s(); __t.one('#debugBtn').click(); const c = s(); __t.one('#debugBtn').click(); return [a, b, c, s()].join(' '); })()") == "true,true false,true true,false true,true")
        check(T + "picking a skill: what it does, what each target would take, and the tokens under the line-up",
              a.until("!!__t.one('#about') && __t.one('#about').innerText.includes('4-7 DMG')", 4000) and "Lost Soul: 2-4 damage" in a.js("__t.one('#about').innerText")
              and a.js("__t.target(201).querySelector('.hit').textContent") == "2-4" and a.js("__t.target(201).querySelectorAll('.mk').length") >= 1, a.js("__t.text()")[:500])
        a.metrics(T + "target picker")
        a.shot(os.path.join(shots, "smoke-%s-targets.png" % tag))
        tap = "(sel => { const b = document.querySelector(sel); b.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); b.dispatchEvent(new PointerEvent('pointerup', { bubbles: true })); })('%s')"
        a.js(tap % '[data-target="201"]')
        time.sleep(0.8)
        check(T + "a tap on a target only looks: it is marked, nothing is used", a.js("document.querySelector('[data-target=\"201\"]').classList.contains('aim')") and not h.all("hub: seat 2 order"), h.all("hub: seat 2 order"))
        a.js("(() => { const b = __t.target(201); b.click(); b.click(); })()")
        check(T + "skill -> target -> real 'ok': 'Done. Watch the Shared Screen'", a.until("__t.text().includes('Done. Watch the Shared Screen')", 5000), a.js("__t.text()")[:200])
        check(T + "no error banner", a.js("!document.getElementById('banner')"), a.js("(document.getElementById('banner') || {innerText: ''}).innerText"))
        check(T + "enemy turn and the host's hero turn are narrated",
              a.until("__t.scr() === 'wait' && (__t.text().includes('Enemy turn') || __t.text().includes('Host is choosing for Garrick'))", 6000), a.js("__t.text()")[:120])
        a.js("(x => x && x.click())(__t.q('[data-unit]').find(b => b.textContent.includes('Vann')))")
        a.js("(x => x && x.click())(__t.one('#skills [data-off]'))")
        check(T + "while others act: my heroes' attacks can be read", a.until("!!__t.one('#offabout') && __t.one('#offabout').innerText.includes('4-7 DMG')", 4000), a.js("__t.text()")[:400])
        a.shot(os.path.join(shots, "smoke-%s-plan.png" % tag))
        a.js("(x => x && x.click())(__t.q('[data-unit]').find(b => b.textContent.includes('Odile')))")
        check(T + "a hero whose turn it is not shows their combat item", a.until("__t.q('#skills [data-off=combat_laudanum]').length === 1", 4000), a.js("__t.text()")[:300])
        a.js("(x => x && x.click())(__t.one('#skills [data-off=combat_laudanum]'))")
        check(T + "... and it can be read", a.until("!!__t.one('#offabout') && __t.one('#offabout').innerText.includes('Laudanum')", 4000), a.js("__t.text()")[:300])
        a.shot(os.path.join(shots, "smoke-%s-item.png" % tag))
        check(T + "guests have no PC tab", a.js("getComputedStyle(__t.one('#tab-pc')).display") == "none")
        a.js("(x => x && x.click())(__t.q('[data-unit]').find(b => b.textContent.includes('Garrick')))")
        check(T + "tapping another player's hero shows that hero's attacks", a.until("__t.q('#skills [data-off]').length > 0 && __t.one('#unit').innerText.includes('Garrick')", 4000), a.js("__t.text()")[:300])
        a.js("(x => x && x.click())(__t.one('#skills [data-off]'))")
        check(T + "... and what each one does", a.until("!!__t.one('#offabout') && __t.one('#offabout').innerText.includes('4-7 DMG')", 4000), a.js("__t.text()")[:300])
        a.shot(os.path.join(shots, "smoke-%s-anyhero.png" % tag))
        check(T + "my second hero's turn arrives; the view shows the damage (Lost Soul 13 -> 2: my 6 and the host's 5)",
              a.until("__t.scr() === 'turn' && document.getElementById('head').innerText.includes('Odile')", 12000)
              and "2/13" in a.js("document.querySelector('#foes [data-unit=\"201\"]').innerText"), a.js("__t.one('#foes').innerText"))
        orders = h.all("order for 101")
        check(T + "double tap on the target reached the game exactly once", len(orders) == 1 and len(h.all("game: Vann hits Lost Soul for 6")) == 1, orders)
        check(T + "the hub's notice about my order shows", "Vann used Wicked Slice" in a.js("(__t.one('#notices') || {innerText: ''}).innerText"),
              a.js("(__t.one('#notices') || {innerText: ''}).innerText"))
        check(T + "item skill from the real decision is tagged", "ITEM" in a.js("__t.skill('Laudanum').innerText").upper(), a.js("__t.q('button[data-skill]').map(b => b.innerText)"))
        a.js("document.getElementById('pass').click()")
        armed = "Tap again to pass" in a.js("document.getElementById('pass').innerText")
        time.sleep(0.45)
        a.js("document.getElementById('pass').click()")
        check(T + "pass: two taps, real 'ok'", armed and a.until("__t.text().includes('Done. Watch the Shared Screen') || __t.scr() === 'wait'", 5000) and
              cp_wait(lambda: len(h.all("game: Odile passes")) == 1, 4), h.all("Odile"))

        # ---------- reconnects ----------
        a.reload()
        check(T + "page reload: same seat, no name prompt, no waiting for the host again", a.until("(__t.scr() === 'wait' || __t.scr() === 'turn') && (w => w.title + ' · ' + w.textContent)(document.getElementById('who')).includes('Seat 2 · Quinn')", 8000),
              [a.js("__t.scr()"), a.js("(w => w.title + ' · ' + w.textContent)(document.getElementById('who'))")])
        h.say("drop")
        saw = a.until("__t.scr() === 'reconnecting'", 4000)
        check(T + "server cuts the line: reconnects by itself to the same seat", saw and a.until("(__t.scr() === 'wait' || __t.scr() === 'turn') && (w => w.title + ' · ' + w.textContent)(document.getElementById('who')).includes('Seat 2 · Quinn')", 10000),
              [saw, a.js("__t.scr()")])
        check(T + "my next turn still works after reconnecting", a.until("__t.scr() === 'turn' && document.getElementById('head').innerText.includes('Vann')", 15000), a.js("__t.text()")[:100])
        a.js("__t.skill('Pistol Shot').click()")
        tid = a.js("__t.legal()[0]")
        a.js("__t.target(%d).click()" % tid)
        check(T + "... order accepted", a.until("__t.text().includes('Done. Watch the Shared Screen') || __t.scr() === 'wait'", 5000) and a.js("!document.getElementById('banner')"),
              a.js("(document.getElementById('banner') || {innerText: ''}).innerText"))

        # ---------- a second device ----------
        b = Browser(exe)
        b.go(link)
        b.js("document.getElementById('name').value = 'Mallory'; document.getElementById('join').click()")
        check(T + "second device with the link: accepted as seat 3, with no heroes of its own",
              b.until("(__t.scr() === 'wait' || __t.scr() === 'lobby') && (w => w.title + ' · ' + w.textContent)(document.getElementById('who')).includes('Seat 3 · Mallory')", 10000)
              and "No heroes are assigned to you yet." in b.js("__t.text()") and b.js("__t.q('button[data-skill]').length") == 0, b.js("__t.text()")[:200])
        check(T + "the first device sees the new seat and keeps its own", a.until("(w => w.title + ' · ' + w.textContent)(document.getElementById('who')).includes('Seat 2 · Quinn')", 3000))

        # ---------- an old-style link ----------
        c = Browser(exe)
        c.go(base + "/?t=0123456789abcdef0123456789abcdef")
        c.js("document.getElementById('name').value = 'Old'; document.getElementById('join').click()")
        check(T + "old-style ?t= link (version 1 switched off): the page loads but ends at 'This link is no longer valid.'",
              c.until("__t.scr() === 'badlink' && __t.text().includes('This link is no longer valid.')", 25000), [c.js("__t.scr()"), c.js("__t.text()")[:120]])

        # ---------- hygiene ----------
        for who, br in (("first device", a), ("second device", b), ("old-link device", c)):
            found = br.js("sessionStorage.getItem('test.csp') || ''")
            check(T + who + ": no Content-Security-Policy violation under the real header", found == "", found)
            errors = [l for l in br.js("__t.log()") if "error" in l.lower()]
            check(T + who + ": no script errors in the debug log", not errors, errors)
        dl = a.js("__t.dlog()")
        check(T + "no key or device token in the debug log", key not in dl and (a.js("localStorage.getItem('dd2ss.token')") or "x") not in dl)
        bad = [l for l in h.all() if "pump error" in l or "event error" in l or "frame did not open" in l.lower()]
        check(T + "the server logged no errors", not bad, bad[:3])
        views = a.js("__t.views()")
        print("   " + T + "newest view lines from the page's debug log: " + " | ".join(v.split("< view ")[-1] for v in views[:2]))
    except Exception as e:
        check(T + "run finished without an exception", False, repr(e))
    finally:
        for br in (a, b, c):
            if br:
                br.close()
        h.stop()
        if any(not r for r in cp.results[before:]):
            print("   --- last server lines ---")
            for l in h.all()[-25:]:
                print("   " + l)
    part = cp.results[before:]
    print("----- %s: %d passed, %d failed -----" % (tag, part.count(True), part.count(False)), flush=True)


def run_camp(exe, shots):
    """Choosing heroes and the Altar of Hope, with the real page and hub; only the game is scripted."""
    print("\n===== real page + real server, hero selection and Altar =====", flush=True)
    hold = """(s => { const b = __t.one(s); b.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 0 })); setTimeout(() => b.dispatchEvent(new PointerEvent('pointerup', { bubbles: true })), 900); })('%s')"""
    tap = """(s => { const b = __t.one(s); b.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 0 })); b.dispatchEvent(new PointerEvent('pointerup', { bubbles: true })); })('%s')"""
    for screen in ("heroSelect", "altar", "shop", "inn", "host", "drive", "loot", "travelogue"):
        T = "[%s] " % screen
        h, a = Harness(cp.free_port(), ["--host-phone", "--journey"] if screen == "host" else ["--guests-drive", "--journey"] if screen == "drive" else ["--loot", "--journey"] if screen == "loot" else ["--loot", "travelogue", "--inn", "inn", "--guests-drive", "--journey"] if screen == "travelogue" else ["--inn" if screen in ("shop", "inn") else "--camp", screen, "--host-points", "hero:502"] + (["--journey"] if screen == "inn" else [])), None
        try:
            join = h.wait_line("JOIN ")
            if not check(T + "harness started", bool(join and h.wait_line("READY", 20)), h.all()[-5:]):
                continue
            a = Browser(exe)
            a.go(join[5:].strip())
            a.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
            if screen == "heroSelect":
                check(T + "the phone opens on hero selection", a.until("__t.scr() === 'choose' && __t.q('[data-pickhero]').length === 6", 10000), a.js("__t.text()")[:300])
                check(T + "place 1 is on the far right, as in the game", a.js("__t.q('[data-place]').map(b => b.getAttribute('data-place')).join()") == "3,2,1,0")
                a.js("__t.one('[data-seat=\"2\"]').click()")
                check(T + "a guest takes a place", a.until("__t.one('[data-seat=\"2\"]').textContent === 'Yield'", 4000), a.js("__t.text()")[:300])
                a.js(tap % '[data-pickhero="502"]')
                a.js("__t.one('#roster [data-k=ph502]').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 1 }))")
                check(T + "host and guest on the same hero: two rings", a.until("__t.one('[data-k=ph502]').getAttribute('data-rings') === '1 2'", 4000), a.js("__t.one('[data-k=ph502]').outerHTML")[:300])
                a.shot(os.path.join(shots, "smoke-rings.png")); a.js("scrollTo(0, 0)"); a.shot(os.path.join(shots, "smoke-choose-top.png"))
                check(T + "a tap shows the full hero", a.until("!!__t.one('#heroinfo') && __t.q('[data-campskill]').length === 6 && __t.q('[data-path]').length === 2", 4000), a.js("__t.text()")[:300])
                check(T + "hero card: circles, helper lines, goal; ten stats, one per line", a.js("__t.q('#herofacts .pip').length === 8 && __t.q('#herofacts .roles li').length === 4 && __t.text().includes('Goal: Visit') && __t.q('#stats li').length === 10"), a.js("__t.text()")[:600])
                a.js("__t.one('#herohead').scrollIntoView()"); a.shot(os.path.join(shots, "smoke-hero-card.png"))
                a.js("__t.one('#campskill').scrollIntoView({block: 'center'})"); a.shot(os.path.join(shots, "smoke-hero-skills.png"))
                a.js("__t.one('#stats').scrollIntoView({block: 'center'})"); a.shot(os.path.join(shots, "smoke-hero-stats.png")); a.metrics(T + "hero card")
                a.js("__t.one('#recruit').click()")
                check(T + "Recruit lights up only the places I play", a.until("!!__t.one('#recruiting')", 3000) and a.js("__t.q('.pickme').length > 0 && __t.q('.pickme').every(b => !b.disabled) && __t.q('.pickme').length + __t.q('.shut').length === 4"), a.js("__t.one('#places').outerHTML")[:500])
                a.shot(os.path.join(shots, "smoke-recruit.png"))
                a.js("__t.one('[data-place=\"2\"]').click()")
                check(T + "a lit place takes the hero", a.until("__t.one('[data-place=\"2\"]').textContent.includes('Plague Doctor')", 4000), a.js("__t.text()")[:300])
                a.js(hold % '[data-campskill="s2"]')
                check(T + "holding a skill equips it", a.until("__t.one('[data-campskill=\"s2\"]').getAttribute('aria-pressed') === 'true'", 4000))
                check(T + "Ready waits for four heroes", a.js("__t.one('#ready').disabled && __t.one('#readywait').textContent.includes('Fill all four')"))
            elif screen == "inn":
                h.say("journey inn")
                check(T + "the Inn shows its four rooms", a.until("__t.q('#innrooms [data-inn]').length === 4", 10000), [a.js("__t.scr()"), a.js("__t.text()")[:300]])
                a.shot(os.path.join(shots, "smoke-inn-hub.png"))
                # The player screen, page and hub together: ask for a hero that is the host's, take it back, ask again.
                a.js("__t.one('#crewBtn').click()")
                check(T + "players: the four heroes and both players", a.until("__t.q('[data-crew]').length === 4 && __t.q('#seatsBox [data-seat]').length === 2", 4000), a.js("__t.sheet()"))
                a.js("__t.q('[data-crew]').forEach(b => { if (!__t.one('#crewask') && !b.getAttribute('aria-label').endsWith('by You')) b.click(); })")
                a.js("__t.one('#crewask').click()")
                check(T + "players: the hub takes the question and the phone can take it back", a.until("!!__t.one('#crewback') && __t.one('#sheet').textContent.includes('Asked ')", 4000), a.js("__t.sheet()"))
                a.shot(os.path.join(shots, "smoke-players.png"))
                a.js("__t.one('#crewback').click()")
                check(T + "players: taken back", a.until("!!__t.one('#crewask')", 4000), a.js("__t.sheet()"))
                a.js("__t.one('#sheetClose').click()")
                # From the Bag tab (Ashmata, 2026-12-21: trinkets could be given from the bag, Inn and coach items led nowhere).
                a.js("__t.one('#tab-bag').click()"); a.until("__t.scr() === 'bag'"); a.js("__t.one('[data-bagsort=\"\"]').click()"); a.js("__t.one('[data-item=\"lute\"]').click()")
                check(T + "bag at the Inn: an Inn item has a 'Use it now' button", a.until("!!__t.one('#toroom') && __t.one('#toroom').textContent === 'Use it now'", 3000), a.js("__t.sheet()"))
                a.shot(os.path.join(shots, "smoke-inn-bag-item.png"))
                a.js("__t.one('#toroom').click()")
                check(T + "bag at the Inn: the button opens the Inn items room with that item picked and the heroes to choose from",
                      a.until("__t.scr() === 'innroom' && !!__t.one('#restitems [data-rest=\"4:lute\"].sel') && __t.q('[data-resthero]').length >= 2 && !!__t.one('#dorest')", 4000) and a.js("__t.sheet()") is None,
                      [a.js("__t.scr()"), a.js("__t.text()")[:300]])
                a.js("__t.one('#tab-bag').click()"); a.until("__t.scr() === 'bag'"); a.js("__t.one('[data-item=\"crate\"]').click()")
                check(T + "bag at the Inn: a coach item has a 'Put it on the coach' button", a.until("!!__t.one('#toroom') && __t.one('#toroom').textContent === 'Put it on the coach'", 3000), a.js("__t.sheet()"))
                a.js("__t.one('#toroom').click()")
                check(T + "bag at the Inn: it opens the Wainwright with that item picked (found by name), ready to fit",
                      a.until("__t.scr() === 'innroom' && !!__t.one('#coachbag [data-coach].sel') && !!__t.one('#docoach')", 4000), [a.js("__t.scr()"), a.js("__t.text()")[:300]])
                a.js("__t.one('#innback').click()")
                check(T + "bag at the Inn: Back from the room is the Inn's first page", a.until("__t.q('#innrooms [data-inn]').length === 4", 4000), a.js("__t.scr()"))
                a.js("__t.one('[data-inn=item]').click()"); a.js("(x => x && x.click())(__t.one('[data-sale]'))")
                check(T + "Provisioner: picture wall, and a card with Add to cart for the picked item", a.until("__t.scr() === 'innroom' && !!__t.one('#tip #addcart')", 4000), a.js("__t.text()")[:300])
                a.shot(os.path.join(shots, "smoke-inn-provisioner.png")); a.metrics(T + "provisioner")
                a.js("__t.one('#innback').click()"); a.js("__t.one('[data-inn=skill]').click()"); a.js("(x => x && x.click())(__t.one('[data-master]'))")
                check(T + "Trainer: heroes, their skills, and a card", a.until("__t.q('#trainees button').length === 4 && !!__t.one('#tip')", 4000), a.js("__t.text()")[:300])
                a.shot(os.path.join(shots, "smoke-inn-trainer.png")); a.metrics(T + "trainer")
                a.js("__t.one('#innback').click()"); a.js("__t.one('[data-inn=coach]').click()"); a.js("__t.one('#coachbag [data-coach]').click()"); a.js("__t.one('#docoach').click()")
                check(T + "Wainwright: a coach item goes from the bag onto the coach", a.until("!__t.one('#coachbag') && __t.one('#coachon').innerText.includes('Iron Crate')", 4000), a.js("__t.text()")[:300])
                check(T + "Wainwright: repairs only, nothing else for sale", a.js("__t.text().includes('Repairs') && !/for sale/i.test(__t.text())"), a.js("__t.text()")[:300])
                check(T + "Wainwright: every place on the coach shows, also locked, trophy, pet and flame", a.js("document.querySelectorAll('#coachon .gi').length === 7 && ['Locked', 'Trophy', 'Pet', 'Flame'].every(x => __t.one('#coachon').innerText.includes(x))"), a.js("__t.one('#coachon').innerText"))
                a.js("__t.one('[data-repair=wheels]').click()")
                check(T + "Wainwright: the hammer puts a repair in the cart and lights the wheel", a.until("document.querySelectorAll('[data-fix=wheels] .soon').length === 1", 4000), a.js("__t.text()")[:300])
                a.js("window.scrollTo(0, 260)")
                a.shot(os.path.join(shots, "smoke-inn-wainwright-cart.png"))
                a.js("__t.one('[data-fix=wheels] [data-take]').click()")
                check(T + "Wainwright: and takes it out again", a.until("!document.querySelector('[data-fix=wheels] .soon')", 4000))
                a.shot(os.path.join(shots, "smoke-inn-wainwright.png")); a.metrics(T + "wainwright")
                a.js("__t.one('#innback').click()"); a.js("__t.one('[data-inn=rest]').click()"); a.js("__t.one('[data-rest]').click()"); a.js("__t.q('[data-resthero]')[0].click()"); a.js("__t.q('[data-resthero]')[1].click()")
                a.shot(os.path.join(shots, "smoke-inn-rest.png"))
                a.js("__t.one('#dorest').click()")
                check(T + "Inn items: pick two heroes, use it", a.until("document.getElementById('lastNotice').textContent.includes('used Lute Song')", 4000), a.js("__t.text()")[:300])
            elif screen == "host":
                a.until("__t.scr() !== 'pending' && !!__t.one('#menuBtn')", 8000)
                a.js("__t.one('#menuBtn').click()")
                ok = a.until("!__t.one('#panelBtn').hidden && __t.one('#panelBtn').offsetHeight >= 44", 4000)
                a.js("__t.one('#panelBtn').click()")
                check(T + "the host's own phone has the F8 button, and it reaches the PC", ok and a.js("__t.one('#menu').hidden") and cp_wait(lambda: bool(h.all("panel toggled")), 4))
                check(T + "the host's phone gets seat 1 and opens the PC controls on the road", a.until("__t.scr() === 'pc' && !!__t.one('#pad')", 10000), [a.js("__t.scr()"), a.js("__t.text()")[:200]])
                a.js("__t.one('[data-pc=w]').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerId: 5 }))")
                check(T + "holding Drive presses W on the PC", cp_wait(lambda: bool(h.all("pc +w")), 4) and not h.all("pc -w"))
                a.js("__t.one('[data-pc=w]').dispatchEvent(new PointerEvent('pointerup', { bubbles: true, pointerId: 5 }))")
                check(T + "letting go releases it", cp_wait(lambda: bool(h.all("pc -w")), 4))
                a.js("(p => { const e = (n, x) => p.dispatchEvent(new PointerEvent(n, { bubbles: true, pointerId: 6, clientX: x, clientY: 200 })); e('pointerdown', 50); e('pointermove', 90); e('pointerup', 90); })(__t.one('#pad'))")
                check(T + "sliding on the pad moves the mouse and does not click", cp_wait(lambda: bool(h.all("pc move")), 4) and not h.all("pc +lmb"))
            elif screen == "loot":
                check(T + "the phone opens on the spoils", a.until("__t.scr() === 'loot' && __t.q('[data-loot]').length === 3 && __t.text().includes('Victory')", 10000), [a.js("__t.scr()"), a.js("__t.text()")[:300]])
                a.js("__t.q('[data-loot]')[1].click()"); a.shot(os.path.join(shots, "smoke-loot-card.png")); a.js("__t.one('#takeone').click()")
                check(T + "one item can be taken", a.until("__t.q('[data-loot]').length === 2", 4000), a.js("__t.text()")[:300])
                a.js("__t.one('#lootleave').click()")
                check(T + "leaving things behind asks the same player once more", a.until("__t.one('#lootleave').textContent.includes('Tap again')", 4000) and a.js("__t.scr()") == "loot", a.js("__t.text()")[:300])
                a.js("__t.one('#lootleave').click()")
                check(T + "a second tap in the same moment does not count", not a.until("__t.scr() !== 'loot'", 700), a.js("__t.scr()"))
                a.js("__t.one('#lootleave').click()")
                check(T + "one player is enough to carry on", a.until("__t.scr() !== 'loot'", 4000), a.js("__t.scr()"))
            elif screen == "travelogue":
                h.say("journey inn")
                check(T + "the phone opens on the travelogue with only Continue", a.until("__t.scr() === 'loot' && __t.text().includes('Travelogue') && __t.text().includes('story so far') && __t.one('#lootleave').textContent === 'Continue'", 10000), a.js("__t.text()")[:300])
                a.shot(os.path.join(shots, "smoke-travelogue.png")); time.sleep(1)
                a.js("__t.one('#lootleave').click()")
                check(T + "Continue leads to the Inn's first page", a.until("__t.scr() === 'place'", 5000), a.js("__t.scr()"))
                a.shot(os.path.join(shots, "smoke-travelogue-after.png"))
                h.say("loot open")
                a.until("__t.scr() === 'loot'", 5000)
                a.js("__t.one('#tab-pc').click()"); time.sleep(1)
                was = a.js("__t.scr()")
                h.say("loot close")
                check(T + "someone else's Continue brings a phone back from Drive", was == "pc" and a.until("__t.scr() === 'place'", 5000), [was, a.js("__t.scr()")])
            elif screen == "drive":
                h.say("journey road")
                a.until("__t.scr() === 'pc'", 8000)
                was = a.js("__t.scr()")
                h.say("journey inn")
                check(T + "arriving at the Inn jumps from Drive to Play", was == "pc" and a.until("__t.one('#tab-battle').getAttribute('aria-selected') === 'true' || __t.scr() === 'place' || __t.scr() === 'innroom'", 8000), [was, a.js("__t.scr()")])
                a.js("__t.one('#tab-pc').click()"); time.sleep(1.2)
                check(T + "Drive can still be opened there and stays open", a.js("__t.scr()") == "pc", a.js("__t.scr()"))
                a.js("__t.one('#tab-battle').click()"); h.say("journey menu")
                check(T + "the main menu opens Drive", a.until("__t.scr() === 'pc'", 8000), a.js("__t.scr()"))
                h.say("journey inn")
                check(T + "a save that starts at the Inn opens Play", a.until("__t.scr() === 'place' || __t.scr() === 'innroom'", 8000), a.js("__t.scr()"))
                h.say("journey road"); time.sleep(1)
                check(T + "a guest the host allows gets the Drive tab", a.until("getComputedStyle(__t.one('#tab-pc')).display !== 'none'", 10000), a.js("__t.text()")[:200])
                check(T + "on the road it opens by itself, with the big reins", a.until("__t.scr() === 'pc' && !!__t.one('.pcdeck.road')", 6000), a.js("__t.scr()"))
                a.js("__t.one('#tab-map').click()")
                check(T + "the map can still be opened and stays", a.until("__t.scr() === 'map'", 3000) and not a.until("__t.scr() === 'pc'", 1500), a.js("__t.scr()"))
                a.js("__t.one('#tab-pc').click()")
                check(T + "and it stays open", a.until("__t.scr() === 'pc' && !!__t.one('#pad')", 4000), a.js("__t.scr()"))
                a.js("document.dispatchEvent(new KeyboardEvent('keydown', { code: 'KeyW', key: 'w', bubbles: true }))")
                a.shot(os.path.join(shots, "smoke-drive-held.png"))
                check(T + "W on a computer drives", cp_wait(lambda: bool(h.all("pc +w")), 4) and not h.all("pc -w"))
                a.js("document.dispatchEvent(new KeyboardEvent('keyup', { code: 'KeyW', key: 'w', bubbles: true }))")
                check(T + "letting go stops", cp_wait(lambda: bool(h.all("pc -w")), 4))
                for name, w, t in (("side", 780, 360), ("tall", 390, 780)):
                    a.cdp.call("Emulation.setDeviceMetricsOverride", width=w, height=t, deviceScaleFactor=2, mobile=True)
                    check(T + "held %s, the reins are on screen without scrolling" % name, a.until("__t.q('.pcdeck button').every(b => { const r = b.getBoundingClientRect(), f = __t.one('#dock').getBoundingClientRect(); return r.top >= 0 && r.bottom <= f.top + 1; })", 3000), a.js("__t.q('.pcdeck button').map(b => Math.round(b.getBoundingClientRect().bottom)).join() + ' dock ' + Math.round(__t.one('#dock').getBoundingClientRect().top)"))
                    a.shot(os.path.join(shots, "smoke-drive-%s.png" % name))
                a.cdp.call("Emulation.setDeviceMetricsOverride", width=360, height=640, deviceScaleFactor=2, mobile=True)
                h.say("journey inn")
                a.until("!__t.one('.pcdeck.road')", 5000); a.js("__t.one('#tab-pc').click()")
                check(T + "off the road the touchpad is the big thing", a.until("!!__t.one('.pcdeck:not(.road) #pad')", 4000), a.js("__t.scr()"))
                a.metrics(T + "off the road"); a.shot(os.path.join(shots, "smoke-drive-off.png"))
                check(T + "touching a word selects nothing", a.js("getComputedStyle(document.body).userSelect") == "none")
            elif screen == "shop":
                check(T + "the phone opens on the shop with the party's purse", a.until("__t.scr() === 'shop' && __t.q('[data-sale]').length === 3 && /41 Relics/.test(__t.text())", 10000), a.js("__t.text()")[:300])
                a.js("__t.one('[data-sale=\"shop:1:ring\"]').click()")
                check(T + "game pictures in texts never show as [brackets]", a.until("__t.text().includes('On hit')", 3000) and "[token" not in a.js("__t.text()"), a.js("__t.text()")[:400])
                a.shot(os.path.join(shots, "smoke-shop-card.png"))
                check(T + "Red Hook's notice is in Settings", "DD2 Couch Co-op+ is not an official Red Hook Studios product" in a.js("document.getElementById('legal').textContent"))
                check(T + "the shop's filters are five pictures with names for screen readers; empty ones are off", a.js("__t.q('#sorts button').length === 5 && __t.q('#sorts button svg').length === 5 && __t.q('#sorts button:disabled').map(b => b.getAttribute('aria-label')).join()") == "Inn items,Coach items")
                a.js("__t.one('#addcart').click()")
                check(T + "one tap puts it in the cart, and the purse shows what is left", a.until("!!__t.one('#tip .count') && /Cart 30.*Left 11/s.test(__t.text())", 4000), a.js("__t.text()")[:400])
                a.js("__t.one('#tip h2').click()")
                check(T + "a tap on the card closes it", a.until("!__t.one('#tip')", 3000))
                a.js("__t.one('#tolist').click()")
                check(T + "the cart is its own page", a.until("!!__t.one('#innback') && __t.q('[data-cart]').length === 1 && !__t.one('[data-sale]')", 3000), a.js("__t.text()")[:400])
                a.js("__t.one('#checkout').click()")
                check(T + "checking out waits for the other player's vote", a.until("!!__t.one('#cartvotes') && __t.one('#cartvotes').textContent.includes('Waiting') && !__t.one('#checkout')", 4000), a.js("__t.text()")[:400])
                a.shot(os.path.join(shots, "smoke-list.png"))
                a.js("history.back()")
                check(T + "the phone's Back button returns to the shop", a.until("!!__t.one('[data-sale]') && !__t.one('#innback')", 3000), a.js("__t.text()")[:400])
                a.js("__t.one('[data-sale]').click()"); a.js("__t.q('#tabs button')[3].click()"); a.js("__t.q('#tabs button')[0].click()")
                check(T + "going to another tab closes the card", a.until("__t.scr() === 'shop' && !__t.one('#tip')", 3000), a.js("__t.text()")[:400])
                a.js("(() => { __t.one('#ready').click(); __t.one('#ready').click(); })()")
                check(T + "done shopping: waits for the host", a.until("__t.one('#shopwait').textContent.includes('Waiting for')", 4000), a.js("__t.text()")[:300])
            else:
                check(T + "the phone opens on the overview: title, areas, Embark and the count", a.until("__t.scr() === 'altar' && __t.q('.agrid [data-area]').length === 3 && __t.one('#ready .hl').textContent === 'Embark'", 10000)
                      and a.js("__t.one('#screen h1').textContent") == "Altar of Hope" and a.until("__t.one('#readywait').textContent.startsWith('0 of 2 Ready to Embark')", 3000), a.js("__t.text()")[:300])
                a.metrics(T + "overview")
                a.shot(os.path.join(shots, "smoke-altar-overview.png"))
                a.js("(() => { __t.one('#ready').click(); __t.one('#ready').click(); })()")
                check(T + "Embark counts this player and waits for the host", a.until("__t.one('#readywait').textContent.startsWith('1 of 2 Ready to Embark') && __t.one('#readywait').textContent.includes('Waiting for')", 4000), a.js("__t.text()")[:300])
                a.js("__t.one('[data-area=city]').click()")
                check(T + "the count shows inside an area too", a.until("!!__t.one('#altarback') && __t.one('#readywait').textContent.includes('1 of 2 Ready to Embark')", 3000))
                a.js("__t.one('#altarback').click()")
                check(T + "the way back leads to the overview", a.until("!!__t.one('.agrid') && !__t.one('#altarback')", 3000))
                a.js("__t.one('#undo').click()")
                check(T + "a second tap takes it back", a.until("__t.one('#readywait').textContent.startsWith('0 of 2')", 4000))
                a.js("__t.one('[data-area=city]').click()")
                check(T + "an area shows its tracks and the candles", a.until("__t.q('[data-area]').length === 3 && __t.q('.tline i').length === 8", 10000) and a.js("__t.one('#candles').textContent").startswith("5 candles"), a.js("__t.text()")[:300])
                a.js("__t.one('[data-area=city]').click()")
                a.js(tap % '[data-offer="track:leper"]')
                check(T + "a tap says what the next upgrade is and spends nothing", a.until("__t.text().includes('Tempest')", 3000) and a.js("__t.one('#candles').textContent").startswith("5"))
                a.shot(os.path.join(shots, "smoke-altar-card.png"))
                a.js(hold % '[data-offer="track:leper"]')
                check(T + "holding buys it once", a.until("__t.one('#candles').textContent.startsWith('2 ')", 5000), a.js("__t.text()")[:300])
                a.js("__t.one('[data-area=fields]').click()")
                check(T + "the Working Fields are four big diamonds", a.until("__t.q('.dias.big .dia').length === 4", 3000), a.js("__t.text()")[:300])
                a.js("__t.one('#menuBtn').click()"); a.shot(os.path.join(shots, "smoke-menu.png"))
                check(T + "the menu button shows the name; the host's F8 button is not offered to a guest", a.js("!__t.one('#menu').hidden && __t.one('#menu').innerText.includes('Quinn') && __t.one('#panelBtn').hidden"))
                a.js("__t.one('#menuBtn').click()")
            a.metrics(T + screen)
            a.shot(os.path.join(shots, "smoke-%s.png" % screen))
        finally:
            if a:
                a.close()
            h.stop()


def run_decisions(exe, shots):
    """Group decisions: the real page and the real hub, core and director; only the journey and the host are scripted."""
    print("\n===== real page + real server, group decisions =====", flush=True)
    before = len(cp.results)
    T = "[decisions] "
    port = cp.free_port()
    h = Harness(port, ["--journey", "--host-votes", "agree", "--host-delay", "500"])
    a = None

    def calls(name):
        return [l.split("journey: ")[1] for l in h.all("journey: " + name)]

    def say(command):
        n = len(h.all("OK " + command.split(" ")[0]))
        h.say(command)
        return cp_wait(lambda: len(h.all("OK " + command.split(" ")[0])) > n, 5)

    def decision(title, ms=8000):
        return a.until("__t.scr() === 'decision' && document.getElementById('dtitle').textContent === %s && document.getElementById('dhead').getAttribute('data-state') === 'open'" % json.dumps(title), ms)

    def plate():
        return a.js("(__t.one('#plate') || {innerText: ''}).innerText")

    try:
        join = h.wait_line("JOIN ")
        if not check(T + "harness started with the scripted journey", bool(join and h.wait_line("READY", 20)), h.all()[-5:]):
            return
        a = Browser(exe)
        a.go(join[5:].strip())
        a.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        check(T + "seated on the road: the map opens by itself; the Play tab still has the 'On the road' card",
              a.until("__t.scr() === 'map'", 10000) and a.js("(() => { __t.one('#tab-battle').click(); return __t.scr() === 'place' && __t.text().includes('On the road') && __t.q('[data-propose]').length; })()") == 0, [a.js("__t.scr()"), a.js("__t.text()")[:160]])

        # ---------- the map ----------
        tf = "new DOMMatrix(getComputedStyle(__t.one('%s')).transform)"
        a.js("__t.one('#tab-map').click()")
        check(T + "map tab: the City region with every stop and road, hidden ones as '?'", a.until("__t.scr() === 'map' && __t.q('.stop').length === 16", 5000)
              and a.js("__t.q('.world line.road').length") == 23 and a.js("__t.q('.stop .ic').filter(x => x.textContent === '?').length") == 2 and "City" in a.js("__t.text()"), a.js("__t.text()")[:200])
        y0 = a.js((tf % "#coach") + ".f"); time.sleep(1.5); y1 = a.js((tf % "#coach") + ".f")
        check(T + "the coach moves up the map by itself", y1 < y0 - 0.5, [y0, y1])
        a.metrics(T + "map")
        a.shot(os.path.join(shots, "smoke-map.png"))
        drag = """(dy => { const b = __t.one('#map'), r = b.getBoundingClientRect(), e = (n, y) => b.dispatchEvent(new PointerEvent(n, { pointerId: 7, bubbles: true, clientX: r.left + 60, clientY: r.top + 100 + y }));
          e('pointerdown', 0); e('pointermove', dy / 2); e('pointermove', dy); e('pointerup', dy); })(%d)"""
        wy = lambda: round(a.js((tf % ".world") + ".f"))
        a.js(drag % 9000); top = wy(); a.js(drag % -9000); bottom = wy()
        ends = a.js("[0, __t.one('#map').clientHeight - __t.one('.world').offsetHeight]")
        check(T + "dragging stops at both ends of the region and stops following", abs(top - ends[0]) <= 1 and abs(bottom - ends[1]) <= 1 and a.js("!__t.one('#findcoach').hidden"), [top, bottom, ends])
        a.js("__t.one('#findcoach').click()")
        check(T + "'Find the coach' goes back to following", a.js("__t.one('#findcoach').hidden"))
        time.sleep(0.2)   # a click right after a drag is part of the drag
        a.js("__t.one('[data-stop=\"b1r5n1\"]').click()")
        check(T + "tapping a stop says what it is and which roads lead there", a.until("!!__t.one('#stopinfo')", 2000) and "Oasis" in a.js("__t.one('#stopinfo').innerText") and "Combat" in a.js("__t.one('#stopinfo').innerText"), a.js("__t.one('#stopinfo') ? __t.one('#stopinfo').innerText : 'no info shown'"))
        a.js("for (let i = 0; i < 9; i++) __t.one('[data-k=zout]').click()")
        check(T + "zoomed out: the whole region fits", a.js("__t.one('.world').offsetHeight <= __t.one('#map').clientHeight + 1"))
        a.shot(os.path.join(shots, "smoke-map-whole.png"))
        a.js("__t.one('#tab-battle').click()")

        # ---------- fork: everyone agrees ----------
        say("journey fork")
        check(T + "fork -> vote 'Which road?' with three road cards", decision("Which road?") and a.js("__t.opts()") == ["0", "1", "2"], [a.js("__t.scr()"), a.js("__t.text()")[:200]])
        txt = a.js("__t.text()")
        check(T + "cards carry the director's words: road consequence, what lies ahead, 'Unscouted'",
              all(x in txt for x in ("Left road", "Middle road", "Right road", "Rough road: wheel damage", "Hospital ahead", "Unscouted", "Nothing is known about this road.")), txt[:400])
        check(T + "the coach is held while the vote is open", cp_wait(lambda: len(h.all("journey: coach HELD")) == 1, 3) and not h.all("journey: coach released"), h.all("journey: coach"))
        a.metrics(T + "fork vote")
        a.shot(os.path.join(shots, "smoke-decisions-fork.png"))
        tap = "(sel => { const b = document.querySelector(sel); b.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); b.dispatchEvent(new PointerEvent('pointerup', { bubbles: true })); })('%s')"
        a.js(tap % '[data-opt="2"]')
        check(T + "a tap on a road only highlights it on the Shared Screen; no vote", cp_wait(lambda: len(h.all("journey: highlight fork 2")) == 1, 3) and not h.all("hub: seat 2 vote"), h.all("journey: highlight"))
        a.js("document.querySelector('[data-opt=\"0\"]').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))")
        time.sleep(0.8)   # held: that is the vote
        check(T + "my pick shows on the card; the host's native click (scripted) agrees -> 'Agreed'",
              a.until("__t.mineOpt().join() === '0'", 3000) and a.until("!!__t.one('#plate') && __t.one('#plate').innerText.includes('Agreed')", 6000), plate())
        check(T + "the game got exactly one TryChooseFork, with the agreed road; the coach was released",
              cp_wait(lambda: calls("TryChooseFork") == ["TryChooseFork(0)"], 3) and len(h.all("journey: coach released")) >= 1, calls("TryChooseFork"))
        check(T + "one vote from me reached the hub (double tap = one request)", len([l for l in h.all("hub: seat 2 vote") if "-> ok" in l and "repeat" not in l]) == 1, h.all("hub: seat 2 vote"))

        # ---------- encounter: heroes propose ----------
        check(T + "the encounter follows by itself -> vote 'What do we do here?'", decision("What do we do here?", 12000) and a.js("__t.opts()") == ["101", "103", "102"], a.js("__t.text()")[:200])
        props = a.js("__t.q('#opts [data-opt]').map(b => b.innerText.replace(/\\s+/g, ' ').toLowerCase())")
        check(T + "each card names the hero who suggests it, mine marked 'yours'",
              len(props) == 3 and "vann suggests" in props[0] and "yours" in props[0] and "garrick suggests" in props[1] and "yours" not in props[1] and "odile suggests" in props[2]
              and "search the wreck" in props[0] and "loot 2, stress 2" in props[0], props)
        a.js("__t.one('[data-face=\"103\"]').click()")
        check(T + "looking at Garrick's idea: Vann glows gold, Odile red; that is not a vote", a.until("__t.one('[data-face=\"101\"]').classList.contains('yes')", 2000)
              and a.js("__t.one('[data-face=\"102\"]').classList.contains('no')") and a.js("__t.mineOpt().length") == 0, a.js("__t.text()")[:300])
        a.metrics(T + "encounter with approvals")
        a.shot(os.path.join(shots, "smoke-decisions-encounter.png"))
        a.js("__t.one('#tab-heroes').click()")
        check(T + "on the Heroes tab: 'Decision waiting: What do we do here?' bar", a.until("__t.scr() === 'heroes' && !__t.one('#decbar').hidden", 4000)
              and a.js("__t.one('#decbar').innerText") == "Decision waiting: What do we do here?", a.js("__t.one('#decbar').innerText"))
        a.metrics(T + "Heroes tab with the decision bar")
        a.js("__t.one('#decbar').click()")
        check(T + "tapping the bar jumps back to the decision", a.until("__t.scr() === 'decision'", 3000))
        a.js("__t.opt('101').click()")
        check(T + "agreed -> exactly one TryChooseNodeOption with the proposing hero's id",
              a.until("!!__t.one('#plate') && __t.one('#plate').innerText.includes('Agreed')", 6000) and cp_wait(lambda: calls("TryChooseNodeOption") == ["TryChooseNodeOption(101)"], 3), calls("TryChooseNodeOption"))

        # ---------- the Inn: everything on one page, one circle for everyone ----------
        check(T + "the Inn page: the regions, the game's reminder, and one circle that waits for a region",
              a.until("__t.scr() === 'place' && __t.text().includes('At the Inn') && __t.q('[data-where]').length === 3 && __t.one('#ready').disabled", 12000)
              and all(x in a.js("__t.text()") for x in ("The Sprawl", "Scorched roads", "Goal: Win 2 road battles", "Set out")), a.js("__t.text()")[:400])
        a.js("__t.one('[data-where=\"1\"]').click()")
        check(T + "choosing a region marks it and lights the circle", a.until("__t.one('[data-where=\"1\"]').getAttribute('aria-pressed') === 'true' && !__t.one('#ready').disabled", 4000), a.js("__t.text()")[:300])
        a.metrics(T + "Inn page with regions")
        a.js("__t.press('#ready', 'pointerdown')")
        time.sleep(1.3)
        check(T + "held -> ready: still at the Inn, says who is awaited, can be undone",
              a.until("__t.scr() === 'place' && !!__t.one('#undo') && __t.one('#restwait').innerText.includes('Waiting for')", 2500), a.js("__t.text()")[:300])
        a.js("__t.one('#undo').scrollIntoView({ block: 'center' })")
        a.shot(os.path.join(shots, "smoke-decisions-setout.png"))
        # Each player says where they want to go before they can be ready (2026-12-11): the host's Set out counts only
        # after the host's own region. The pretend host presses first, then picks the region, then presses again.
        early = cp_wait(lambda: len(h.all("host: set out before choosing a region")) > 0, 8)
        check(T + "the host presses Set out before choosing a region -> not ready, the game is not told a region",
              early and [l.strip() for l in h.all("host: set out before choosing a region")] == ["host: set out before choosing a region -> not ready"] and calls("TrySelectRegion") == []
              and a.js("!!__t.one('#undo') && __t.one('#restwait').innerText.includes('Waiting for')"), [h.all("host: set out"), calls("TrySelectRegion"), a.js("__t.text()")[-120:]])
        check(T + "the host is ready too -> the region once, Embark once, 'yes' on the game's dialog once, no more questions",
              cp_wait(lambda: calls("TrySelectRegion") == ["TrySelectRegion(1)"] and calls("TryAdvanceInn") == ["TryAdvanceInn()"] and calls("TryConfirmDialog") == ["TryConfirmDialog(yes)"], 12)
              and calls("TryOpenRegionSelect") == [], [calls("TrySelectRegion"), calls("TryAdvanceInn"), calls("TryConfirmDialog")])
        check(T + "a new relationship is revealed by itself; then one Continue", a.until("!!__t.one('[data-propose=go]')", 12000) and calls("TryRevealRelationships") == ["TryRevealRelationships()"], a.js("__t.text()")[:300])
        a.shot(os.path.join(shots, "smoke-decisions-embark.png"))
        a.js("__t.one('[data-propose=go]').click()")
        check(T + "Continue -> exactly one TryEmbark; back on the road, where the map opens by itself",
              cp_wait(lambda: calls("TryEmbark") == ["TryEmbark()"], 8) and a.until("__t.scr() === 'map'", 10000), [calls("TryEmbark"), a.js("__t.scr()")])

        # ---------- fork: picks differ -> dice ----------
        say("hostvotes differ")
        say("journey fork")
        check(T + "second fork: a new vote", decision("Which road?"))
        a.js("__t.opt('2').click()")
        check(T + "picks differ -> the dice wait for a press; no result yet", a.until("!!__t.one('#rolldice')", 8000) and not a.js("!!__t.dice()"), a.js("__t.text()")[:300])
        a.shot(os.path.join(shots, "smoke-decisions-roll.png"))
        a.js("__t.one('#rolldice').click()")
        rolled = a.until("!!__t.dice() && __t.dice().stage === 'done'", 20000)
        dice = a.js("__t.dice()")
        win = a.js("__t.q('#opts .opt.win').map(b => b.getAttribute('data-opt'))")
        check(T + "host picks another road -> the dice play on the page and land: one die per seat, a winning card", rolled and len(win) == 1 and win[0] in ("0", "2")
              and len(dice["values"]) == 2, [dice, win])
        a.shot(os.path.join(shots, "smoke-decisions-dice.png"))
        check(T + "the dice result is what the game got: exactly one more TryChooseFork, with the winning road",
              cp_wait(lambda: len(calls("TryChooseFork")) == 2, 6) and calls("TryChooseFork")[1:] == ["TryChooseFork(%s)" % (win[0] if win else "?")], calls("TryChooseFork"))
        notice = [l for l in h.all("hub: decision") if "settled (fork" in l]
        check(T + "the hub logged both forks as settled and carried out", len(notice) == 2 and all("carried out" in l for l in notice), notice)

        # ---------- a vote that crosses the decision being called off ----------
        say("hostvotes never")
        a.until("__t.scr() === 'place'", 10000)
        say("journey fork")
        check(T + "third fork: vote open", decision("Which road?"))
        a.js("window.__holdFrames = true")
        a.js("__t.opt('1').click()")
        say("journey road")                      # the coach rolls on by itself before my vote arrives
        gone = cp_wait(lambda: any("called off" in l for l in h.all("hub: decision")), 5)
        sent = a.js("__releaseFrames()")
        stale = cp_wait(lambda: any("-> stale" in l for l in h.all("hub: seat 2 vote")), 5)
        check(T + "stale vote: the decision was called off first, my late vote is refused, the game is not called",
              gone and sent >= 1 and stale and len(calls("TryChooseFork")) == 2, [gone, sent, h.all("hub: seat 2 vote")[-2:]])
        check(T + "the page says the decision was called off and returns to the road (the map)", a.until("__t.scr() === 'map'", 8000), a.js("__t.scr()"))

        # ---------- retreat: proposed from the phone, declined by the host ----------
        say("hostvotes decline")
        h.say("fight")
        check(T + "fight: my turn, with a quiet 'Suggest retreat'", a.until("__t.scr() === 'turn' && !!__t.one('#retreat:not(:disabled)')", 10000), a.js("__t.scr()"))
        a.js("__t.one('#retreat').click()")
        time.sleep(0.45)
        a.js("__t.one('#retreat').click()")
        check(T + "two taps -> ready check 'Retreat?' with 'No, keep going', me ready", decision("Retreat?") and a.until("!!__t.one('#decline') && !!__t.one('#imready')", 3000), a.js("__t.text()")[:200])
        check(T + "the host says no -> 'Host said no'; no retreat in the game; the fight goes on",
              a.until("!!__t.one('#plate') && __t.one('#plate').innerText.includes('Host said no')", 6000) and calls("TryRetreat") == []
              and a.until("__t.scr() === 'turn' || __t.scr() === 'wait'", 8000), [plate(), calls("TryRetreat"), a.js("__t.scr()")])

        # ---------- hygiene ----------
        found = a.js("sessionStorage.getItem('test.csp') || ''")
        check(T + "no Content-Security-Policy violation", found == "", found)
        errors = [l for l in a.js("__t.log()") if "error" in l.lower()]
        check(T + "no script errors in the page's debug log", not errors, errors)
        bad = [l for l in h.all() if "pump error" in l or "event error" in l or "decision error" in l or "native click error" in l]
        check(T + "the server logged no errors", not bad, bad[:3])
    except Exception as e:
        check(T + "run finished without an exception", False, repr(e))
    finally:
        if a:
            a.close()
        h.stop()
        if any(not r for r in cp.results[before:]):
            print("   --- last server lines ---")
            for l in h.all()[-40:]:
                print("   " + l)
    part = cp.results[before:]
    print("----- decisions: %d passed, %d failed -----" % (part.count(True), part.count(False)), flush=True)


def cp_wait(fn, seconds):
    end = time.time() + seconds
    while time.time() < end:
        if fn():
            return True
        time.sleep(0.05)
    return False


def default_shots():
    # Started through \\wsl.localhost\<distro>\...: put screenshots in that distro's /tmp/opencode/dd2, as the other checks do.
    parts = HERE.replace("/", "\\").split("\\")
    if HERE.startswith("\\\\") and len(parts) > 4 and parts[2].lower().startswith("wsl"):
        return "\\\\" + "\\".join(parts[2:4] + ["tmp", "opencode", "dd2"])
    return os.path.join(tempfile.gettempdir(), "opencode", "dd2")


def run_gate(exe, shots):
    """The way in when nobody accepts, then the F8 panel's New Link (the hub's RotateKey): real page, real server."""
    print("\n===== real page + real server, the way in and a new link =====", flush=True)
    T = "[gate] "
    seat = "(w => w.title + ' · ' + w.textContent)(document.getElementById('who'))"
    h = Harness(cp.free_port(), accept=False)
    a = b = None
    try:
        link = (h.wait_line("JOIN ") or "JOIN ")[5:].strip()
        if not check(T + "harness started with nobody accepting joins", bool(link and h.wait_line("READY nobody accepts", 20)), h.all()[-5:]):
            return
        a = Browser(exe)
        a.go(link)
        a.js("document.getElementById('name').value = 'Mallory'; document.getElementById('join').click()")
        check(T + "a device with the link goes straight to 'Waiting for the host to let ... in', with nothing to type",
              a.until("__t.scr() === 'pending' && __t.text().includes('Waiting for the host to let Mallory in')", 8000)
              and a.js("document.querySelectorAll('#app input').length") == 0, a.js("__t.text()"))
        h.say("fight")
        time.sleep(4.0)
        check(T + "... and there it stays while the game goes on: no seat, no view, nothing of the game on the page",
              a.js("__t.scr()") == "pending" and not h.all("is seat 2") and len(h.all("waiting for the host (")) == 1 and not a.js("__t.views()")
              and a.js("!document.getElementById('tiles') && !document.getElementById('head')"), [a.js("__t.scr()"), h.all("seat")[-3:], a.js("__t.views()")[:2]])
        a.reload()
        time.sleep(2.0)
        check(T + "a reload is the same one request, still waiting", a.until("__t.scr() === 'pending'", 6000) and not h.all("is seat 2")
              and len({l.split("token ")[-1] for l in h.all("waiting for the host (")}) == 1, h.all("waiting for the host (")[-3:])
        errors = [l for l in a.js("__t.log()") if "error" in l.lower()]
        check(T + "no script errors in the debug log", not errors, errors)
    except Exception as e:
        check(T + "run finished without an exception", False, repr(e))
    finally:
        if a: a.close()
        h.stop()

    T = "[new link] "
    h = Harness(cp.free_port())
    a = b = None
    try:
        link = (h.wait_line("JOIN ") or "JOIN ")[5:].strip()
        if not check(T + "harness started", bool(link and h.wait_line("READY", 20)), h.all()[-5:]):
            return
        a = Browser(exe)
        a.go(link)
        a.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        check(T + "a player is in, seat 2", a.until("__t.scr() === 'lobby'", 10000) and "Seat 2 · Quinn" in a.js(seat), a.js("__t.scr()"))
        token = a.js("localStorage.getItem('dd2ss.token')")
        h.say("newlink")
        fresh = (h.wait_line("NEWJOIN ", 10) or "NEWJOIN ")[8:].strip()
        check(T + "the host makes a new link: the phone is told so in plain words and stops",
              bool(fresh) and fresh != link and a.until("__t.scr() === 'bye' && __t.text().includes('The host made a new link. Ask the host for it.')", 8000), a.js("__t.text()"))
        b = Browser(exe)
        b.go(link)
        b.js("document.getElementById('name').value = 'Mallory'; document.getElementById('join').click()")
        check(T + "the old link no longer works for anyone: 'This link is no longer valid.', and the game never hears of it",
              b.until("__t.scr() === 'badlink' && __t.text().includes('This link is no longer valid.')", 25000) and not [l for l in h.all("waiting for the host (") if "Mallory" in l],
              [b.js("__t.scr()"), h.all("waiting for the host (")])
        a.go(fresh)
        # The address is the same, so the page keeps its device token (start.js, adoptKey) and the game knows it:
        # the same seat, no name asked, no second Accept. The New Link text in the panel (HostFlow.NewLinkAbout) says this.
        lets = len(h.all("auto-accept: "))
        check(T + "the same phone opens the new link: straight back in seat 2 with its old device token, no name asked",
              a.until("__t.scr() === 'lobby'", 10000) and "Seat 2 · Quinn" in a.js(seat) and a.js("localStorage.getItem('dd2ss.token')") == token, [a.js("__t.scr()"), a.js(seat)])
        time.sleep(2.5)                                    # longer than the harness waits before it accepts anyone
        check(T + "... and the host was not asked again: nobody was waiting, no second seat was made",
              len(h.all("auto-accept: ")) == lets == 1 and "Seat 3" not in a.js("__t.text()") and "Seat 2 · Quinn" in a.js(seat), [h.all("auto-accept: "), a.js("__t.text()")[:300].replace("\n", " | ")])
    except Exception as e:
        check(T + "run finished without an exception", False, repr(e))
    finally:
        for br in (a, b):
            if br: br.close()
        h.stop()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--shots", default=default_shots())
    ap.add_argument("--no-build", action="store_true", help="use the harness as it was last built")
    ap.add_argument("--only", choices=("plain", "gate", "decisions", "camp"), default="")
    ap.add_argument("--stay", action="store_true", help="do not hop to the Windows python from WSL")
    a = ap.parse_args()
    exe = next((x for x in cp.BROWSERS if os.path.exists(x)), None)
    if not exe:
        print("no Chrome, Chromium or Edge found")
        return 2
    os.makedirs(a.shots, exist_ok=True)
    if not a.no_build:
        b = subprocess.run([DOTNET, "build", PROJECT, "-nologo", "-v", "q"], capture_output=True, text=True)
        if not check("harness builds (embeds the current page)", b.returncode == 0, (b.stdout + b.stderr)[-600:]):
            return 1
    if a.only in ("", "plain"):
        run("plain", exe, a.shots)
    if a.only in ("", "gate"):
        run_gate(exe, a.shots)
    if a.only in ("", "decisions"):
        run_decisions(exe, a.shots)
    if a.only in ("", "camp"):
        run_camp(exe, a.shots)
    print("\nscreenshots in " + a.shots)
    print("RESULT: %d passed, %d failed" % (cp.results.count(True), cp.results.count(False)))
    return 0 if all(cp.results) else 1


if __name__ == "__main__":
    sys.exit(main())
