package main

// The rooms: one per host, passing locked messages both ways. It never has the key to those messages.
// This is relay/src/relay.js (the Room and Code Durable Objects) in Go; the numbers and the close codes are the same.
//
// Lines between relay and host: one letter, a guest or request number, a colon, the rest.
//   to the host:    o = guest arrived (key id, address)   n = guest arrived with a typed code (first half, address)
//                   m = message   c = guest left   g = picture wanted   t0:<first half> = the code asked for ("t0:" = none)
//   from the host:  m = message   c = send this guest away (code)   k = new link key id   binary = a picture (4-byte number, then the file)
//                   t0: = make a typed code's first half   x0: = forget it
//
// All room state is behind one lock (hub.mu). Nothing under it waits on a network or a disk: writes to a line are
// queued, writes to the database are queued.

import (
	"crypto/rand"
	"crypto/sha256"
	"encoding/base32"
	"encoding/binary"
	"encoding/hex"
	"log/slog"
	"regexp"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/gorilla/websocket"
)

const (
	maxGuests     = 12
	maxGuestText  = 16 * 1024
	maxPending    = 64
	iconWait      = 8 * time.Second
	askAfter      = 1024 * 1024
	behind        = 4 * 1024 * 1024
	maxTextsPer10 = 1000
	maxHostBytes  = 1024 * 1024
	maxHostPer10  = 3000
	tooOld        = 4408 // close code for the host: the room is a day old
	noGuest       = 4410 // ... nobody joined for an hour
	full          = 4503 // close code for a guest: the room is full, or too many typed-code guests at once
	codeLife      = 10 * time.Minute
	maxCodeGuests = 3
	claimGap      = time.Second
	codeAlphabet  = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"
	floodWindow   = 10 * time.Second
)

var (
	reKid      = regexp.MustCompile(`^[A-Za-z0-9_-]{11}$`)
	reHalf     = regexp.MustCompile(`^[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$`)
	reRoomName = regexp.MustCompile(`^[a-z2-7]{16}$`)
	reGuestEnd = regexp.MustCompile(`^(1000|1008|1009|1011|1012|1013|[34]\d{3})$`)
)

// A host's room name is a fingerprint of its secret, so only that host can open the room.
// (Same rule as roomOf in relay/src/relay.js and RelayLink.RoomOf in the mod.)
func roomOf(secret string) string {
	sum := sha256.Sum256([]byte("dd2-relay-room:" + secret))
	return strings.ToLower(base32.StdEncoding.EncodeToString(sum[:10]))
}

type room struct {
	name      string
	host      *conn // nil until the host's line is up (also right after a restart)
	page, kid string
	n         uint64
	born      time.Time
	lastGuest time.Time
	guests    map[string]*conn
	pending   map[uint32]chan []byte
	claimed   time.Time
	timer     *time.Timer
	gen       int
}

type hold struct {
	room  string
	until time.Time
	timer *time.Timer
}

type hub struct {
	mu      sync.Mutex
	cfg     *config
	log     *slog.Logger
	assets  *assets
	store   *store
	rooms   map[string]*room
	codes   map[string]*hold
	closing bool
	loops   atomic.Int64 // lines being read
	limited atomic.Int64 // calls turned away since the last log line (no addresses kept)
	stop    chan struct{}
	wg      sync.WaitGroup
}

func newHub(cfg *config, a *assets, st *store) (*hub, error) {
	h := &hub{cfg: cfg, log: cfg.Log, assets: a, store: st, rooms: map[string]*room{}, codes: map[string]*hold{}, stop: make(chan struct{})}
	now := time.Now()
	rows, err := st.loadRooms()
	if err != nil {
		return nil, err
	}
	for _, r := range rows {
		rm := &room{name: r.Room, page: r.Page, kid: r.Kid, n: r.N, born: r.Born, lastGuest: r.LastGuest, guests: map[string]*conn{}, pending: map[uint32]chan []byte{}}
		if !h.deadline(rm).After(now) {
			continue // its time ran out while we were down; the sweep below removes the row
		}
		h.rooms[rm.name] = rm
		h.arm(rm)
	}
	codes, err := st.loadCodes()
	if err != nil {
		return nil, err
	}
	for _, c := range codes {
		if c.Until.After(now) {
			h.setHold(c.Half, c.Room, c.Until, false)
		}
	}
	st.sweep(now, cfg.RoomAge, cfg.RoomIdle)
	h.log.Info("state loaded", "rooms", len(h.rooms), "codes", len(h.codes))
	h.wg.Add(1)
	go h.ticker()
	return h, nil
}

// ---- timers -------------------------------------------------------------------------------------------------

// The room's next closing time: a day after it was born; or, with no guest in it, an hour after the last one left.
func (h *hub) deadline(rm *room) time.Time {
	old := rm.born.Add(h.cfg.RoomAge)
	if len(rm.guests) > 0 {
		return old
	}
	if idle := rm.lastGuest.Add(h.cfg.RoomIdle); idle.Before(old) {
		return idle
	}
	return old
}

func (h *hub) arm(rm *room) {
	rm.gen++
	gen := rm.gen
	if rm.timer != nil {
		rm.timer.Stop()
	}
	d := time.Until(h.deadline(rm))
	if d < 0 {
		d = 0
	}
	rm.timer = time.AfterFunc(d, func() { h.alarm(rm, gen) })
}

func (h *hub) alarm(rm *room, gen int) {
	h.mu.Lock()
	defer h.mu.Unlock()
	if h.closing || rm.gen != gen || h.rooms[rm.name] != rm {
		return
	}
	now := time.Now()
	if rm.host != nil && now.Before(rm.born.Add(h.cfg.RoomAge)) && len(rm.guests) > 0 {
		h.arm(rm) // still in use
		return
	}
	code, why := noGuest, "no guest for an hour"
	if !now.Before(rm.born.Add(h.cfg.RoomAge)) {
		code, why = tooOld, "room too old"
	}
	h.log.Info("room closed", "room", short(rm.name), "code", code, "host_here", rm.host != nil)
	if rm.host != nil {
		rm.host.old = true
		rm.host.shut(code, why)
	}
	h.sendAllAway(rm)
	h.dropRoom(rm)
}

func (h *hub) ticker() {
	defer h.wg.Done()
	t := time.NewTicker(h.cfg.Tick)
	defer t.Stop()
	sweep := time.Now()
	for {
		select {
		case <-h.stop:
			return
		case now := <-t.C:
			h.mu.Lock()
			for _, rm := range h.rooms {
				if len(rm.guests) > 0 { // guests are in: keep the quiet clock fresh, so a crash still counts from about now
					rm.lastGuest = now
					h.store.touchRoom(rm.name, now)
				}
			}
			h.mu.Unlock()
			h.calls().sweep()
			h.loads().sweep()
			if now.Sub(sweep) >= time.Minute {
				sweep = now
				h.store.sweep(now, h.cfg.RoomAge, h.cfg.RoomIdle)
				if n := h.limited.Swap(0); n > 0 {
					h.log.Info("calls turned away (limits) in the last minute", "count", n)
				}
			}
		}
	}
}

func (h *hub) calls() *limiter { return h.cfg.calls }
func (h *hub) loads() *limiter { return h.cfg.loads }

// dropRoom forgets a room everywhere (memory and database). Held under hub.mu.
func (h *hub) dropRoom(rm *room) {
	rm.gen++
	if rm.timer != nil {
		rm.timer.Stop()
	}
	for id, ch := range rm.pending {
		select {
		case ch <- nil:
		default:
		}
		delete(rm.pending, id)
	}
	if h.rooms[rm.name] == rm {
		delete(h.rooms, rm.name)
		h.store.delRoom(rm.name)
	}
}

func (h *hub) sendAllAway(rm *room) {
	for id, g := range rm.guests {
		g.shut(1012, "host left")
		delete(rm.guests, id)
	}
}

func short(room string) string { return room[:4] + "…" }

// ---- the host's line ------------------------------------------------------------------------------------------

// hostConflict: is a newer start already connected (or remembered from before a restart)?
func (h *hub) hostConflict(name string, n uint64) bool {
	h.mu.Lock()
	defer h.mu.Unlock()
	rm := h.rooms[name]
	return rm != nil && rm.n > n
}

// attachHost registers a host line and reads from it until it ends.
func (h *hub) attachHost(ws *websocket.Conn, name, page, kid string, n uint64) {
	c := newConn(ws, hostQueue)
	h.mu.Lock()
	rm := h.rooms[name]
	if h.closing || (rm != nil && rm.n > n) {
		closing := h.closing
		h.mu.Unlock()
		if closing {
			c.shut(1012, "relay restarting")
		} else {
			c.shut(4000, "a newer start is connected")
		}
		h.readUntilDone(c, nil)
		return
	}
	now := time.Now()
	fresh := true
	if rm == nil {
		rm = &room{name: name, guests: map[string]*conn{}, pending: map[uint32]chan []byte{}}
		h.rooms[name] = rm
	} else if rm.host != nil {
		rm.host.old = true
		rm.host.shut(4000, "replaced")
		rm.host = nil
		h.sendAllAway(rm)
	} else {
		fresh = false // back after a restart: the room keeps its true age and quiet time
	}
	c.room = rm
	rm.host, rm.page, rm.kid, rm.n = c, page, kid, n
	if fresh {
		rm.born, rm.lastGuest = now, now
	}
	h.store.putRoom(roomRow{Room: name, Page: page, Kid: kid, N: n, Born: rm.born, LastGuest: rm.lastGuest})
	h.arm(rm)
	h.mu.Unlock()
	h.log.Info("host connected", "room", short(name), "page", page, "resumed", !fresh)
	h.readUntilDone(c, h.hostMessage)
	h.hostGone(c)
}

func (h *hub) hostGone(c *conn) {
	h.mu.Lock()
	rm := c.room
	if !h.closing && !c.old && rm != nil && rm.host == c {
		h.log.Info("host left", "room", short(rm.name))
		h.sendAllAway(rm)
		rm.host = nil
		h.dropRoom(rm)
	}
	h.mu.Unlock()
	c.hangUp()
}

// readUntilDone reads messages until the line ends. h.mu is NOT held while reading.
func (h *hub) readUntilDone(c *conn, handle func(*conn, int, []byte)) {
	h.loops.Add(1)
	defer h.loops.Add(-1)
	c.ws.SetReadLimit(4 << 20)
	_ = c.ws.SetReadDeadline(time.Now().Add(readTimeout))
	c.ws.SetPongHandler(func(string) error { return c.ws.SetReadDeadline(time.Now().Add(readTimeout)) })
	for {
		typ, data, err := c.ws.ReadMessage()
		if err != nil {
			return
		}
		_ = c.ws.SetReadDeadline(time.Now().Add(readTimeout))
		if typ == websocket.TextMessage && len(data) == 1 && data[0] == 'p' {
			c.sendText("q") // "still there?" is answered without counting
			continue
		}
		if handle != nil {
			handle(c, typ, data)
		}
	}
}

// parseLine splits "m12:rest" into its letter, number text and rest. ok is false for anything else.
func parseLine(s string) (kind byte, num, rest string, ok bool) {
	if len(s) < 3 || strings.IndexByte("mcktx", s[0]) < 0 {
		return
	}
	i := 1
	for i < len(s) && i <= 10 && s[i] >= '0' && s[i] <= '9' {
		i++
	}
	if i == 1 || i >= len(s) || s[i] != ':' {
		return
	}
	return s[0], s[1:i], s[i+1:], true
}

func (h *hub) hostMessage(c *conn, typ int, data []byte) {
	h.mu.Lock()
	defer h.mu.Unlock()
	rm := c.room
	if c.old || h.closing {
		return
	}
	now := time.Now()
	f := &c.flow
	if now.Sub(f.since) > floodWindow {
		f.since, f.texts = now, 0
	}
	f.texts++
	size := len(data)
	if typ == websocket.TextMessage {
		size = u16len(string(data))
	}
	if f.texts > maxHostPer10 || size > maxHostBytes {
		c.old = true
		h.log.Warn("host dropped: too much", "room", short(rm.name))
		h.sendAllAway(rm)
		c.shut(1013, "too much")
		rm.host = nil
		h.dropRoom(rm)
		return
	}
	if typ == websocket.BinaryMessage {
		if len(data) >= 4 {
			id := binary.BigEndian.Uint32(data)
			if ch, ok := rm.pending[id]; ok {
				select {
				case ch <- append([]byte(nil), data[4:]...):
				default:
				}
			}
		}
		return
	}
	kind, num, rest, ok := parseLine(string(data))
	switch {
	case ok && kind == 'k':
		if reKid.MatchString(rest) {
			rm.kid = rest
			h.store.setKid(rm.name, rest)
		}
		return
	case ok && kind == 't':
		h.claim(c, now)
		return
	case ok && kind == 'x':
		h.unclaim(c)
		return
	}
	if !ok {
		return
	}
	g := rm.guests[num]
	if g == nil {
		return
	}
	if kind == 'm' {
		h.pass(g, rest)
	} else if reGuestEnd.MatchString(rest) {
		code, _ := strconv.Atoi(rest)
		g.shut(code, "")
	} else {
		g.shut(1011, "")
	}
}

// pass gives a guest one of the host's messages, and asks the guest to keep up.
func (h *hub) pass(g *conn, text string) {
	f := &g.flow
	n := u16len(text)
	f.sent += n
	f.after += n
	if f.sent > behind {
		g.shut(1013, "too slow")
		return
	}
	g.sendText(text)
	if f.ask == "" && f.sent > askAfter {
		var b [16]byte
		_, _ = rand.Read(b[:])
		f.ask = "~" + hex.EncodeToString(b[:])
		f.after = 0
		g.sendText(f.ask)
	}
}

// ---- guests -----------------------------------------------------------------------------------------------------

type verdict struct {
	status int    // an HTTP answer, before the line is opened
	text   string
	turn   int // a close code, after the line is opened (a page cannot read an HTTP status)
}

func (h *hub) guestCount(rm *room) (all, code int) {
	for _, g := range rm.guests {
		all++
		if g.isCode {
			code++
		}
	}
	return
}

// admitCheck: may a guest with this link key id (or typed first half) come in? hub.mu held.
func (h *hub) admitCheck(name, kid, code string, byCode bool, now time.Time) verdict {
	rm := h.rooms[name]
	var host *conn
	if rm != nil {
		host = rm.host
	}
	if byCode && (host == nil || host.old || host.half != code || now.After(host.halfEnd)) {
		return verdict{turn: 4404, text: "no such code"}
	}
	if host == nil || host.old {
		return verdict{status: 503, text: "no host"}
	}
	if !byCode && rm.kid != kid {
		return verdict{status: 403, text: "old link"} // the host never hears of it
	}
	all, codeGuests := h.guestCount(rm)
	if all >= maxGuests {
		return verdict{turn: full, text: "full"} // a close code, like "no such code": the page reads it and says the game is full
	}
	if byCode && codeGuests >= maxCodeGuests {
		return verdict{turn: full, text: "busy"}
	}
	return verdict{}
}

func (h *hub) precheck(name, kid, code string, byCode bool) verdict {
	h.mu.Lock()
	defer h.mu.Unlock()
	if h.closing {
		return verdict{status: 503, text: "restarting"}
	}
	return h.admitCheck(name, kid, code, byCode, time.Now())
}

func (h *hub) randomID(rm *room) (uint32, string) {
	for {
		var b [4]byte
		_, _ = rand.Read(b[:])
		id := binary.BigEndian.Uint32(b[:]) >> 1
		s := strconv.FormatUint(uint64(id), 10)
		if _, taken := rm.guests[s]; !taken {
			return id, s
		}
	}
}

// attachGuest registers a guest line and reads from it until it ends. addr is only passed on to the host.
func (h *hub) attachGuest(ws *websocket.Conn, name, kid, code string, byCode bool, addr string) {
	c := newConn(ws, queueLen)
	c.guest = true
	h.mu.Lock()
	v := h.admitCheck(name, kid, code, byCode, time.Now())
	if h.closing {
		v = verdict{turn: 1012}
	}
	if v.status != 0 || v.turn != 0 {
		h.mu.Unlock()
		turn := v.turn
		if turn == 0 {
			turn = 1012
		}
		c.shut(turn, v.text)
		h.readUntilDone(c, nil)
		c.hangUp()
		return
	}
	rm := h.rooms[name]
	c.room, c.isCode = rm, byCode
	c.id, c.idStr = h.randomID(rm)
	rm.guests[c.idStr] = c
	if byCode {
		rm.host.sendText("n" + c.idStr + ":" + code + " " + addr)
	} else {
		rm.host.sendText("o" + c.idStr + ":" + kid + " " + addr)
	}
	h.arm(rm)
	h.mu.Unlock()
	h.readUntilDone(c, h.guestMessage)
	h.guestGone(c)
}

func (h *hub) guestMessage(c *conn, typ int, data []byte) {
	if typ != websocket.TextMessage || u16len(string(data)) > maxGuestText {
		c.shut(1009, "too big")
		return
	}
	text := string(data)
	h.mu.Lock()
	defer h.mu.Unlock()
	rm := c.room
	if h.closing || rm == nil || rm.guests[c.idStr] != c {
		return
	}
	f := &c.flow
	if len(text) > 0 && text[0] == '~' { // the guest answers our "keep up" question
		if text == f.ask {
			f.ask = ""
			f.sent = f.after
		}
		return
	}
	now := time.Now()
	if now.Sub(f.since) > floodWindow {
		f.since, f.texts = now, 0
	}
	f.texts++
	if f.texts > maxTextsPer10 {
		c.shut(1013, "too fast")
		return
	}
	if rm.host == nil || rm.host.old {
		c.shut(1012, "host left")
		return
	}
	rm.host.sendText("m" + c.idStr + ":" + text)
}

func (h *hub) guestGone(c *conn) {
	h.mu.Lock()
	rm := c.room
	if !h.closing && rm != nil && rm.guests[c.idStr] == c {
		delete(rm.guests, c.idStr)
		if rm.host != nil && !rm.host.old {
			rm.host.sendText("c" + c.idStr + ":")
			if len(rm.guests) == 0 { // the room is empty again: the quiet hour starts now
				rm.lastGuest = time.Now()
				h.store.touchRoom(rm.name, rm.lastGuest)
				h.arm(rm)
			}
		}
	}
	h.mu.Unlock()
	c.hangUp()
}

// ---- pages and pictures -----------------------------------------------------------------------------------------

// hostPage: the controller page id of this room's live host ("" if none). With kid, only if the link key id matches.
func (h *hub) hostPage(name, kid string, checkKid bool) string {
	h.mu.Lock()
	defer h.mu.Unlock()
	rm := h.rooms[name]
	if rm == nil || rm.host == nil || rm.host.old || (checkKid && rm.kid != kid) {
		return ""
	}
	return rm.page
}

// askPicture asks the host for a picture and waits up to 8 seconds. status 0 = got bytes.
func (h *hub) askPicture(name, path string, gone <-chan struct{}) (body []byte, status int) {
	h.mu.Lock()
	rm := h.rooms[name]
	if rm == nil || rm.host == nil || rm.host.old || len(rm.pending) >= maxPending {
		h.mu.Unlock()
		return nil, 503
	}
	var id uint32
	for {
		var b [4]byte
		_, _ = rand.Read(b[:])
		id = binary.BigEndian.Uint32(b[:]) >> 1
		if _, taken := rm.pending[id]; !taken {
			break
		}
	}
	ch := make(chan []byte, 1)
	rm.pending[id] = ch
	rm.host.sendText("g" + strconv.FormatUint(uint64(id), 10) + ":" + path)
	h.mu.Unlock()
	timer := time.NewTimer(iconWait)
	defer timer.Stop()
	select {
	case body = <-ch:
	case <-timer.C:
	case <-gone:
	}
	h.mu.Lock()
	delete(rm.pending, id)
	h.mu.Unlock()
	return body, 0
}

// pictureType: pictures only, so a host can never slip in a page or a script.
func pictureType(b []byte) string {
	if len(b) < 16 {
		return ""
	}
	if b[0] == 137 && string(b[1:4]) == "PNG" {
		return "image/png"
	}
	if string(b[0:4]) == "RIFF" && string(b[8:12]) == "WEBP" {
		return "image/webp"
	}
	return ""
}

// ---- typed codes (docs/typed-code.md) -------------------------------------------------------------------------

func (h *hub) setHold(half, room string, until time.Time, persist bool) {
	if old := h.codes[half]; old != nil && old.timer != nil {
		old.timer.Stop()
	}
	hd := &hold{room: room, until: until}
	hd.timer = time.AfterFunc(time.Until(until), func() {
		h.mu.Lock()
		defer h.mu.Unlock()
		if h.codes[half] == hd {
			delete(h.codes, half)
			h.store.delCode(half)
		}
	})
	h.codes[half] = hd
	if persist {
		h.store.putCode(codeRow{Half: half, Room: room, Until: until})
	}
}

// findCode: which room does this live first half belong to? ("" = none.)
func (h *hub) findCode(half string) string {
	h.mu.Lock()
	defer h.mu.Unlock()
	if hd := h.codes[half]; hd != nil && hd.until.After(time.Now()) {
		return hd.room
	}
	return ""
}

func (h *hub) claimHold(half, room string, now time.Time) bool {
	live := h.codes[half]
	if live != nil && !live.until.After(now) {
		live = nil
	}
	if !reRoomName.MatchString(room) || (live != nil && live.room != room) {
		return false
	}
	h.setHold(half, room, now.Add(codeLife), true)
	return true
}

// claim: the host asks for a typed code's first half. At most one a second; a free half is held for 10 minutes.
func (h *hub) claim(c *conn, now time.Time) {
	rm := c.room
	if now.Sub(rm.claimed) < claimGap {
		c.sendText("t0:")
		return
	}
	rm.claimed = now
	h.unclaim(c)
	for i := 0; i < 8; i++ {
		var b [4]byte
		_, _ = rand.Read(b[:])
		half := make([]byte, 4)
		for j := range half {
			half[j] = codeAlphabet[b[j]&31]
		}
		if !h.claimHold(string(half), rm.name, now) {
			continue
		}
		if c.dead.Load() {
			return
		}
		c.half, c.halfEnd = string(half), now.Add(codeLife)
		c.sendText("t0:" + c.half)
		return
	}
	c.sendText("t0:")
}

func (h *hub) unclaim(c *conn) {
	if c.half == "" {
		return
	}
	half := c.half
	c.half, c.halfEnd = "", time.Time{}
	if hd := h.codes[half]; hd != nil && hd.until.After(time.Now()) && hd.room == c.room.name {
		if hd.timer != nil {
			hd.timer.Stop()
		}
		delete(h.codes, half)
		h.store.delCode(half)
	}
}

// ---- shutting down ----------------------------------------------------------------------------------------------

// shutdown: tell every line to come back (1012, "service restart"), note the quiet clocks, and write the database.
// The rooms stay in the database; they are not forgotten. Hosts and guests reconnect to the next run.
func (h *hub) shutdown() {
	h.mu.Lock()
	h.closing = true
	now := time.Now()
	for _, rm := range h.rooms {
		if rm.timer != nil {
			rm.timer.Stop()
		}
		if len(rm.guests) > 0 { // they leave now: the quiet hour starts at this moment
			rm.lastGuest = now
			h.store.touchRoom(rm.name, now)
		}
		for _, g := range rm.guests {
			g.shut(1012, "relay restarting")
		}
		if rm.host != nil {
			rm.host.shut(1012, "relay restarting")
		}
	}
	for _, hd := range h.codes {
		if hd.timer != nil {
			hd.timer.Stop()
		}
	}
	h.mu.Unlock()
	close(h.stop)
	h.wg.Wait()
	for i := 0; i < 100 && h.loops.Load() > 0; i++ { // up to 2 seconds for the lines to say goodbye
		time.Sleep(20 * time.Millisecond)
	}
	h.store.flush()
}
