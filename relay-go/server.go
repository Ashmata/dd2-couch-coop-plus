package main

// The web side: the same routes, answers and headers as relay/src/relay.js (and relay/src/app.js for the start screen).

import (
	"net/http"
	"regexp"
	"strconv"
	"strings"
	"time"

	"github.com/gorilla/websocket"
)

var (
	reRoomPath = regexp.MustCompile(`^/g/([a-z2-7]{16})/(.*)$`)
	reIcon     = regexp.MustCompile(`^icon/[a-z0-9_]{1,64}/[a-z0-9_]{1,64}\.png$`)
	reBearer   = regexp.MustCompile(`^Bearer ([A-Za-z0-9_-]{43})$`)
	reDigits   = regexp.MustCompile(`^\d{1,9}$`)
)

// How the mod talks to the relay; a mod that says another number is told to update.
var protocolVersions = map[string]bool{"1": true}

type server struct {
	cfg *config
	hub *hub
	st  *store
	up  websocket.Upgrader
}

func newServer(cfg *config) (*server, error) {
	a, err := loadAssets(cfg.AssetsDir)
	if err != nil {
		return nil, err
	}
	return newServerWith(cfg, a)
}

func newServerWith(cfg *config, a *assets) (*server, error) {
	st, err := openStore(cfg.DataDir, cfg.Log)
	if err != nil {
		return nil, err
	}
	h, err := newHub(cfg, a, st)
	if err != nil {
		st.close()
		return nil, err
	}
	s := &server{cfg: cfg, hub: h, st: st}
	// Origin is checked by hand below (a host has none, a guest must match the relay's own address).
	s.up = websocket.Upgrader{ReadBufferSize: 4096, WriteBufferSize: 4096, CheckOrigin: func(*http.Request) bool { return true }}
	return s, nil
}

// close: say goodbye to every line (1012), then close the database cleanly.
func (s *server) close() error {
	s.hub.shutdown()
	return s.st.close()
}

var safe = map[string]string{"X-Content-Type-Options": "nosniff", "Referrer-Policy": "no-referrer", "Cache-Control": "no-store"}

func setSafe(w http.ResponseWriter) {
	for k, v := range safe {
		w.Header().Set(k, v)
	}
}

func plain(w http.ResponseWriter, status int, text string) {
	setSafe(w)
	w.Header().Set("Content-Type", "text/plain; charset=utf-8")
	w.WriteHeader(status)
	_, _ = w.Write([]byte(text))
}

func say(w http.ResponseWriter, status int, title, text string) {
	setSafe(w)
	w.Header().Set("Content-Type", "text/html; charset=utf-8")
	w.Header().Set("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'")
	w.WriteHeader(status)
	_, _ = w.Write([]byte(`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>DD2 Couch Co-op+</title>
<style>body{margin:0;min-height:100vh;display:grid;place-items:center;background:#0d0b0a;color:#d9cdb8;font:18px/1.5 Georgia,serif;text-align:center}main{padding:24px;max-width:30em}h1{color:#c8a15a;font-weight:400}</style>
<main><h1>` + title + `</h1><p>` + text + `</p></main></html>`))
}

// turnAway opens the line and closes it at once with a code the mod can read: it only sees the close code.
func (s *server) turnAway(w http.ResponseWriter, r *http.Request, code int, why string) {
	ws, err := s.up.Upgrade(w, r, nil)
	if err != nil {
		return
	}
	_ = ws.WriteControl(websocket.CloseMessage, websocket.FormatCloseMessage(code, why), time.Now().Add(5*time.Second))
	_ = ws.SetReadDeadline(time.Now().Add(2 * time.Second))
	_, _, _ = ws.ReadMessage() // wait for the answer to the goodbye, or two seconds
	_ = ws.Close()
}

func (s *server) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	path := r.URL.EscapedPath()
	socket := strings.EqualFold(r.Header.Get("Upgrade"), "websocket")
	if r.Method != http.MethodGet {
		plain(w, 405, "GET only")
		return
	}
	if s.serveApp(w, path) {
		return
	}
	if path == "/health" {
		plain(w, 200, "ok")
		return
	}
	ip := s.cfg.clientIP(r)
	lim := s.cfg.loads
	if path == "/host" || strings.HasSuffix(path, "/ws") || strings.HasPrefix(path, "/c/") {
		lim = s.cfg.calls
	}
	key := netKey(ip)
	if !lim.allow(key) {
		s.hub.limited.Add(1)
		plain(w, 429, "too many requests")
		return
	}
	if strings.HasPrefix(path, "/c/") {
		// A typed code's first half: which room? The second half stays in the fragment, which the browser keeps across the redirect.
		half := strings.ToUpper(path[3:])
		room := ""
		if reHalf.MatchString(half) {
			room = s.hub.findCode(half)
		}
		if room == "" {
			say(w, 404, "No game has that code", `Check the code, or ask the host for a new one.<br><br><a href="/">Try again</a>`)
			return
		}
		setSafe(w)
		w.Header().Set("Location", "/g/"+room+"/")
		w.WriteHeader(302)
		return
	}
	q := r.URL.Query()
	if socket && (path == "/host" || strings.HasSuffix(path, "/ws")) { // held until the line ends: host() and guest() return then
		if status, text := s.cfg.lines.take(key); status != 0 {
			s.hub.limited.Add(1)
			plain(w, status, text)
			return
		}
		defer s.cfg.lines.done(key)
	}
	if path == "/host" {
		s.host(w, r, socket, q.Get)
		return
	}
	m := reRoomPath.FindStringSubmatch(path)
	if m == nil {
		plain(w, 404, "not found")
		return
	}
	room, rest := m[1], m[2]
	switch {
	case rest == "ws":
		s.guest(w, r, socket, room, ip)
	case reIcon.MatchString(rest):
		s.icon(w, r, room, "/"+rest)
	case rest == "here": // the start screen's "Rejoin last game": is this game still on, with this link? (204 yes, 410 no)
		kid := q.Get("kid")
		page := ""
		if reKid.MatchString(kid) {
			page = s.hub.hostPage(room, kid, true)
		}
		setSafe(w)
		if s.hub.assets.known(page) {
			w.WriteHeader(204)
		} else {
			w.WriteHeader(410)
		}
	case rest != "":
		plain(w, 404, "not found")
	default:
		s.page(w, r, room)
	}
}

// The start screen and the installable app's files (relay/src/app.js).
func (s *server) serveApp(w http.ResponseWriter, path string) bool {
	a := s.hub.assets
	if rt, ok := a.app[path]; ok {
		for k, v := range rt.Headers {
			w.Header().Set(k, v)
		}
		w.WriteHeader(rt.Status)
		_, _ = w.Write([]byte(rt.Body))
		return true
	}
	if strings.HasPrefix(path, "/app/") {
		if b, ok := a.icon(path[5:]); ok {
			setSafe(w)
			w.Header().Set("Content-Type", "image/png")
			w.Header().Set("Cache-Control", "public, max-age=86400")
			w.WriteHeader(200)
			_, _ = w.Write(b)
			return true
		}
	}
	return false
}

func (s *server) host(w http.ResponseWriter, r *http.Request, socket bool, get func(string) string) {
	m := reBearer.FindStringSubmatch(r.Header.Get("Authorization"))
	_, hasOrigin := r.Header["Origin"]
	if !socket || m == nil || hasOrigin { // a web page always sends Origin; the mod does not
		plain(w, 403, "forbidden")
		return
	}
	page, kid, n := get("page"), get("kid"), get("n")
	if !reKid.MatchString(kid) || !reDigits.MatchString(n) {
		plain(w, 400, "bad request")
		return
	}
	v := get("v")
	if v == "" {
		v = "1"
	}
	if !protocolVersions[v] {
		s.turnAway(w, r, 4427, "update the mod")
		return
	}
	if !s.hub.assets.known(page) {
		s.turnAway(w, r, 4426, "unknown mod version")
		return
	}
	room := roomOf(m[1])
	num, _ := strconv.ParseUint(n, 10, 64)
	if s.hub.hostConflict(room, num) {
		plain(w, 409, "a newer start is connected")
		return
	}
	ws, err := s.up.Upgrade(w, r, nil)
	if err != nil {
		return
	}
	s.hub.attachHost(ws, room, page, kid, num)
}

func (s *server) guest(w http.ResponseWriter, r *http.Request, socket bool, room, ip string) {
	q := r.URL.Query()
	kid := q.Get("kid")
	codes, byCode := q["code"]
	code := ""
	if byCode {
		code = codes[0]
	}
	bad := !socket || r.Header.Get("Origin") != s.cfg.origin(r)
	if byCode {
		bad = bad || !reHalf.MatchString(code)
	} else {
		bad = bad || !reKid.MatchString(kid)
	}
	if bad {
		plain(w, 403, "forbidden")
		return
	}
	v := s.hub.precheck(room, kid, code, byCode)
	if v.status != 0 {
		plain(w, v.status, v.text)
		return
	}
	if v.turn != 0 {
		s.turnAway(w, r, v.turn, v.text) // a page cannot read an HTTP status, so a guest hears "no such code" (4404) and "full" or "busy" (4503) as close codes
		return
	}
	ws, err := s.up.Upgrade(w, r, nil)
	if err != nil {
		return
	}
	s.hub.attachGuest(ws, room, kid, code, byCode, ip)
}

func (s *server) icon(w http.ResponseWriter, r *http.Request, room, path string) {
	body, status := s.hub.askPicture(room, path, r.Context().Done())
	if status != 0 {
		plain(w, status, "busy")
		return
	}
	typ := pictureType(body)
	if typ == "" {
		plain(w, 404, "not found")
		return
	}
	setSafe(w)
	w.Header().Set("Content-Type", typ)
	w.Header().Set("Cache-Control", "private, max-age=3600")
	// These pictures come from whoever hosts the room. Only the room's own page may show them, so nobody can use
	// this address to put a picture of theirs on another website.
	w.Header().Set("Cross-Origin-Resource-Policy", "same-origin")
	_, _ = w.Write(body)
}

// The controller page of the host's mod version. It comes from here, never from the host. Only its own scripts may
// run; it may start the app's service worker.
func (s *server) page(w http.ResponseWriter, r *http.Request, room string) {
	page := s.hub.hostPage(room, "", false)
	if !s.hub.assets.known(page) {
		say(w, 503, "The host's game is not connected", `If they restarted the game, this link is old: ask them for a new one. Otherwise ask them to turn remote play on, then reload this page.<br><br><a href="/">Start screen</a>`)
		return
	}
	file, err := s.hub.assets.pageFile(page)
	if err != nil {
		plain(w, 500, "page missing")
		return
	}
	hashes := make([]string, 0, 3)
	for _, h := range s.hub.assets.index[page] {
		hashes = append(hashes, "'sha256-"+h+"'")
	}
	origin := s.cfg.origin(r)
	ws := "ws" + strings.TrimPrefix(origin, "http")
	setSafe(w)
	w.Header().Set("Content-Type", "text/html; charset=utf-8")
	w.Header().Set("Content-Security-Policy", "default-src 'self'; script-src "+strings.Join(hashes, " ")+"; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' "+ws+"; worker-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")
	_, _ = w.Write(file)
}
