#!/usr/bin/env python3
"""Keeps the copies of the page's crypto scripts (sealed.js, typedcode.js) identical to their sources.

    python3 sync_sealed.py            # check only: exit 0 when every copy in the page is byte-identical, 1 when one drifted
    python3 sync_sealed.py --write    # replace the page's copies with the current sources

The page must stay one self-contained file, so the crypto is pasted in rather than loaded. Edit
src/Plugin/Web/page-parts/*.js (and run their vector tests), never the copies in the page. typedcode.js comes right
after sealed.js (it uses Dd2Sealed); relay/build.py hashes every <script> of the page for the relay's CSP.
"""
import os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
PARTS = os.path.join(ROOT, "src", "Plugin", "Web", "page-parts")
PAGE = os.path.join(ROOT, "src", "Plugin", "Web", "page", "index.html")
NAMES = ("sealed.js", "typedcode.js")
# The host's screen share page (docs/screen-share.md) carries sealed.js only.
SHARE = os.path.join(ROOT, "src", "Plugin", "Web", "page", "share.html")
SHARE_NAMES = ("sealed.js",)
SOURCE = os.path.join(PARTS, "sealed.js")


def markers(name):
    begin = ("<!-- %s BEGIN: verbatim copy of src/Plugin/Web/page-parts/%s. Do not edit here; "
             "re-sync with tools/controller-mock/sync_sealed.py --write -->\n<script>\n" % (name, name)).encode()
    end = ("</script>\n<!-- %s END -->\n" % name).encode()
    return begin, end


BEGIN, END = markers("sealed.js")


def read(path):
    with open(path, "rb") as f:
        return f.read()


def inlined(page, name="sealed.js"):
    """-> (start, end) byte offsets of the pasted copy inside the page, or None when the markers are missing."""
    begin, end = markers(name)
    a = page.find(begin)
    b = page.find(end, a + len(begin)) if a >= 0 else -1
    return (a + len(begin), b) if a >= 0 and b >= 0 else None


def check(page_path=PAGE, parts=PARTS):
    """-> '' when every copy is identical, else a sentence saying what is wrong."""
    if page_path == PAGE and os.path.exists(SHARE):
        share = read(SHARE)
        for name in SHARE_NAMES:
            span = inlined(share, name)
            if not span:
                return "share.html has no %s BEGIN/END markers" % name
            if share[span[0]:span[1]] != read(os.path.join(parts, name)):
                return "the copy of %s in share.html differs from src/Plugin/Web/page-parts/%s (run sync_sealed.py --write)" % (name, name)
    page = read(page_path)
    for name in NAMES:
        span = inlined(page, name)
        if not span:
            return "the page has no %s BEGIN/END markers" % name
        if page[span[0]:span[1]] != read(os.path.join(parts, name)):
            return "the copy of %s in the page differs from src/Plugin/Web/page-parts/%s (run sync_sealed.py --write)" % (name, name)
    a, b = inlined(page, "sealed.js"), inlined(page, "typedcode.js")
    if b[0] < a[1]:
        return "typedcode.js must come after sealed.js in the page"
    return ""


def main():
    if "--write" in sys.argv:
        page = read(PAGE)
        for name in NAMES:
            source = read(os.path.join(PARTS, name))
            if b"</script" in source.lower():
                print("%s contains '</script', which cannot be pasted into a page" % name)
                return 1
            span = inlined(page, name)
            if not span:
                print("the page has no %s BEGIN/END markers" % name)
                return 1
            page = page[:span[0]] + source + page[span[1]:]
            print("page updated from %s (%d bytes)" % (name, len(source)))
        with open(PAGE, "wb") as f:
            f.write(page)
        share = read(SHARE)
        for name in SHARE_NAMES:
            span = inlined(share, name)
            if not span:
                print("share.html has no %s BEGIN/END markers" % name)
                return 1
            share = share[:span[0]] + read(os.path.join(PARTS, name)) + share[span[1]:]
            print("share.html updated from %s" % name)
        with open(SHARE, "wb") as f:
            f.write(share)
        return 0
    problem = check()
    print(problem or "sealed.js and typedcode.js in the page are identical to their sources")
    return 1 if problem else 0


if __name__ == "__main__":
    sys.exit(main())
