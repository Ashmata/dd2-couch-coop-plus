"""Can the share window stay out of the host's way? (docs/screen-share.md, "The share window stays out of the way")

Windows only, standard library only. Run with the Windows Python (from WSL: /mnt/c/Python313/python.exe hidden_window_probe.py).
Nothing is installed and no setting is changed: every browser run uses a throwaway profile.

A stand-in for the game (a browser app window titled TITLE, drawing a moving square and playing a tone) is captured by
a second browser started the way the mod could start its share window:
  normal         a visible app window (the old way)
  offscreen      --window-position far off every screen
  minimized      started minimized and without focus (STARTUPINFO SW_SHOWMINNOACTIVE, as the mod does)
  min-offscreen  both
  offscreen-noactivate  off screen and started with SW_SHOWNOACTIVATE: what ShareBrowser does since 2026-12-11
  offscreen-then-min  off screen, then minimised without activation once its window exists (what ShareBrowser.Keep does)
Results on 2026-12-11 (Edge 158, Chrome 147, Windows 11): every mode picked the game window with no picker and got
"Application Audio"; off screen gave 24-29 fps; Chromium never honoured "start minimised"; minimised after start, Edge
gave 1-2 fps in 2 of 3 runs (Chrome kept 29). The focus result is noisy on a desktop in use.
Each run checks: did the share window take the keyboard focus from the window that had it; does the capture start with
no picker (the auto-select switch); do frames reach a WebRTC encoder (a loopback connection inside the page) and how
many per second; does the game's sound arrive. Prints one line per run.
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import ctypes, ctypes.wintypes as W, http.server, json, os, socket, subprocess, sys, threading, time, urllib.request
from check_page import Cdp, free_port

TITLE = "DD2 Hidden Window Probe"
BROWSERS = {
    "Edge": r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    "Chrome": r"C:\Program Files\Google\Chrome\Application\chrome.exe",
}
GAME = """<!doctype html><meta charset="utf-8"><title>%s</title><body style="margin:0;background:#211c18">
<canvas id=c width=640 height=360></canvas><script>
const g = c.getContext('2d'); let n = 0;
setInterval(() => { n++; g.fillStyle = '#211c18'; g.fillRect(0, 0, 640, 360); g.fillStyle = '#d9a441'; g.fillRect((n * 7) %% 600, 140, 60, 60); }, 33);
const a = new AudioContext(), o = a.createOscillator(), v = a.createGain(); v.gain.value = 0.12; o.frequency.value = 440; o.connect(v).connect(a.destination); o.start();
setInterval(() => a.resume(), 500);
</script>""" % TITLE
SHARE = r"""<!doctype html><meta charset="utf-8"><title>share probe</title><body>share probe<script>
const sleep = ms => new Promise(r => setTimeout(r, ms));
window.probe = async () => {
  const out = { hidden: document.visibilityState };
  let s;
  try {
    s = await navigator.mediaDevices.getDisplayMedia({ video: { displaySurface: 'window' }, audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false },
      windowAudio: 'window', systemAudio: 'include', selfBrowserSurface: 'exclude', surfaceSwitching: 'exclude', monitorTypeSurfaces: 'exclude' });
  } catch (e) { out.error = e.name + ': ' + e.message; return out; }
  const v = s.getVideoTracks()[0], a = s.getAudioTracks()[0];
  out.video = v && v.label; out.surface = v && v.getSettings().displaySurface; out.audio = a ? a.label : null;
  const p1 = new RTCPeerConnection(), p2 = new RTCPeerConnection();
  p1.onicecandidate = e => e.candidate && p2.addIceCandidate(e.candidate);
  p2.onicecandidate = e => e.candidate && p1.addIceCandidate(e.candidate);
  s.getTracks().forEach(t => p1.addTrack(t, s));
  await p1.setLocalDescription(await p1.createOffer()); await p2.setRemoteDescription(p1.localDescription);
  await p2.setLocalDescription(await p2.createAnswer()); await p1.setRemoteDescription(p2.localDescription);
  const read = async () => { let f = 0, ab = 0; (await p1.getStats()).forEach(x => { if (x.type === 'outbound-rtp' && x.kind === 'video') f = x.framesEncoded || 0; if (x.type === 'outbound-rtp' && x.kind === 'audio') ab = x.bytesSent || 0; }); return [f, ab]; };
  await sleep(2500);
  const [f0, a0] = await read(); await sleep(4000); const [f1, a1] = await read();
  out.fps = Math.round((f1 - f0) / 4 * 10) / 10; out.audioKbps = Math.round((a1 - a0) * 8 / 4000);
  out.hiddenAfter = document.visibilityState;
  s.getTracks().forEach(t => t.stop()); p1.close(); p2.close();
  return out;
};
</script>"""

user32 = ctypes.windll.user32
SW_SHOWNOACTIVATE, SW_SHOWMINNOACTIVE, STARTF_USESHOWWINDOW = 4, 7, 1


def serve():
    class H(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            body = (GAME if self.path.startswith("/game") else SHARE).encode()
            self.send_response(200); self.send_header("Content-Type", "text/html; charset=utf-8"); self.send_header("Content-Length", str(len(body)))
            self.end_headers(); self.wfile.write(body)

        def log_message(self, *a):
            pass
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    return srv.server_address[1]


def windows_of(pid):
    found = []
    def each(h, _):
        p = W.DWORD()
        user32.GetWindowThreadProcessId(h, ctypes.byref(p))
        if p.value == pid and user32.IsWindowVisible(h):
            found.append(h)
        return True
    user32.EnumWindows(ctypes.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)(each), 0)
    return found


def title(h):
    b = ctypes.create_unicode_buffer(256)
    user32.GetWindowTextW(h, b, 256)
    return b.value


def run(exe, port, mode):
    profile = throwaway.profile("dd2-hidden-probe-")
    dport = free_port()
    args = [exe, "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + profile, "--remote-debugging-port=%d" % dport,
            "--autoplay-policy=no-user-gesture-required", "--disable-background-timer-throttling", "--disable-renderer-backgrounding",
            "--disable-backgrounding-occluded-windows", "--auto-select-window-capture-source-by-title=" + TITLE, "--system-audio-capture-default_checked",
            "--window-size=480,640"]
    args.append("--window-position=-32000,-32000" if "offscreen" in mode else "--window-position=60,260")
    args.append("--app=http://127.0.0.1:%d/share" % port)
    si = subprocess.STARTUPINFO()
    if mode.startswith("min"):
        si.dwFlags |= STARTF_USESHOWWINDOW
        si.wShowWindow = SW_SHOWMINNOACTIVE
    elif mode.endswith("noactivate"):
        si.dwFlags |= STARTF_USESHOWWINDOW
        si.wShowWindow = SW_SHOWNOACTIVATE
    fg_before = user32.GetForegroundWindow()
    proc = subprocess.Popen(args, startupinfo=si, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    out = {"mode": mode}
    try:
        target = None
        for _ in range(100):
            try:
                tabs = json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % dport, timeout=2).read())
                target = next(t for t in tabs if t.get("type") == "page" and "/share" in t.get("url", ""))
                break
            except Exception:
                time.sleep(0.2)
        if not target:
            return dict(out, error="browser did not start")
        time.sleep(1.5)
        if mode.endswith("then-min"):
            for h in windows_of(proc.pid):
                user32.ShowWindow(h, SW_SHOWMINNOACTIVE)
            time.sleep(0.5)
        fg_after = user32.GetForegroundWindow()
        out["took_focus"] = fg_after != fg_before
        out["focus_now"] = title(fg_after)[:40]
        wins = windows_of(proc.pid)
        if wins:
            r = W.RECT()
            user32.GetWindowRect(wins[0], ctypes.byref(r))
            out["window"] = "minimized" if user32.IsIconic(wins[0]) else "at %d,%d" % (r.left, r.top)
        else:
            out["window"] = "no visible window of the first process (another process owns it)"
        cdp = Cdp(target["webSocketDebuggerUrl"])
        cdp.s.settimeout(30)
        try:
            r = cdp.call("Runtime.evaluate", expression="probe()", awaitPromise=True, returnByValue=True, userGesture=False)
            out.update(r.get("result", {}).get("value") or {"error": json.dumps(r)[:200]})
        except socket.timeout:
            out["error"] = "no answer within 30 s (a picker waiting for a click?)"
        return out
    finally:
        proc.kill()


def main():
    if os.name != "nt":
        print("Run this with the Windows Python.")
        return 2
    port = serve()
    game_exe = BROWSERS["Edge"] if os.path.exists(BROWSERS["Edge"]) else BROWSERS["Chrome"]
    game = subprocess.Popen([game_exe, "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + throwaway.profile("dd2-hidden-game-"),
                             "--autoplay-policy=no-user-gesture-required", "--window-position=40,40", "--window-size=660,420",
                             "--app=http://127.0.0.1:%d/game" % port], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(4)
    try:
        for name, exe in BROWSERS.items():
            if not os.path.exists(exe):
                print(name, "not installed")
                continue
            for mode in (sys.argv[1:] or ("normal", "offscreen", "offscreen-noactivate", "minimized", "min-offscreen", "offscreen-then-min")):
                print("%-6s %s" % (name, json.dumps(run(exe, port, mode))), flush=True)
    finally:
        game.kill()
    return 0


if __name__ == "__main__":
    sys.exit(main())
