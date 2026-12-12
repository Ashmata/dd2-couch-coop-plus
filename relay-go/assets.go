package main

// The saved pages and the start screen's files. In a release they are inside the program (go:embed, filled by
// build.sh); for tests or a quick look they can be read from a folder instead (-assets-dir).
//
// Layout (the same inside the program and in a folder):
//   pages/<page id>.html   the controller page of each mod version
//   pages/index.json       page id -> the hashes of its scripts (for the Content-Security-Policy)
//   pages/app/*.png        the app's icons
//   app.json               the start screen, offline page, manifest and service worker, made from relay/src/app.js

import (
	"embed"
	"encoding/json"
	"fmt"
	"io/fs"
	"os"
	"strings"
)

//go:embed all:assets
var embeddedAssets embed.FS

type appRoute struct {
	Status  int               `json:"status"`
	Headers map[string]string `json:"headers"`
	Body    string            `json:"body"`
}

type assets struct {
	fsys   fs.FS
	index  map[string][]string
	app    map[string]appRoute
	icons  map[string]bool
}

// The icons the app may hand out (ICONS in relay/src/app.js).
var iconNames = []string{"icon-192.png", "icon-512.png", "maskable-512.png", "apple-touch-icon.png", "favicon-48.png"}

func loadAssets(dir string) (*assets, error) {
	var fsys fs.FS
	if dir != "" {
		fsys = os.DirFS(dir)
	} else {
		sub, err := fs.Sub(embeddedAssets, "assets")
		if err != nil {
			return nil, err
		}
		fsys = sub
	}
	return loadAssetsFS(fsys)
}

func loadAssetsFS(fsys fs.FS) (*assets, error) {
	a := &assets{fsys: fsys, icons: map[string]bool{}}
	raw, err := fs.ReadFile(fsys, "pages/index.json")
	if err != nil {
		return nil, fmt.Errorf("no saved pages (run build.sh first, or pass -assets-dir): %w", err)
	}
	if err := json.Unmarshal(raw, &a.index); err != nil {
		return nil, fmt.Errorf("pages/index.json: %w", err)
	}
	raw, err = fs.ReadFile(fsys, "app.json")
	if err != nil {
		return nil, fmt.Errorf("no app.json (run build.sh first): %w", err)
	}
	if err := json.Unmarshal(raw, &a.app); err != nil {
		return nil, fmt.Errorf("app.json: %w", err)
	}
	for _, n := range iconNames {
		a.icons[n] = true
	}
	return a, nil
}

// known: does the relay have the controller page of this mod version? (A page id is only a name in the index.)
func (a *assets) known(page string) bool {
	_, ok := a.index[page]
	return ok
}

func (a *assets) pageFile(page string) ([]byte, error) {
	if !a.known(page) || strings.ContainsAny(page, "/\\.") {
		return nil, fs.ErrNotExist
	}
	return fs.ReadFile(a.fsys, "pages/"+page+".html")
}

func (a *assets) icon(name string) ([]byte, bool) {
	if !a.icons[name] {
		return nil, false
	}
	b, err := fs.ReadFile(a.fsys, "pages/app/"+name)
	return b, err == nil
}
