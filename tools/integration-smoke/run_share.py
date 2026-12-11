#!/usr/bin/env python3
"""End-to-end check of the screen share outside the game (docs/screen-share.md): the REAL share page and controller
page against the REAL server and hub (WebHostHarness --serve-v3), with three separate headless browsers on this PC:
the host's share page (sending a test picture with a beep), a player watching from the controller page, and a
watcher on the watch link. Pictures and sound go browser to browser (WebRTC); the mod only passes the sealed set-up.

    python3 tools/integration-smoke/run_share.py [--shots DIR] [--no-build]

Exit code 0 = every check passed. Started from WSL it re-starts itself with the Windows python (see run_smoke.py).
"""
import argparse, json, os, shutil, subprocess, sys, time

if sys.platform != "win32" and any(n.startswith("WSLInterop") for n in (os.listdir("/proc/sys/fs/binfmt_misc") if os.path.isdir("/proc/sys/fs/binfmt_misc") else [])):   # the harness listens on the Windows side
    for name in ("python.exe", "/mnt/c/Python313/python.exe", "/mnt/c/Python312/python.exe", "py.exe"):
        exe = shutil.which(name) or (name if os.path.exists(name) else None)
        if exe:
            script = subprocess.run(["wslpath", "-w", os.path.abspath(__file__)], capture_output=True, text=True).stdout.strip()
            sys.exit(subprocess.call([exe, script] + sys.argv[1:]))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import run_smoke as rs           # Harness, Browser, the build and the PASS/FAIL bookkeeping

cp, check = rs.cp, rs.cp.check

# Samples the loudest moment of the received sound for a few seconds (the test picture beeps once a second).
PEAK = r"""
(async () => {
  const v = document.querySelector(%s), s = v && v.srcObject;
  if (!s || !s.getAudioTracks().length) return -1;
  const ctx = new AudioContext(); await ctx.resume();
  const an = ctx.createAnalyser(); an.fftSize = 2048;
  ctx.createMediaStreamSource(s).connect(an);
  const buf = new Float32Array(an.fftSize); let peak = 0;
  const end = Date.now() + 3500;
  while (Date.now() < end) { an.getFloatTimeDomainData(buf); for (const x of buf) peak = Math.max(peak, Math.abs(x)); await new Promise(r => setTimeout(r, 25)); }
  ctx.close();
  return peak;
})()
"""
# Outgoing video per watcher over a time window, straight from getStats (bytes sent, frame height, fps).
MEASURE = r"""
(async () => {
  const peers = [...window.shareDebug.peers.values()].filter(p => p.state === 'connected');
  const read = async p => { let o = null; (await p.pc.getStats()).forEach(x => { if (x.type === 'outbound-rtp' && x.kind === 'video') o = x; }); return o; };
  const a = await Promise.all(peers.map(read)), t0 = performance.now();
  await new Promise(r => setTimeout(r, %d));
  const b = await Promise.all(peers.map(read)), dt = performance.now() - t0;
  return JSON.stringify(peers.map((p, i) => ({ name: p.name, h: b[i] ? b[i].frameHeight || 0 : 0, fps: b[i] ? Math.round(b[i].framesPerSecond || 0) : 0,
    mbit: a[i] && b[i] ? +((b[i].bytesSent - a[i].bytesSent) * 8 / dt / 1000).toFixed(3) : 0, keys: b[i] ? b[i].keyFramesEncoded || 0 : 0,
    qp: a[i] && b[i] && b[i].framesEncoded > a[i].framesEncoded ? +((b[i].qpSum - a[i].qpSum) / (b[i].framesEncoded - a[i].framesEncoded)).toFixed(1) : null })));
})()
"""
# Real delay from drawing to showing: the test picture carries the clock (Date.now() mod 2^24 ms) as 24 black/white
# blocks along the top right; this reads them back from the shown video (same PC, same clock) every 10 ms, and counts
# each new value once (the first time it is seen).
DELAY = r"""
(async () => {
  const v = document.querySelector(SEL), c = document.createElement('canvas'); c.width = 960; c.height = 540;
  const g = c.getContext('2d', { willReadFrequently: true }), out = [], end = Date.now() + MS;
  let last = -1;
  while (Date.now() < end) {
    if (v.readyState >= 2) {
      g.drawImage(v, 0, 0, 960, 540);
      const d = g.getImageData(480, 17, 480, 1).data, bw = 20;
      let t = 0;
      for (let b = 0; b < 24; b++) { const i = 4 * Math.floor(b * bw + bw / 2); t = t * 2 + ((d[i] + d[i + 1] + d[i + 2]) / 3 > 128 ? 1 : 0); }
      if (t !== last) { last = t; const dl = (Date.now() % 16777216 - t + 16777216) % 16777216; if (dl < 5000) out.push(dl); }
    }
    await new Promise(r => setTimeout(r, 10));
  }
  out.sort((a, b) => a - b);
  return JSON.stringify({ n: out.length, med: out.length ? out[Math.floor(out.length / 2)] : null, p90: out.length ? out[Math.floor(out.length * 0.9)] : null });
})()
"""
FRAMES = "(v => v && v.getVideoPlaybackQuality ? v.getVideoPlaybackQuality().totalVideoFrames : 0)(document.querySelector(%s))"


def frames_grow(b, sel, ms=12000):
    """True when the video shows a picture and new frames keep arriving."""
    if not b.until("(v => v && v.readyState >= 2 && v.videoWidth > 0)(document.querySelector(%s))" % json.dumps(sel), ms):
        return False, 0
    first = b.js(FRAMES % json.dumps(sel))
    time.sleep(2)
    second = b.js(FRAMES % json.dumps(sel))
    return second > first + 10, second - first


def peak(b, sel):
    r = b.cdp.call("Runtime.evaluate", expression=PEAK % json.dumps(sel), awaitPromise=True, returnByValue=True, userGesture=True)
    return r.get("result", {}).get("value")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--shots", default=rs.default_shots())
    ap.add_argument("--no-build", action="store_true")
    a = ap.parse_args()
    exe = next((b for b in cp.BROWSERS if os.path.exists(b)), None)
    if not exe:
        print("no Chrome or Edge found")
        return 2
    os.makedirs(a.shots, exist_ok=True)
    if not a.no_build:
        r = subprocess.run([rs.DOTNET, "build", rs.PROJECT, "-v", "q", "-nologo"], capture_output=True, text=True)
        if not check("harness builds", r.returncode == 0, r.stdout[-600:]):
            return 1
    port = cp.free_port()
    h = rs.Harness(port, None, ["--share-test-picture"])
    host = player = watcher = None
    try:
        join, share = h.wait_line("JOIN "), h.wait_line("SHARE ")
        if not check("harness started and printed its JOIN and SHARE lines", bool(join and share and h.wait_line("READY", 20)), h.all()[-5:]):
            return 1
        link, share_url = join[5:].strip(), share[6:].strip()
        base = "http://127.0.0.1:%d" % port
        check("share link is this PC only, with its own key", share_url.startswith(base + "/share#s=") and share_url.split("#s=")[1] != link.split("#k=")[1])

        # ---------- the host's share page, sending the test picture ----------
        host = rs.Browser(exe)
        host.cdp.call("Emulation.setDeviceMetricsOverride", width=1100, height=800, deviceScaleFactor=1, mobile=False)
        host.go(share_url, wait=1.5)
        host.until("window.shareDebug.ready", 8000)
        # A click (a user gesture), as the host would: without one the browser keeps the test beep's sound engine asleep.
        host.cdp.call("Runtime.evaluate", expression="document.getElementById('testBtn').click()", userGesture=True)
        check("share page: connects to the real mod and shares the test picture",
              host.until("window.shareDebug.ready && !!window.shareDebug.stream && document.getElementById('badge').textContent.toUpperCase().includes('SHARING')", 10000),
              host.js("document.getElementById('badge').textContent + ' / ' + document.getElementById('msg').textContent"))

        # ---------- a player watches from the controller page ----------
        player = rs.Browser(exe)
        player.go(link)
        player.js("document.getElementById('name').value = 'Quinn'; document.getElementById('join').click()")
        check("player: joins and sees the Watch button", player.until("!document.getElementById('tvBtn').hidden", 12000), player.js("__t.scr()"))
        player.js("document.getElementById('tvBtn').click()")
        ok, n = frames_grow(player, "#tv video", 20000)
        check("player: the host's picture arrives and keeps moving (%d frames in 2 s)" % n, ok,
              [player.js("document.querySelector('#tv .say').textContent"), [l for l in player.js("__t.log()") if "share" in l][-6:],
               host.js("JSON.stringify([...window.shareDebug.peers.values()].map(p => [p.state, p.pc.connectionState, p.pc.iceConnectionState, p.pc.signalingState]))"),
               [l for l in h.all() if "share" in l.lower() or "watch" in l.lower()][-12:]])
        p = peak(player, "#tv video")
        check("player: the host's sound arrives (peak %.3f)" % (p or 0), isinstance(p, (int, float)) and p > 0.05, p)
        check("share page: counts the player as watching", host.until("document.body.innerText.includes('Quinn')", 5000))
        player.shot(os.path.join(a.shots, "share-e2e-player.png"))

        # ---------- a watcher on the watch link (no seat) ----------
        watcher = rs.Browser(exe)
        watcher.cdp.call("Emulation.setDeviceMetricsOverride", width=1280, height=800, deviceScaleFactor=1, mobile=False)
        watcher.go(link + "&w=1")
        watcher.js("document.getElementById('name').value = 'Sam'; document.getElementById('join').click()")
        check("watch link: accepted by the host, shows the watch page", watcher.until("__t.scr() === 'watch'", 12000), watcher.js("__t.text()")[:200])
        ok, n = frames_grow(watcher, "#watchpage video", 20000)
        check("watch link: the picture arrives (%d frames in 2 s)" % n, ok, watcher.js("document.querySelector('#watchpage .say').textContent"))
        p = peak(watcher, "#watchpage video")
        check("watch link: the sound arrives (peak %.3f)" % (p or 0), isinstance(p, (int, float)) and p > 0.05, p)
        check("watch link: shows the normal player link as a code (the real QR from the mod)",
              watcher.until("!!document.getElementById('joinqr')", 5000) and watcher.js("document.getElementById('joinlink').textContent") == link,
              watcher.js("(document.getElementById('joinlink') || {}).textContent"))
        h.say("viewers")
        line = h.wait_line("VIEWERS ", 5) or ""
        check("the host's list shows the watcher, let in and watching", ":Sam:in:watching" in line, line)
        check("the watcher has no seat: the game has one guest player", "Sam" not in json.dumps(player.js("__t.text()")))
        watcher.shot(os.path.join(a.shots, "share-e2e-watch-page.png"))

        # ---------- 4K and Auto: the test picture follows the quality (3840×2160), two watchers ----------
        def quality(q):
            host.cdp.call("Runtime.evaluate", expression="(s => { s.value = %s; s.dispatchEvent(new Event('change')); })(document.getElementById('quality'))" % json.dumps(q), userGesture=True)

        def sent():
            return host.js("JSON.stringify([...window.shareDebug.peers.values()].map(p => p.st && { name: p.name, w: p.st.w, h: p.st.h, fps: Math.round(p.st.fps), mbit: +(p.st.kbps / 1000).toFixed(2), codec: p.st.codec, hw: p.st.hw, impl: p.st.impl, why: p.st.reason, est: +(p.st.aob / 1e6).toFixed(1), level: p.level }))")

        # ---------- sound: what Opus was agreed and what it really uses ----------
        AUDIO = r"""(async () => {
          const p = [...window.shareDebug.peers.values()].find(p => p.name === 'Sam'); if (!p) return '{}';
          const read = async () => { let o = null; (await p.pc.getStats()).forEach(x => { if (x.type === 'outbound-rtp' && x.kind === 'audio') o = x; }); return o; };
          const a = await read(); await new Promise(r => setTimeout(r, 5000)); const b = await read();
          const fmtp = (p.pc.remoteDescription.sdp.match(/^a=fmtp:\d+ [^\r\n]*useinbandfec[^\r\n]*/m) || [''])[0];
          const enc = p.pc.getSenders().find(s => s.track && s.track.kind === 'audio').getParameters().encodings[0];
          return JSON.stringify({ kbps: +((b.bytesSent - a.bytesSent) * 8 / 5000).toFixed(1), fmtp, maxBitrate: enc.maxBitrate });
        })()"""
        r = host.cdp.call("Runtime.evaluate", awaitPromise=True, returnByValue=True, expression=AUDIO)
        au = json.loads(r.get("result", {}).get("value") or "{}")
        print("    sound to the watcher: %s kbit/s over 5 s (test beep: 0.25 s each second); agreed: %s; cap %s" % (au.get("kbps"), au.get("fmtp"), au.get("maxBitrate")))
        host.js("window.shareDebug.patternTone = true")
        r = host.cdp.call("Runtime.evaluate", awaitPromise=True, returnByValue=True, expression=AUDIO)
        au2 = json.loads(r.get("result", {}).get("value") or "{}")
        host.js("window.shareDebug.patternTone = false")
        print("    sound to the watcher with a steady sweeping tone (like music): %s kbit/s" % au2.get("kbps"))
        check("sound: Opus in stereo, DTX off (it would cut quiet music), under the 128 kbit/s cap",
              "stereo=1" in au.get("fmtp", "") and "usedtx=1" not in au.get("fmtp", "") and 0 < (au.get("kbps") or 0) <= 140, au)

        host.until("window.shareDebug.hw.known", 5000)
        print("    this PC's 4K hardware encoders (Media Capabilities): %s" % host.js("JSON.stringify(window.shareDebug.hw)"))

        # ---------- fit each copy to the watcher's screen: measured before (fit off) and after ----------
        def measure(label, secs=8):
            r = host.cdp.call("Runtime.evaluate", awaitPromise=True, returnByValue=True, expression=MEASURE % (secs * 1000))
            v = json.loads(r.get("result", {}).get("value") or "[]")
            print("    %-34s %s" % (label, "  |  ".join("%s %sp %s fps %.2f Mbit/s" % (x["name"], x["h"], x["fps"], x["mbit"]) for x in v)))
            return {x["name"]: x for x in v}

        host.js("window.shareDebug.patternMode = 'busy'")
        results = {}
        for q in ("normal", "uhd"):
            quality(q)
            for fit in (False, True):
                host.js("window.shareDebug.fit = %s; [...window.shareDebug.peers.values()].forEach(p => window.shareDebug._apply(p))" % ("true" if fit else "false"))
                time.sleep(6)
                results[(q, fit)] = measure("busy %s, fit %s:" % (q, "on" if fit else "off"))
        host.js("window.shareDebug.fit = true")
        for name in ("Quinn", "Sam"):
            for q in ("normal", "uhd"):
                a, b = results[(q, False)].get(name), results[(q, True)].get(name)
                if a and b:
                    print("    saving %-6s %-6s %4sp %.2f -> %4sp %.2f Mbit/s (%d%% less)" % (name, q, a["h"], a["mbit"], b["h"], b["mbit"], round(100 * (1 - b["mbit"] / a["mbit"])) if a["mbit"] else 0))
        check("fit: the small Watch box gets at most 540p even at 4K", (results[("uhd", True)].get("Quinn") or {}).get("h", 9999) <= 540, results[("uhd", True)].get("Quinn"))
        check("fit: the 1280×800 watch page gets at most 540p even at 4K", (results[("uhd", True)].get("Sam") or {}).get("h", 9999) <= 540, results[("uhd", True)].get("Sam"))
        host.js("window.shareDebug.patternMode = 'move'")

        # A 4K screen (1920×1080 CSS pixels at 2x) for the watcher: it gets the full 4K; the small box still does not.
        watcher.cdp.call("Emulation.setDeviceMetricsOverride", width=1920, height=1080, deviceScaleFactor=2, mobile=False)
        ok = watcher.until("document.querySelector('#watchpage video').videoWidth === 3840", 30000)
        check("4K: the watcher on a 4K screen receives 3840×2160, the small Watch box no more than 540p", ok and player.js("document.querySelector('#tv video').videoHeight") <= 540,
              [watcher.js("document.querySelector('#watchpage video').videoWidth"), player.js("document.querySelector('#tv video').videoHeight")])
        ok, n = frames_grow(watcher, "#watchpage video", 5000)
        check("4K: the picture keeps moving (%d frames in 2 s)" % n, ok)
        time.sleep(8)
        print("    4K, sent per guest after 10 s: %s" % sent())
        print("    4K, share page says: %s | %s" % (host.js("document.getElementById('upload').textContent"), host.js("document.getElementById('warn').textContent")))
        check("4K: the share page lists each guest's resolution, fps and bitrate",
              host.js("(t => (t.match(/\\d+×\\d+ · \\d+ fps · [\\d.]+ Mbit\\/s/g) || []).length)(document.getElementById('watchers').textContent)") == 2,
              host.js("document.getElementById('watchers').textContent"))
        quality("auto")
        check("Auto: starts at 1080p", watcher.until("document.querySelector('#watchpage video').videoWidth === 1920", 15000),
              watcher.js("document.querySelector('#watchpage video').videoWidth"))
        t0, seen = time.time(), set()
        while time.time() - t0 < 24:
            seen.add(watcher.js("document.querySelector('#watchpage video').videoWidth"))
            time.sleep(1)
        print("    Auto: widths seen at the watcher over 24 s: %s; sent now: %s" % (sorted(seen), sent()))
        check("the share page shows each guest's delay and what limits it",
              host.until("/delay ≈ \\d+ ms/.test(document.getElementById('watchers').textContent) && /their buffer\\+decode \\d+/.test(document.getElementById('watchers').textContent)", 8000),
              host.js("document.getElementById('watchers').textContent"))
        check("the small Watch box is reported as limited by its screen", "limited by their screen" in host.js("document.getElementById('watchers').textContent"),
              host.js("document.getElementById('watchers').textContent"))

        # ---------- per quality, at the 4K-screen watcher: resolution, fps, bitrate and real delay ----------
        def delay(ms=4000):
            r = watcher.cdp.call("Runtime.evaluate", awaitPromise=True, returnByValue=True, expression=DELAY.replace("SEL", json.dumps("#watchpage video")).replace("MS", str(ms)))
            return json.loads(r.get("result", {}).get("value") or "{}")

        def row(label, settle):
            time.sleep(settle)
            s = measure("", 4).get("Sam") or {}
            d = delay()
            enc = host.js("(p => p && p.st ? Math.round(p.st.enc) : null)([...window.shareDebug.peers.values()].find(p => p.name === 'Sam'))")
            codec = host.js("(p => p && p.st ? p.st.codec : '')([...window.shareDebug.peers.values()].find(p => p.name === 'Sam'))")
            line = "%-22s %5sp %3s fps %6.2f Mbit/s  QP %s  encode %s ms  delay median %s ms, 90%% %s ms (%s frames)  %s" % (
                label, s.get("h"), s.get("fps"), s.get("mbit", 0), s.get("qp"), enc, d.get("med"), d.get("p90"), d.get("n"), codec)
            print("    " + line)
            return s, d

        print("    --- per quality (moving test picture with the clock; watcher on a 4K screen; small box also watching) ---")
        table = {}
        for q in ("normal", "sharp", "sharp60", "uhd", "uhd60"):
            quality(q)
            table[q] = row(q, 8)
        quality("auto")
        table["auto"] = row("auto (after 25 s)", 25)
        check("delay is measured from the picture itself at every quality",
              all(table[q][1].get("n", 0) >= 5 and table[q][1].get("med") is not None for q in table), {q: table[q][1] for q in table})
        quality("uhd")
        row("uhd, hint motion", 8)
        host.js("window.shareDebug.patternMode = 'busy'")
        row("uhd busy, hint motion", 8)
        host.js("window.shareDebug.hintOverride = 'detail'; window.shareDebug.stream.getVideoTracks()[0].contentHint = 'detail'")
        row("uhd busy, hint detail", 8)
        host.js("window.shareDebug.patternMode = 'move'")
        row("uhd, hint detail", 8)
        host.js("window.shareDebug.hintOverride = ''; window.shareDebug.stream.getVideoTracks()[0].contentHint = 'motion'")
        print("    --- still vs moving (outgoing to the 4K-screen watcher) ---")
        for q in ("normal", "uhd"):
            quality(q)
            for mode in ("still", "move", "busy"):
                host.js("window.shareDebug.patternMode = %s" % json.dumps(mode))
                time.sleep(6)
                s = measure("", 5).get("Sam") or {}
                print("    %-7s %-6s %5sp %3s fps %6.3f Mbit/s  QP %s  key frames so far %s" % (q, mode, s.get("h"), s.get("fps"), s.get("mbit", 0), s.get("qp"), s.get("keys")))
        host.js("window.shareDebug.patternMode = 'move'")

        # ---------- a hidden watcher gets no video (sound goes on); back in view: a key frame at once ----------
        HIDE = "Object.defineProperty(document, 'visibilityState', { get: () => %s, configurable: true }); document.dispatchEvent(new Event('visibilitychange')); true"
        keys0 = (measure("before hiding:", 2).get("Sam") or {}).get("keys", 0)
        watcher.js(HIDE % "'hidden'")
        check("hidden tab: the share page pauses that watcher's video", host.until("[...window.shareDebug.peers.values()].some(p => p.name === 'Sam' && p.paused)", 5000))
        time.sleep(2)
        hid = measure("Sam's tab hidden:", 4)
        p = peak(watcher, "#watchpage video")
        check("hidden tab: no video goes out to it (%.3f Mbit/s), the small box still gets its picture" % (hid.get("Sam") or {}).get("mbit", -1),
              (hid.get("Sam") or {}).get("mbit", 1) < 0.005 and (hid.get("Quinn") or {}).get("fps", 0) > 0, hid)
        check("hidden tab: the sound still arrives (peak %.3f)" % (p or 0), isinstance(p, (int, float)) and p > 0.05, p)
        check("hidden tab: the share page says the picture is paused", "Picture paused" in host.js("document.getElementById('watchers').textContent"))
        watcher.js(HIDE % "'visible'")
        ok, n = frames_grow(watcher, "#watchpage video", 8000)
        back = measure("Sam's tab visible again:", 3)
        check("visible again: the picture resumes at once with a fresh key frame (%d frames in 2 s; key frames %s -> %s)" % (n, keys0, (back.get("Sam") or {}).get("keys")),
              n > 0 and (back.get("Sam") or {}).get("keys", 0) > keys0, back)
        quality("normal")
        check("back to Normal: 1280×720", watcher.until("document.querySelector('#watchpage video').videoWidth === 1280", 15000))

        # ---------- the host removes the watcher ----------
        vid = line.split(" ", 1)[1].split(":")[0] if " " in line else "0"
        h.say("removeviewer " + vid)
        check("host removes the watcher: their page closes with a message, the picture stops",
              watcher.until("!document.querySelector('#watchpage video') || !document.querySelector('#watchpage video').srcObject || __t.scr() !== 'watch'", 6000)
              and "stopped your watch link" in watcher.js("__t.text()"), watcher.js("__t.text()")[:200])
        ok, n = frames_grow(player, "#tv video", 5000)
        check("the player still watches", ok)

        # ---------- the host stops sharing from the game's F8 panel ----------
        h.say("stopshare")
        check("F8 Stop: the share page stops its capture and says why",
              host.until("!window.shareDebug.stream && document.getElementById('msg').textContent.includes('F8')", 6000),
              host.js("document.getElementById('msg').textContent"))
        check("host stops: the player's picture stops and says so",
              player.until("!document.querySelector('#tv video').srcObject && document.body.innerText.includes('The host stopped sharing.')", 6000),
              player.js("document.querySelector('#tv .say').textContent"))
        check("host stops: the share page sends nothing to anyone",
              host.js("!window.shareDebug.stream && window.shareDebug.peers.size === 0"))
        errs = [l for l in player.js("__t.log()") if "error" in l.lower()]
        check("no script errors in the player's page", not errs, errs)
    finally:
        for b in (host, player, watcher):
            if b:
                b.close()
        h.stop()
    print("\nRESULT: %d passed, %d failed" % (cp.results.count(True), cp.results.count(False)))
    return 0 if all(cp.results) else 1


if __name__ == "__main__":
    sys.exit(main())
