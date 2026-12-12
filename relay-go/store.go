package main

// The database: SQLite in one data folder, WAL mode. It keeps only what a restart should not lose:
//   rooms   room id, page id, link key id (public name of the link key), start number, born time, last-guest time
//   codes   a typed code's first half, its room, when it runs out
// Never message contents, pictures, secrets or addresses. The program's memory is the working copy; the database is
// written behind it by one goroutine (so a slow disk never stalls a game) and read once, at start.

import (
	"database/sql"
	"fmt"
	"log/slog"
	"os"
	"path/filepath"
	"sync"
	"time"

	_ "modernc.org/sqlite"
)

type roomRow struct {
	Room      string
	Page      string
	Kid       string
	N         uint64
	Born      time.Time
	LastGuest time.Time
}

type codeRow struct {
	Half  string
	Room  string
	Until time.Time
}

type op struct {
	query string
	args  []any
	done  chan struct{} // closed once this op (and all before it) is on disk; for flush()
}

type store struct {
	db  *sql.DB
	q   chan op
	wg  sync.WaitGroup
	log *slog.Logger
	mu  sync.Mutex
	end bool
}

const schema = `
CREATE TABLE IF NOT EXISTS rooms (
  room       TEXT PRIMARY KEY,
  page       TEXT NOT NULL,
  kid        TEXT NOT NULL,
  n          INTEGER NOT NULL,
  born       INTEGER NOT NULL,   -- unix ms: the room's age clock
  last_guest INTEGER NOT NULL    -- unix ms: the quiet clock (last guest left or host came; bumped while guests are in)
);
CREATE TABLE IF NOT EXISTS codes (
  half  TEXT PRIMARY KEY,        -- first four characters of a typed code
  room  TEXT NOT NULL,
  until INTEGER NOT NULL         -- unix ms
);
PRAGMA user_version = 1;`

func openStore(dir string, log *slog.Logger) (*store, error) {
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return nil, err
	}
	path := filepath.Join(dir, "relay.db")
	dsn := "file:" + filepath.ToSlash(path) + "?_pragma=journal_mode(WAL)&_pragma=busy_timeout(5000)&_pragma=synchronous(NORMAL)&_pragma=foreign_keys(1)"
	db, err := sql.Open("sqlite", dsn)
	if err != nil {
		return nil, err
	}
	db.SetMaxOpenConns(1)
	if _, err := db.Exec(schema); err != nil {
		db.Close()
		return nil, fmt.Errorf("database %s: %w", path, err)
	}
	_ = os.Chmod(path, 0o600)
	s := &store{db: db, q: make(chan op, 4096), log: log}
	s.wg.Add(1)
	go s.writer()
	return s, nil
}

func ms(t time.Time) int64 { return t.UnixMilli() }

func (s *store) loadRooms() ([]roomRow, error) {
	rows, err := s.db.Query(`SELECT room, page, kid, n, born, last_guest FROM rooms`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []roomRow
	for rows.Next() {
		var r roomRow
		var n, born, last int64
		if err := rows.Scan(&r.Room, &r.Page, &r.Kid, &n, &born, &last); err != nil {
			return nil, err
		}
		r.N, r.Born, r.LastGuest = uint64(n), time.UnixMilli(born), time.UnixMilli(last)
		out = append(out, r)
	}
	return out, rows.Err()
}

func (s *store) loadCodes() ([]codeRow, error) {
	rows, err := s.db.Query(`SELECT half, room, until FROM codes`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []codeRow
	for rows.Next() {
		var c codeRow
		var until int64
		if err := rows.Scan(&c.Half, &c.Room, &until); err != nil {
			return nil, err
		}
		c.Until = time.UnixMilli(until)
		out = append(out, c)
	}
	return out, rows.Err()
}

// push queues a write. It blocks only if 4096 writes are already waiting.
func (s *store) push(o op) {
	s.mu.Lock()
	ended := s.end
	s.mu.Unlock()
	if ended {
		return
	}
	s.q <- o
}

func (s *store) putRoom(r roomRow) {
	s.push(op{query: `INSERT INTO rooms(room,page,kid,n,born,last_guest) VALUES(?,?,?,?,?,?)
		ON CONFLICT(room) DO UPDATE SET page=excluded.page, kid=excluded.kid, n=excluded.n, born=excluded.born, last_guest=excluded.last_guest`,
		args: []any{r.Room, r.Page, r.Kid, int64(r.N), ms(r.Born), ms(r.LastGuest)}})
}
func (s *store) setKid(room, kid string) {
	s.push(op{query: `UPDATE rooms SET kid=? WHERE room=?`, args: []any{kid, room}})
}
func (s *store) touchRoom(room string, last time.Time) {
	s.push(op{query: `UPDATE rooms SET last_guest=? WHERE room=?`, args: []any{ms(last), room}})
}
func (s *store) delRoom(room string) {
	s.push(op{query: `DELETE FROM rooms WHERE room=?`, args: []any{room}})
}
func (s *store) putCode(c codeRow) {
	s.push(op{query: `INSERT INTO codes(half,room,until) VALUES(?,?,?) ON CONFLICT(half) DO UPDATE SET room=excluded.room, until=excluded.until`,
		args: []any{c.Half, c.Room, ms(c.Until)}})
}
func (s *store) delCode(half string) {
	s.push(op{query: `DELETE FROM codes WHERE half=?`, args: []any{half}})
}

// sweep removes rows whose time has run out (the program does this itself as timers fire; this is the safety net).
func (s *store) sweep(now time.Time, age, idle time.Duration) {
	s.push(op{query: `DELETE FROM rooms WHERE born + ? <= ? OR last_guest + ? <= ?`,
		args: []any{age.Milliseconds(), ms(now), idle.Milliseconds(), ms(now)}})
	s.push(op{query: `DELETE FROM codes WHERE until <= ?`, args: []any{ms(now)}})
}

// flush waits until everything queued so far is on disk.
func (s *store) flush() {
	d := make(chan struct{})
	s.push(op{done: d})
	select {
	case <-d:
	case <-time.After(10 * time.Second):
	}
}

func (s *store) writer() {
	defer s.wg.Done()
	for first := range s.q {
		batch := []op{first}
	more:
		for len(batch) < 256 {
			select {
			case o, ok := <-s.q:
				if !ok {
					break more
				}
				batch = append(batch, o)
			default:
				break more
			}
		}
		tx, err := s.db.Begin()
		if err == nil {
			for _, o := range batch {
				if o.query == "" {
					continue
				}
				if _, e := tx.Exec(o.query, o.args...); e != nil {
					s.log.Error("database write failed", "err", e)
				}
			}
			err = tx.Commit()
		}
		if err != nil {
			s.log.Error("database commit failed", "err", err)
		}
		for _, o := range batch {
			if o.done != nil {
				close(o.done)
			}
		}
	}
}

// close writes what is queued, then closes the database cleanly (folding the WAL into the main file).
func (s *store) close() error {
	s.mu.Lock()
	if s.end {
		s.mu.Unlock()
		return nil
	}
	s.end = true
	s.mu.Unlock()
	close(s.q)
	s.wg.Wait()
	_, _ = s.db.Exec(`PRAGMA wal_checkpoint(TRUNCATE)`)
	return s.db.Close()
}
