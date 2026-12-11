"""Packs the rendered dice frames into the sprite sheets the controller page loads, and makes preview sheets.

Run with Blender's own Python (it brings numpy and can write WebP; nothing else is needed):

    blender -b -P pack_dice.py -- --in <render folder> --assets <src/Plugin/Web/page/assets> --preview <art/dice/preview> [--quality 80] [--cell 176]

For each variant (a, b) found in the render folder:
  dice-<v>.webp       40 tumble frames, 8 x 5 grid, left to right then top to bottom
  dice-<v>-<n>.webp   the same grid: drawn OVER the tumble so the die carries n on the face it lands on (only the pixels that differ)
  the same as PNG     for the game screen
  preview/rolls-<v>.png   whole rolls that land on 6, 14 and 20
dice.json describes the layout and timing for the page.
"""
import bpy, sys, os, json
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default):
    return argv[argv.index(name) + 1] if name in argv else default


HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.abspath(arg("--in", os.path.join(HERE, "out")))
ASSETS = os.path.abspath(arg("--assets", os.path.join(HERE, "..", "..", "src", "Plugin", "Web", "page", "assets")))
PREVIEW = os.path.abspath(arg("--preview", os.path.join(HERE, "preview")))
QUALITY = int(arg("--quality", "80"))
CELL = int(arg("--cell", "256"))
FRAMES, COLS, ROWS, NUMS = 40, 8, 5, 20
HOST = os.path.abspath(arg("--host", os.path.join(HERE, "..", "..", "src", "Plugin", "Coop", "Panel", "dice")))   # PNG copies for the game screen (Unity cannot read WebP)
BOXES = {}
BG = np.array([0x0d, 0x0b, 0x0a], dtype=np.float32) / 255.0      # the page's background


def load(path):
    """-> float array (h, w, 4), top row first, straight alpha, sRGB values 0-1."""
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape(h, w, 4)[::-1].copy()


def save(arr, path, fmt, quality=90):
    h, w, _ = arr.shape
    img = bpy.data.images.new("out", w, h, alpha=True)
    img.alpha_mode = "STRAIGHT"
    img.pixels.foreach_set(np.clip(arr[::-1], 0, 1).astype(np.float32).ravel())
    img.filepath_raw = path
    img.file_format = fmt
    img.save(quality=quality)
    bpy.data.images.remove(img)
    return os.path.getsize(path)


def to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def to_srgb(c):
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 0) ** (1 / 2.4) - 0.055)


def shrink(arr, cell):
    """Box-filter down to cell x cell, averaging premultiplied linear colour so edges get no light or dark fringe."""
    h, w, _ = arr.shape
    k = h // cell
    if k <= 1:
        return arr
    a = arr[..., 3:4]
    pre = to_linear(arr[..., :3]) * a
    pre = pre[:cell * k, :cell * k].reshape(cell, k, cell, k, 3).mean(axis=(1, 3))
    al = a[:cell * k, :cell * k].reshape(cell, k, cell, k, 1).mean(axis=(1, 3))
    rgb = to_srgb(np.where(al > 1e-5, pre / np.maximum(al, 1e-5), 0))
    return np.concatenate([rgb, al], axis=2).astype(np.float32)


def over(top, bottom_rgb):
    a = top[..., 3:4]
    return top[..., :3] * a + bottom_rgb * (1 - a)


def grid(cells, cols, rows, cell):
    sheet = np.zeros((rows * cell, cols * cell, cells[0].shape[2]), dtype=np.float32)
    for i, c in enumerate(cells):
        y, x = divmod(i, cols)
        sheet[y * cell:(y + 1) * cell, x * cell:(x + 1) * cell] = c
    return sheet


def dilate(mask, times):
    for _ in range(times):
        m = mask.copy()
        m[1:] |= mask[:-1]; m[:-1] |= mask[1:]; m[:, 1:] |= mask[:, :-1]; m[:, :-1] |= mask[:, 1:]
        mask = m
    return mask


def pack(v):
    folder = os.path.join(SRC, v)
    with open(os.path.join(folder, "meta.json")) as fh:
        heights = json.load(fh)["height"]
    low = min(heights)
    # The shadow is handled apart from the die: it fades toward the rim of the picture, and it is only at full strength
    # when the die is on the table. In the air the real shadow lies far off to the side and would be cut by the frame.
    ramp = np.clip((np.minimum(np.arange(CELL), np.arange(CELL)[::-1]) + 0.5) / (CELL * 0.10), 0, 1)
    ramp = ramp * ramp * (3 - 2 * ramp)
    rim = np.minimum(ramp[:, None], ramp[None, :]).astype(np.float32)
    frames, edge, solid = [], 0.0, 0
    for i in range(1, FRAMES + 1):
        full = shrink(load(os.path.join(folder, "f_%02d.png" % i)), CELL)
        die = shrink(load(os.path.join(folder, "a_%02d.png" % i)), CELL)[..., 3]
        die = np.minimum(die, full[..., 3])
        shadow = np.clip(full[..., 3] - die, 0, 1)
        near = float(np.clip(1 - (heights[i - 1] - low) / 0.9, 0, 1)) ** 1.5
        alpha = die + shadow * rim * (0.25 + 0.75 * near)
        pre = full[..., :3] * full[..., 3:4]                      # the shadow adds no colour, so this is the die's light alone
        full[..., :3] = np.where(alpha[..., None] > 1e-4, pre / np.maximum(alpha[..., None], 1e-4), 0)
        full[..., 3] = alpha
        frames.append(np.clip(full, 0, 1))
        edge = max(edge, float(max(alpha[0].max(), alpha[-1].max(), alpha[:, 0].max(), alpha[:, -1].max())))
        solid = max(solid, int((die[0] > 0.02).sum() + (die[-1] > 0.02).sum() + (die[:, 0] > 0.02).sum() + (die[:, -1] > 0.02).sum()))
    rest = frames[-1]
    os.makedirs(ASSETS, exist_ok=True)
    os.makedirs(HOST, exist_ok=True)
    os.makedirs(PREVIEW, exist_ok=True)
    sizes, changed, strips = {}, [], []

    def both(arr, name, quality):
        sizes[name + ".webp"] = save(arr, os.path.join(ASSETS, name + ".webp"), "WEBP", quality)
        sizes[name + ".png"] = save(arr, os.path.join(HOST, name + ".png"), "PNG", 100)

    both(grid(frames, COLS, ROWS, CELL), "dice-%s" % v, QUALITY)
    for n in range(1, NUMS + 1):
        cells = []
        for i in range(1, FRAMES + 1):
            path = os.path.join(folder, "n_%02d_%02d.png" % (n, i))
            base = frames[i - 1]
            if not os.path.exists(path):
                cells.append(np.zeros_like(base))
                continue
            full = shrink(load(path), CELL)
            diff = np.abs(full[..., :3] - base[..., :3]).max(axis=2) * (full[..., 3] > 0.97) * (base[..., 3] > 0.97)
            core = diff > 0.07                                       # lone pixels are render noise, not a numeral
            near = sum(np.roll(np.roll(core, dy, 0), dx, 1).astype(int) for dy in (-1, 0, 1) for dx in (-1, 0, 1))
            mask = dilate(core & (near >= 4), 3) & (full[..., 3] > 0.97)
            cells.append(np.where(mask[..., None], np.dstack([full[..., :3], np.ones(mask.shape, np.float32)]), 0).astype(np.float32))
        changed.append(int((cells[-1][..., 3] > 0).sum()))
        both(grid(cells, COLS, ROWS, CELL), "dice-%s-%d" % (v, n), min(95, QUALITY + 5))
        if n in (6, 14, 20):
            strips.append(np.dstack([over(grid(cells, COLS, ROWS, CELL), over(grid(frames, COLS, ROWS, CELL), BG)), np.ones((ROWS * CELL, COLS * CELL), np.float32)]))
    save(np.concatenate(strips, axis=0), os.path.join(PREVIEW, "rolls-%s.png" % v), "PNG")
    # where the resting die sits in the cell (solid pixels only), so the page can centre it over its badge
    ys, xs = np.nonzero(rest[..., 3] > 0.985)
    box = [round(float(xs.min()) / CELL, 4), round(float(ys.min()) / CELL, 4), round(float(xs.max() + 1) / CELL, 4), round(float(ys.max() + 1) / CELL, 4)]
    print("PACK %s: alpha at the frame edge max %.3f; die pixels touching the frame edge %d (should be 0); decal pixels per number %d-%d; resting die box %s"
          % (v, edge, solid, min(changed), max(changed), box), flush=True)
    BOXES[v] = box
    return sizes


def main():
    sizes = {}
    variants = [v for v in ("a", "b") if os.path.exists(os.path.join(SRC, v, "f_%02d.png" % FRAMES)) and os.path.exists(os.path.join(SRC, v, "n_20_%02d.png" % FRAMES))]
    for v in variants:
        sizes.update(pack(v))
    meta = {
        "about": "Tie-break dice for the controller page. Original art; see art/dice/README.md.",
        "cell": CELL,
        "tumbles": [{"id": v, "sheet": "dice-%s.webp" % v, "frames": FRAMES, "cols": COLS, "rows": ROWS,
                     "numbers": "dice-%s-<number>.webp" % v,
                     "restBox": BOXES[v]} for v in variants],
    }
    path = os.path.join(ASSETS, "dice.json")
    with open(path, "w", newline="\n") as fh:
        json.dump(meta, fh, indent=1)
        fh.write("\n")
    sizes["dice.json"] = os.path.getsize(path)
    for name, size in sizes.items():
        print("PACK %-18s %7.1f KB" % (name, size / 1024.0), flush=True)
    print("PACK total %.1f KB" % (sum(sizes.values()) / 1024.0), flush=True)


main()
