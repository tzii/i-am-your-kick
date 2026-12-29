"""Draws dropkick.png, an original 128 px icon in the game's white silhouette style."""
import math, pathlib
from PIL import Image, ImageDraw
S = 8
im = Image.new("L", (128 * S, 128 * S), 0)
d = ImageDraw.Draw(im)
def dot(x, y, r, v=255): d.ellipse([(x - r) * S, (y - r) * S, (x + r) * S, (y + r) * S], fill=v)
def limb(pts, w, v=255):
    for a, b in zip(pts, pts[1:]): d.line([a[0] * S, a[1] * S, b[0] * S, b[1] * S], fill=v, width=int(w * S))
    for x, y in pts: dot(x, y, w / 2, v)
def poly(pts, v=255): d.polygon([(x * S, y * S) for x, y in pts], fill=v)
def boot(hx, hy, deg):  # hx, hy is the ankle. The sole faces along deg.
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    shape = [(-6, -8.5), (2, -8.5), (3, -12), (6, -15), (13, -15), (13, 7.5), (-6, 7.5)]
    poly([(hx + x * c - y * s, hy + x * s + y * c) for x, y in shape])
TILT = -24
dot(27, 29, 17)                          # head
limb([(27, 63), (39, 92)], 25)           # torso, leaning back
limb([(24, 60), (9, 84)], 11)            # trailing arm
for hip, ankle in (((40, 76), (74, 57)), ((42, 100), (84, 84))):
    limb([(39, 92), hip, ankle], 17); boot(*ankle, TILT)
for deg, n in ((-66, 25), (TILT, 29), (18, 25)):  # impact burst
    a, p = math.radians(deg), math.radians(deg + 90)
    bx, by = 97 + 7 * math.cos(a), 57 + 19 * math.sin(math.radians(deg - TILT))
    poly([(bx + 6 * math.cos(p), by + 6 * math.sin(p)), (bx - 6 * math.cos(p), by - 6 * math.sin(p)),
          (bx + n * math.cos(a), by + n * math.sin(a))])
a = im.resize((128, 128), Image.LANCZOS)
out = Image.new("RGBA", (128, 128), (255, 255, 255, 0)); out.putalpha(a)
out.save(pathlib.Path(__file__).with_name("dropkick.png"), optimize=True)
