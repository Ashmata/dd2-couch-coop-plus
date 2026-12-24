#!/usr/bin/env python3
"""Takes the preview pictures of the dice on the phone: the mock host, a real headless browser, PNG files.

    python.exe dice_shots.py --out <folder>          (Windows Python and Edge; or python3 with Chrome on Linux)

Pictures (360 x 640 phone, twice as sharp):
  phone-2-dice-tumbling.png, phone-2-dice-rest.png      two players, mid-throw and landed (winner and loser marked)
  phone-4-dice-tumbling.png, phone-4-dice-rest.png      four players
  phone-tie-round.png, phone-tie-rethrow.png            a tie lies there; then only the tied dice are thrown again
  phone-away-die-waiting.png                            my die has landed, an away player's die waits for the host
  phone-roll-card.png                                   before anyone rolls
  phone-plain-fallback.png                              the same die when the face pictures have not arrived
  all-20-faces.png                                      every result at rest, on the page's panel colour
Not a check: check_page.py is. This only makes pictures to look at.
"""
import argparse, base64, json, os, subprocess, sys, time, urllib.parse, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import check_page as cp
import throwaway


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    browser = next((b for b in cp.BROWSERS if os.path.exists(b)), None)
    port, dport = cp.free_port(), cp.free_port()
    mock = subprocess.Popen([sys.executable, os.path.join(HERE, "mock_server.py"), "--port", str(port), "--key", cp.KEY, "--hold", "--start", "lobby",
                             "--approve-ms", "200", "--hello-deadline", "2"], stdout=subprocess.DEVNULL)
    proc = subprocess.Popen([browser, "--headless=new", "--disable-gpu", "--no-first-run", "--no-sandbox", "--hide-scrollbars",
                             "--disable-background-timer-throttling", "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding",
                             "--host-resolver-rules=MAP %s 127.0.0.1" % cp.PAGE_HOST, "--remote-debugging-port=%d" % dport,
                             "--user-data-dir=" + throwaway.profile("dd2ss-dice-shots-"), "about:blank"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    at = "http://127.0.0.1:%d" % port

    def ctl(**kw):
        return json.loads(urllib.request.urlopen(at + "/ctl?" + urllib.parse.urlencode(kw), timeout=5).read())

    try:
        target = None
        for _ in range(150):
            try:
                target = next(t for t in json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % dport, timeout=2).read()) if t.get("type") == "page")
                ctl()
                break
            except Exception:
                time.sleep(0.2)
        cdp = cp.Cdp(target["webSocketDebuggerUrl"])
        cdp.call("Page.enable")
        cdp.call("Runtime.enable")
        try:
            cdp.call("Emulation.setFocusEmulationEnabled", enabled=True)
        except Exception:
            pass
        cdp.call("Emulation.setDeviceMetricsOverride", width=360, height=640, deviceScaleFactor=2, mobile=True)

        def until(expr, ms=6000):
            return cdp.js("__t.until(() => (%s), %d)" % (expr, ms))

        def shot(name):
            with open(os.path.join(a.out, name), "wb") as f:
                f.write(base64.b64decode(cdp.call("Page.captureScreenshot", format="png")["data"]))
            print("wrote " + name, flush=True)

        def show_dice():
            cdp.js("(e => e && e.scrollIntoView({ block: 'center' }))(document.getElementById('dice') || document.getElementById('rollcard'))")

        cdp.call("Page.navigate", url="http://%s:%d/#k=%s" % (cp.PAGE_HOST, port, cp.KEY))
        time.sleep(1.0)
        cdp.js(cp.HELPERS)
        cdp.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        assert until("__t.scr() === 'lobby'", 8000), cdp.js("__t.scr()")
        ctl(goto="lobby", decide="off", place="off", linger=9000, dpartner="none")

        def split(dice, mine="1", others=(("hostpick", "0"),), at="fork2", **more):
            """A vote where the picks differ, up to the Roll button."""
            ctl(decide="off")
            until("__t.scr() !== 'decision'", 12000)
            ctl(clear=1, dmode="ok", ddelay=0, dice=dice, **more)
            ctl(decide=at)
            assert until("__t.scr() === 'decision' && __t.opts().length > 0"), cdp.js("__t.scr()")
            cdp.js("__t.opt(%s).click()" % json.dumps(mine))
            for k, v in others:
                ctl(**{k: v})
            assert until("!!__t.one('#rolldice')"), cdp.js("__t.text()")

        def roll(mid, rest):
            show_dice()
            cdp.js("__t.one('#rolldice').click()")
            until("!!__t.dice() && __t.q('#dice .die.air').length > 0", 3000)
            show_dice()
            time.sleep(0.75)
            if mid: shot(mid)
            until("__t.dice().stage !== 'tumble'", 6000)
            time.sleep(0.5)
            show_dice()
            if rest: shot(rest)

        until("window.dd2dice && dd2dice.art()", 1)
        split("9:17", seat3=0, seat4=0, hostaway=0)
        show_dice(); time.sleep(0.4)
        until("dd2dice.art()", 3000)
        shot("phone-roll-card.png")
        roll("phone-2-dice-tumbling.png", "phone-2-dice-rest.png")

        split("6:20:9:13", seat3=1, seat4=1, others=(("hostpick", "0"), ("seat3pick", "0"), ("seat4pick", "1")))
        roll("phone-4-dice-tumbling.png", "phone-4-dice-rest.png")

        split("15:15:4,3:11", seat4=0, at="fork", others=(("hostpick", "0"), ("seat3pick", "2")))
        roll(None, "phone-tie-round.png")
        until("!!__t.one('#rolldice')")
        roll("phone-tie-rethrow.png", None)

        split("12:7", seat3=0, hostaway=1)
        roll(None, None)
        until("__t.dice().stage === 'part'")
        time.sleep(0.4)
        show_dice()
        shot("phone-away-die-waiting.png")

        ctl(hostaway=0, diceart=0)
        cdp.call("Page.reload")
        time.sleep(1.5)
        cdp.js(cp.HELPERS)
        until("__t.scr() === 'decision' && !!__t.dice()", 12000)
        time.sleep(0.4)
        show_dice()
        shot("phone-plain-fallback.png")
        ctl(diceart=1, decide="off")
        cdp.call("Page.reload")
        time.sleep(1.5)
        cdp.js(cp.HELPERS)
        until("__t.scr() === 'lobby'", 12000)

        # every result at rest
        cdp.js("""(async () => {
          dd2dice.paint('warm', 1, 1, 10);
          await __t.until(() => dd2dice.art(), 4000);
          const box = document.createElement('div');
          box.id = 'allfaces';
          box.style.cssText = 'position:fixed;inset:0;z-index:99999;background:#1b1511;display:grid;grid-template-columns:repeat(4,90px);grid-auto-rows:122px;justify-content:center;align-content:center;';
          for (let n = 1; n <= 20; n++) {
            const cell = document.createElement('div'), c = dd2dice.paint('sheet|0|1|' + n, n, 1, 38), cap = document.createElement('div');
            cell.style.cssText = 'position:relative;';
            c.style.cssText += 'position:absolute;left:50%;top:44px;transform:translate(-50%,-50%);';
            cap.textContent = n; cap.style.cssText = 'position:absolute;left:0;right:0;top:92px;text-align:center;font:800 16px Georgia,serif;color:#cfc4b4;';
            cell.append(c, cap); box.append(cell);
          }
          document.body.append(box);
        })()""")
        time.sleep(0.4)
        shot("all-20-faces.png")
    finally:
        proc.terminate()
        mock.terminate()


if __name__ == "__main__":
    main()
