"""Render Play Store PNGs from the app-icon design (no text, 32-bit RGBA, 1:1).
Outputs: app-icon-512.png (Play app icon), iap-icon-1024.png (in-app product icon, with unlock badge)."""
from PIL import Image, ImageDraw
import math, os

OUT = os.path.dirname(os.path.abspath(__file__))
K = 4                       # supersample
N = 1024 * K
S = N / 456                 # svg viewBox -> pixels

def gradient():
    im = Image.new("RGBA", (N, N))
    px = im.load()
    a, b = (0x0F, 0x2A, 0x33), (0x0A, 0x1A, 0x20)
    for y in range(N):
        for x in range(N):
            t = (x + y) / (2 * N)
            px[x, y] = tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3)) + (255,)
    return im

def line(d, pts, w, col):
    d.line([(x * S, y * S) for x, y in pts], fill=col, width=round(w * S), joint="curve")
    r = w * S / 2
    for x, y in (pts[0], pts[-1]):
        d.ellipse([x * S - r, y * S - r, x * S + r, y * S + r], fill=col)

def arc(cx, cy, r, a0, a1, n=24):
    return [(cx + r * math.cos(math.radians(a0 + (a1 - a0) * i / n)),
             cy + r * math.sin(math.radians(a0 + (a1 - a0) * i / n))) for i in range(n + 1)]

def glyph(d):
    teal, face = "#5EEAD4", "#E0F7F7"
    w = 22
    line(d, [(120, 190), (120, 130)] + arc(150, 130, 30, 180, 270) + [(150, 100), (210, 100)], w, teal)
    line(d, [(336, 190), (336, 130)] + arc(306, 130, 30, 0, -90) + [(306, 100), (246, 100)], w, teal)
    line(d, [(120, 266), (120, 326)] + arc(150, 326, 30, 180, 90) + [(150, 356), (210, 356)], w, teal)
    line(d, [(336, 266), (336, 326)] + arc(306, 326, 30, 0, 90) + [(306, 356), (246, 356)], w, teal)
    d.ellipse([(228 - 46) * S, (214 - 46) * S, (228 + 46) * S, (214 + 46) * S], fill=face)
    d.pieslice([148 * S, 260 * S, 308 * S, 400 * S], 180, 360, fill=face)

def badge(d):
    """Gold open-padlock badge, bottom right."""
    cx, cy, R = 350, 350, 70
    d.ellipse([(cx - R) * S, (cy - R) * S, (cx + R) * S, (cy + R) * S], fill="#FBBF24", outline="#0A1A20", width=round(8 * S))
    dark = "#0F2A33"
    d.rounded_rectangle([(cx - 30) * S, (cy - 4) * S, (cx + 30) * S, (cy + 38) * S], radius=7 * S, fill=dark)
    line(d, [(cx - 16, cy - 4), (cx - 16, cy - 22)] + arc(cx, cy - 22, 16, 180, 360) + [(cx + 16, cy - 36)], 9, dark)

def save(im, name, size):
    im = im.resize((size, size), Image.LANCZOS)
    im.save(os.path.join(OUT, name), "PNG")

base = gradient()
d = ImageDraw.Draw(base); glyph(d)
save(base, "app-icon-512.png", 512)

iap = base.copy(); d = ImageDraw.Draw(iap); badge(d)
save(iap, "iap-icon-1024.png", 1024)
