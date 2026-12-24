package main

// Per-address limits, the same numbers as relay/wrangler.jsonc: CALLS 60 a minute (opening a line), LOADS 1500 a
// minute (the page and its pictures). A fixed one-minute window per address, in memory only; old windows are swept.

import (
	"net/netip"
	"sync"
	"time"
)

type limiter struct {
	mu     sync.Mutex
	limit  int
	window time.Duration
	m      map[string]*bucket
	now    func() time.Time
}

type bucket struct {
	start time.Time
	count int
}

const maxBuckets = 200000

func newLimiter(limit int, window time.Duration) *limiter {
	return &limiter{limit: limit, window: window, m: map[string]*bucket{}, now: time.Now}
}

// allow counts one call from key and says whether it is within the limit.
func (l *limiter) allow(key string) bool {
	if l.limit <= 0 {
		return true
	}
	now := l.now()
	l.mu.Lock()
	defer l.mu.Unlock()
	b := l.m[key]
	if b == nil {
		if len(l.m) >= maxBuckets {
			l.sweepLocked(now)
			if len(l.m) >= maxBuckets {
				key = "*" // a flood of addresses shares one bucket rather than growing the map
				b = l.m[key]
			}
		}
		if b == nil {
			b = &bucket{start: now}
			l.m[key] = b
		}
	}
	if now.Sub(b.start) >= l.window {
		b.start, b.count = now, 0
	}
	b.count++
	return b.count <= l.limit
}

func (l *limiter) sweepLocked(now time.Time) {
	for k, b := range l.m {
		if now.Sub(b.start) >= l.window {
			delete(l.m, k)
		}
	}
}

// netKey: whose limit an address counts against. One home gets a whole /64 of IPv6 addresses, so those count as one.
func netKey(ip string) string {
	a, err := netip.ParseAddr(ip)
	if err != nil || !a.Is6() || a.Is4In6() {
		return ip
	}
	p, err := a.WithZone("").Prefix(64)
	if err != nil {
		return ip
	}
	return p.String()
}

// lines caps the lines open at the same moment: in all, and per address. The per-minute limit above only slows down
// how fast they are opened; a line can stay open for a day, so without this a few machines could fill the memory.
type lines struct {
	mu         sync.Mutex
	max, perIP int
	all        int
	by         map[string]int
}

func newLines(max, perIP int) *lines { return &lines{max: max, perIP: perIP, by: map[string]int{}} }

// take claims a place. status 0 = yes (give it back with done), else the HTTP answer.
func (l *lines) take(key string) (status int, text string) {
	l.mu.Lock()
	defer l.mu.Unlock()
	if l.perIP > 0 && l.by[key] >= l.perIP {
		return 429, "too many lines from this address"
	}
	if l.max > 0 && l.all >= l.max {
		return 503, "the relay is full"
	}
	l.all++
	l.by[key]++
	return 0, ""
}

func (l *lines) done(key string) {
	l.mu.Lock()
	defer l.mu.Unlock()
	l.all--
	if l.by[key]--; l.by[key] <= 0 {
		delete(l.by, key)
	}
}

func (l *limiter) sweep() {
	l.mu.Lock()
	l.sweepLocked(l.now())
	l.mu.Unlock()
}

func (l *limiter) size() int {
	l.mu.Lock()
	defer l.mu.Unlock()
	return len(l.m)
}
