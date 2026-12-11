"""Screen-share sound test: tiny local helper (Python standard library only).

Serves sender.html (open on the gaming PC as http://localhost:8765/) and viewer.html (open on a phone on the
same Wi-Fi as http://<this PC's address>:8765/viewer), and passes WebRTC set-up messages between them.
Nothing leaves the home network: no outside servers, no installs.

    python serve.py            (Windows)   or   python3 serve.py
    python serve.py --port 9000

Stop it with Ctrl+C.
"""
import argparse
import json
import os
import re
import socket
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
PAGES = {"/": "sender.html", "/sender": "sender.html", "/viewer": "viewer.html"}
MAX_KEPT = 500
POLL_WAIT_S = 20

_lock = threading.Condition()
_queues = {"sender": [], "viewer": []}  # role -> list of (seq, data)
_seq = 0
_last_status = [0.0, ""]


def lan_ip():
    """Address of this PC on the home network (the interface used for the default route). Sends nothing."""
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        s.connect(("192.0.2.1", 9))  # TEST-NET address; connect() on UDP only picks a route, no packet goes out
        return s.getsockname()[0]
    except OSError:
        return "127.0.0.1"
    finally:
        s.close()


MDNS = re.compile(r"\b[0-9a-fA-F-]{36}\.local\b")


def with_real_address(data, client_ip, own_ip):
    """Browsers hide their own address in WebRTC candidates behind a random *.local name, which some phones
    cannot look up. We know the real address (who sent the message), so we add a copy of the candidate with it."""
    if data.get("type") != "candidate" or not isinstance(data.get("candidate"), dict):
        return [data]
    cand = data["candidate"].get("candidate") or ""
    if not MDNS.search(cand):
        return [data]
    ip = own_ip if client_ip.startswith("127.") or client_ip == "::1" else client_ip
    copy = json.loads(json.dumps(data))
    copy["candidate"]["candidate"] = MDNS.sub(ip, cand)
    return [copy, data]


def post(role, items):
    global _seq
    with _lock:
        q = _queues[role]
        for d in items:
            _seq += 1
            q.append((_seq, d))
        del q[:-MAX_KEPT]
        _lock.notify_all()


def poll(role, after):
    deadline = time.time() + POLL_WAIT_S
    with _lock:
        while True:
            got = [{"seq": s, "data": d} for s, d in _queues[role] if s > after]
            left = deadline - time.time()
            if got or left <= 0:
                return got, _seq
            _lock.wait(left)


class Handler(BaseHTTPRequestHandler):
    server_version = "ScreenshareTest/1"

    def log_message(self, fmt, *args):  # keep the console readable: only our own lines
        pass

    def _send(self, code, body, ctype="application/json"):
        raw = body if isinstance(body, bytes) else body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(raw)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        url = urlparse(self.path)
        if url.path in PAGES:
            with open(os.path.join(HERE, PAGES[url.path]), "rb") as f:
                return self._send(200, f.read(), "text/html; charset=utf-8")
        if url.path == "/info":
            ip = self.server.own_ip
            port = self.server.server_address[1]
            with _lock:
                last = _seq
            return self._send(200, json.dumps({"lanIp": ip, "viewerUrl": "http://%s:%d/viewer" % (ip, port), "last": last}))
        if url.path == "/poll":
            qs = parse_qs(url.query)
            role = (qs.get("who") or [""])[0]
            if role not in _queues:
                return self._send(400, '{"error":"who"}')
            try:
                after = int((qs.get("after") or ["0"])[0])
            except ValueError:
                after = 0
            msgs, last = poll(role, after)
            return self._send(200, json.dumps({"messages": msgs, "last": last}))
        self._send(404, '{"error":"not found"}')

    def do_POST(self):
        if urlparse(self.path).path != "/msg":
            return self._send(404, '{"error":"not found"}')
        try:
            n = int(self.headers.get("Content-Length") or 0)
            body = json.loads(self.rfile.read(min(n, 256 * 1024)) or b"{}")
            role, data = body["to"], body["data"]
            if role not in _queues or not isinstance(data, dict):
                raise ValueError
        except (ValueError, KeyError, TypeError):
            return self._send(400, '{"error":"bad message"}')
        client = self.client_address[0]
        if data.get("type") == "status":
            line = "phone %s: %s" % (client, data.get("text", ""))
            now = time.time()
            if line != _last_status[1] or now - _last_status[0] > 10:
                _last_status[:] = [now, line]
                print(time.strftime("%H:%M:%S"), line, flush=True)
        elif data.get("type") in ("hello", "offer", "answer"):
            print(time.strftime("%H:%M:%S"), "%s -> %s: %s" % (client, role, data["type"]), flush=True)
        post(role, with_real_address(data, client, self.server.own_ip))
        self._send(200, '{"ok":true}')


def main():
    ap = argparse.ArgumentParser(description="Screen-share sound test helper")
    ap.add_argument("--port", type=int, default=8765)
    args = ap.parse_args()
    try:
        sys.stdout.reconfigure(errors="replace")  # an old Windows console must not choke on a phone's text
    except (AttributeError, ValueError):
        pass
    srv = ThreadingHTTPServer(("0.0.0.0", args.port), Handler)
    srv.daemon_threads = True
    srv.own_ip = lan_ip()
    print("Screen-share sound test is running.")
    print("  On this PC, open:   http://localhost:%d/" % args.port)
    print("  On the phone, open: http://%s:%d/viewer" % (srv.own_ip, args.port))
    print("If Windows asks whether Python may use the network, allow it on private networks.")
    print("Press Ctrl+C to stop.", flush=True)
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        print("Stopped.")


if __name__ == "__main__":
    main()
