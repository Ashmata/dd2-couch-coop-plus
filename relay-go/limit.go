package main

// Per-address limits, the same numbers as relay/wrangler.jsonc: CALLS 60 a minute (opening a line), LOADS 1500 a
// minute (the page and its pictures). A fixed one-minute window per address, in memory only; old windows are swept.

import (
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
