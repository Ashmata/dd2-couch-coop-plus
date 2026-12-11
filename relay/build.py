"""Puts the controller page where the relay can hand it out: pages/<fingerprint>.html, plus the fingerprints of its scripts."""
import base64, hashlib, json, re, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "tools" / "controller-mock"))
import build_page
problem = build_page.check()   # the page the relay hands out must be the one the parts make (and the mod embeds)
assert not problem, problem
page = (HERE.parent / "src/Plugin/Web/page/index.html").read_bytes()
name = hashlib.sha256(page).hexdigest()[:16]
out = HERE / "pages"
out.mkdir(exist_ok=True)
(out / (name + ".html")).write_bytes(page)
index = out / "index.json"
known = json.loads(index.read_text()) if index.exists() else {}
known[name] = [base64.b64encode(hashlib.sha256(s).digest()).decode() for s in re.findall(rb"<script>(.*?)</script>", page, re.S)]
assert len(known[name]) in (2, 3), "the page should have two scripts (three once typedcode.js is pasted in)"
index.write_text(json.dumps(known, indent=1) + "\n")
print("page", name)
