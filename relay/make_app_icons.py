"""Makes the installable app's icons from the brand master: relay/pages/app/*.png. Needs Pillow (the Windows python has it).

    python relay/make_app_icons.py

Run again only when the master picture changes; the results are committed.
"""
from pathlib import Path
from PIL import Image

HERE = Path(__file__).resolve().parent
master = Image.open(HERE.parent / "release/brand/masters/couch-coop-icon.png").convert("RGB")
out = HERE / "pages" / "app"
out.mkdir(parents=True, exist_ok=True)
BG = (13, 11, 10)   # #0d0b0a, the page's own background


def save(img, name):
    img.quantize(colors=256, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.FLOYDSTEINBERG).save(out / name, optimize=True)
    print(name, (out / name).stat().st_size, "bytes")


for size, name in ((192, "icon-192.png"), (512, "icon-512.png"), (180, "apple-touch-icon.png"), (48, "favicon-48.png")):
    save(master.resize((size, size), Image.LANCZOS), name)

# "maskable": a phone may cut the icon into a circle or a squircle, so the picture sits inside the middle 80%.
canvas = Image.new("RGB", (512, 512), BG)
inner = round(512 * 0.8)
canvas.paste(master.resize((inner, inner), Image.LANCZOS), ((512 - inner) // 2, (512 - inner) // 2))
save(canvas, "maskable-512.png")
