package main

// One WebSocket line (a host's or a guest's). Writes go through a queue and one writer goroutine, so a slow phone can
// never stall the host's line; if a queue fills up the line is cut.

import (
	"sync"
	"sync/atomic"
	"time"

	"github.com/gorilla/websocket"
)

const (
	queueLen    = 4096
	writeWait   = 15 * time.Second
	pingEvery   = 30 * time.Second
	readTimeout = 100 * time.Second // any frame, ping answers included, renews it
)

type frame struct {
	typ  int // websocket.TextMessage, BinaryMessage, or CloseMessage
	data []byte
	code int
}

type conn struct {
	ws    *websocket.Conn
	out   chan frame
	quit  chan struct{}
	dead  atomic.Bool
	once  sync.Once
	guest bool

	// Everything below is guarded by hub.mu.
	room    *room
	id      uint32
	idStr   string
	isCode  bool // a guest who came with a typed code
	old     bool // a host that was replaced, closed or dropped: its lines no longer count
	half    string
	halfEnd time.Time
	flow    flow
}

// How far a guest or host has got: for the flow-control and flood limits (same numbers as relay/src/relay.js).
type flow struct {
	sent  int
	after int
	ask   string
	since time.Time
	texts int
}

func newConn(ws *websocket.Conn) *conn {
	c := &conn{ws: ws, out: make(chan frame, queueLen), quit: make(chan struct{})}
	go c.writer()
	return c
}

func (c *conn) writer() {
	tick := time.NewTicker(pingEvery)
	defer tick.Stop()
	for {
		select {
		case <-c.quit:
			return
		case <-tick.C:
			_ = c.ws.WriteControl(websocket.PingMessage, nil, time.Now().Add(writeWait))
		case f := <-c.out:
			if f.typ == websocket.CloseMessage {
				_ = c.ws.WriteControl(websocket.CloseMessage, websocket.FormatCloseMessage(f.code, string(f.data)), time.Now().Add(writeWait))
				// give the other side a moment to answer the close, then hang up
				time.AfterFunc(2*time.Second, c.hangUp)
				c.dead.Store(true)
				return
			}
			_ = c.ws.SetWriteDeadline(time.Now().Add(writeWait))
			if err := c.ws.WriteMessage(f.typ, f.data); err != nil {
				c.hangUp()
				return
			}
		}
	}
}

// send queues a frame; false if the line is gone or too far behind (then it is cut).
func (c *conn) send(typ int, data []byte) bool {
	if c.dead.Load() {
		return false
	}
	select {
	case c.out <- frame{typ: typ, data: data}:
		return true
	default:
		c.hangUp()
		return false
	}
}

func (c *conn) sendText(s string) bool { return c.send(websocket.TextMessage, []byte(s)) }

// shut closes the line with a code the other side can read, after what is already queued.
func (c *conn) shut(code int, why string) {
	if c.dead.Swap(true) {
		return
	}
	reason := []byte(why)
	if len(reason) > 100 {
		reason = reason[:100]
	}
	select {
	case c.out <- frame{typ: websocket.CloseMessage, data: reason, code: code}:
	default:
		c.hangUp()
	}
}

// hangUp drops the line at once, without a goodbye.
func (c *conn) hangUp() {
	c.dead.Store(true)
	c.once.Do(func() {
		close(c.quit)
		_ = c.ws.Close()
	})
}

// u16len is the length JavaScript's string.length would give (the Worker's limits are in those units).
func u16len(s string) int {
	n := 0
	for _, r := range s {
		if r >= 0x10000 {
			n += 2
		} else {
			n++
		}
	}
	return n
}
