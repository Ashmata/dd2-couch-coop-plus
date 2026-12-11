#!/usr/bin/env python3
"""Assembles the controller page, src/Plugin/Web/page/index.html, from its parts in src/Plugin/Web/page-parts/.

    python3 build_page.py            # check only: exit 0 when index.html is exactly what the parts make, 1 when not
    python3 build_page.py --write    # write index.html from the parts (tools/build.sh does this before every build)

The phone gets one self-contained file: no loads, so the relay's Content-Security-Policy can allow the page's
scripts by their hash (relay/build.py). For reading and editing, the page is kept in pieces instead:

    page-parts/page.html    the shell: head, body markup, and one line <!-- part: NAME --> where each piece goes
    page-parts/style/*.css   the style sheet, in pieces, all inside the shell's one <style>
    page-parts/script/*.js   the page's script, in pieces, all inside the shell's last <script>. Together they are ONE
                             function: start.js opens it and keyboard-start.js closes it, so a piece is not a script
                             of its own and every piece sees every other piece's names.
    page-parts/sealed.js, typedcode.js   the crypto, each in its own <script> (sync_sealed.py checks the copies)

Each part line is replaced by the part's bytes, nothing else changes, so the same parts always make the same page.
Edit the parts, never index.html: the next build writes it again.
"""
import os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
PARTS = os.path.join(ROOT, "src", "Plugin", "Web", "page-parts")
SHELL = os.path.join(PARTS, "page.html")
PAGE = os.path.join(ROOT, "src", "Plugin", "Web", "page", "index.html")
PART = re.compile(rb"^<!-- part: ([a-z0-9_./-]+) -->\n", re.M)


def read(path):
    with open(path, "rb") as f:
        return f.read()


def assemble(shell=SHELL, parts=PARTS):
    """-> the page's bytes. Raises ValueError when a part is missing, does not end a line, or could close its block."""
    def one(m):
        name = m.group(1).decode()
        path = os.path.normpath(os.path.join(parts, name))
        if not path.startswith(os.path.normpath(parts) + os.sep) or not os.path.isfile(path):
            raise ValueError("no part %s in page-parts" % name)
        data = read(path)
        if not data.endswith(b"\n"):
            raise ValueError("%s must end with a line break" % name)
        low = data.lower()
        if b"</script" in low or b"</style" in low:
            raise ValueError("%s contains '</script' or '</style', which would end its block in the page" % name)
        return data
    return PART.sub(one, read(shell))


def check():
    """-> '' when index.html is exactly what the parts make, else a sentence saying what is wrong."""
    try:
        made = assemble()
    except ValueError as e:
        return str(e)
    if made != read(PAGE):
        return "src/Plugin/Web/page/index.html differs from what page-parts make (run tools/controller-mock/build_page.py --write)"
    return ""


def main():
    if "--write" in sys.argv:
        try:
            made = assemble()
        except ValueError as e:
            print(e)
            return 1
        if os.path.exists(PAGE) and read(PAGE) == made:
            print("page unchanged (%d bytes)" % len(made))
            return 0
        with open(PAGE, "wb") as f:
            f.write(made)
        print("page written from page-parts (%d bytes)" % len(made))
        return 0
    problem = check()
    print(problem or "index.html is exactly what page-parts make")
    return 1 if problem else 0


if __name__ == "__main__":
    sys.exit(main())
