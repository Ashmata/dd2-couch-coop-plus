"""Makes the installer's pictures from the brand masters, in the F8 panel's dark gold-on-black look.

    python tools/package/art/make_art.py        (needs Pillow; Windows Python, for the Palatino font)

Writes beside this file (committed, so building the installer needs no Pillow):
  wizard-<w>x<h>.png   the tall picture on the Welcome and Finish pages, 164:314, for 100, 125, 150, 200 and 250 % Windows scaling
                       (Inno Setup 6.6+ image areas: 100 % 202x386 ... 250 % 534x1022; Setup picks the closest)
  small-<n>.png        the square top-right picture on the other pages (100 % 58, 125 % 77, 150 % 97, 200 % 124, 250 % 159)
  setup.ico            the Setup program's icon, from the couch co-op icon
Sources: release/brand/masters/couch-coop-icon.png. Colours: the panel's background and gold (PanelTheme.cs).
"""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
ICON = Image.open(os.path.join(ROOT, 'release', 'brand', 'masters', 'couch-coop-icon.png')).convert('RGB')
BG, GOLD, TEXT, DIM, EMBER = (13, 11, 10), (217, 164, 65), (239, 230, 214), (179, 165, 145), (138, 66, 21)
FONTS = 'C:/Windows/Fonts/'
L = Image.LANCZOS


def font(name, size):
    try:
        return ImageFont.truetype(FONTS + name, size)
    except OSError:
        return ImageFont.load_default()


def wizard(w, h):
    """The icon at the top, fading into the dark, an ember glow, then the name in gold and the studio line."""
    im = Image.new('RGB', (w, h), BG)
    glow = Image.new('RGB', (w, h), BG)
    d = ImageDraw.Draw(glow)
    d.ellipse((-w * .4, h * .42, w * 1.4, h * 1.05), fill=(42, 19, 8))
    glow = glow.filter(ImageFilter.GaussianBlur(w * .3))
    im.paste(glow)
    pic = ICON.resize((w, w), L)
    fade = Image.new('L', (w, w), 255)
    fd = ImageDraw.Draw(fade)
    for y in range(int(w * .72), w):            # the bottom of the picture melts into the background
        fd.line((0, y, w, y), fill=int(255 * (w - y) / (w * .28)))
    im.paste(pic, (0, int(h * .04)), fade)
    d = ImageDraw.Draw(im)
    cx, y = w // 2, int(h * .04) + int(w * .98)
    d.text((cx, y), 'DD2 Couch Co-op+', font=font('palab.ttf', round(w * .084)), fill=GOLD, anchor='mt')
    y += round(w * .16)
    d.line((w * .2, y, w * .8, y), fill=(90, 70, 40), width=max(1, w // 200))
    y += round(w * .05)
    d.text((cx, y), 'An Ashmatonian Mod', font=font('palai.ttf', round(w * .085)), fill=DIM, anchor='mt')
    y += round(w * .17)
    for line in ('Local or', 'Online.'):
        d.text((cx, y), line, font=font('pala.ttf', round(w * .075)), fill=TEXT if line.startswith('Local') else (240, 138, 46), anchor='mt')
        y += round(w * .1)
    d.rectangle((0, 0, w - 1, h - 1), outline=(58, 46, 36), width=max(1, w // 160))
    return im


def small(n):
    """The whole icon (its big DD2 letters stay readable when small), with a thin gold edge."""
    pic = ICON.resize((n, n), L)
    d = ImageDraw.Draw(pic)
    d.rectangle((0, 0, n - 1, n - 1), outline=GOLD, width=max(1, n // 40))
    return pic


def main():
    for w, h in ((202, 386), (269, 515), (336, 643), (430, 824), (534, 1022)):
        wizard(w, h).save(os.path.join(HERE, 'wizard-%dx%d.png' % (w, h)), optimize=True)
    for n in (58, 77, 97, 124, 159):
        small(n).save(os.path.join(HERE, 'small-%d.png' % n), optimize=True)
    ICON.save(os.path.join(HERE, 'setup.ico'), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    for f in sorted(os.listdir(HERE)):
        if not f.endswith('.py'):
            print(f, os.path.getsize(os.path.join(HERE, f)) // 1024, 'KB')


if __name__ == '__main__':
    main()
