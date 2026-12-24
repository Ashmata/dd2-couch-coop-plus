package main

import (
	"bytes"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"testing"
	"testing/fstest"
	"time"

	"github.com/gorilla/websocket"
)

const (
	testPage   = "aaaaaaaaaaaaaaaa"
	testKid    = "BBBBBBBBBBB"
	testRoom   = "ciiglmtgdgy7kjy7"                             // roomOf(testSecret), worked out with relay/src/relay.js's rule
)

var testSecret = strings.Repeat("L", 43)

var testPNG = append([]byte{137, 'P', 'N', 'G', 13, 10, 26, 10}, bytes.Repeat([]byte{1}, 20)...)

func testAssets() *assets {
	fs := fstest.MapFS{
		"pages/index.json":          {Data: []byte(`{"` + testPage + `":["h1=","h2="]}`)},
		"pages/" + testPage + ".html": {Data: []byte("<html>controller</html>")},
		"pages/app/icon-192.png":    {Data: testPNG},
		"app.json": {Data: []byte(`{"/":{"status":200,"headers":{"content-type":"text/html; charset=utf-8","content-security-policy":"default-src 'none'"},"body":"start"},
			"/offline":{"status":200,"headers":{},"body":"off"},"/app.webmanifest":{"status":200,"headers":{},"body":"{}"},"/sw.js":{"status":200,"headers":{},"body":"//"}}`)},
	}
	a, err := loadAssetsFS(fs)
	if err != nil {
		panic(err)
	}
	return a
}

type opts struct {
	idle, age time.Duration
	calls     int
	lines     int // per address
	ipHeader  string
}

type rig struct {
	t    *testing.T
	dir  string
	srv  *server
	ts   *httptest.Server
	opts opts
}

func (r *rig) config() *config {
	o := r.opts
	if o.idle == 0 {
		o.idle = time.Hour
	}
	if o.age == 0 {
		o.age = 24 * time.Hour
	}
	if o.calls == 0 {
		o.calls = 1000
	}
	if o.ipHeader == "" {
		o.ipHeader = "none"
	}
	return &config{DataDir: r.dir, IPHeader: o.ipHeader, RoomIdle: o.idle, RoomAge: o.age, CallsPerMin: o.calls, LoadsPerMin: 100000, Tick: 50 * time.Millisecond,
		Log:   slog.New(slog.NewTextHandler(io.Discard, nil)),
		calls: newLimiter(o.calls, time.Minute), loads: newLimiter(100000, time.Minute), lines: newLines(3000, o.lines)}
}

// start (or restart) the relay on the same data folder.
func (r *rig) start() {
	r.t.Helper()
	srv, err := newServerWith(r.config(), testAssets())
	if err != nil {
		r.t.Fatal(err)
	}
	r.srv, r.ts = srv, httptest.NewServer(srv)
}

func (r *rig) stop() {
	srv := r.srv
	r.srv = nil
	if err := srv.close(); err != nil { // says goodbye (1012) to every line first
		r.t.Error(err)
	}
	r.ts.CloseClientConnections()
	r.ts.Close()
}

func newRig(t *testing.T, o opts) *rig {
	r := &rig{t: t, dir: t.TempDir(), opts: o}
	r.start()
	t.Cleanup(func() {
		if r.srv != nil {
			r.stop()
		}
	})
	return r
}

func (r *rig) ws() string   { return "ws" + strings.TrimPrefix(r.ts.URL, "http") }
func (r *rig) base() string { return r.ts.URL }

func (r *rig) dialHost(secret string, n int, extra string) (*websocket.Conn, *http.Response, error) {
	h := http.Header{"Authorization": {"Bearer " + secret}}
	return websocket.DefaultDialer.Dial(r.ws()+"/host?page="+testPage+"&kid="+testKid+"&n="+strconv.Itoa(n)+extra, h)
}

func (r *rig) host(secret string, n int) *wsc {
	r.t.Helper()
	c, _, err := r.dialHost(secret, n, "")
	if err != nil {
		r.t.Fatal("host:", err)
	}
	return newWsc(c)
}

func (r *rig) dialGuest(room, query string) (*websocket.Conn, *http.Response, error) {
	return websocket.DefaultDialer.Dial(r.ws()+"/g/"+room+"/ws?"+query, http.Header{"Origin": {r.base()}})
}

func (r *rig) guest(room string) *wsc {
	r.t.Helper()
	c, resp, err := r.dialGuest(room, "kid="+testKid)
	if err != nil {
		r.t.Fatal("guest:", err, resp)
	}
	return newWsc(c)
}

// wsc: a line with a reader goroutine, so tests can wait for lines and close codes.
type wsc struct {
	c      *websocket.Conn
	msgs   chan string
	bins   chan []byte
	closed chan int
}

func newWsc(c *websocket.Conn) *wsc {
	w := &wsc{c: c, msgs: make(chan string, 4096), bins: make(chan []byte, 16), closed: make(chan int, 1)}
	go func() {
		for {
			typ, data, err := c.ReadMessage()
			if err != nil {
				if ce, ok := err.(*websocket.CloseError); ok {
					w.closed <- ce.Code
				} else {
					w.closed <- -1
				}
				return
			}
			if typ == websocket.BinaryMessage {
				w.bins <- data
			} else {
				w.msgs <- string(data)
			}
		}
	}()
	return w
}

func (w *wsc) send(s string) {
	if err := w.c.WriteMessage(websocket.TextMessage, []byte(s)); err != nil {
		// the other side may already have closed; a test that cares looks at closed
		_ = err
	}
}

func (w *wsc) next(t *testing.T) string {
	t.Helper()
	select {
	case m := <-w.msgs:
		return m
	case <-time.After(5 * time.Second):
		t.Fatal("no message")
		return ""
	}
}

// wait: the next line that starts with prefix (skipping others, such as arrivals and departures).
func (w *wsc) wait(t *testing.T, prefix string) string {
	t.Helper()
	for {
		if m := w.next(t); strings.HasPrefix(m, prefix) {
			return m
		}
	}
}

// arrival: the next "a guest came" line (skipping "guest left" lines from earlier).
func (w *wsc) arrival(t *testing.T) string {
	t.Helper()
	for {
		if m := w.next(t); strings.HasPrefix(m, "o") || strings.HasPrefix(m, "n") {
			return m
		}
	}
}

func (w *wsc) closeCode(t *testing.T, within time.Duration) int {
	t.Helper()
	select {
	case c := <-w.closed:
		w.closed <- c
		return c
	case <-time.After(within):
		return 0
	}
}

func get(t *testing.T, url string, headers ...string) (*http.Response, string) {
	t.Helper()
	req, _ := http.NewRequest("GET", url, nil)
	for i := 0; i+1 < len(headers); i += 2 {
		req.Header.Set(headers[i], headers[i+1])
	}
	resp, err := (&http.Client{CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}).Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	b, _ := io.ReadAll(resp.Body)
	return resp, string(b)
}

func idOf(t *testing.T, line string) string {
	t.Helper()
	i := strings.IndexByte(line, ':')
	if i < 2 {
		t.Fatal("not a line:", line)
	}
	return line[1:i]
}

func waitFor(t *testing.T, what string, cond func() bool) {
	t.Helper()
	for i := 0; i < 200; i++ {
		if cond() {
			return
		}
		time.Sleep(25 * time.Millisecond)
	}
	t.Fatal("timed out waiting for", what)
}

// ---- the tests ----------------------------------------------------------------------------------------------------

func TestRoomNameMatchesTheWorker(t *testing.T) {
	if got := roomOf(testSecret); got != testRoom {
		t.Fatalf("roomOf = %s, want %s", got, testRoom)
	}
}

func TestHostGuestMessagesPicturesAndPing(t *testing.T) {
	r := newRig(t, opts{})
	h := r.host(testSecret, 1)
	h.send("p")
	if m := h.next(t); m != "q" {
		t.Fatalf("ping answer %q", m)
	}
	g := r.guest(testRoom)
	line := h.next(t)
	if !strings.HasPrefix(line, "o") || !strings.Contains(line, ":"+testKid+" ") {
		t.Fatalf("arrival line %q", line)
	}
	id := idOf(t, line)
	g.send("hello")
	if m := h.next(t); m != "m"+id+":hello" {
		t.Fatalf("guest message %q", m)
	}
	h.send("m" + id + ":back")
	if m := g.next(t); m != "back" {
		t.Fatalf("host message %q", m)
	}
	g.send("p")
	if m := g.next(t); m != "q" {
		t.Fatalf("guest ping %q", m)
	}
	// a picture: the relay asks, the host answers with 4 bytes of number and the file
	done := make(chan string, 1)
	go func() {
		resp, body := get(t, r.base()+"/g/"+testRoom+"/icon/skills/x_y.png")
		done <- resp.Header.Get("Content-Type") + "|" + resp.Header.Get("Cache-Control") + "|" + strconv.Itoa(len(body)) + "|" + resp.Header.Get("Cross-Origin-Resource-Policy")
	}()
	ask := h.next(t)
	if !strings.HasPrefix(ask, "g") || !strings.HasSuffix(ask, ":/icon/skills/x_y.png") {
		t.Fatalf("picture ask %q", ask)
	}
	n, _ := strconv.ParseUint(idOf(t, ask), 10, 32)
	h.c.WriteMessage(websocket.BinaryMessage, append([]byte{byte(n >> 24), byte(n >> 16), byte(n >> 8), byte(n)}, testPNG...))
	if got := <-done; got != "image/png|private, max-age=3600|"+strconv.Itoa(len(testPNG))+"|same-origin" {
		t.Fatalf("picture answer %q", got)
	}
	// a host cannot slip in a page: not a picture -> 404
	go func() { resp, _ := get(t, r.base()+"/g/"+testRoom+"/icon/a/b.png"); done <- strconv.Itoa(resp.StatusCode) }()
	ask = h.next(t)
	n, _ = strconv.ParseUint(idOf(t, ask), 10, 32)
	h.c.WriteMessage(websocket.BinaryMessage, append([]byte{byte(n >> 24), byte(n >> 16), byte(n >> 8), byte(n)}, []byte("<script>alert(1)</script>")...))
	if got := <-done; got != "404" {
		t.Fatalf("fake picture status %s", got)
	}
	// host sends a guest away with a code; guest leaving is told to the host
	h.send("c" + id + ":4401")
	if c := g.closeCode(t, 3*time.Second); c != 4401 {
		t.Fatalf("guest close %d", c)
	}
	if m := h.next(t); m != "c"+id+":" {
		t.Fatalf("leave line %q", m)
	}
}

func TestChecksBeforeAnyLineOpens(t *testing.T) {
	r := newRig(t, opts{})
	if resp, _ := get(t, r.base()+"/host"); resp.StatusCode != 403 {
		t.Fatalf("host without upgrade: %d", resp.StatusCode)
	}
	if _, resp, err := websocket.DefaultDialer.Dial(r.ws()+"/host?page="+testPage+"&kid="+testKid+"&n=1", nil); err == nil || resp.StatusCode != 403 {
		t.Fatal("host without secret should get 403")
	}
	if _, resp, err := websocket.DefaultDialer.Dial(r.ws()+"/host?page="+testPage+"&kid="+testKid+"&n=1", http.Header{"Authorization": {"Bearer " + testSecret}, "Origin": {"https://evil.example"}}); err == nil || resp.StatusCode != 403 {
		t.Fatal("a web page cannot be a host")
	}
	if _, resp, err := websocket.DefaultDialer.Dial(r.ws()+"/host?page="+testPage+"&kid=short&n=1", http.Header{"Authorization": {"Bearer " + testSecret}}); err == nil || resp.StatusCode != 400 {
		t.Fatal("bad kid should be 400")
	}
	// version and page: told by close code
	for _, c := range []struct {
		extra, page string
		code        int
	}{{"&v=99", testPage, 4427}, {"", "constructor", 4426}, {"", "nosuchpage", 4426}} {
		conn, _, err := websocket.DefaultDialer.Dial(r.ws()+"/host?page="+c.page+"&kid="+testKid+"&n=1"+c.extra, http.Header{"Authorization": {"Bearer " + testSecret}})
		if err != nil {
			t.Fatal(err)
		}
		if got := newWsc(conn).closeCode(t, 3*time.Second); got != c.code {
			t.Fatalf("%s %s: close %d, want %d", c.extra, c.page, got, c.code)
		}
	}
	h := r.host(testSecret, 5)
	_ = h
	// guest without Origin, from another site, with an old link, without a host
	if _, resp, err := websocket.DefaultDialer.Dial(r.ws()+"/g/"+testRoom+"/ws?kid="+testKid, nil); err == nil || resp.StatusCode != 403 {
		t.Fatal("guest without Origin should get 403")
	}
	if _, resp, err := websocket.DefaultDialer.Dial(r.ws()+"/g/"+testRoom+"/ws?kid="+testKid, http.Header{"Origin": {"https://evil.example"}}); err == nil || resp.StatusCode != 403 {
		t.Fatal("guest from another site should get 403")
	}
	if _, resp, err := r.dialGuest(testRoom, "kid=AAAAAAAAAAA"); err == nil || resp.StatusCode != 403 {
		t.Fatal("old link should get 403")
	}
	if _, resp, err := r.dialGuest("aaaaaaaaaaaaaaaa", "kid="+testKid); err == nil || resp.StatusCode != 503 {
		t.Fatal("room without host should get 503")
	}
	// an older start cannot push out a newer one
	if _, resp, err := r.dialHost(testSecret, 4, ""); err == nil || resp.StatusCode != 409 {
		t.Fatal("older start should get 409")
	}
	// a newer one replaces: the old line gets 4000, its guests are sent away (1012)
	g := r.guest(testRoom)
	h2 := r.host(testSecret, 6)
	if c := h.closeCode(t, 3*time.Second); c != 4000 {
		t.Fatalf("replaced host close %d", c)
	}
	if c := g.closeCode(t, 3*time.Second); c != 1012 {
		t.Fatalf("guest of replaced host close %d", c)
	}
	_ = h2
}

func TestTwelveGuestsAndTheTypedCodeCap(t *testing.T) {
	r := newRig(t, opts{})
	h := r.host(testSecret, 1)
	var gs []*wsc
	for i := 0; i < 12; i++ {
		gs = append(gs, r.guest(testRoom))
	}
	// A page cannot read an HTTP status: "full" arrives as close code 4503 on an opened line, and the host never hears of it.
	c13, _, err := r.dialGuest(testRoom, "kid="+testKid)
	if err != nil {
		t.Fatal("13th guest: the line should open and then close with 4503: ", err)
	}
	if code := newWsc(c13).closeCode(t, 3*time.Second); code != 4503 {
		t.Fatalf("13th guest close %d, want 4503", code)
	}
	for _, g := range gs {
		g.c.Close()
	}
	waitFor(t, "guests gone", func() bool { r.srv.hub.mu.Lock(); defer r.srv.hub.mu.Unlock(); return len(r.srv.hub.rooms[testRoom].guests) == 0 })
	h.send("t0:")
	half := strings.TrimPrefix(h.wait(t, "t0:"), "t0:")
	if !reHalf.MatchString(half) {
		t.Fatalf("half %q", half)
	}
	for i := 0; i < 3; i++ {
		c, _, err := r.dialGuest(testRoom, "code="+half)
		if err != nil {
			t.Fatal(err)
		}
		newWsc(c)
		if line := h.arrival(t); !strings.HasPrefix(line, "n") || !strings.Contains(line, ":"+half+" ") {
			t.Fatalf("code arrival %q", line)
		}
	}
	c4, _, err := r.dialGuest(testRoom, "code="+half)
	if err != nil {
		t.Fatal("4th code guest: the line should open and then close with 4503: ", err)
	}
	if code := newWsc(c4).closeCode(t, 3*time.Second); code != 4503 {
		t.Fatalf("4th code guest close %d, want 4503", code)
	}
	if _, resp, err := websocket.DefaultDialer.Dial(r.ws()+"/g/"+testRoom+"/ws?code="+half, nil); err == nil || resp.StatusCode != 403 {
		t.Fatal("code guest without Origin should get 403")
	}
}

func TestTypedCodes(t *testing.T) {
	r := newRig(t, opts{})
	h := r.host(testSecret, 1)
	h.send("t0:")
	half := strings.TrimPrefix(h.next(t), "t0:")
	if !reHalf.MatchString(half) {
		t.Fatalf("half %q", half)
	}
	h.send("t0:") // asking again within a second gets nothing
	if m := h.next(t); m != "t0:" {
		t.Fatalf("second ask %q", m)
	}
	for _, p := range []string{half, strings.ToLower(half)} {
		if resp, _ := get(t, r.base()+"/c/"+p); resp.StatusCode != 302 || resp.Header.Get("Location") != "/g/"+testRoom+"/" {
			t.Fatalf("/c/%s: %d %s", p, resp.StatusCode, resp.Header.Get("Location"))
		}
	}
	if resp, body := get(t, r.base()+"/c/AB0I"); resp.StatusCode != 404 || !strings.Contains(body, "No game has that code") {
		t.Fatal("malformed half should be 404")
	}
	// a guest who is not told the right half is turned away by close code 4404
	c, _, err := r.dialGuest(testRoom, "code=ZZZZ")
	if err != nil {
		t.Fatal(err)
	}
	if code := newWsc(c).closeCode(t, 3*time.Second); code != 4404 {
		t.Fatalf("wrong half close %d", code)
	}
	h.send("x0:")
	waitFor(t, "forgotten", func() bool { return r.srv.hub.findCode(half) == "" })
	if resp, _ := get(t, r.base()+"/c/"+half); resp.StatusCode != 404 {
		t.Fatal("after x0 the half leads nowhere")
	}
	c, _, err = r.dialGuest(testRoom, "code="+half)
	if err != nil {
		t.Fatal(err)
	}
	if code := newWsc(c).closeCode(t, 3*time.Second); code != 4404 {
		t.Fatalf("after x0 close %d", code)
	}
}

func TestTypedCodeHoldRunsOutAndIsForgottenWhenSomeoneElseOwnsIt(t *testing.T) {
	r := newRig(t, opts{})
	hub := r.srv.hub
	hub.mu.Lock()
	hub.setHold("K7MP", "aaaaaaaaaaaaaaaa", time.Now().Add(150*time.Millisecond), true)
	taken := !hub.claimHold("K7MP", testRoom, time.Now())     // someone else's live half is taken
	mine := hub.claimHold("K7MP", "aaaaaaaaaaaaaaaa", time.Now()) // the owner may renew
	hub.mu.Unlock()
	if !taken || !mine {
		t.Fatalf("taken=%v mine=%v", taken, mine)
	}
	hub.mu.Lock()
	hub.setHold("K7MP", "aaaaaaaaaaaaaaaa", time.Now().Add(100*time.Millisecond), true)
	hub.mu.Unlock()
	waitFor(t, "hold to run out", func() bool { return hub.findCode("K7MP") == "" })
}

func TestGuestFlowControlAndFloods(t *testing.T) {
	r := newRig(t, opts{})
	h := r.host(testSecret, 1)
	g := r.guest(testRoom)
	id := idOf(t, h.next(t))
	big := strings.Repeat("x", 250*1024)
	for i := 0; i < 40; i++ {
		h.send("m" + id + ":" + big)
	}
	if c := g.closeCode(t, 10*time.Second); c != 1013 {
		t.Fatalf("a guest that never answers should be dropped (1013), got %d", c)
	}
	got := 0
	for len(g.msgs) > 0 {
		if !strings.HasPrefix(<-g.msgs, "~") {
			got++
		}
	}
	if got >= 20 {
		t.Fatalf("guest got %d messages before the drop", got)
	}
	// flood from a guest
	g2 := r.guest(testRoom)
	h.arrival(t)
	for i := 0; i < 1100; i++ {
		g2.send("m")
	}
	if c := g2.closeCode(t, 5*time.Second); c != 1013 {
		t.Fatalf("flooding guest close %d", c)
	}
	// too big a message
	g3 := r.guest(testRoom)
	g3.send(strings.Repeat("y", 17*1024))
	if c := g3.closeCode(t, 5*time.Second); c != 1009 {
		t.Fatalf("too big close %d", c)
	}
	// flood from the host: dropped with 1013; its room is gone
	h2c, _, err := r.dialHost(strings.Repeat("F", 43), 1, "")
	if err != nil {
		t.Fatal(err)
	}
	h2 := newWsc(h2c)
	for i := 0; i < 3100; i++ {
		h2.send("m1:x")
	}
	if c := h2.closeCode(t, 8*time.Second); c != 1013 {
		t.Fatalf("flooding host close %d", c)
	}
}

// A line that takes nothing holds at most queueBytes in memory, then it is cut.
func TestQueueIsLimitedInBytes(t *testing.T) {
	c := &conn{out: make(chan frame, hostQueue), quit: make(chan struct{})}
	c.once.Do(func() {}) // no socket here: hangUp only marks the line dead
	big := make([]byte, 16*1024)
	n := 0
	for c.send(websocket.TextMessage, big) {
		n++
	}
	if n != queueBytes/len(big) || !c.dead.Load() {
		t.Fatalf("queued %d messages, dead %v", n, c.dead.Load())
	}
}

func TestRoomsCloseByThemselves(t *testing.T) {
	r := newRig(t, opts{idle: 400 * time.Millisecond, age: 1500 * time.Millisecond})
	h := r.host(testSecret, 1)
	start := time.Now()
	if c := h.closeCode(t, 3*time.Second); c != 4410 {
		t.Fatalf("idle close %d", c)
	}
	if d := time.Since(start); d < 300*time.Millisecond || d > 1200*time.Millisecond {
		t.Fatalf("idle close came after %v", d)
	}
	if resp, _ := get(t, r.base()+"/g/"+testRoom+"/"); resp.StatusCode != 503 {
		t.Fatal("closed room should say the host is not here")
	}
	// a room with a guest in it stays open past the quiet time, but not past its age
	h = r.host(testSecret, 2)
	start = time.Now()
	g := r.guest(testRoom)
	if c := h.closeCode(t, 4*time.Second); c != 4408 {
		t.Fatalf("age close %d", c)
	}
	if d := time.Since(start); d < 1200*time.Millisecond {
		t.Fatalf("age close came after only %v", d)
	}
	if c := g.closeCode(t, 3*time.Second); c != 1012 {
		t.Fatalf("guest of closed room: %d", c)
	}
	// when the last guest leaves, the quiet time starts again
	h = r.host(testSecret, 3)
	g = r.guest(testRoom)
	time.Sleep(600 * time.Millisecond)
	if c := h.closeCode(t, 10*time.Millisecond); c != 0 {
		t.Fatalf("room with a guest closed early (%d)", c)
	}
	g.c.Close()
	if c := h.closeCode(t, 3*time.Second); c != 4410 {
		t.Fatalf("after the last guest left: %d", c)
	}
}

func TestPagesAndHeaders(t *testing.T) {
	r := newRig(t, opts{})
	if resp, _ := get(t, r.base()+"/health"); resp.StatusCode != 200 {
		t.Fatal("health")
	}
	if req, _ := http.NewRequest("POST", r.base()+"/", nil); true {
		resp, _ := http.DefaultClient.Do(req)
		if resp.StatusCode != 405 {
			t.Fatal("POST should be 405")
		}
	}
	if resp, body := get(t, r.base()+"/"); resp.StatusCode != 200 || body != "start" || resp.Header.Get("Content-Security-Policy") == "" {
		t.Fatal("start screen")
	}
	if resp, _ := get(t, r.base()+"/app/icon-192.png"); resp.StatusCode != 200 || resp.Header.Get("Content-Type") != "image/png" || resp.Header.Get("Cache-Control") != "public, max-age=86400" {
		t.Fatal("icon")
	}
	for _, p := range []string{"/app/index.json", "/app/", "/app/../index.json", "/app/icon-512.png", "/nothing"} {
		if resp, _ := get(t, r.base()+p); resp.StatusCode != 404 {
			t.Fatalf("%s: %d", p, resp.StatusCode)
		}
	}
	resp, body := get(t, r.base()+"/g/"+testRoom+"/")
	if resp.StatusCode != 503 || !strings.Contains(body, "The host's game is not connected") || !strings.Contains(body, "this link is old: ask them for a new one") {
		t.Fatal("page without host")
	}
	if resp, _ := get(t, r.base()+"/g/"+testRoom+"/here?kid="+testKid); resp.StatusCode != 410 {
		t.Fatal("here without host should be 410")
	}
	h := r.host(testSecret, 1)
	_ = h
	resp, body = get(t, r.base()+"/g/"+testRoom+"/")
	if resp.StatusCode != 200 || body != "<html>controller</html>" {
		t.Fatalf("page: %d %s", resp.StatusCode, body)
	}
	csp := resp.Header.Get("Content-Security-Policy")
	want := "default-src 'self'; script-src 'sha256-h1=' 'sha256-h2='; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' " + "ws" + strings.TrimPrefix(r.base(), "http") + "; worker-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"
	if csp != want {
		t.Fatalf("CSP\n got %s\nwant %s", csp, want)
	}
	if resp.Header.Get("X-Content-Type-Options") != "nosniff" || resp.Header.Get("Referrer-Policy") != "no-referrer" || resp.Header.Get("Cache-Control") != "no-store" {
		t.Fatal("security headers")
	}
	for kid, want := range map[string]int{testKid: 204, "AAAAAAAAAAA": 410, "short": 410} {
		if resp, _ := get(t, r.base()+"/g/"+testRoom+"/here?kid="+kid); resp.StatusCode != want {
			t.Fatalf("here %s: %d", kid, resp.StatusCode)
		}
	}
	h.send("k0:CCCCCCCCCCC") // a new link key id: the old link stops working
	waitFor(t, "kid change", func() bool {
		resp, _ := get(t, r.base()+"/g/"+testRoom+"/here?kid=CCCCCCCCCCC")
		return resp.StatusCode == 204
	})
	if _, resp, err := r.dialGuest(testRoom, "kid="+testKid); err == nil || resp.StatusCode != 403 {
		t.Fatal("old link after k0 should get 403")
	}
}

func TestRateLimits(t *testing.T) {
	r := newRig(t, opts{calls: 5})
	limited := 0
	for i := 0; i < 10; i++ {
		resp, _ := get(t, r.base()+"/host")
		if resp.StatusCode == 429 {
			limited++
		}
	}
	if limited != 5 {
		t.Fatalf("429s: %d, want 5", limited)
	}
	// page loads have their own, bigger limit; the start screen and /health are not counted
	for i := 0; i < 20; i++ {
		if resp, _ := get(t, r.base()+"/health"); resp.StatusCode != 200 {
			t.Fatal("health should never be limited")
		}
	}
}

func TestLinesOpenAtOncePerAddress(t *testing.T) {
	r := newRig(t, opts{lines: 3})
	a := r.host(strings.Repeat("A", 43), 1)
	r.host(strings.Repeat("B", 43), 1)
	r.guest(roomOf(strings.Repeat("A", 43)))
	if _, resp, err := r.dialHost(strings.Repeat("C", 43), 1, ""); err == nil || resp == nil || resp.StatusCode != 429 {
		t.Fatalf("a fourth line from one address should be refused: %v %v", err, resp)
	}
	if resp, _ := get(t, r.base()+"/g/"+roomOf(strings.Repeat("A", 43))+"/"); resp.StatusCode != 200 {
		t.Fatalf("the page is not a line: %d", resp.StatusCode)
	}
	_ = a.c.Close() // the host goes, and takes the guest's line with it
	waitFor(t, "both places to be free again", func() bool { l := r.srv.cfg.lines; l.mu.Lock(); defer l.mu.Unlock(); return l.all == 1 })
	r.host(strings.Repeat("C", 43), 1)
}

func TestLinesInAllAndNetKey(t *testing.T) {
	l := newLines(2, 2)
	l.take("a")
	l.take("b")
	if s, _ := l.take("c"); s != 503 {
		t.Fatalf("full: %d", s)
	}
	l.done("a")
	if s, _ := l.take("c"); s != 0 || len(l.by) != 2 {
		t.Fatalf("a free place again: %d, %v", s, l.by)
	}
	for ip, want := range map[string]string{"203.0.113.9": "203.0.113.9", "2001:db8:1:2:3:4:5:6": "2001:db8:1:2::/64", "2001:db8:1:2::9": "2001:db8:1:2::/64", "odd": "odd"} {
		if got := netKey(ip); got != want {
			t.Errorf("netKey(%s) = %s, want %s", ip, got, want)
		}
	}
}

func TestLimiterWindowAndCleanup(t *testing.T) {
	now := time.Unix(1000, 0)
	l := newLimiter(3, time.Minute)
	l.now = func() time.Time { return now }
	for i := 0; i < 3; i++ {
		if !l.allow("a") {
			t.Fatal("within the limit")
		}
	}
	if l.allow("a") || !l.allow("b") {
		t.Fatal("a is over, b is not")
	}
	now = now.Add(61 * time.Second)
	if !l.allow("a") {
		t.Fatal("a new minute")
	}
	l.sweep()
	if l.size() != 1 { // b's window ended; only a (fresh) is left
		t.Fatalf("map size after sweep: %d", l.size())
	}
}

func TestVisitorAddress(t *testing.T) {
	mk := func(remote string, hdr ...string) *http.Request {
		r := httptest.NewRequest("GET", "/", nil)
		r.RemoteAddr = remote
		for i := 0; i+1 < len(hdr); i += 2 {
			r.Header.Add(hdr[i], hdr[i+1])
		}
		return r
	}
	cf, xff, none := &config{IPHeader: "cf"}, &config{IPHeader: "xff"}, &config{IPHeader: "none"}
	cases := []struct {
		c    *config
		r    *http.Request
		want string
	}{
		{cf, mk("127.0.0.1:5", "CF-Connecting-IP", "203.0.113.9"), "203.0.113.9"},
		{cf, mk("[::1]:5", "CF-Connecting-IP", "2001:db8::1"), "2001:db8::1"},
		{cf, mk("198.51.100.4:5", "CF-Connecting-IP", "203.0.113.9"), "198.51.100.4"}, // not from the proxy: header ignored
		{cf, mk("127.0.0.1:5", "CF-Connecting-IP", "not an address"), "127.0.0.1"},
		{cf, mk("127.0.0.1:5"), "127.0.0.1"},
		{xff, mk("127.0.0.1:5", "X-Forwarded-For", "6.6.6.6, 203.0.113.9"), "203.0.113.9"}, // the proxy's own entry is last
		{xff, mk("10.0.0.1:5", "X-Forwarded-For", "203.0.113.9"), "10.0.0.1"},
		{none, mk("127.0.0.1:5", "CF-Connecting-IP", "203.0.113.9"), "127.0.0.1"},
	}
	for i, c := range cases {
		if got := c.c.clientIP(c.r); got != c.want {
			t.Errorf("case %d: %s, want %s", i, got, c.want)
		}
	}
	// the origin a guest's page must come from
	o := mk("127.0.0.1:5", "X-Forwarded-Proto", "https")
	o.Host = "play.ashmatonia.dev"
	if got := (&config{}).origin(o); got != "https://play.ashmatonia.dev" {
		t.Errorf("origin %s", got)
	}
	o = mk("198.51.100.4:5", "X-Forwarded-Proto", "https")
	o.Host = "play.ashmatonia.dev"
	if got := (&config{}).origin(o); got != "http://play.ashmatonia.dev" {
		t.Errorf("origin from a stranger %s", got)
	}
}

// ---- persistence ------------------------------------------------------------------------------------------------

func TestRestartKeepsRoomsCodesAndTimers(t *testing.T) {
	r := newRig(t, opts{age: 3 * time.Second, idle: 2 * time.Second})
	h := r.host(testSecret, 5)
	h.send("t0:")
	half := strings.TrimPrefix(h.next(t), "t0:")
	g := r.guest(testRoom)
	h.next(t)
	r.srv.hub.mu.Lock()
	born := r.srv.hub.rooms[testRoom].born
	r.srv.hub.mu.Unlock()

	r.stop() // a clean shutdown; every line is told to come back
	if c := h.closeCode(t, 3*time.Second); c != 1012 {
		t.Fatalf("host told %d at shutdown, want 1012 (service restart)", c)
	}
	if c := g.closeCode(t, 3*time.Second); c != 1012 {
		t.Fatalf("guest told %d at shutdown, want 1012", c)
	}
	// what is on disk: the fields and nothing else
	st, err := openStore(r.dir, slog.New(slog.NewTextHandler(io.Discard, nil)))
	if err != nil {
		t.Fatal(err)
	}
	rows, _ := st.loadRooms()
	codes, _ := st.loadCodes()
	st.close()
	if len(rows) != 1 || rows[0].Room != testRoom || rows[0].Page != testPage || rows[0].Kid != testKid || rows[0].N != 5 || rows[0].Born.UnixMilli() != born.UnixMilli() {
		t.Fatalf("saved rooms: %+v", rows)
	}
	if len(codes) != 1 || codes[0].Half != half || codes[0].Room != testRoom {
		t.Fatalf("saved codes: %+v", codes)
	}
	r.start()

	// the room is remembered; the host is not here yet
	if resp, _ := get(t, r.base()+"/g/"+testRoom+"/"); resp.StatusCode != 503 {
		t.Fatal("before the host is back: host not here")
	}
	if resp, _ := get(t, r.base()+"/c/"+half); resp.StatusCode != 302 {
		t.Fatalf("the typed code's first half survived the restart: %d", resp.StatusCode)
	}
	if _, resp, err := r.dialHost(testSecret, 4, ""); err == nil || resp.StatusCode != 409 {
		t.Fatal("an older start number must still be refused after a restart")
	}
	// the same secret and start number: the same room and link
	h = r.host(testSecret, 5)
	resp, body := get(t, r.base()+"/g/"+testRoom+"/")
	if resp.StatusCode != 200 || body != "<html>controller</html>" {
		t.Fatalf("page after the host came back: %d", resp.StatusCode)
	}
	if resp, _ := get(t, r.base()+"/g/"+testRoom+"/here?kid="+testKid); resp.StatusCode != 204 {
		t.Fatal("Rejoin works again")
	}
	g = r.guest(testRoom) // the phone's link works again
	if l := h.next(t); !strings.HasPrefix(l, "o") {
		t.Fatalf("arrival after restart %q", l)
	}
	r.srv.hub.mu.Lock()
	born2 := r.srv.hub.rooms[testRoom].born
	r.srv.hub.mu.Unlock()
	if born2.UnixMilli() != born.UnixMilli() {
		t.Fatalf("born changed across the restart: %v -> %v", born, born2)
	}
	// the room closes on its true schedule: 3 seconds after it was born, not after the restart
	if c := h.closeCode(t, 5*time.Second); c != 4408 {
		t.Fatalf("close %d, want 4408", c)
	}
	if d := time.Since(born); d < 2800*time.Millisecond || d > 3600*time.Millisecond {
		t.Fatalf("the room closed %v after it was born, want about 3s", d)
	}
	_ = g
}

func TestRoomThatRunsOutWhileDownIsGoneAndRowsAreSwept(t *testing.T) {
	r := newRig(t, opts{age: 24 * time.Hour, idle: 600 * time.Millisecond})
	h := r.host(testSecret, 5)
	h.send("t0:")
	half := strings.TrimPrefix(h.next(t), "t0:")
	r.stop()
	time.Sleep(700 * time.Millisecond) // the quiet hour (here 600 ms) passes while the relay is down
	r.start()
	if resp, _ := get(t, r.base()+"/g/"+testRoom+"/"); resp.StatusCode != 503 {
		t.Fatal("page")
	}
	// the old start number is forgotten with the room: any host may start again
	h2 := r.host(testSecret, 1)
	_ = h2
	waitFor(t, "the host to be registered", func() bool {
		r.srv.hub.mu.Lock()
		defer r.srv.hub.mu.Unlock()
		rm := r.srv.hub.rooms[testRoom]
		return rm != nil && rm.host != nil
	})
	r.stop()
	st, _ := openStore(r.dir, slog.New(slog.NewTextHandler(io.Discard, nil)))
	rows, _ := st.loadRooms()
	st.close()
	if len(rows) != 1 || rows[0].N != 1 {
		t.Fatalf("rows after the sweep: %+v", rows)
	}
	_ = half
	r.start()
}

func TestExpiredCodesAndRoomsAreCleanedFromTheDatabase(t *testing.T) {
	dir := t.TempDir()
	quiet := slog.New(slog.NewTextHandler(io.Discard, nil))
	st, err := openStore(dir, quiet)
	if err != nil {
		t.Fatal(err)
	}
	now := time.Now()
	st.putRoom(roomRow{Room: "aaaaaaaaaaaaaaaa", Page: testPage, Kid: testKid, N: 1, Born: now.Add(-2 * time.Hour), LastGuest: now.Add(-90 * time.Minute)}) // quiet too long
	st.putRoom(roomRow{Room: "bbbbbbbbbbbbbbbb", Page: testPage, Kid: testKid, N: 1, Born: now.Add(-25 * time.Hour), LastGuest: now})                            // a day old
	st.putRoom(roomRow{Room: "cccccccccccccccc", Page: testPage, Kid: testKid, N: 1, Born: now.Add(-10 * time.Minute), LastGuest: now.Add(-5 * time.Minute)})  // fine
	st.putCode(codeRow{Half: "AAAA", Room: "cccccccccccccccc", Until: now.Add(-time.Second)})
	st.putCode(codeRow{Half: "BBBB", Room: "cccccccccccccccc", Until: now.Add(5 * time.Minute)})
	st.close()

	r := &rig{t: t, dir: dir}
	r.start()
	defer r.stop()
	r.srv.hub.mu.Lock()
	rooms, codes := len(r.srv.hub.rooms), len(r.srv.hub.codes)
	r.srv.hub.mu.Unlock()
	if rooms != 1 || codes != 1 {
		t.Fatalf("loaded %d rooms and %d codes, want 1 and 1", rooms, codes)
	}
	r.srv.hub.store.flush()
	st2, _ := openStore(dir+"/", quiet) // a second look at the same file
	rr, _ := st2.loadRooms()
	cc, _ := st2.loadCodes()
	st2.close()
	if len(rr) != 1 || rr[0].Room != "cccccccccccccccc" || len(cc) != 1 || cc[0].Half != "BBBB" {
		t.Fatalf("after cleanup: %+v %+v", rr, cc)
	}
}

func TestDatabaseHoldsNoSecretsOrMessages(t *testing.T) {
	r := newRig(t, opts{})
	h := r.host(testSecret, 1)
	g := r.guest(testRoom)
	id := idOf(t, h.next(t))
	g.send("TOPSECRETMESSAGE-from-guest")
	h.next(t)
	h.send("m" + id + ":TOPSECRETMESSAGE-from-host")
	g.next(t)
	r.stop()
	var all []byte
	files, _ := filepath.Glob(filepath.Join(r.dir, "*"))
	for _, f := range files {
		b, _ := os.ReadFile(f)
		all = append(all, b...)
	}
	if len(files) == 0 || bytes.Contains(all, []byte("TOPSECRET")) || bytes.Contains(all, []byte(testSecret)) {
		t.Fatal("the database must not hold messages or the secret")
	}
	r.start()
}

func TestAHostWhoLeavesForgetsTheRoom(t *testing.T) {
	r := newRig(t, opts{})
	h := r.host(testSecret, 7)
	g := r.guest(testRoom)
	h.next(t)
	h.c.Close()
	if c := g.closeCode(t, 3*time.Second); c != 1012 {
		t.Fatalf("guest close %d", c)
	}
	waitFor(t, "room forgotten", func() bool { r.srv.hub.mu.Lock(); defer r.srv.hub.mu.Unlock(); return r.srv.hub.rooms[testRoom] == nil })
	// like the Worker: a plain drop forgets the start number too; an older one may now start
	h2 := r.host(testSecret, 3)
	_ = h2
}
