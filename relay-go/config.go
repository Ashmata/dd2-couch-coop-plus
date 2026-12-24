package main

import (
	"flag"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/netip"
	"strconv"
	"strings"
	"time"
)

// config: every setting has a flag and an environment variable (the flag wins).
type config struct {
	Listen       string        // -listen / LISTEN_ADDR
	DataDir      string        // -data / DATA_DIR (systemd: STATE_DIRECTORY)
	AssetsDir    string        // -assets-dir / ASSETS_DIR: read pages from a folder instead of the built-in ones
	IPHeader     string        // -ip-header / IP_HEADER: cf | xff | none  (where the visitor's real address is)
	PublicOrigin string        // -public-origin / PUBLIC_ORIGIN: e.g. https://play.ashmatonia.dev (else worked out from each request)
	RoomIdle     time.Duration // -room-idle-ms / ROOM_IDLE_MS (default one hour)
	RoomAge      time.Duration // -room-age-ms / ROOM_AGE_MS (default one day)
	CallsPerMin  int           // -calls-per-min / CALLS_PER_MIN (default 60)
	LoadsPerMin  int           // -loads-per-min / LOADS_PER_MIN (default 1500)
	MaxLines     int           // -max-lines / MAX_LINES (default 3000): lines open at the same moment, in all
	LinesPerIP   int           // -lines-per-ip / LINES_PER_IP (default 64): ... from one address (an IPv6 /64 counts as one)
	LogFormat    string        // -log-format / LOG_FORMAT: text | json
	Tick         time.Duration // how often a room with guests renews its quiet clock in the database

	Log          *slog.Logger
	calls, loads *limiter
	lines        *lines
}

func parseConfig(args []string, getenv func(string) string, logOut io.Writer) (*config, error) {
	c := &config{}
	env := func(k, def string) string {
		if v := getenv(k); v != "" {
			return v
		}
		return def
	}
	envInt := func(k string, def int64) int64 {
		if v, err := strconv.ParseInt(getenv(k), 10, 64); err == nil {
			return v
		}
		return def
	}
	fs := flag.NewFlagSet("dd2-relay", flag.ContinueOnError)
	fs.StringVar(&c.Listen, "listen", env("LISTEN_ADDR", "127.0.0.1:8787"), "address to listen on")
	fs.StringVar(&c.DataDir, "data", env("DATA_DIR", env("STATE_DIRECTORY", "./data")), "folder for the database")
	fs.StringVar(&c.AssetsDir, "assets-dir", env("ASSETS_DIR", ""), "read pages from this folder instead of the ones built in")
	fs.StringVar(&c.IPHeader, "ip-header", env("IP_HEADER", "none"), "where the visitor's address is: cf (CF-Connecting-IP), xff (X-Forwarded-For), none; only trusted from loopback")
	fs.StringVar(&c.PublicOrigin, "public-origin", env("PUBLIC_ORIGIN", ""), "the public address, e.g. https://play.ashmatonia.dev (default: worked out per request)")
	idle := fs.Int64("room-idle-ms", envInt("ROOM_IDLE_MS", 60*60*1000), "close a room with no guest after this many ms")
	age := fs.Int64("room-age-ms", envInt("ROOM_AGE_MS", 24*60*60*1000), "close any room after this many ms")
	fs.IntVar(&c.CallsPerMin, "calls-per-min", int(envInt("CALLS_PER_MIN", 60)), "lines one address may open per minute")
	fs.IntVar(&c.LoadsPerMin, "loads-per-min", int(envInt("LOADS_PER_MIN", 1500)), "page and picture loads one address may make per minute")
	fs.IntVar(&c.MaxLines, "max-lines", int(envInt("MAX_LINES", 3000)), "lines open at the same moment, in all (0 = no cap)")
	fs.IntVar(&c.LinesPerIP, "lines-per-ip", int(envInt("LINES_PER_IP", 64)), "lines one address may have open at the same moment (0 = no cap)")
	fs.StringVar(&c.LogFormat, "log-format", env("LOG_FORMAT", "text"), "text or json")
	tick := fs.Int64("tick-ms", 30000, "how often rooms with guests renew their quiet clock in the database")
	fs.SetOutput(logOut)
	if err := fs.Parse(args); err != nil {
		return nil, err
	}
	if *idle <= 0 || *age <= 0 {
		return nil, fmt.Errorf("room times must be positive")
	}
	switch c.IPHeader {
	case "cf", "xff", "none":
	default:
		return nil, fmt.Errorf("-ip-header must be cf, xff or none")
	}
	c.PublicOrigin = strings.TrimRight(c.PublicOrigin, "/")
	c.RoomIdle, c.RoomAge, c.Tick = time.Duration(*idle)*time.Millisecond, time.Duration(*age)*time.Millisecond, time.Duration(*tick)*time.Millisecond
	var lh slog.Handler
	if c.LogFormat == "json" {
		lh = slog.NewJSONHandler(logOut, nil)
	} else {
		lh = slog.NewTextHandler(logOut, nil)
	}
	c.Log = slog.New(lh)
	c.calls, c.loads = newLimiter(c.CallsPerMin, time.Minute), newLimiter(c.LoadsPerMin, time.Minute)
	c.lines = newLines(c.MaxLines, c.LinesPerIP)
	return c, nil
}

func isLoopback(host string) bool {
	a, err := netip.ParseAddr(host)
	return err == nil && a.Unmap().IsLoopback()
}

func peerOf(r *http.Request) string {
	h, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		return r.RemoteAddr
	}
	return h
}

// fromProxy: did this request come from the proxy on this machine? Only then are forwarding headers believed.
func fromProxy(r *http.Request) bool { return isLoopback(peerOf(r)) }

// clientIP is the visitor's address: from the proxy's header when it is set up and the request came from this machine.
func (c *config) clientIP(r *http.Request) string {
	peer := peerOf(r)
	if a, err := netip.ParseAddr(peer); err == nil {
		peer = a.Unmap().String()
	}
	if c.IPHeader == "none" || !fromProxy(r) {
		return peer
	}
	var raw string
	switch c.IPHeader {
	case "cf":
		raw = r.Header.Get("CF-Connecting-IP")
	case "xff":
		parts := strings.Split(strings.Join(r.Header.Values("X-Forwarded-For"), ","), ",")
		raw = parts[len(parts)-1] // the proxy adds the address it saw last
	}
	if a, err := netip.ParseAddr(strings.TrimSpace(raw)); err == nil {
		return a.Unmap().String()
	}
	return peer
}

func (c *config) origin(r *http.Request) string {
	if c.PublicOrigin != "" {
		return c.PublicOrigin
	}
	scheme := "http"
	if r.TLS != nil || (fromProxy(r) && strings.EqualFold(r.Header.Get("X-Forwarded-Proto"), "https")) {
		scheme = "https"
	}
	return scheme + "://" + r.Host
}
