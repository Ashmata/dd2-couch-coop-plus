// dd2-relay: the DD2 Couch Co-op+ relay as a standalone program (Go + SQLite). It is the Cloudflare Worker in
// relay/ with the same wire protocol, so the mod and the phone pages work unchanged. Plain words: README.md.
package main

import (
	"context"
	"errors"
	"net"
	"net/http"
	"os"
	"os/signal"
	"syscall"
	"time"
)

func main() {
	cfg, err := parseConfig(os.Args[1:], os.Getenv, os.Stderr)
	if err != nil {
		os.Exit(2)
	}
	if err := run(cfg); err != nil {
		cfg.Log.Error("stopped with an error", "err", err)
		os.Exit(1)
	}
}

func run(cfg *config) error {
	srv, err := newServer(cfg)
	if err != nil {
		return err
	}
	ln, err := net.Listen("tcp", cfg.Listen)
	if err != nil {
		srv.close()
		return err
	}
	hs := &http.Server{Handler: srv, ReadHeaderTimeout: 10 * time.Second, IdleTimeout: 120 * time.Second}
	errc := make(chan error, 1)
	go func() { errc <- hs.Serve(ln) }()
	cfg.Log.Info("relay up", "listen", ln.Addr().String(), "data", cfg.DataDir, "ip_header", cfg.IPHeader,
		"room_idle", cfg.RoomIdle.String(), "room_age", cfg.RoomAge.String(), "calls_per_min", cfg.CallsPerMin, "loads_per_min", cfg.LoadsPerMin)

	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGINT, syscall.SIGTERM)
	defer stop()
	select {
	case err = <-errc:
		if errors.Is(err, http.ErrServerClosed) {
			err = nil
		}
	case <-ctx.Done():
		cfg.Log.Info("shutting down")
	}
	// Stop taking new visitors, then tell every line to come back (1012) and close the database cleanly.
	sctx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
	_ = hs.Shutdown(sctx)
	cancel()
	_ = hs.Close()
	if e := srv.close(); e != nil && err == nil {
		err = e
	}
	cfg.Log.Info("stopped")
	return err
}
