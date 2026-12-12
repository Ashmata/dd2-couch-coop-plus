"""Can the browser's share picker be skipped, with the window's own sound? (docs/screen-share.md, "No picker")

Windows only, standard library only. Run with the Windows Python (from WSL: /mnt/c/Python313/python.exe picker_probe.py).
Nothing is installed and no setting is changed: every browser run uses a throwaway profile that is deleted afterwards.

What it does:
1. Opens a small window titled "DD2 Picker Probe Window" that plays a quiet tone (a stand-in for the game).
2. Serves a probe page on http://127.0.0.1 and starts Chrome and Edge with a throwaway profile and these switches:
     --auto-select-window-capture-source-by-title=DD2 Picker Probe Window
     --system-audio-capture-default_checked        (only in some runs; the underscore is how Chromium spells it)
3. The page calls getDisplayMedia({windowAudio: "window", ...}) like the share page. If the picker still appears,
   nobody presses it and the run times out ("picker shown").
4. Prints what came back: the window chosen, the sound track and whether it carried the tone.
With --decoy: proves a window titled "Darkest Dungeon II – decoy", opened first, is not picked once the game window has
the mod's unique share title (see decoy_check).
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import http.server, json, math, os, socket, struct, subprocess, sys, tempfile, threading, time, urllib.request, wave

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "controller-mock"))
from check_page import Cdp, free_port

TITLE = "DD2 Picker Probe Window"
BROWSERS = {
    "Chrome": r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    "Edge": r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
}
PAGE = r"""<!doctype html><meta charset="utf-8"><title>probe</title><body>probe<script>
window.probe = async (opts) => {
  const out = {};
  try {
    const s = await navigator.mediaDevices.getDisplayMedia(opts);
    const v = s.getVideoTracks()[0], a = s.getAudioTracks()[0];
    out.video = v ? { label: v.label, settings: v.getSettings() } : null;
    out.audio = a ? { label: a.label, settings: a.getSettings() } : null;
    if (a) {
      const ctx = new AudioContext(); await ctx.resume();
      const an = ctx.createAnalyser(); an.fftSize = 2048;
      ctx.createMediaStreamSource(new MediaStream([a])).connect(an);
      const buf = new Float32Array(2048); let peak = 0;
      for (let i = 0; i < 80; i++) { await new Promise(r => setTimeout(r, 50)); an.getFloatTimeDomainData(buf); for (const x of buf) peak = Math.max(peak, Math.abs(x)); }
      out.peak = Math.round(peak * 1000) / 1000;
    }
    s.getTracks().forEach(t => t.stop());
  } catch (e) { out.error = e.name + ': ' + e.message; }
  return out;
};
</script>"""
OPTS = {"video": {"displaySurface": "window"}, "audio": {"echoCancellation": False, "noiseSuppression": False, "autoGainControl": False,
        "suppressLocalAudioPlayback": False}, "windowAudio": "window", "systemAudio": "include", "selfBrowserSurface": "exclude",
        "surfaceSwitching": "exclude"}


def tone_file():
    path = os.path.join(tempfile.gettempdir(), "dd2-probe-tone.wav")
    with wave.open(path, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(22050)
        w.writeframes(b"".join(struct.pack("<h", int(6000 * math.sin(2 * math.pi * 440 * i / 22050))) for i in range(22050)))
    return path


def window_with_tone(title=TITLE, tone=True, name="dd2_probe_window.py", pos="+40+40"):
    """A separate windowless process (pythonw) with a small window titled TITLE that loops a quiet 440 Hz tone, like the game.
    The title is only in a script file, never on a command line: a terminal showing the command line would match it too."""
    code = ("import tkinter, winsound\n"
            "r = tkinter.Tk(); r.title(%r); r.geometry('360x120%s')\n"
            "tkinter.Label(r, text='DD2 Couch Co-op+ picker probe window. It closes by itself.', wraplength=330).pack(expand=1)\n"
            + ("winsound.PlaySound(%r, winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_LOOP)\n" % tone_file() if tone else "")
            + "r.after(240000, r.destroy); r.mainloop()\n") % (title, pos)
    script = os.path.join(tempfile.gettempdir(), name)
    with open(script, "w", encoding="utf-8") as f:
        f.write(code)
    pyw = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
    return subprocess.Popen([pyw if os.path.exists(pyw) else sys.executable, script])


TONE_PAGE = """<!doctype html><meta charset="utf-8"><title>%s</title><body style="background:#211c18;color:#eee">
Stand-in for the game: plays a 440 Hz tone. Closes by itself.<script>
const c = new AudioContext(), o = c.createOscillator(), g = c.createGain(); g.gain.value = 0.15;
o.frequency.value = 440; o.connect(g).connect(c.destination); o.start();
setInterval(() => c.resume(), 500);
</script>""" % TITLE


def tone_window(port):
    """A second, separate browser (own throwaway profile) in app mode: a window titled TITLE whose own sound is a tone.
    Its audio is an ordinary app audio stream, as the game's is."""
    exe = BROWSERS["Edge"] if os.path.exists(BROWSERS["Edge"]) else BROWSERS["Chrome"]
    profile = throwaway.profile("dd2-picker-tone-")
    return subprocess.Popen([exe, "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + profile, "--autoplay-policy=no-user-gesture-required",
                             "--window-position=40,40", "--window-size=420,160", "--app=http://127.0.0.1:%d/tone" % port],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def serve():
    class H(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            body = (TONE_PAGE if self.path.startswith("/tone") else PAGE).encode()
            self.send_response(200); self.send_header("Content-Type", "text/html; charset=utf-8"); self.send_header("Content-Length", str(len(body)))
            self.end_headers(); self.wfile.write(body)

        def log_message(self, *a):
            pass
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    return srv.server_address[1]


def window_title(result):
    """The title of the window the browser captured, from the "window:<handle>:0" label (Windows window handle)."""
    try:
        import ctypes
        hwnd = int(result["video"]["label"].split(":")[1])
        n = ctypes.windll.user32.GetWindowTextLengthW(hwnd)
        b = ctypes.create_unicode_buffer(n + 1)
        ctypes.windll.user32.GetWindowTextW(hwnd, b, n + 1)
        return b.value
    except Exception as e:
        return "?" + str(e)


def running(exe):
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq " + os.path.basename(exe), "/NH"], capture_output=True, text=True).stdout
    return os.path.basename(exe).lower() in out.lower()


def run(name, exe, port, flags, headless, opts=None, gesture=True):
    profile = throwaway.profile("dd2-picker-probe-")
    dport = free_port()
    args = [exe, "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + profile, "--remote-debugging-port=%d" % dport,
            "--autoplay-policy=no-user-gesture-required"] + flags
    args += ["--headless=new"] if headless else ["--window-position=60,260", "--window-size=700,400"]
    proc = subprocess.Popen(args + ["about:blank"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        target = None
        for _ in range(100):
            try:
                tabs = json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % dport, timeout=2).read())
                target = next(t for t in tabs if t.get("type") == "page")
                break
            except Exception:
                time.sleep(0.2)
        if not target:
            return {"error": "browser did not start"}
        cdp = Cdp(target["webSocketDebuggerUrl"])
        cdp.s.settimeout(25)
        cdp.call("Page.enable")
        cdp.call("Page.navigate", url="http://127.0.0.1:%d/" % port)
        time.sleep(1.5)
        try:
            r = cdp.call("Runtime.evaluate", expression="probe(%s)" % json.dumps(opts or OPTS), awaitPromise=True, returnByValue=True, userGesture=gesture)
            r.setdefault("result", {})
            if isinstance(r["result"].get("value"), dict):
                r["result"]["value"]["window_title_seen"] = window_title(r["result"]["value"])
            return r["result"].get("value") or {"error": json.dumps(r)[:300]}
        except socket.timeout:
            return {"error": "no answer within 25 s: the picker was shown and waited for a click"}
    finally:
        proc.kill()


def decoy_check():
    """The 2026-12-11 bug: the switch matches any title that CONTAINS the text, so a window like "Darkest Dungeon II – decoy"
    (a browser tab, Explorer on the game folder, Steam) could be picked. The mod now gives the game window a unique title
    ("Darkest Dungeon II - DD2CC <8 random>") while the share starts. Here the decoy opens FIRST, then the stand-in game
    window with the unique title; every browser must capture the stand-in. A control run with the plain title shows
    which one the loose match takes. Exit code 1 if a decoy is ever picked with the unique title."""
    import secrets
    unique = "Darkest Dungeon II - DD2CC " + "".join(secrets.choice("abcdefghijklmnopqrstuvwxyz0123456789") for _ in range(8))
    decoy = window_with_tone("Darkest Dungeon II \u2013 decoy", False, "dd2_probe_decoy.py", "+40+200")
    time.sleep(2)
    game = window_with_tone(unique, True, "dd2_probe_game.py", "+420+200")
    time.sleep(3)
    port = serve()
    bad = 0
    try:
        for name, exe in BROWSERS.items():
            if not os.path.exists(exe):
                print("%-6s not installed" % name)
                continue
            for label, title in (("unique title", unique), ("control: plain title", "Darkest Dungeon II")):
                r = run(name, exe, port, ["--auto-select-window-capture-source-by-title=" + title, "--system-audio-capture-default_checked"], False)
                seen = r.get("window_title_seen") if isinstance(r, dict) else None
                ok = seen == unique
                if label == "unique title" and not ok:
                    bad += 1
                print("%-6s %-22s picked %r -> %s" % (name, label, seen, "game" if ok else "NOT the game" if seen else r.get("error")), flush=True)
    finally:
        game.kill(); decoy.kill()
    print("\nDecoy picked with the unique title: %d time(s)" % bad)
    return 1 if bad else 0


def main():
    if os.name != "nt":
        print("Run this with the Windows Python.")
        return 2
    if "--decoy" in sys.argv:
        return decoy_check()
    sel = "--auto-select-window-capture-source-by-title=" + TITLE
    plans = [
        ("auto-select + sound on by default", [sel, "--system-audio-capture-default_checked"], False),
        ("auto-select only", [sel], False),
        ("auto-select + sound on, headless", [sel, "--system-audio-capture-default_checked"], True),
        # Control: the whole PC's sound. If the tone shows up here but not above, the tone plays and only the window's sound is missing.
        ("control: whole-PC sound", [sel, "--system-audio-capture-default_checked"], False, dict(OPTS, windowAudio="system")),
        # Without a click on the page first (a page that starts sharing as soon as it opens).
        ("no click on the page first", [sel, "--system-audio-capture-default_checked"], False, None, False),
    ]
    if "--quick" in sys.argv:
        plans = plans[-1:]
    port = serve()
    win = tone_window(port) if "--tk" not in sys.argv else window_with_tone()
    time.sleep(4)
    report = []
    try:
        for name, exe in BROWSERS.items():
            if not os.path.exists(exe):
                report.append((name, "-", {"error": "not installed"}))
                continue
            version = os.listdir(os.path.dirname(exe))
            was = running(exe)
            for label, flags, headless, *more in plans:
                r = run(name, exe, port, flags, headless, more[0] if more else None, more[1] if len(more) > 1 else True)
                r["already_running_before"] = was
                report.append((name, label, r))
                print("%-6s %-36s %s" % (name, label, json.dumps(r)), flush=True)
    finally:
        win.kill()
    good = [x for x in report if isinstance(x[2], dict) and x[2].get("audio") and (x[2].get("peak") or 0) > 0.02]
    print("\nRuns with the window's own sound and no picker: %d of %d" % (len(good), len(report)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
