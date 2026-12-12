"""Wording checks on the page's own text (review 2026-12-11). No browser: reads src/Plugin/Web/page-parts.

Every piece of text a player can read is a string in the page's scripts or plain text in page.html. This pulls those
out (comments, regular expressions and the debug log's lines are not player text) and fails when one of them
  - says "the screen" where it means the Shared Screen (the screen everyone watches is always "the Shared Screen";
    "the host's screen" on the join screens is left for the owner to decide and is not judged here), or
  - holds an em dash (player text uses a colon or a full stop).
Part of check_page.py: run(check). Alone: python3 page_checks_words.py
"""
import glob, os, re

PARTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "src", "Plugin", "Web", "page-parts")
BEFORE_REGEX = set("(,=:[!&|?{};\n")


def strings(js):
    """The string literals of a script, in order. Comments and regular expression literals are skipped."""
    out, i, n, last = [], 0, len(js), "\n"
    while i < n:
        c = js[i]
        if c == "/" and js[i + 1:i + 2] == "/":
            i = js.find("\n", i)
            i = n if i < 0 else i
        elif c == "/" and js[i + 1:i + 2] == "*":
            i = js.find("*/", i) + 2
        elif c == "/" and last in BEFORE_REGEX:
            i += 1
            in_class = False
            while i < n and (js[i] != "/" or in_class) and js[i] != "\n":
                if js[i] == "\\":
                    i += 1
                elif js[i] == "[":
                    in_class = True
                elif js[i] == "]":
                    in_class = False
                i += 1
            i += 1
            last = "/"
        elif c in "'\"`":
            j, text = i + 1, []
            while j < n and js[j] != c:
                if js[j] == "\\":
                    text.append(js[j:j + 2])
                    j += 2
                else:
                    text.append(js[j])
                    j += 1
            out.append("".join(text))
            i, last = j + 1, c
        else:
            if not c.isspace():
                last = c
            elif c == "\n" and last in ")]}":
                pass
            i += 1
    return out


def player_text():
    """(where, text) for every string in the scripts that is not a debug line, and the visible text of page.html."""
    found = []
    for path in sorted(glob.glob(os.path.join(PARTS, "script", "*.js")) + [os.path.join(PARTS, "typedcode.js")]):
        js = open(path, encoding="utf-8").read()
        js = re.sub(r"\bdbg\((?:[^()]|\([^()]*\))*\)", "dbg()", js)          # the debug list in Settings: not player text
        found += [(os.path.basename(path), s) for s in strings(js)]
    html = open(os.path.join(PARTS, "page.html"), encoding="utf-8").read()
    html = re.sub(r"(?s)<(script|style)>.*?</\1>", "", html)
    found += [("page.html", s) for s in re.findall(r">([^<>]+)<", html) + re.findall(r'(?:aria-label|title|placeholder|alt|content)="([^"]*)"', html)]
    return found


def problems():
    bad = []
    for where, s in player_text():
        if "—" in s or "\\u2014" in s:
            bad.append("%s: an em dash in %r" % (where, s[:70]))
        if re.search(r"(?i)\b(watch|see|check|on|at|to) the screen\b", s) or re.search(r"(?i)\bthe screen\b(?! share)", s):
            bad.append("%s: 'the screen' for the Shared Screen in %r" % (where, s[:70]))
    return bad


def run(check):
    texts = player_text()
    check("wording: the scan finds the page's text (%d strings)" % len(texts), len(texts) > 800 and any(s == "Look at the Shared Screen" for _, s in texts), len(texts))
    bad = problems()
    check("wording: no player text says 'the screen' for the Shared Screen, and none holds an em dash", not bad, bad[:6])
    said = [s for _, s in texts]
    check("wording: one word for the coach ('coach', never 'stagecoach' in what a player reads), 'Inn' with a capital",
          not [s for s in said if re.search(r"\b[Ss]tagecoach\b", s) and " " in s] and not [s for s in said if re.search(r"\b(at|the) inn\b", s)],
          [s for s in said if re.search(r"\b[Ss]tagecoach\b", s) and " " in s or re.search(r"\b(at|the) inn\b", s)][:4])


if __name__ == "__main__":
    def show(name, ok, detail=""):
        print(("PASS  " if ok else "FAIL  ") + name + ("" if ok else "   -> " + str(detail)))
    run(show)
