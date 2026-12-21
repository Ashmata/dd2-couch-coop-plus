"""How fast can the share browser capture a big window? (docs/screen-share.md, "Why 4K capture is slow")

Windows only, standard library only. Run with the Windows Python:
    /mnt/c/Python313/python.exe capture_size_probe.py [--secs 6] [--monitor X,Y] [--title "Window title"] [--ask 30,60,120] [--encfps 30] [--size 3840x2160] [only <name> ...]
--ask is the list of frame rates asked of the capture; --encfps limits the encoder separately ("only" must come last).
--title captures an existing window (the real game, at its main menu) instead of the stand-in.
Nothing is installed and no setting is changed: every browser run uses a throwaway profile.

A stand-in for the game (a browser app window that repaints its whole picture every frame) is put on screen at
1920x1080 and at 3840x2160 physical pixels, and captured by a second, off-screen Edge started the way the mod starts
its share window (Coop/ShareBrowser.cs), with different switches. Each run prints: the size the capture reports, the
frames a second the capture hands to the encoder ("src", from the media-source stats), the frames encoded, the
encoder and the stand-in's own frame rate. The picture goes through a loopback WebRTC connection at 1080p, H.264.

Why: the play test of 2026-12-13 (4K game window) showed src = 15-20 fps with a hardware encoder that needed 9 ms a
frame and no bandwidth limit. Chromium's DesktopCaptureDevice never spends more than half a core on capturing: the
next capture starts no sooner than twice the time the last one took (kDefaultMaximumCpuConsumptionPercentage = 50),
so a capture that takes 27 ms gives 18 fps.
"""
import sys as _sys, os as _os
_sys.path.insert(0, _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "controller-mock"))
import throwaway
import ctypes, ctypes.wintypes as W, http.server, json, os, socket, subprocess, sys, threading, time, urllib.request
from check_page import Cdp, free_port

TITLE = "DD2 Capture Size Probe"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
GAME = """<!doctype html><meta charset="utf-8"><title>%s</title><body style="margin:0;overflow:hidden;background:#000">
<canvas id=c style="display:block;width:100vw;height:100vh"></canvas><script>
const g = c.getContext('2d'); let n = 0, t0 = performance.now(), f0 = 0; window.fps = 0;
function size() { c.width = Math.round(innerWidth * devicePixelRatio); c.height = Math.round(innerHeight * devicePixelRatio); }
size(); addEventListener('resize', size);
function draw() {
  n++; const w = c.width, h = c.height;
  g.fillStyle = 'hsl(' + (n %% 360) + ',35%%,' + (12 + (n %% 7)) + '%%)'; g.fillRect(0, 0, w, h);          // the whole picture changes every frame
  for (let i = 0; i < 24; i++) { g.fillStyle = 'hsl(' + ((n * 3 + i * 15) %% 360) + ',70%%,55%%)'; g.fillRect((n * (7 + i) + i * 160) %% w, (i * h / 24) | 0, w / 9, h / 30); }
  g.fillStyle = '#fff'; g.font = (h / 12 | 0) + 'px sans-serif'; g.fillText('frame ' + n + '  ' + w + 'x' + h, w / 20, h / 2);
  const t = performance.now(); if (t - t0 >= 1000) { window.fps = Math.round((n - f0) * 1000 / (t - t0)); f0 = n; t0 = t; }
  requestAnimationFrame(draw);
}
requestAnimationFrame(draw);
</script>""" % TITLE
SHARE = r"""<!doctype html><meta charset="utf-8"><title>share probe</title><body>share probe<script>
const sleep = ms => new Promise(r => setTimeout(r, ms));
window.probe = async (fps, secs, cap1080, encFps) => {
  const out = {};
  let s;
  const video = { displaySurface: 'window', frameRate: { ideal: fps, max: fps } };
  if (cap1080) { video.width = { max: 1920 }; video.height = { max: 1080 }; }
  try {
    s = await navigator.mediaDevices.getDisplayMedia({ video, audio: false, selfBrowserSurface: 'exclude', surfaceSwitching: 'exclude', monitorTypeSurfaces: 'exclude' });
  } catch (e) { out.error = e.name + ': ' + e.message; return out; }
  const v = s.getVideoTracks()[0], set = v.getSettings();
  v.contentHint = 'motion';
  const p1 = new RTCPeerConnection(), p2 = new RTCPeerConnection();
  p1.onicecandidate = e => e.candidate && p2.addIceCandidate(e.candidate);
  p2.onicecandidate = e => e.candidate && p1.addIceCandidate(e.candidate);
  const tr = p1.addTransceiver(v, { direction: 'sendonly', streams: [s] });
  const caps = RTCRtpSender.getCapabilities('video').codecs, h264 = caps.filter(c => c.mimeType.toLowerCase() === 'video/h264');
  if (tr.setCodecPreferences && h264.length) tr.setCodecPreferences(h264.concat(caps.filter(c => c.mimeType.toLowerCase() !== 'video/h264')));
  await p1.setLocalDescription(await p1.createOffer()); await p2.setRemoteDescription(p1.localDescription);
  await p2.setLocalDescription(await p2.createAnswer());
  await p1.setRemoteDescription({ type: 'answer', sdp: p2.localDescription.sdp.replace(/^(a=fmtp:\d+ .*)$/gm, '$1;x-google-start-bitrate=6000;x-google-min-bitrate=4000;x-google-max-bitrate=8000') });
  const par = tr.sender.getParameters();
  par.encodings[0].maxBitrate = 8000000; par.encodings[0].maxFramerate = encFps || fps;
  par.encodings[0].scaleResolutionDownBy = Math.max(1, (set.height || 1080) / 1080);
  par.degradationPreference = 'maintain-framerate';
  await tr.sender.setParameters(par);
  const read = async () => { const r = { src: 0, enc: 0, impl: '', w: 0, h: 0, qlr: '', encTime: 0, dec: 0, sw: 0, sh: 0 };
    (await p1.getStats()).forEach(x => {
      if (x.type === 'media-source' && x.kind === 'video') { r.src = x.frames || 0; r.sw = x.width || 0; r.sh = x.height || 0; }
      if (x.type === 'outbound-rtp' && x.kind === 'video') { r.enc = x.framesEncoded || 0; r.impl = x.encoderImplementation || ''; r.w = x.frameWidth || 0; r.h = x.frameHeight || 0; r.qlr = x.qualityLimitationReason || ''; r.encTime = x.totalEncodeTime || 0; r.hw = x.powerEfficientEncoder; }
    });
    (await p2.getStats()).forEach(x => { if (x.type === 'inbound-rtp' && x.kind === 'video') r.dec = x.framesDecoded || 0; });
    return r; };
  await sleep(5000);
  const a = await read(); await sleep(secs * 1000); const b = await read();
  out.src_fps = Math.round((b.src - a.src) / secs * 10) / 10; out.enc_fps = Math.round((b.enc - a.enc) / secs * 10) / 10; out.dec_fps = Math.round((b.dec - a.dec) / secs * 10) / 10;
  out.captured = b.sw + 'x' + b.sh; out.sent = b.w + 'x' + b.h; out.impl = b.impl; out.hw = b.hw; out.qlr = b.qlr;
  out.enc_ms = b.enc > a.enc ? Math.round((b.encTime - a.encTime) / (b.enc - a.enc) * 10000) / 10 : null;
  s.getTracks().forEach(t => t.stop()); p1.close(); p2.close();
  return out;
};
</script>"""

user32 = ctypes.windll.user32
SW_SHOWNOACTIVATE, STARTF_USESHOWWINDOW = 4, 1
# name -> (extra switches, constrain the capture to 1080p in getDisplayMedia)
VARIANTS = [
    ("as the mod does", [], False),
    ("WgcUsingTexture", ["--enable-features=WebRtcAllowWgcUsingTexture"], False),
    ("ZeroCopyDesktopCapture", ["--enable-features=ZeroCopyDesktopCapture"], False),
    ("both features", ["--enable-features=WebRtcAllowWgcUsingTexture,ZeroCopyDesktopCapture"], False),
    ("capture asked at 1080p", [], True),
    ("both features + 1080p", ["--enable-features=WebRtcAllowWgcUsingTexture,ZeroCopyDesktopCapture"], True),
]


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


def page(dport, part):
    for _ in range(100):
        try:
            tabs = json.loads(urllib.request.urlopen("http://127.0.0.1:%d/json" % dport, timeout=2).read())
            return next(t for t in tabs if t.get("type") == "page" and part in t.get("url", ""))
        except Exception:
            time.sleep(0.2)
    return None


def window_titled(text):
    found = []
    def each(h, _):
        b = ctypes.create_unicode_buffer(256)
        user32.GetWindowTextW(h, b, 256)
        if b.value.startswith(text) and user32.IsWindowVisible(h):
            found.append(h)
        return True
    user32.EnumWindows(ctypes.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)(each), 0)
    return found[0] if found else None


def start_game(port, x, y, w, h):
    dport = free_port()
    proc = subprocess.Popen([EDGE, "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + throwaway.profile("dd2-size-game-"),
                             "--remote-debugging-port=%d" % dport, "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding",
                             "--disable-features=CalculateNativeWinOcclusion", "--window-position=%d,%d" % (x, y), "--window-size=800,600",
                             "--app=http://127.0.0.1:%d/game" % port], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    t = page(dport, "/game")
    hwnd = None
    for _ in range(50):
        hwnd = window_titled(TITLE)
        if hwnd:
            break
        time.sleep(0.2)
    if hwnd:
        user32.SetWindowPos(hwnd, 0, x, y, w, h, 0x0010 | 0x0004)   # physical pixels (this process is DPI aware); no activate, no z-order change
    time.sleep(1.5)
    r = W.RECT()
    if hwnd:
        user32.GetWindowRect(hwnd, ctypes.byref(r))
    cdp = Cdp(t["webSocketDebuggerUrl"]) if t else None
    return proc, cdp, "%dx%d" % (r.right - r.left, r.bottom - r.top)


def run(port, extra, fps, secs, cap1080, title=TITLE, enc_fps=0):
    dport = free_port()
    args = [EDGE, "--no-first-run", "--no-default-browser-check", "--user-data-dir=" + throwaway.profile("dd2-size-share-"), "--remote-debugging-port=%d" % dport,
            "--autoplay-policy=no-user-gesture-required", "--disable-background-timer-throttling", "--disable-renderer-backgrounding",
            "--disable-backgrounding-occluded-windows", "--auto-select-window-capture-source-by-title=" + title,
            "--window-size=480,640", "--window-position=" + ("60,60" if "--onscreen" in sys.argv else "-32000,-32000")]   # --onscreen: share window in view, to rule out off-screen throttling
    feats = [a for a in extra if a.startswith("--enable-features=")]
    args += extra if feats else []
    args.append("--disable-features=CalculateNativeWinOcclusion")
    args.append("--app=http://127.0.0.1:%d/share" % port)
    si = subprocess.STARTUPINFO()
    si.dwFlags |= STARTF_USESHOWWINDOW
    si.wShowWindow = SW_SHOWNOACTIVATE
    proc = subprocess.Popen(args, startupinfo=si, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        target = page(dport, "/share")
        if not target:
            return {"error": "browser did not start"}
        time.sleep(1.5)
        cdp = Cdp(target["webSocketDebuggerUrl"])
        cdp.s.settimeout(secs + 40)
        for _ in range(50):   # the page may still be loading
            if cdp.call("Runtime.evaluate", expression="typeof window.probe", returnByValue=True).get("result", {}).get("value") == "function":
                break
            time.sleep(0.2)
        try:
            r = cdp.call("Runtime.evaluate", expression="probe(%d, %d, %s, %d)" % (fps, secs, "true" if cap1080 else "false", enc_fps), awaitPromise=True, returnByValue=True, userGesture=False)
            return r.get("result", {}).get("value") or {"error": json.dumps(r)[:200]}
        except socket.timeout:
            return {"error": "no answer (a picker waiting for a click?)"}
    finally:
        proc.kill()


def main():
    if os.name != "nt":
        print("Run this with the Windows Python.")
        return 2
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        pass
    argv = sys.argv[1:]
    secs = int(argv[argv.index("--secs") + 1]) if "--secs" in argv else 6
    mx, my = (int(v) for v in argv[argv.index("--monitor") + 1].split(",")) if "--monitor" in argv else (0, 0)
    only = argv[argv.index("only") + 1:] if "only" in argv else None
    asks = [int(v) for v in argv[argv.index("--ask") + 1].split(",")] if "--ask" in argv else [30, 60]   # frame rates asked of the capture
    enc_fps = int(argv[argv.index("--encfps") + 1]) if "--encfps" in argv else 0                          # encoder limit (0 = same as asked)
    if "--size" in argv:
        sizes_arg = [tuple(int(v) for v in argv[argv.index("--size") + 1].split("x"))]
    else:
        sizes_arg = None
    sizes = sizes_arg or [(1920, 1080), (3840, 2160)]
    port = serve()
    if "--title" in argv:   # an existing window (the real game): no stand-in
        title = argv[argv.index("--title") + 1]
        for name, extra, cap1080 in VARIANTS:
            if only and not any(o.lower() in name.lower() for o in only):
                continue
            for fps in asks:
                print("window %-9s  asked %2d fps  %-26s %s" % ("(real)", fps, name, json.dumps(run(port, extra, fps, secs, cap1080, title, enc_fps))), flush=True)
        return 0
    for w, h in sizes:
        game, gcdp, real = start_game(port, mx, my, w, h)
        try:
            for name, extra, cap1080 in VARIANTS:
                if (w, h) == (1920, 1080) and not sizes_arg and name not in ("as the mod does", "WgcUsingTexture"):
                    continue
                if only and not any(o.lower() in name.lower() for o in only):
                    continue
                for fps in asks:
                    out = run(port, extra, fps, secs, cap1080, enc_fps=enc_fps)
                    try:
                        out["game_fps"] = gcdp.call("Runtime.evaluate", expression="window.fps", returnByValue=True).get("result", {}).get("value")
                    except Exception:
                        out["game_fps"] = None
                    print("window %-9s  asked %2d fps  %-26s %s" % (real, fps, name, json.dumps(out)), flush=True)
        finally:
            game.kill()
    return 0


if __name__ == "__main__":
    sys.exit(main())
