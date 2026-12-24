"""The screen share part of the mock (docs/screen-share.md): stands in for CoopHub's Hub/ScreenShare.cs and Hub/Viewers.cs.

The host's share page (/share#s=<share key>) connects with its own key; the mock passes the WebRTC set-up messages
between it and the controller pages that watch, as the mod does. Watchers (role "watch" in the hello) get no seat.
Only what the page checks need: no Accept list for watchers here (the mock's usual approve timer lets them in).
"""
import re
import threading
import sealed

STOPPED = "The host stopped sharing."
NOT_ON = "The host is not sharing right now."
MAX = 6


class ShareMock:
    def __init__(self):
        self.share_key = sealed.new_key()
        self.share_conn = None
        self.share = {"on": False, "audio": False, "app": False}
        self.watches = {}            # w -> controller connection
        self.next_w = 1
        self.resumed = 0             # pictures that went on after their line dropped (Hub/ScreenShare.cs, WatchKeepMs)
        self.block = False           # True: drop every network candidate, so no direct connection can form
        self.log = {"share_hellos": 0, "share_states": [], "watch_asks": [], "peer_states": [], "qr_asks": 0,
                    "autofail": [], "notgame": [], "stats": [], "wstat": {}, "slog": []}

    # ----- from the host's share page -----
    def opened(self, c):
        c.share = True
        c.chan = sealed.Channel(self.share_key, False)
        c.send({"type": "hi", "protocol": 3, "sid": c.chan.local_id(), "share": True})

    def from_share(self, g, c, m):
        t = m.get("type")
        if t == "hello":
            if m.get("role") != "share" or m.get("peer") != c.chan.local_id():
                return c.close(1008)
            old = self.share_conn
            if old is not None and old is not c and old.alive:
                old.send({"type": "bye", "message": "The screen share was opened in another tab."})
                old.close()
            self.share_conn = c
            self.log["share_hellos"] += 1
            c.send({"type": "sharewelcome", "echo": c.chan.peer_id(), "max": MAX, "ice": []})
        elif c is not self.share_conn:
            return
        elif t == "ping":
            c.send({"type": "pong", "n": m.get("n")})
        elif t == "state":
            self.log["share_states"].append({k: m.get(k) for k in ("on", "audio", "app", "surface", "src", "q")})
            self.share = {"on": m.get("on") is True, "audio": m.get("audio") is True, "app": m.get("app") is True}
            if not self.share["on"]:
                self.end_all(g, STOPPED)
            self.push(g)
        elif t == "peer":
            self.log["peer_states"].append(m.get("state"))
        elif t in ("autofail", "notgame"):                  # as ScreenShare.cs: F8 says why (the bridge closes the window)
            self.log[t].append(str(m.get("why") or "")[:120])
        elif t == "stats":                                  # for the F8 panel: quality, what goes out, a warning
            self.log["stats"] = (self.log["stats"] + [{k: m.get(k) for k in ("q", "up", "warn")}])[-5:]
        elif t == "wstat":
            self.log["wstat"][str(m.get("w"))] = str(m.get("line") or "")[:200]
        elif t == "slog":                                   # diagnostics for the game log (the mod limits and cleans them)
            if m.get("k") in ("env", "cap", "watch", "change"):
                self.log["slog"].append({"k": m.get("k"), "w": m.get("w"), "line": str(m.get("line") or "")[:700]})
                self.log["slog"] = self.log["slog"][-200:]
        elif t == "rtc":
            w, kind = m.get("w"), m.get("kind")
            guest = self.watches.get(w)
            if guest is None:
                return
            if kind == "offer":
                guest.send({"type": "rtc", "w": w, "kind": "offer", "sdp": m.get("sdp"), "ice": []})
            elif kind == "cand" and not self.block:
                guest.send({"type": "rtc", "w": w, "kind": "cand", "c": m.get("c") or "", "mid": m.get("mid"), "ml": m.get("ml")})
            elif kind == "end":
                del self.watches[w]
                guest.send({"type": "rtc", "w": w, "kind": "end", "why": STOPPED})
                self.push(g)

    def closed(self, g, c):
        if c is self.share_conn:
            self.share_conn = None
            self.share = {"on": False, "audio": False, "app": False}
            self.end_all(g, STOPPED)
            self.push(g)
            return
        for w in [w for w, x in self.watches.items() if x is c]:      # kept a moment, as the hub does (shorter here)
            def end(w=w):
                if self.watches.get(w) is c:
                    del self.watches[w]
                    if self.share_conn:
                        self.share_conn.send({"type": "gone", "w": w, "why": "left"})
            timer = threading.Timer(6, end)
            timer.daemon = True
            timer.start()

    # ----- from controller pages -----
    def from_guest(self, g, c, m):
        """True when the message was a screen share one."""
        t = m.get("type")
        if t not in ("watch", "rtc", "qr"):
            return False
        if c.status not in ("seated", "watch"):
            return True
        mine = [w for w, x in self.watches.items() if x is c]
        if t == "watch":
            self.log["watch_asks"].append(m.get("on") is True)
            if m.get("on") is True:
                if not self.share_conn or not self.share["on"]:
                    c.send({"type": "sharenote", "ok": False, "text": NOT_ON})
                    return True
                old = [w for w, x in self.watches.items() if x is not c and not x.alive and x.token == c.token]
                if m.get("keep") in old:                    # the same device is back and its picture still runs
                    self.watches[m["keep"]] = c
                    self.resumed += 1
                    c.send({"type": "sharenote", "ok": True, "text": ""})
                    return True
                for w in mine + old:                        # as the hub: asking again restarts the watch
                    del self.watches[w]
                    self.share_conn.send({"type": "gone", "w": w, "why": "watching again"})
                if not self.share_conn or not self.share["on"]:
                    c.send({"type": "sharenote", "ok": False, "text": NOT_ON})
                    return True
                w = self.next_w
                self.next_w += 1
                self.watches[w] = c
                self.share_conn.send({"type": "want", "w": w, "seat": 2 if c.status == "seated" else 0, "name": c.name,
                                      "remote": False, "viewer": c.status == "watch"})
                c.send({"type": "sharenote", "ok": True, "text": "Connecting to the host's screen…"})
            else:
                for w in mine:
                    del self.watches[w]
                    if self.share_conn:
                        self.share_conn.send({"type": "gone", "w": w, "why": "stopped"})
            self.push(g)
        elif t == "rtc":
            w, kind = m.get("w"), m.get("kind")
            if w not in mine or not self.share_conn:
                return True
            if kind == "answer":
                self.share_conn.send({"type": "rtc", "w": w, "kind": "answer", "sdp": m.get("sdp")})
            elif kind == "cand" and not self.block:
                self.share_conn.send({"type": "rtc", "w": w, "kind": "cand", "c": m.get("c") or "", "mid": m.get("mid"), "ml": m.get("ml")})
            elif kind == "view" and all(isinstance(m.get(k), int) and 1 <= m.get(k) <= 8192 for k in ("vw", "vh")):   # as ScreenShare.cs
                v = {"type": "rtc", "w": w, "kind": "view", "vw": m["vw"], "vh": m["vh"]}
                if isinstance(m.get("ms"), int) and 0 <= m["ms"] <= 60000:
                    v["ms"] = m["ms"]
                if m.get("show") in (0, 1):
                    v["show"] = m["show"]
                # the watcher's own decoding report, field by field, as ScreenShare.cs
                for k, hi in (("fps", 1000), ("drop", 1000000)):
                    if isinstance(m.get(k), int) and 0 <= m[k] <= hi:
                        v[k] = m[k]
                if m.get("dec") in ("h264", "vp8", "vp9", "av1", "h265"):
                    v["dec"] = m["dec"]
                if m.get("dhw") in (0, 1) and not isinstance(m.get("dhw"), bool):
                    v["dhw"] = m["dhw"]
                if isinstance(m.get("dimpl"), str) and re.fullmatch(r"[A-Za-z0-9._ \-]{1,32}", m["dimpl"]):
                    v["dimpl"] = m["dimpl"]
                if m.get("ua") in ("chrome", "firefox", "safari", "edge", "other"):
                    v["ua"] = m["ua"]
                if m.get("mob") in (0, 1):
                    v["mob"] = m["mob"]
                self.share_conn.send(v)
        elif t == "qr" and c.status == "watch":
            self.log["qr_asks"] += 1
            base = str(m.get("base") or "")[:300]
            n = 21                                          # a stand-in pattern of the right shape, not a real code
            rows = ["".join("1" if (x * y + x + y) % 3 == 0 or x < 7 and y < 7 else "0" for x in range(n)) for y in range(n)]
            c.send({"type": "joinqr", "link": base + "#k=" + sealed.key_text(g.key), "size": n, "rows": rows})
        return True

    def end_all(self, g, why):
        for w, guest in list(self.watches.items()):
            guest.send({"type": "rtc", "w": w, "kind": "end", "why": why})
        self.watches.clear()

    def state(self):
        return {"type": "share", "on": self.share["on"], "audio": self.share["audio"], "app": self.share["app"],
                "watching": len(self.watches), "max": MAX}

    def push(self, g):
        out = self.state()
        for x in list(g.conns):
            if x.alive and not getattr(x, "share", False) and x.status in ("seated", "watch"):
                x.send(out)

    def tell(self, c):
        """A phone seated just now hears the share state at once, as CoopHub does (its _shareTold per connection)."""
        if self.share_conn is not None or self.share["on"]:
            c.send(self.state())

    def kick(self, g, w=None):
        """The host removed a watcher (or every one): their picture stops."""
        for ww, guest in list(self.watches.items()):
            if w is None or ww == w:
                del self.watches[ww]
                guest.send({"type": "rtc", "w": ww, "kind": "end", "why": "The host stopped your video."})
                if self.share_conn:
                    self.share_conn.send({"type": "gone", "w": ww, "why": "removed"})
        self.push(g)
